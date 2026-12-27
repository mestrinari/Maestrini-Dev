using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MaestriniDev.Apresentacao.Modulos.Olho;
using MaestriniDev.Infraestrutura.Video;
using MaestriniDev.Nucleo.Olho;

internal static partial class CameraChecks
{
    private static async Task VerificarAssistenteNaJanelaAsync(Action<bool, string> check)
    {
        var camera = new CameraSimulada { Candidatas = [Primeira, Segunda] };
        var relogio = new RelogioManualOlho();
        var rastreador = new RastreadorSimulado();
        var saida = new CursorEmMemoria();
        MonitorOlho[] monitores =
        [
            new("principal", "Principal", true, new LimitesMonitorOlho(0, 0, 1920, 1080)),
            new("esquerdo", "Esquerdo", false, new LimitesMonitorOlho(-1280, 0, 1280, 720))
        ];
        var janela = new JanelaOlho(camera, relogio, rastreador, listarMonitores: () => monitores, saidaCursor: saida,
            registrarAtalho: (_, parar) => new AtalhoEmMemoria(parar, 0));
        janela.Show();
        JanelaAssistenteOlho? modal = null;
        try
        {
            var origem = Obter<Button>(janela, "AbrirAssistente");
            var aberturaModal = janela.Dispatcher.InvokeAsync(() => Clicar(origem));
            await EsperarAsync(() => janela.OwnedWindows.OfType<JanelaAssistenteOlho>().Any(w => w.IsVisible));
            modal = janela.OwnedWindows.OfType<JanelaAssistenteOlho>().Single();
            var selecaoCamera = Campo<ComboBox>("Camera");
            var selecaoMonitor = Campo<ComboBox>("Monitor");
            var continuar = Campo<Button>("Continuar");
            await EsperarAsync(() => selecaoCamera.HasItems);
            check(!continuar.IsEnabled && Campo<TextBlock>("Etapa").Text == "Etapa 1 de 10" && modal.Owner == janela,
                "Assistente: a etapa de preparação é modal e aguarda prévia e monitor antes de avançar");

            selecaoCamera.SelectedItem = Segunda;
            selecaoMonitor.SelectedIndex = 1;
            var espelhar = Campo<CheckBox>("Espelhar");
            espelhar.IsChecked = false;
            espelhar.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await EsperarAsync(() => Campo<Button>("IniciarVideo").IsEnabled);
            Clicar(Campo<Button>("IniciarVideo"));
            var aberturaCamera = camera.Aberturas.Single();
            var captura = aberturaCamera.Concluir();
            var previa = Obter<Image>(janela, "ImagemPrevia");
            byte pixel = 0;

            async Task EnviarAsync(CenarioRastreio cenario, int intervalo = 1000, PontoOlho? ponto = null)
            {
                relogio.Avancar(intervalo);
                byte cor = ++pixel;
                aberturaCamera.Enviar(cor);
                var leitura = await rastreador.AguardarAsync();
                if (ponto is { } p)
                    leitura.Concluir(new AmostraRastreamento(leitura.Quadro.Identidade, EstadoAmostra.Valida, p, 0.99));
                else
                    leitura.Concluir(cenario);
                await EsperarAsync(() => previa.Source is not null && LerAzul(previa) == cor);
            }

            await EnviarAsync(CenarioRastreio.SemMao);
            await EsperarAsync(() => continuar.IsEnabled);
            var video = Campo<System.Windows.Shapes.Rectangle>("Video");
            var imagemModal = new RenderTargetBitmap((int)Math.Ceiling(video.ActualWidth),
                (int)Math.Ceiling(video.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            imagemModal.Render(video);
            var amostraPrevia = new byte[4];
            imagemModal.CopyPixels(new Int32Rect(imagemModal.PixelWidth / 2, imagemModal.PixelHeight / 2, 1, 1), amostraPrevia, 4, 0);
            check(aberturaCamera.Camera == Segunda && janela.Coordenador.Calibracao.Monitor == monitores[1] &&
                !janela.Coordenador.Calibracao.Configuracao.Espelhada &&
                video.Fill is VisualBrush brush && ReferenceEquals(brush.Visual, janela.FindName("PreviaOlho")) &&
                amostraPrevia.SequenceEqual(new byte[] { pixel, 0, 0, 255 }),
                "Assistente: seleção, espelhamento e prévia usam a configuração real do Olho");

            Clicar(continuar);
            var iniciar = Campo<Button>("IniciarFundo");
            check(iniciar.IsEnabled && Campo<TextBlock>("TempoFundo").Text == "02:00 restantes" && !janela.Coordenador.PodeAtivarCursor,
                "Assistente: a etapa de fundo oferece início manual de 120 s com saída de cursor bloqueada");
            Clicar(iniciar);
            janela.Coordenador.AtivarCursor();
            await EnviarAsync(CenarioRastreio.Centro);
            await EnviarAsync(CenarioRastreio.Centro, 50);
            modal.AtualizarTela();
            var ocorrencias = Campo<ListBox>("Ocorrencias");
            Clicar(Campo<Button>("QuadroSemMao"));
            check(ocorrencias.Items.Count == 1 && Campo<TextBlock>("ContagemFundo").Text.Contains("2 marcações") &&
                Campo<TextBlock>("ObservacaoSelecionada").Text.Contains("estava sem mãos") && saida.Tentativas == 0,
                "Assistente: duas marcações produzem uma ocorrência classificável, com zero comandos de cursor");

            for (int i = 0; i < 119; i++)
                await EnviarAsync(CenarioRastreio.SemMao);
            modal.AtualizarTela();
            var concluir = Campo<Button>("Concluir");
            check(concluir.Visibility == Visibility.Collapsed && Campo<TextBlock>("EstadoFundo").Text.Contains("repita"),
                "Assistente: uma observação com marcação permanece em revisão ao completar o prazo");

            janela.Coordenador.InvalidarTopologia();
            modal.AtualizarTela();
            check(continuar.IsVisible && Campo<TextBlock>("AvisoPreparacao").Text.Contains("mudou"),
                "Assistente: mudança de topologia invalida o resultado e volta à preparação");

            espelhar.IsChecked = true;
            espelhar.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Clicar(continuar);
            Clicar(iniciar);
            for (int i = 0; i < 119; i++)
                await EnviarAsync(CenarioRastreio.SemMao);
            modal.AtualizarTela();
            check(concluir.Visibility == Visibility.Collapsed && Campo<TextBlock>("TempoFundo").Text == "00:01 restantes",
                "Assistente: repetir usa uma contagem nova e aguarda o prazo completo");
            await EnviarAsync(CenarioRastreio.SemMao);
            modal.AtualizarTela();
            var conferir = Campo<Button>("ConferirIndicador");
            check(conferir.IsVisible && !concluir.IsVisible && Campo<TextBlock>("EstadoFundo").Text.Contains("aprovado") &&
                !janela.Coordenador.CursorArmado, "Assistente: 120 s de observação limpa liberam a conferência do indicador");
            Clicar(conferir);
            var confirmarIndicador = Campo<Button>("ConfirmarIndicador");
            var progresso = Campo<TextBlock>("ProgressoIndicador");
            check(Campo<TextBlock>("Etapa").Text == "Etapa 3 de 10" && !confirmarIndicador.IsEnabled && !concluir.IsVisible,
                "Indicador: começa no primeiro quadrante e aguarda uma nova amostra");

            async Task ObservarIndicador(CenarioRastreio cenario)
            {
                await EnviarAsync(cenario, 50);
                modal.AtualizarTela();
            }

            await ObservarIndicador(CenarioRastreio.SuperiorEsquerdo);
            Clicar(confirmarIndicador);
            check(!confirmarIndicador.IsEnabled && progresso.Text.StartsWith("0 de 7"),
                "Indicador: bloqueia confirmação de quadrante errado na prévia espelhada");
            await ObservarIndicador(CenarioRastreio.SuperiorDireito);
            relogio.Avancar(151);
            Clicar(confirmarIndicador);
            check(!confirmarIndicador.IsEnabled && progresso.Text.StartsWith("0 de 7"),
                "Indicador: uma leitura que venceu antes do clique não confirma a checagem");
            await ObservarIndicador(CenarioRastreio.SuperiorDireito);
            Clicar(confirmarIndicador);
            check(progresso.Text.StartsWith("1 de 7") && !confirmarIndicador.IsEnabled,
                "Indicador: aceita o quadrante orientado e exige uma nova leitura para o próximo");
            Clicar(Campo<Button>("RepetirIndicador"));
            check(progresso.Text.StartsWith("0 de 7") && !confirmarIndicador.IsEnabled,
                "Indicador: repetir zera as confirmações sem refazer o teste de fundo");

            foreach (var cenario in new[] { CenarioRastreio.SuperiorDireito, CenarioRastreio.SuperiorEsquerdo,
                CenarioRastreio.InferiorDireito, CenarioRastreio.InferiorEsquerdo })
            {
                await ObservarIndicador(cenario);
                Clicar(confirmarIndicador);
            }

            check(progresso.Text.StartsWith("4 de 7") && Campo<TextBlock>("TituloChecagem").Text == "Mão inclinada",
                "Indicador: os quatro quadrantes antecedem a conferência visual da mão inclinada");
            await ObservarIndicador(CenarioRastreio.Centro);
            Clicar(confirmarIndicador);
            await ObservarIndicador(CenarioRastreio.Ambigua);
            check(!confirmarIndicador.IsEnabled && progresso.Text.StartsWith("5 de 7"),
                "Indicador: duas mãos não satisfazem a checagem de retirada");
            await ObservarIndicador(CenarioRastreio.SemMao);
            Clicar(confirmarIndicador);
            await ObservarIndicador(CenarioRastreio.SemMao);
            check(!confirmarIndicador.IsEnabled && progresso.Text.StartsWith("6 de 7") && !concluir.IsVisible,
                "Indicador: ausência de mão não satisfaz a checagem de ambiguidade");
            await ObservarIndicador(CenarioRastreio.Ambigua);
            Clicar(confirmarIndicador);
            var prepararCanto = Campo<Button>("PrepararCantoSuperior");
            check(progresso.Text.StartsWith("7 de 7") && prepararCanto.IsVisible && !concluir.IsVisible && saida.Tentativas == 0,
                "Indicador: confirma ambiguidade, completa as sete observações e não emite comandos de cursor");
            var areaAntesDaCaptura = janela.Coordenador.Calibracao.Configuracao.Area;
            Clicar(prepararCanto);
            var capturarCanto = Campo<Button>("CapturarCantoAssistente");
            var prepararInferior = Campo<Button>("PrepararCantoInferior");
            var progressoCanto = Campo<TextBlock>("ProgressoCantoSuperior");
            var marcadorCanto = janela.FindName("MarcadorCantoSuperior") as FrameworkElement;
            check(Campo<TextBlock>("Etapa").Text == "Etapa 4 de 10" && progressoCanto.Text.StartsWith("0 de 5") && !prepararInferior.IsVisible,
                "Canto superior: a captura exige ação explícita na quarta etapa");

            relogio.Avancar(50);
            byte corPendente = ++pixel;
            aberturaCamera.Enviar(corPendente);
            var leituraPendente = await rastreador.AguardarAsync();
            Clicar(capturarCanto);
            leituraPendente.Concluir(CenarioRastreio.Centro);
            await EsperarAsync(() => LerAzul(previa) == corPendente);
            await EnviarAsync(CenarioRastreio.Ambigua, 50);
            modal.AtualizarTela();
            check(progressoCanto.Text.StartsWith("0 de 5"), "Canto superior: ignora leitura pendente anterior ao comando e leitura ambígua");
            for (int i = 0; i < 4; i++)
                await EnviarAsync(CenarioRastreio.Centro, 50);
            modal.AtualizarTela();
            check(progressoCanto.Text.StartsWith("4 de 5") && !prepararInferior.IsVisible, "Canto superior: quatro amostras não concluem a captura");
            relogio.Avancar(151);
            await janela.Coordenador.AtualizarAsync();
            modal.AtualizarTela();
            check(progressoCanto.Text.StartsWith("0 de 5"), "Canto superior: uma lacuna maior que o frescor reinicia a coleta parcial");

            foreach (PontoOlho ponto in new PontoOlho[] { new(.75, .22), new(.8, .25), new(.83, .27), new(.78, .29), new(.85, .2) })
                await EnviarAsync(CenarioRastreio.Centro, 50, ponto);
            modal.AtualizarTela();
            check(progressoCanto.Text.StartsWith("5 de 5") && prepararInferior.IsVisible && marcadorCanto?.IsVisible == true &&
                janela.Coordenador.Calibracao.CantoSuperior is { } mediana && Math.Abs(mediana.X - .2) < 1E-8 && mediana.Y == .25,
                "Canto superior: cinco amostras fixam a mediana espelhada e mostram o ponto capturado");
            Clicar(capturarCanto);
            check(progressoCanto.Text.StartsWith("0 de 5") && marcadorCanto?.IsVisible == false && !prepararInferior.IsVisible,
                "Canto superior: repetir remove o ponto anterior e exige cinco novas amostras");
            await EnviarAsync(CenarioRastreio.Centro, 50);
            Clicar(Campo<Button>("Voltar"));
            check(Campo<TextBlock>("Etapa").Text == "Etapa 3 de 10" && janela.Coordenador.Calibracao.AmostrasCanto == 0,
                "Canto superior: voltar cancela a coleta parcial");
            Clicar(prepararCanto);
            Clicar(capturarCanto);
            for (int i = 0; i < 5; i++)
                await EnviarAsync(CenarioRastreio.Centro, 50, new(.8, .2));
            modal.AtualizarTela();
            Clicar(prepararInferior);
            var capturarInferior = Campo<Button>("CapturarCantoInferiorAssistente");
            var progressoInferior = Campo<TextBlock>("ProgressoCantoInferior");
            var ensaiarArea = Campo<Button>("EnsaiarArea");
            var calibracao = janela.Coordenador.Calibracao;
            var retangulo = Obter<FrameworkElement>(janela, "RetanguloAreaAtiva");
            double larguraOriginal = retangulo.Width;
            check(Campo<TextBlock>("Etapa").Text == "Etapa 5 de 10" && progressoInferior.Text.StartsWith("0 de 5") && !ensaiarArea.IsVisible,
                "Canto inferior: etapa aguarda captura explícita com o canto superior registrado");

            async Task CapturarInferiorAsync(PontoOlho ponto)
            {
                Clicar(capturarInferior);
                for (int i = 0; i < 5; i++)
                    await EnviarAsync(CenarioRastreio.Centro, 50, ponto);
                modal.AtualizarTela();
            }

            await CapturarInferiorAsync(new(.9, .1));
            check(calibracao.PropostaInvalida && calibracao.TemCantoSuperior && progressoInferior.Text.StartsWith("5 de 5") && !ensaiarArea.IsVisible,
                "Canto inferior: cantos invertidos são recusados e o canto superior fica disponível para repetir");
            await CapturarInferiorAsync(new(.7, .85));
            check(calibracao.PropostaInvalida && calibracao.Configuracao.Area == areaAntesDaCaptura && retangulo.Width == larguraOriginal,
                "Canto inferior: área estreita não substitui o retângulo ativo");

            Clicar(capturarInferior);
            await EnviarAsync(CenarioRastreio.Ambigua, 50);
            for (int i = 0; i < 4; i++)
                await EnviarAsync(CenarioRastreio.Centro, 50, new(.1, .9));
            modal.AtualizarTela();
            check(progressoInferior.Text.StartsWith("4 de 5") && !ensaiarArea.IsVisible,
                "Canto inferior: ambiguidade não conta e quatro amostras não liberam confirmação");
            relogio.Avancar(151);
            await janela.Coordenador.AtualizarAsync();
            modal.AtualizarTela();
            check(progressoInferior.Text.StartsWith("0 de 5"), "Canto inferior: lacuna reinicia a coleta parcial");

            await CapturarInferiorAsync(new(.1, .9));
            check(calibracao.AreaProposta is { Direita: .9, Base: .9 } && calibracao.Configuracao.Area == areaAntesDaCaptura &&
                retangulo.Width > larguraOriginal && ensaiarArea.IsVisible && !concluir.IsVisible,
                "Canto inferior: prévia mostra área válida espelhada sem aplicá-la");
            Clicar(Campo<Button>("Voltar"));
            check(calibracao.AreaProposta is null && calibracao.TemCantoSuperior && retangulo.Width == larguraOriginal && !concluir.IsVisible,
                "Canto inferior: voltar descarta a proposta e preserva o canto superior");
            Clicar(prepararInferior);
            await CapturarInferiorAsync(new(.1, .9));
            var areaEsperada = calibracao.AreaProposta;
            Clicar(ensaiarArea);
            var progressoEnsaio = Campo<TextBlock>("ProgressoEnsaio");
            var cursorVirtual = Obter<FrameworkElement>(janela, "CursorVirtualOlho");
            var alvoVirtual = Obter<FrameworkElement>(janela, "AlvoVirtualOlho");
            var estabilidade = Campo<ProgressBar>("BarraEstabilidade");
            check(Campo<TextBlock>("Etapa").Text == "Etapa 6 de 10" && progressoEnsaio.Text.StartsWith("0 de 10") &&
                alvoVirtual.IsVisible && !cursorVirtual.IsVisible && !concluir.IsVisible,
                "Ensaio: inicia no centro e ignora a amostra anterior ao modal");

            async Task EnviarNoEnsaio(double x, double y)
            {
                var area = areaEsperada!.Value;
                var orientado = new PontoOlho(area.Esquerda + x * area.Largura, area.Topo + y * area.Altura);
                await EnviarAsync(CenarioRastreio.Centro, 50, orientado.Orientar(calibracao.Configuracao.Espelhada));
                modal.AtualizarTela();
            }

            foreach (var (x, y) in new[] { (.5, .5), (-.05, -.05), (1.05, -.05), (-.05, 1.05), (1.05, 1.05) })
                await EnviarNoEnsaio(x, y);
            check(progressoEnsaio.Text.StartsWith("5 de 10") && cursorVirtual.IsVisible && saida.Tentativas == 0,
                "Ensaio: centro e quatro cantos avançam usando a área espelhada e o monitor de origem negativa");
            for (int i = 0; i < 5; i++)
                await EnviarNoEnsaio(0, .5);
            check(progressoEnsaio.Text.StartsWith("5 de 10"), "Ensaio: tocar a borda não confirma saturação além dela");

            foreach (var (x, y) in new[] { (-.05, .5), (1.05, .5), (.5, -.05), (.5, 1.05) })
                for (int i = 0; i < 6; i++)
                    await EnviarNoEnsaio(x, y);
            check(progressoEnsaio.Text.StartsWith("9 de 10") && estabilidade.IsVisible && !concluir.IsVisible,
                "Ensaio: as quatro bordas saturam e o fluxo aguarda a estabilidade");

            for (int i = 0; i < 12; i++)
                await EnviarNoEnsaio(.5, .5);
            check(estabilidade.Value is > 0 and < 1 && !concluir.IsVisible, "Ensaio: menos de um segundo no centro não basta");
            await EnviarAsync(CenarioRastreio.SemMao, 50);
            modal.AtualizarTela();
            check(estabilidade.Value == 0 && !cursorVirtual.IsVisible, "Ensaio: retirada da mão apaga o ponto e reinicia a estabilidade");
            for (int i = 0; i <= 20; i++)
                await EnviarNoEnsaio(.5, .5);
            var prepararEngate = Campo<Button>("PrepararEngate");
            check(progressoEnsaio.Text.StartsWith("10 de 10") && prepararEngate.IsVisible && !concluir.IsVisible &&
                calibracao.Configuracao.Area == areaAntesDaCaptura && saida.Tentativas == 0,
                "Ensaio: um segundo estável libera confirmação com zero comandos de cursor real");
            Clicar(prepararEngate);
            var acaoEngate = Campo<Button>("AcaoEngate");
            var progressoEngate = Campo<TextBlock>("ProgressoEngate");
            var estadoEngate = Campo<TextBlock>("EstadoEngate");
            check(Campo<TextBlock>("Etapa").Text == "Etapa 7 de 10" && progressoEngate.Text.StartsWith("0 de 9") && !concluir.IsVisible,
                "Engate: a sétima etapa começa desativada e exige ativação manual simulada");
            Clicar(acaoEngate);
            Clicar(acaoEngate);
            check(estadoEngate.Text.Contains("5 segundos") && progressoEngate.Text.Contains("0 movimentos"),
                "Engate: cinco segundos sem mão desativam a simulação com zero movimentos");
            Clicar(acaoEngate);
            Clicar(acaoEngate);
            Clicar(acaoEngate);
            check(estadoEngate.Text.Contains("2/3") && progressoEngate.Text.Contains("0 movimentos"),
                "Engate: duas amostras mantêm a simulação aguardando mão");
            Clicar(acaoEngate);
            check(estadoEngate.Text.Contains("simulado ativo") && progressoEngate.Text.Contains("1 movimentos"),
                "Engate: a terceira amostra fresca emite o primeiro movimento virtual");
            Clicar(acaoEngate);
            check(estadoEngate.Text.Contains("pausado") && progressoEngate.Text.Contains("1 movimentos"),
                "Engate: retirar a mão interrompe a emissão imediatamente");
            Clicar(acaoEngate);
            Clicar(acaoEngate);
            check(estadoEngate.Text.Contains("exige reativação") && progressoEngate.Text.Contains("1 movimentos"),
                "Engate: após 500 ms a volta da mão mantém o controle desativado");
            Clicar(acaoEngate);
            for (int i = 0; i < 3; i++)
                Clicar(acaoEngate);
            var prepararReal = Campo<Button>("PrepararReal");
            check(prepararReal.IsVisible && !concluir.IsVisible && estadoEngate.Text.Contains("concluído") && progressoEngate.Text.Contains("2 movimentos") &&
                !janela.Coordenador.CursorArmado && saida.Tentativas == 0,
                "Engate: reativar e receber três novas amostras completa o ensaio e desliga a simulação");
            Clicar(Campo<Button>("RepetirEngate"));
            check(!concluir.IsVisible && progressoEngate.Text.StartsWith("0 de 9") && progressoEngate.Text.Contains("0 movimentos"),
                "Engate: repetir reinicia o relógio, o controle e os contadores");
            for (int i = 0; i < 13; i++)
                Clicar(acaoEngate);
            Clicar(prepararReal);
            check(Campo<TextBlock>("Etapa").Text == "Etapa 8 de 10" && !janela.Coordenador.CursorArmado && saida.Tentativas == 0,
                "Cursor real: entrar na oitava etapa aplica a área mas aguarda ativação expressa");
            Clicar(Campo<Button>("AtivarReal"));
            for (int i = 0; i < 3; i++)
                await EnviarNoEnsaio(.5, .5);
            foreach (var (x, y) in new[] { (-.05, -.05), (1.05, -.05), (-.05, 1.05), (1.05, 1.05) })
                await EnviarNoEnsaio(x, y);
            check(Campo<TextBlock>("EstadoReal").Text.StartsWith("5/5") && saida.Tentativas > 0,
                "Cursor real: somente emissões autorizadas confirmam os cinco destinos no adaptador de teste");
            Clicar(Campo<Button>("PararReal"));
            int movimentosAntes = saida.Tentativas;
            await EnviarNoEnsaio(.5, .5);
            check(!janela.Coordenador.CursorArmado && saida.Tentativas == movimentosAntes,
                "Cursor real: botão de parada impede emissões posteriores");
            Clicar(Campo<Button>("IrHomologacao"));
            check(Campo<TextBlock>("Etapa").Text == "Etapa 9 de 10" && !janela.Coordenador.CursorArmado,
                "Homologação: avançar preserva o atalho não testado como pendência e desativa o controle");
            Clicar(Campo<Button>("IniciarHomologacao"));
            for (int i = 0; i < 3; i++)
                await EnviarNoEnsaio(.5, .5);
            relogio.Avancar(300000);
            modal.AtualizarTela();
            check(Campo<TextBlock>("EstadoHomologacao").Text.Contains("300/300") && !janela.Coordenador.CursorArmado &&
                Campo<TextBlock>("ResultadoMetricas").Text.Contains("emissões"),
                "Homologação: o limite de cinco minutos congela as métricas e desativa a saída");
            Clicar(Campo<Button>("IrRevisao"));
            await EsperarAsync(() => !janela.Coordenador.Ocupado);
            modal.AtualizarTela();
            check(Campo<TextBlock>("Etapa").Text == "Etapa 10 de 10" && captura.Descartes == 1 &&
                Campo<ComboBox>("LuzBaixa").Text == "Pendente" && Campo<TextBlock>("ResumoFinal").Text.Contains("atalho pendente"),
                "Revisão: câmera liberada, cenários físicos pendentes e resultado do atalho explícito");
            Campo<ComboBox>("MaoInclinada").SelectedIndex = 2;
            using (var relatorio = System.Text.Json.JsonDocument.Parse(modal.GerarRelatorioJson()))
            {
                var raiz = relatorio.RootElement;
                check(raiz.GetProperty("CapturaLiberada").GetBoolean() && !raiz.GetProperty("Atalho").GetBoolean() &&
                    raiz.GetProperty("Cenarios").GetProperty("MaoInclinada").GetString() == "Falhou" &&
                    raiz.GetProperty("Cenarios").GetProperty("SegundaExecucao").GetString() == "Pendente" &&
                    raiz.GetProperty("Modelos").GetProperty("OnnxRuntime").GetString() == "1.32.0" &&
                    raiz.GetProperty("Metricas").GetProperty("Emissoes").GetInt64() >= 1,
                    "Relatório: JSON preserva falhas, pendências, hashes dos modelos e contagens da medição");
            }
            Clicar(concluir);
            await aberturaModal.Task;
            check(!modal.IsVisible && captura.Descartes == 1 && !janela.Coordenador.CursorArmado &&
                areaEsperada.HasValue && calibracao.Configuracao.Area == areaEsperada.Value && calibracao.AreaProposta is null,
                "Canto inferior: confirmar aplica a área e mantém o cursor desativado");

            Clicar(Obter<Button>(janela, "ConfirmarAreaAtiva"));
            check(!janela.Coordenador.PodeAtivarCursor, "Assistente: finalizar com a câmera parada exige nova sessão e ativação");
            Obter<ComboBox>(janela, "SeletorMonitor").SelectedIndex = 0;
            Clicar(Obter<Button>(janela, "ConfirmarAreaAtiva"));
            check(!janela.Coordenador.PodeAtivarCursor && janela.Coordenador.DetalheCursor.Contains("teste do fundo"),
                "Assistente: mudar o monitor exige novo teste mesmo após confirmar a área");

            await janela.Coordenador.PararAsync();
            var segundaAberturaModal = janela.Dispatcher.InvokeAsync(() => Clicar(origem));
            await EsperarAsync(() => janela.OwnedWindows.OfType<JanelaAssistenteOlho>().Any(w => w.IsVisible));
            modal = janela.OwnedWindows.OfType<JanelaAssistenteOlho>().Single();
            await EsperarAsync(() => Campo<Button>("IniciarVideo").IsEnabled);
            Clicar(Campo<Button>("IniciarVideo"));
            aberturaCamera = camera.Aberturas.Last();
            var capturaCancelada = aberturaCamera.Concluir();
            await EnviarAsync(CenarioRastreio.SemMao);
            await EsperarAsync(() => Campo<Button>("Continuar").IsEnabled);
            Clicar(Campo<Button>("Continuar"));
            Clicar(Campo<Button>("IniciarFundo"));
            check(Campo<Button>("Cancelar").IsCancel, "Assistente: durante o teste, Escape é a ação de cancelamento do modal");
            modal.Close();
            await segundaAberturaModal.Task;
            await EsperarAsync(() => janela.Coordenador.Estado == EstadoCapturaOlho.Parada && origem.IsEnabled);
            check(capturaCancelada.Descartes == 1 && previa.Source is null && !janela.Coordenador.CursorArmado,
                "Assistente: cancelar durante a observação libera a câmera aberta pelo assistente e deixa o cursor desativado");
        }
        finally
        {
            if (modal?.IsVisible == true)
                modal.Close();
            foreach (var pendente in camera.Aberturas.Where(abertura => !abertura.Completou))
                pendente.Concluir();
            await janela.RequestCloseAsync();
        }

        T Campo<T>(string nome) where T : class => (T)modal!.FindName(nome);
    }
}

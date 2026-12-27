using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MaestriniDev.Apresentacao.Modulos.Olho;
using MaestriniDev.Infraestrutura.Camera;
using MaestriniDev.Infraestrutura.Video;
using MaestriniDev.Infraestrutura.Visao;
using MaestriniDev.Nucleo.Olho;

internal static partial class CameraChecks
{
    private static readonly CameraOlho Primeira = new("grupo-1", "fonte-1", "Câmera USB");
    private static readonly CameraOlho Segunda = new("grupo-2", "fonte-2", "Câmera USB");

    public static async Task ExecutarAsync(Action<bool, string> check)
    {
        VerificarCopiaERenderizacao(check);
        await VerificarPrazosAsync(check);
        await VerificarCancelamentoEFalhasAsync(check);
        await VerificarJanelaAsync(check);
        await VerificarRastreamentoNaJanelaAsync(check);
        await VerificarCalibracaoNaJanelaAsync(check);
        await VerificarCursorNaJanelaAsync(check);
        await VerificarAssistenteNaJanelaAsync(check);
    }

    private static void VerificarCopiaERenderizacao(Action<bool, string> check)
    {
        byte[] origem = [99, 10, 20, 30, 0, 99, 99, 40, 50, 60, 0, 99];
        var quadro = ServicoCameraWindows.CopiarBgra(origem, 1, 6, 1, 2);
        check(quadro.Stride == 4 && quadro.Pixels.SequenceEqual(new byte[] { 10, 20, 30, 0, 40, 50, 60, 0 }),
            "A cópia BGRA8 respeita offset inicial e descarta o preenchimento das linhas");
        quadro = ServicoCameraWindows.CopiarBgra(origem, 7, -6, 1, 2);
        check(quadro.Pixels.SequenceEqual(new byte[] { 40, 50, 60, 0, 10, 20, 30, 0 }),
            "A cópia preserva a ordem visual quando o stride é negativo");
        bool rejeitou = false;
        try { ServicoCameraWindows.CopiarBgra(origem.AsSpan(0, 10), 1, 6, 1, 2); }
        catch (ArgumentException) { rejeitou = true; }
        check(rejeitou, "Um plano truncado é rejeitado antes da cópia");

        var imagem = new Image();
        var previa = new RenderizadorPreviaOlho(imagem);
        using var quadroCamera = new QuadroCamera(default, quadro.Largura, quadro.Altura, quadro.Stride, quadro.Pixels);
        previa.Exibir(quadroCamera);
        var bitmap = (BitmapSource)imagem.Source;
        var pixels = new byte[8];
        bitmap.CopyPixels(pixels, 4, 0);
        check(bitmap.Format == PixelFormats.Bgr32 && pixels.AsSpan(0, 3).SequenceEqual(quadro.Pixels.AsSpan(0, 3)) &&
            pixels.AsSpan(4, 3).SequenceEqual(quadro.Pixels.AsSpan(4, 3)), "A prévia Bgr32 preserva os canais de cor e a ordem das linhas");
        previa.Exibir(quadroCamera);
        check(ReferenceEquals(bitmap, imagem.Source), "A prévia reutiliza o bitmap com a mesma dimensão");
        using var quadroMenor = new QuadroCamera(default, 1, 1, 4, [7, 0, 0, 0]);
        previa.Exibir(quadroMenor);
        check(imagem.Source is BitmapSource { PixelHeight: 1 } && !ReferenceEquals(bitmap, imagem.Source),
            "A prévia recria o bitmap quando a dimensão muda");
        previa.Limpar();
        check(imagem.Source is null, "Limpar libera a imagem da prévia");
    }

    private static async Task VerificarPrazosAsync(Action<bool, string> check)
    {
        var (olho, camera, relogio, imagem) = CriarCoordenador();
        olho.Iniciar(Primeira);
        olho.Iniciar(Primeira);
        check(camera.Aberturas.Count == 1 && olho.Estado == EstadoCapturaOlho.Iniciando,
            "Inícios repetidos criam apenas uma captura");

        relogio.Avancar(6000);
        await olho.AtualizarAsync();
        check(olho.Estado == EstadoCapturaOlho.Iniciando, "O prazo do primeiro quadro começa depois que o leitor inicia");
        var abertura = camera.Aberturas[0];
        var captura = abertura.Concluir();
        await EsperarAsync(() => abertura.Publicada);
        relogio.Avancar(4999);
        await olho.AtualizarAsync();
        check(olho.Estado == EstadoCapturaOlho.Iniciando && imagem.Source is null, "A câmera aguarda até o prazo do primeiro quadro");
        relogio.Avancar(1);
        await olho.AtualizarAsync();
        check(olho.Estado == EstadoCapturaOlho.Falha && captura.Descartes == 1 && olho.Detalhe.Contains("primeiro quadro"),
            "No limite de cinco segundos sem primeiro quadro a câmera entra em falha e libera o leitor");

        olho.Iniciar(Segunda);
        var ativa = camera.Aberturas[1];
        captura = ativa.Concluir();
        await EsperarAsync(() => ativa.Publicada);
        abertura.Enviar(99);
        abertura.Falhar(new InvalidOperationException("Falha atrasada da primeira câmera"));
        await olho.AtualizarAsync();
        check(olho.Estado == EstadoCapturaOlho.Iniciando && imagem.Source is null, "Quadros e falhas de uma sessão encerrada são descartados");
        ativa.Enviar(11);
        ativa.Enviar(22);
        await olho.AtualizarAsync();
        check(olho.Estado == EstadoCapturaOlho.Capturando && olho.Detalhe.Contains("1 × 1") && LerAzul(imagem) == 22,
            "O primeiro quadro válido inicia a prévia e o quadro mais recente substitui o anterior");

        relogio.Avancar(1999);
        await olho.AtualizarAsync();
        check(olho.Estado == EstadoCapturaOlho.Capturando, "A prévia permanece ativa até o prazo sem quadros");
        relogio.Avancar(1);
        ativa.Enviar(33);
        await olho.AtualizarAsync();
        check(olho.Estado == EstadoCapturaOlho.Falha && imagem.Source is null && captura.Descartes == 1,
            "Um quadro tardio não mascara a interrupção de dois segundos do fluxo");

        olho.Iniciar(Primeira);
        var silenciosa = camera.Aberturas[2];
        captura = silenciosa.Concluir();
        silenciosa.Enviar(31);
        await EsperarAsync(() => silenciosa.Publicada);
        await olho.AtualizarAsync();
        relogio.Avancar(2000);
        await olho.AtualizarAsync();
        check(olho.Estado == EstadoCapturaOlho.Falha && imagem.Source is null && captura.Descartes == 1,
            "O watchdog detecta perda de vídeo sem receber um callback da câmera");
    }

    private static async Task VerificarCancelamentoEFalhasAsync(Action<bool, string> check)
    {
        var (olho, camera, _, imagem) = CriarCoordenador();
        olho.Iniciar(Primeira);
        var primeira = camera.Aberturas[0];
        var parada = olho.PararAsync();
        var repetida = olho.PararAsync();
        olho.Iniciar(Segunda);
        primeira.Enviar(42);
        check(ReferenceEquals(parada, repetida) && primeira.Cancelamento.IsCancellationRequested &&
            olho.Estado == EstadoCapturaOlho.Parando && camera.Aberturas.Count == 1 && imagem.Source is null,
            "Parar invalida quadros e compartilha a limpeza enquanto a inicialização ainda está pendente");
        var captura = primeira.Concluir();
        await parada;
        check(olho.Estado == EstadoCapturaOlho.Parada && captura.Descartes == 1,
            "Uma captura retornada após cancelamento é liberada antes de concluir a parada");

        olho.Iniciar(Segunda);
        camera.Aberturas[1].Rejeitar(new UnauthorizedAccessException());
        await olho.AtualizarAsync();
        check(olho.Estado == EstadoCapturaOlho.Falha && olho.Detalhe.Contains("0x80070005") && !olho.Ocupado,
            "Acesso negado mostra o HRESULT e permite tentar novamente");

        olho.Iniciar(Segunda);
        var ativa = camera.Aberturas[2];
        captura = ativa.Concluir();
        await EsperarAsync(() => ativa.Publicada);
        ativa.Enviar(8);
        await olho.AtualizarAsync();
        ativa.Falhar(new InvalidOperationException("Dispositivo removido"));
        await olho.AtualizarAsync();
        check(olho.Estado == EstadoCapturaOlho.Falha && olho.Detalhe.Contains("Dispositivo removido") &&
            imagem.Source is null && captura.Descartes == 1, "Desconexão limpa a prévia e libera a captura");
    }

    private static async Task VerificarJanelaAsync(Action<bool, string> check)
    {
        var camera = new CameraSimulada { Candidatas = [Primeira, Segunda] };
        var janela = new JanelaOlho(camera, new RelogioManualOlho());
        janela.Show();
        try
        {
            var seletor = Obter<ComboBox>(janela, "SeletorCamera");
            var iniciar = Obter<Button>(janela, "IniciarCamera");
            await EsperarAsync(() => seletor.Items.Count == 2);
            check(!iniciar.IsEnabled && camera.Aberturas.Count == 0, "Listar dispositivos ao abrir não inicia a câmera");

            seletor.SelectedItem = Segunda;
            camera.Candidatas = [Primeira, Segunda with { Nome = "USB traseira" }];
            await janela.AtualizarCamerasAsync();
            check(seletor.SelectedItem is CameraOlho { GrupoId: "grupo-2", FonteId: "fonte-2", Nome: "USB traseira" },
                "O seletor preserva os IDs do grupo e da fonte ao atualizar a lista");
            Clicar(iniciar);
            var ativa = camera.Aberturas.Single();
            var captura = ativa.Concluir();
            ativa.Enviar(14);
            await EsperarAsync(() => Obter<Image>(janela, "ImagemPrevia").Source is not null);
            check(ativa.Camera.GrupoId == Segunda.GrupoId && ativa.Camera.FonteId == Segunda.FonteId &&
                Obter<Image>(janela, "ImagemPrevia") is { Stretch: Stretch.Uniform, RenderTransform: ScaleTransform { ScaleX: -1 } },
                "O botão abre a fonte selecionada e exibe a prévia proporcional e espelhada");

            seletor.SelectedItem = Primeira;
            check(camera.Aberturas.Count == 1 && captura.Descartes == 1 && iniciar.IsEnabled,
                "Trocar a câmera para a captura e exige novo início explícito");
            camera.Candidatas = [Segunda];
            await janela.AtualizarCamerasAsync();
            check(seletor.SelectedItem is null && !iniciar.IsEnabled && Obter<TextBlock>(janela, "EstadoLista").Text.Contains("saiu"),
                "A remoção da seleção exige escolher outra câmera");
            camera.Candidatas = [];
            await janela.AtualizarCamerasAsync();
            check(!seletor.HasItems && Obter<TextBlock>(janela, "EstadoLista").Text.Contains("Nenhuma câmera") &&
                Obter<Button>(janela, "AtualizarCameras").IsEnabled, "A lista vazia é explicada e pode ser atualizada");

            camera.Candidatas = [Primeira];
            await janela.AtualizarCamerasAsync();
            seletor.SelectedItem = Primeira;
            Clicar(iniciar);
            var ultima = camera.Aberturas[1];
            janela.Close();
            var fechamento = janela.RequestCloseAsync();
            check(janela.IsVisible && !fechamento.IsCompleted && ultima.Cancelamento.IsCancellationRequested,
                "Fechar a janela invalida a abertura em curso e aguarda a limpeza");
            captura = ultima.Concluir();
            check(await fechamento && captura.Descartes == 1 && !janela.IsVisible,
                "O fechamento termina depois de liberar a câmera");
        }
        finally
        {
            foreach (var pendente in camera.Aberturas.Where(abertura => !abertura.Completou))
                pendente.Concluir();
            await janela.RequestCloseAsync();
        }
    }

    private static async Task VerificarRastreamentoNaJanelaAsync(Action<bool, string> check)
    {
        var camera = new CameraSimulada { Candidatas = [Primeira, Segunda] };
        var relogio = new RelogioManualOlho();
        var rastreador = new RastreadorSimulado(respeitarCancelamento: false);
        var janela = new JanelaOlho(camera, relogio, rastreador);
        janela.Show();
        try
        {
            var seletor = Obter<ComboBox>(janela, "SeletorCamera");
            var iniciar = Obter<Button>(janela, "IniciarCamera");
            var parar = Obter<Button>(janela, "PararCamera");
            var imagem = Obter<Image>(janela, "ImagemPrevia");
            var area = Obter<Canvas>(janela, "SobreposicaoPrevia");
            var marcador = Obter<FrameworkElement>(janela, "MarcadorIndicador");
            var estado = Obter<TextBlock>(janela, "EstadoCamera");
            await EsperarAsync(() => seletor.Items.Count == 2);
            seletor.SelectedItem = Primeira;
            Clicar(iniciar);
            var primeira = camera.Aberturas[0];
            primeira.Concluir();
            primeira.Enviar(19);
            var leitura = await rastreador.AguardarAsync();
            await EsperarAsync(() => estado.Text == "Capturando");
            check(imagem.Source is null && marcador.Visibility == Visibility.Collapsed,
                "Enquanto a análise está em andamento, a captura está ativa sem publicar um par incompleto");

            leitura.Concluir(new AmostraRastreamento(leitura.Quadro.Identidade, EstadoAmostra.Valida,
                new PontoOlho(0.25, 0.75), 0.99));
            await EsperarAsync(() => marcador.Visibility == Visibility.Visible);
            check(LerAzul(imagem) == 19 && MarcadorPosicionado(area, marcador, 0.75, 0.75),
                "A janela renderiza o quadro analisado e o ponto espelhado no mesmo par");

            double largura = area.ActualWidth;
            janela.Width += 90;
            await EsperarAsync(() => area.ActualWidth > largura);
            check(MarcadorPosicionado(area, marcador, 0.75, 0.75),
                "Redimensionar reposiciona o marcador na área efetiva sem exigir outro quadro");

            relogio.Avancar(150);
            await janela.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            check(marcador.Visibility == Visibility.Visible, "O marcador continua visível aos 150 ms");
            relogio.Avancar(1);
            await EsperarAsync(() => marcador.Visibility == Visibility.Collapsed);
            check(imagem.Source is not null && estado.Text == "Capturando", "O marcador vencido some mesmo se a câmera não enviar outro quadro");

            primeira.Enviar(26);
            leitura = await rastreador.AguardarAsync();
            seletor.SelectedItem = Segunda;
            await EsperarAsync(() => leitura.Cancelamento.IsCancellationRequested);
            check(estado.Text == "Parando câmera…" && imagem.Source is null && marcador.Visibility == Visibility.Collapsed,
                "Trocar de câmera invalida a prévia e espera a leitura em andamento");
            leitura.Concluir();
            await EsperarAsync(() => iniciar.IsEnabled);
            check(QuadroLiberado(leitura) && imagem.Source is null, "O resultado da câmera anterior não aparece após a troca");

            Clicar(iniciar);
            var segunda = camera.Aberturas[1];
            segunda.Concluir();
            segunda.Enviar(35);
            leitura = await rastreador.AguardarAsync();
            leitura.Concluir(CenarioRastreio.SemMao);
            await EsperarAsync(() => imagem.Source is not null);
            check(LerAzul(imagem) == 35 && marcador.Visibility == Visibility.Collapsed,
                "O quadro sem mão mantém a imagem e oculta o indicador");

            relogio.Avancar(50);
            segunda.Enviar(36);
            leitura = await rastreador.AguardarAsync();
            Clicar(parar);
            await EsperarAsync(() => leitura.Cancelamento.IsCancellationRequested);
            leitura.Concluir();
            await EsperarAsync(() => iniciar.IsEnabled);
            check(QuadroLiberado(leitura) && imagem.Source is null && marcador.Visibility == Visibility.Collapsed,
                "Parar durante a leitura rejeita o ponto tardio e devolve o quadro");

            Clicar(iniciar);
            var terceira = camera.Aberturas[2];
            var captura = terceira.Concluir();
            terceira.Enviar(48);
            leitura = await rastreador.AguardarAsync();
            janela.Close();
            var fechamento = janela.RequestCloseAsync();
            await EsperarAsync(() => leitura.Cancelamento.IsCancellationRequested);
            check(!fechamento.IsCompleted && leitura.Quadro.Pixels.Span[0] == 48,
                "O fechamento aguarda o consumidor e preserva o buffer enquanto ele está em leitura");
            leitura.Concluir();
            check(await fechamento && captura.Descartes == 1 && QuadroLiberado(leitura) && marcador.Visibility == Visibility.Collapsed,
                "Fechar libera câmera e quadro sem publicar o resultado da sessão encerrada");
        }
        finally
        {
            foreach (var pendente in camera.Aberturas.Where(abertura => !abertura.Completou))
                pendente.Concluir();
            var fechamento = janela.RequestCloseAsync();
            rastreador.LiberarLeiturasNoFimDoTeste();
            await fechamento;
        }
    }

    private static bool MarcadorPosicionado(Canvas area, FrameworkElement marcador, double x, double y)
    {
        double ladoVideo = Math.Min(area.ActualWidth, area.ActualHeight);
        double esperadoX = (area.ActualWidth - ladoVideo) / 2 + x * ladoVideo;
        double esperadoY = (area.ActualHeight - ladoVideo) / 2 + y * ladoVideo;
        return Math.Abs(Canvas.GetLeft(marcador) + marcador.Width / 2 - esperadoX) <= 0.01 &&
               Math.Abs(Canvas.GetTop(marcador) + marcador.Height / 2 - esperadoY) <= 0.01;
    }

    private static bool QuadroLiberado(RastreadorSimulado.Leitura leitura)
    {
        try { _ = leitura.Quadro.Pixels; }
        catch (ObjectDisposedException) { return true; }
        return false;
    }

    private static async Task VerificarCalibracaoNaJanelaAsync(Action<bool, string> check)
    {
        var camera = new CameraSimulada { Candidatas = [Primeira, Segunda] };
        var relogio = new RelogioManualOlho();
        var rastreador = new RastreadorSimulado();
        var esquerdo = new MonitorOlho("esquerdo", "Esquerdo", false, new LimitesMonitorOlho(-2560, 0, 2560, 1440));
        var primario = new MonitorOlho("primario", "Primário", true, new LimitesMonitorOlho(0, 0, 1920, 1080));
        IReadOnlyList<MonitorOlho> monitores = [esquerdo, primario];
        var janela = new JanelaOlho(camera, relogio, rastreador, listarMonitores: () => monitores);
        janela.Show();
        try
        {
            var seletor = Obter<ComboBox>(janela, "SeletorCamera");
            var seletorMonitor = Obter<ComboBox>(janela, "SeletorMonitor");
            var superior = Obter<Button>(janela, "CapturarCantoSuperior");
            var inferior = Obter<Button>(janela, "CapturarCantoInferior");
            var area = Obter<Canvas>(janela, "SobreposicaoPrevia");
            var retangulo = Obter<FrameworkElement>(janela, "RetanguloAreaAtiva");
            var destino = Obter<TextBlock>(janela, "DestinoPrevisto");
            var estado = Obter<TextBlock>(janela, "EstadoCalibracao");
            var imagem = Obter<Image>(janela, "ImagemPrevia");
            await EsperarAsync(() => seletor.HasItems && seletorMonitor.HasItems);
            check(Equals(seletorMonitor.SelectedItem, primario) && !superior.IsEnabled && !inferior.IsEnabled,
                "A janela seleciona o monitor primário e aguarda o rastreamento para calibrar");

            seletor.SelectedItem = Primeira;
            Clicar(Obter<Button>(janela, "IniciarCamera"));
            var abertura = camera.Aberturas.Single();
            abertura.Concluir();
            byte azul = 0;
            async Task EnviarPontoAsync(PontoOlho ponto)
            {
                relogio.Avancar(50);
                byte cor = ++azul;
                abertura.Enviar(cor);
                var leitura = await rastreador.AguardarAsync();
                leitura.Concluir(new AmostraRastreamento(leitura.Quadro.Identidade, EstadoAmostra.Valida, ponto, .99));
                await EsperarAsync(() => imagem.Source is not null && LerAzul(imagem) == cor);
            }

            await EnviarPontoAsync(new(.1, .9));
            check(superior.IsEnabled && !inferior.IsEnabled && destino.Text.Contains("(1919, 1079)") &&
                  AreaVisivel(area, retangulo, AreaAtivaOlho.Padrao),
                "A área padrão aparece no vídeo e o ponto fora dela prevê a borda do monitor primário");

            Clicar(superior);
            for (int i = 0; i < CalibradorOlho.PontosPorCanto; i++)
                await EnviarPontoAsync(new(.8, .30));
            check(inferior.IsEnabled && estado.Text.Contains("superior esquerdo capturado") &&
                  AreaVisivel(area, retangulo, AreaAtivaOlho.Padrao), "Cinco pontos capturam o primeiro canto e preservam a área até a confirmação");

            Clicar(inferior);
            for (int i = 0; i < CalibradorOlho.PontosPorCanto; i++)
                await EnviarPontoAsync(new(.3, .8));
            check(estado.Text == "Área ativa calibrada." && AreaVisivel(area, retangulo, new(.20, .30, .70, .80)) &&
                  destino.Text.Contains("(1919, 1079)"), "A nova área aparece na prévia e o destino corresponde ao canto calibrado");

            double largura = area.ActualWidth;
            janela.Width += 100;
            await EsperarAsync(() => area.ActualWidth > largura);
            check(AreaVisivel(area, retangulo, new(.20, .30, .70, .80)), "O retângulo acompanha o vídeo redimensionado com barras laterais");

            seletorMonitor.SelectedItem = esquerdo;
            check(destino.Text.EndsWith('—'), "Selecionar outro monitor limpa o destino anterior");
            await EnviarPontoAsync(new(.3, .8));
            check(destino.Text.Contains("(-1, 1439)"), "A janela mostra o último pixel físico do monitor de origem negativa");

            var espelhar = Obter<CheckBox>(janela, "EspelharPrevia");
            espelhar.IsChecked = false;
            espelhar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(destino.Text.EndsWith('—') && AreaVisivel(area, retangulo, new(.30, .30, .80, .80)) &&
                  imagem.RenderTransform is ScaleTransform { ScaleX: 1 }, "Alterar a orientação reflete a área e reinicia o destino");
            await EnviarPontoAsync(new(.3, .8));
            check(destino.Text.Contains("(-2560, 1439)"), "Com a prévia sem espelhamento, o mesmo ponto mapeia à outra borda");

            var redimensionado = esquerdo with { Limites = new LimitesMonitorOlho(-1920, -100, 1920, 1080) };
            monitores = [redimensionado, primario];
            janela.AtualizarMonitores();
            check(Equals(seletorMonitor.SelectedItem, redimensionado) && destino.Text.EndsWith('—'),
                "Atualizar a topologia conserva o identificador selecionado e descarta o destino nas dimensões antigas");
            await EnviarPontoAsync(new(.3, .8));
            check(destino.Text.Contains("(-1920, 979)"), "O próximo quadro usa os novos limites físicos do monitor");

            Clicar(Obter<Button>(janela, "RestaurarCalibracao"));
            check(destino.Text.EndsWith('—') && estado.Text == "Calibração padrão restaurada." &&
                  AreaVisivel(area, retangulo, AreaAtivaOlho.Padrao) && !inferior.IsEnabled,
                "Restaurar a calibração padrão limpa os pontos provisórios e redesenha a área");

            await EnviarPontoAsync(new(1, 1));
            relogio.Avancar(151);
            await EsperarAsync(() => destino.Text.EndsWith('—'));
            check(imagem.Source is not null, "O destino previsto expira sem apagar a prévia");

            Clicar(superior);
            for (int i = 0; i < CalibradorOlho.PontosPorCanto; i++)
                await EnviarPontoAsync(new(.25, .25));
            check(inferior.IsEnabled, "A sessão atual pode preparar um canto sem confirmar uma nova área");
            seletor.SelectedItem = Segunda;
            var iniciar = Obter<Button>(janela, "IniciarCamera");
            await EsperarAsync(() => iniciar.IsEnabled);
            Clicar(iniciar);
            abertura = camera.Aberturas[1];
            abertura.Concluir();
            await EnviarPontoAsync(new(1, 1));
            check(superior.IsEnabled && !inferior.IsEnabled && destino.Text.Contains("(-1, 979)"),
                "Trocar de câmera cancela o canto provisório e inicia a previsão pela posição absoluta da nova sessão");
        }
        finally
        {
            foreach (var pendente in camera.Aberturas.Where(abertura => !abertura.Completou))
                pendente.Concluir();
            await janela.RequestCloseAsync();
        }
    }

    private static bool AreaVisivel(Canvas area, FrameworkElement retangulo, AreaAtivaOlho esperada)
    {
        double lado = Math.Min(area.ActualWidth, area.ActualHeight);
        double x = (area.ActualWidth - lado) / 2 + esperada.Esquerda * lado;
        double y = (area.ActualHeight - lado) / 2 + esperada.Topo * lado;
        return retangulo.Visibility == Visibility.Visible && Math.Abs(Canvas.GetLeft(retangulo) - x) < .01 &&
            Math.Abs(Canvas.GetTop(retangulo) - y) < .01 && Math.Abs(retangulo.Width - esperada.Largura * lado) < .01 &&
            Math.Abs(retangulo.Height - esperada.Altura * lado) < .01;
    }

    public static async Task VerificarAtivacaoOnnxAsync(QuadroPreviaOlho positivo, IReadOnlyList<QuadroPreviaOlho> quadrantes,
        QuadroPreviaOlho negativo, Action<bool, string> check)
    {
        var camera = new CameraSimulada { Candidatas = [Primeira] };
        var pastaVazia = Directory.CreateTempSubdirectory("Panda-Olho-Modelo-Ausente-");
        var relogio = new RelogioManualOlho();
        int preparacoes = 0;
        var janela = new JanelaOlho(camera, relogio, prepararRastreador: cancelamento =>
            ++preparacoes == 1
                ? Task.Run<IRastreadorMao>(() => RastreadorMaoOnnx.Abrir(pastaVazia.FullName, cancelamento), cancelamento)
                : RastreadorMaoOnnx.PrepararAsync(cancelamento));
        janela.Show();
        try
        {
            var seletor = Obter<ComboBox>(janela, "SeletorCamera");
            var botao = Obter<Button>(janela, "RastrearMao");
            var status = Obter<TextBlock>(janela, "EstadoRastreamento");
            var imagem = Obter<Image>(janela, "ImagemPrevia");
            var area = Obter<Canvas>(janela, "SobreposicaoPrevia");
            var marcador = Obter<FrameworkElement>(janela, "MarcadorIndicador");
            await EsperarAsync(() => seletor.HasItems);
            check(!botao.IsEnabled && preparacoes == 0, "A janela só oferece rastreamento com a captura ativa");
            seletor.SelectedIndex = 0;
            Clicar(Obter<Button>(janela, "IniciarCamera"));
            var ativa = camera.Aberturas.Single();
            ativa.Concluir();
            ativa.Enviar(7);
            await EsperarAsync(() => botao.IsEnabled);
            check(preparacoes == 0 && imagem.Source is not null, "Iniciar a câmera oferece prévia antes de preparar os modelos");

            Clicar(botao);
            await EsperarAsync(() => botao.IsEnabled && status.Text.Contains("Rastreamento indisponível"));
            ativa.Enviar(42);
            await EsperarAsync(() => LerAzul(imagem) == 42);
            check(status.Text.Contains("palm_detection_mediapipe_2023feb.onnx") && marcador.Visibility == Visibility.Collapsed,
                "A interface identifica o modelo ausente e mantém a prévia e a opção de tentar de novo");

            Clicar(botao);
            await EsperarAsync(() => status.Text == "Procurando mão…");
            ativa.Enviar(positivo);
            await EsperarAsync(() => status.Text == "Indicador localizado" && marcador.Visibility == Visibility.Visible);
            check(preparacoes == 2 && camera.Aberturas.Count == 1 && !botao.IsEnabled,
                "A nova tentativa usa ONNX real e mostra o ponto do indicador sem reiniciar a câmera");

            for (int i = 0; i < quadrantes.Count; i++)
            {
                int esperado = i;
                relogio.Avancar(50);
                ativa.Enviar(quadrantes[i]);
                await EsperarAsync(() => QuadranteMarcador(area, marcador) == esperado);
                check(status.Text == "Indicador localizado", $"ONNX e prévia WPF acompanham o indicador no quadrante {i + 1}");
            }

            relogio.Avancar(50);
            ativa.Enviar(negativo);
            await EsperarAsync(() => status.Text == "Nenhuma mão detectada");
            check(marcador.Visibility == Visibility.Collapsed && imagem.Source is not null,
                "O ponto desaparece quando a fonte de vídeo deixa de mostrar a mão");
        }
        finally
        {
            foreach (var pendente in camera.Aberturas.Where(abertura => !abertura.Completou))
                pendente.Concluir();
            await janela.RequestCloseAsync();
            pastaVazia.Delete();
        }

        await VerificarFechamentoDurantePreparoAsync(check);
    }

    private static async Task VerificarFechamentoDurantePreparoAsync(Action<bool, string> check)
    {
        var camera = new CameraSimulada { Candidatas = [Primeira] };
        var preparacao = new TaskCompletionSource<IRastreadorMao>(TaskCreationOptions.RunContinuationsAsynchronously);
        var iniciarPreparo = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rastreador = new RastreadorDescartavel();
        var janela = new JanelaOlho(camera, new RelogioManualOlho(), prepararRastreador: cancelamento =>
        {
            iniciarPreparo.SetResult(cancelamento);
            return preparacao.Task;
        });

        janela.Show();
        try
        {
            var seletor = Obter<ComboBox>(janela, "SeletorCamera");
            var botao = Obter<Button>(janela, "RastrearMao");
            await EsperarAsync(() => seletor.HasItems);
            seletor.SelectedIndex = 0;
            Clicar(Obter<Button>(janela, "IniciarCamera"));
            var ativa = camera.Aberturas.Single();
            ativa.Concluir();
            ativa.Enviar(7);
            await EsperarAsync(() => botao.IsEnabled);
            Clicar(botao);
            var cancelamento = await iniciarPreparo.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var fechamento = janela.RequestCloseAsync();
            check(cancelamento.IsCancellationRequested && !fechamento.IsCompleted,
                "Fechar cancela a preparação e aguarda sua conclusão");
            preparacao.SetResult(rastreador);
            check(await fechamento && rastreador.Descartado, "Um rastreador preparado após o fechamento é descartado sem analisar quadros");
        }
        finally
        {
            foreach (var pendente in camera.Aberturas.Where(abertura => !abertura.Completou))
                pendente.Concluir();
            preparacao.TrySetResult(rastreador);
            await janela.RequestCloseAsync();
        }
    }

    private static int? QuadranteMarcador(Canvas area, FrameworkElement marcador)
    {
        if (marcador.Visibility != Visibility.Visible)
            return null;

        int x = Canvas.GetLeft(marcador) + marcador.Width / 2 >= area.ActualWidth / 2 ? 1 : 0;
        int y = Canvas.GetTop(marcador) + marcador.Height / 2 >= area.ActualHeight / 2 ? 2 : 0;
        // A prévia espelhada troca os lados em relação ao quadro recebido.
        return (1 - x) + y;
    }

    public static async Task HomologarRastreamentoAsync(TimeSpan duracao, Action<bool, string> check)
    {
        var janela = new JanelaOlho();
        janela.Show();
        try
        {
            var seletor = Obter<ComboBox>(janela, "SeletorCamera");
            await EsperarAsync(() => seletor.HasItems);
            seletor.SelectedIndex = 0;
            await IniciarCapturaRealAsync(janela);
            var status = Obter<TextBlock>(janela, "EstadoRastreamento");
            Clicar(Obter<Button>(janela, "RastrearMao"));
            await EsperarAsync(() => status.Text is "Nenhuma mão detectada" or "Indicador localizado" or "Mais de uma mão detectada"
                || status.Text.StartsWith("Rastreamento indisponível", StringComparison.Ordinal));
            check(!status.Text.StartsWith("Rastreamento indisponível", StringComparison.Ordinal),
                $"A webcam executou os modelos reais. {Obter<TextBlock>(janela, "DetalheCamera").Text}. {status.Text}");

            var area = Obter<Canvas>(janela, "SobreposicaoPrevia");
            var marcador = Obter<FrameworkElement>(janela, "MarcadorIndicador");
            var quadrantes = new HashSet<int>();
            bool desapareceu = false;
            var cronometro = Stopwatch.StartNew();
            while (cronometro.Elapsed < duracao)
            {
                if (QuadranteMarcador(area, marcador) is int quadrante)
                {
                    quadrantes.Add(quadrante);
                }
                else if (quadrantes.Count > 0 && status.Text == "Nenhuma mão detectada")
                {
                    desapareceu = true;
                }

                await Task.Delay(60);
            }

            check(Obter<TextBlock>(janela, "EstadoCamera").Text == "Capturando" &&
                status.Text is "Nenhuma mão detectada" or "Indicador localizado" or "Mais de uma mão detectada" or "Procurando mão…",
                $"A captura e o rastreador ficaram ativos por {cronometro.Elapsed.TotalSeconds:0} segundos");
            Console.WriteLine($"Webcam: quadrantes observados {quadrantes.Count}/4; desaparecimento após detectar: {desapareceu}.");
        }
        finally
        {
            await janela.RequestCloseAsync();
        }
    }

    public static async Task HomologarCameraAsync(TimeSpan duracao, Action<bool, string> check)
    {
        var janela = new JanelaOlho();
        janela.Show();
        try
        {
            var seletor = Obter<ComboBox>(janela, "SeletorCamera");
            await EsperarAsync(() => Obter<Button>(janela, "AtualizarCameras").IsEnabled);
            var cameras = seletor.Items.OfType<CameraOlho>().ToArray();
            check(cameras.Length > 0, $"O Windows enumerou {cameras.Length} câmera(s) colorida(s)");
            var iniciar = Obter<Button>(janela, "IniciarCamera");
            var parar = Obter<Button>(janela, "PararCamera");
            var imagem = Obter<Image>(janela, "ImagemPrevia");
            var detalhe = Obter<TextBlock>(janela, "DetalheCamera");

            foreach (var camera in cameras)
            {
                seletor.SelectedItem = camera;
                await IniciarCapturaRealAsync(janela);
                check(imagem.Source is BitmapSource { Format.BitsPerPixel: 32 }, $"{camera.Nome}: {detalhe.Text}");
                Clicar(parar);
                await EsperarAsync(() => iniciar.IsEnabled);
            }

            seletor.SelectedItem = cameras[0];
            for (int ciclo = 1; ciclo <= 10; ciclo++)
            {
                await IniciarCapturaRealAsync(janela);
                Clicar(parar);
                await EsperarAsync(() => iniciar.IsEnabled);
                check(imagem.Source is null && Obter<TextBlock>(janela, "EstadoCamera").Text == "Câmera parada",
                    $"Ciclo {ciclo}: o leitor parou e a imagem foi limpa");
            }

            await IniciarCapturaRealAsync(janela);
            var cronometro = Stopwatch.StartNew();
            int atualizacoes = 0;
            var bitmap = imagem.Source as BitmapSource ?? throw new InvalidOperationException("Prévia sem bitmap.");
            bitmap.Changed += ContarAtualizacao;
            void ContarAtualizacao(object? sender, EventArgs args) => atualizacoes++;
            try
            {
                while (cronometro.Elapsed < duracao)
                {
                    await Task.Delay(250);
                    if (Obter<TextBlock>(janela, "EstadoCamera").Text != "Capturando")
                        throw new InvalidOperationException($"A câmera interrompeu a prévia: {detalhe.Text}");
                }

                check(atualizacoes > 0, $"Prévia responsiva por {cronometro.Elapsed.TotalSeconds:0} s, com {atualizacoes} atualizações de bitmap");
            }
            finally
            {
                bitmap.Changed -= ContarAtualizacao;
            }
        }
        finally
        {
            await janela.RequestCloseAsync();
        }

        var reaberta = new JanelaOlho();
        reaberta.Show();
        try
        {
            var seletor = Obter<ComboBox>(reaberta, "SeletorCamera");
            await EsperarAsync(() => seletor.HasItems);
            seletor.SelectedIndex = 0;
            await IniciarCapturaRealAsync(reaberta);
            check(true, "Uma nova janela abriu a webcam após o fechamento durante a captura");
        }
        finally
        {
            await reaberta.RequestCloseAsync();
        }
    }

    private static async Task IniciarCapturaRealAsync(JanelaOlho janela)
    {
        var estado = Obter<TextBlock>(janela, "EstadoCamera");
        Clicar(Obter<Button>(janela, "IniciarCamera"));
        await EsperarAsync(() => estado.Text is "Capturando" or "Falha na câmera");
        if (estado.Text != "Capturando")
            throw new InvalidOperationException(Obter<TextBlock>(janela, "DetalheCamera").Text);
    }

    private static async Task EsperarAsync(Func<bool> condicao)
    {
        var prazo = Stopwatch.StartNew();
        while (!condicao())
        {
            if (prazo.Elapsed > TimeSpan.FromSeconds(12))
                throw new TimeoutException("A condição da câmera não foi atingida na thread da janela.");

            await Task.Delay(10);
        }
    }

    private static (CoordenadorOlho, CameraSimulada, RelogioManualOlho, Image) CriarCoordenador()
    {
        var imagem = new Image();
        var camera = new CameraSimulada();
        var relogio = new RelogioManualOlho();
        return (new CoordenadorOlho(camera, new RenderizadorPreviaOlho(imagem), imagem.Dispatcher, relogio), camera, relogio, imagem);
    }

    private static byte LerAzul(Image imagem)
    {
        var pixels = new byte[4];
        ((BitmapSource)imagem.Source).CopyPixels(pixels, 4, 0);
        return pixels[0];
    }

    private static QuadroPreviaOlho CriarQuadro(byte azul) => new(1, 1, 4, [azul, 0, 0, 0]);
    private static T Obter<T>(JanelaOlho janela, string nome) where T : class => (T)janela.FindName(nome);
    private static void Clicar(Button botao) => botao.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class CameraSimulada : IServicoCameraOlho
    {
        public IReadOnlyList<CameraOlho> Candidatas { get; set; } = [];
        public List<Abertura> Aberturas { get; } = [];

        public Task<IReadOnlyList<CameraOlho>> ListarAsync() => Task.FromResult(Candidatas);

        public async Task<ICapturaCameraOlho> AbrirAsync(CameraOlho camera, Action<QuadroPreviaOlho> quadroRecebido,
            Action<Exception> capturaFalhou, CancellationToken cancelamento)
        {
            var abertura = new Abertura(camera, quadroRecebido, capturaFalhou, cancelamento);
            Aberturas.Add(abertura);
            return await abertura.EsperarAsync();
        }
    }

    private sealed class Abertura(CameraOlho camera, Action<QuadroPreviaOlho> quadroRecebido,
        Action<Exception> capturaFalhou, CancellationToken cancelamento)
    {
        private readonly TaskCompletionSource<ICapturaCameraOlho> _resultado = new();
        public CameraOlho Camera { get; } = camera;
        public CancellationToken Cancelamento { get; } = cancelamento;
        public bool Completou => _resultado.Task.IsCompleted;
        public bool Publicada { get; private set; }

        public async Task<ICapturaCameraOlho> EsperarAsync()
        {
            var captura = await _resultado.Task;
            Publicada = true;
            return captura;
        }

        public CapturaFalsa Concluir()
        {
            var captura = new CapturaFalsa();
            _resultado.SetResult(captura);
            return captura;
        }

        public void Rejeitar(Exception falha) => _resultado.SetException(falha);
        public void Enviar(byte cor) => quadroRecebido(CriarQuadro(cor));
        public void Enviar(QuadroPreviaOlho quadro) => quadroRecebido(quadro);
        public void Falhar(Exception falha) => capturaFalhou(falha);
    }

    private sealed class CapturaFalsa : ICapturaCameraOlho
    {
        public string Formato => "Teste · 1 × 1";
        public int Descartes { get; private set; }
        public ValueTask DisposeAsync()
        {
            Descartes++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RastreadorDescartavel : IRastreadorMao, IDisposable
    {
        public bool Descartado { get; private set; }
        public ValueTask<AmostraRastreamento> RastrearAsync(QuadroCamera quadro, CancellationToken cancelamento) =>
            throw new InvalidOperationException("Uma preparação cancelada não pode analisar quadros.");
        public void Dispose() => Descartado = true;
    }
}

using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Apresentacao.Modulos.Olho;
using MaestriniDev.Infraestrutura.Video;
using MaestriniDev.Nucleo.Olho;

internal static partial class CameraChecks
{
    private static async Task VerificarCursorNaJanelaAsync(Action<bool, string> check)
    {
        var camera = new CameraSimulada { Candidatas = [Primeira] };
        var relogio = new RelogioManualOlho();
        var rastreador = new RastreadorSimulado();
        var saida = new CursorEmMemoria();
        var principal = new MonitorOlho("primario", "Primário", true, new LimitesMonitorOlho(0, 0, 1920, 1080));
        var esquerdo = new MonitorOlho("esquerdo", "Esquerdo", false, new LimitesMonitorOlho(-2560, 0, 2560, 1440));
        IReadOnlyList<MonitorOlho> monitores = [principal, esquerdo];
        AtalhoEmMemoria? atalho = null;
        var janela = new JanelaOlho(camera, relogio, rastreador, listarMonitores: () => monitores, saidaCursor: saida,
            registrarAtalho: (_, parar) => atalho = new AtalhoEmMemoria(parar, atalho is null ? 1409 : 0));
        janela.Show();
        try
        {
            var seletor = Obter<ComboBox>(janela, "SeletorCamera");
            var ativar = Obter<Button>(janela, "AtivarControleCursor");
            var desativar = Obter<Button>(janela, "DesativarControleCursor");
            var estado = Obter<TextBlock>(janela, "EstadoCursor");
            var imagem = Obter<Image>(janela, "ImagemPrevia");
            var confirmar = Obter<Button>(janela, "ConfirmarAreaAtiva");
            await EsperarAsync(() => seletor.HasItems);
            seletor.SelectedIndex = 0;
            Clicar(Obter<Button>(janela, "IniciarCamera"));
            var abertura = camera.Aberturas.Single();
            var captura = abertura.Concluir();
            byte azul = 0;

            async Task<(byte Cor, RastreadorSimulado.Leitura Leitura)> PrepararAsync(int intervalo)
            {
                relogio.Avancar(intervalo);
                byte cor = ++azul;
                abertura.Enviar(cor);
                return (cor, await rastreador.AguardarAsync());
            }

            async Task ResolverAsync((byte Cor, RastreadorSimulado.Leitura Leitura) quadro,
                EstadoAmostra estadoAmostra, PontoOlho? ponto)
            {
                quadro.Leitura.Concluir(new AmostraRastreamento(quadro.Leitura.Quadro.Identidade, estadoAmostra,
                    ponto ?? new PontoOlho(.5, .5), .99));
                await EsperarAsync(() => imagem.Source is not null && LerAzul(imagem) == quadro.Cor);
            }

            async Task EnviarAsync(PontoOlho? ponto = null, EstadoAmostra estadoAmostra = EstadoAmostra.Valida, int intervalo = 50) =>
                await ResolverAsync(await PrepararAsync(intervalo), estadoAmostra, ponto);

            async Task EngatarAsync(PontoOlho? ponto = null)
            {
                Clicar(ativar);
                for (int i = 0; i < 3; i++)
                    await EnviarAsync(ponto);
            }

            await EnviarAsync();
            check(saida.Tentativas == 0 && !ativar.IsEnabled && Obter<TextBlock>(janela, "EstadoAtalho").Text.Contains("1409"),
                "Vídeo e rastreamento sem ativação movem zero vezes, e atalho ocupado bloqueia o controle");
            Clicar(Obter<Button>(janela, "TentarAtalho"));
            check(ativar.IsEnabled && atalho is { Registrado: true }, "Registrar novamente libera a opção sem armar o cursor");

            Clicar(ativar);
            for (int i = 0; i < 5; i++)
                await EnviarAsync(estadoAmostra: EstadoAmostra.SemMao, intervalo: 1000);
            check(ativar.IsEnabled && estado.Text.Contains("5 s") && saida.Tentativas == 0,
                "Cinco segundos de vídeo sem mão expiram a ativação com zero movimentos");

            Clicar(ativar);
            await EnviarAsync(new(.2, .2));
            await EnviarAsync(new(.2, .2));
            check(desativar.IsEnabled && saida.Tentativas == 0, "O cursor aguarda três amostras após acionar o botão");
            await EnviarAsync(new(.2, .2));
            check(estado.Text == "Cursor ativo" && saida.Movimentos.Single().Destino == new PontoTelaOlho(1919, 0),
                "O primeiro movimento sai na borda absoluta da área espelhada");

            await EnviarAsync(estadoAmostra: EstadoAmostra.SemMao);
            check(estado.Text.Contains("pausado") && saida.Tentativas == 1, "A falta de mão interrompe os movimentos mantendo a câmera ativa");
            await EnviarAsync(intervalo: 450);
            check(estado.Text.Contains("rastreamento perdido") && ativar.IsEnabled && saida.Tentativas == 1,
                "A volta da mão após perder rastreamento por 500 ms exige reativação");

            await EngatarAsync();
            var leituraPendente = await PrepararAsync(50);
            int antesAtalho = saida.Tentativas;
            atalho!.Acionar();
            await ResolverAsync(leituraPendente, EstadoAmostra.Valida, new(.8, .8));
            check(estado.Text.Contains("atalho global") && saida.Tentativas == antesAtalho && imagem.Source is not null,
                "O atalho invalida um quadro em análise e mantém o vídeo");

            await EngatarAsync();
            monitores = [esquerdo];
            janela.AtualizarMonitores();
            int antesRemocao = saida.Tentativas;
            Clicar(ativar);
            await EnviarAsync();
            check(estado.Text.Contains("confirme a área") && confirmar.IsEnabled && !ativar.IsEnabled && saida.Tentativas == antesRemocao,
                "A remoção do monitor interrompe o cursor e exige confirmação da área antes de rearmar");
            Clicar(confirmar);
            await EngatarAsync(new(.8, .2));
            check(saida.Movimentos[^1] == (new PontoTelaOlho(-2560, 0), "esquerdo"),
                "Selecionar o substituto confirmado usa as coordenadas assinadas do novo monitor");

            saida.Falha = 5;
            await EnviarAsync(new(.2, .8));
            check(estado.Text.Contains("falha ao mover (Win32 5)") && ativar.IsEnabled && !desativar.IsEnabled,
                "Erro na saída desarma e exibe o código Win32");

            saida.Falha = null;
            await EngatarAsync();
            abertura.Falhar(new InvalidOperationException("Câmera desconectada"));
            await EsperarAsync(() => estado.Text.Contains("falha na câmera"));
            check(!ativar.IsEnabled && imagem.Source is null && captura.Descartes == 1,
                "A falha da câmera desarma, invalida a prévia e libera a captura");
        }
        finally
        {
            foreach (var pendente in camera.Aberturas.Where(abertura => !abertura.Completou))
                pendente.Concluir();
            await janela.RequestCloseAsync();
        }

        check(atalho is { Registrado: false }, "Fechar a janela libera o atalho global");
    }

    private sealed class CursorEmMemoria : ISaidaCursorOlho
    {
        public List<(PontoTelaOlho Destino, string MonitorId)> Movimentos { get; } = [];
        public int Tentativas { get; private set; }
        public int? Falha { get; set; }

        public ResultadoSaidaCursorOlho Mover(PontoTelaOlho destino, AlvoCursorOlho alvo, Func<bool> autorizar)
        {
            if (!autorizar())
                return default;

            Tentativas++;
            if (Falha is null)
                Movimentos.Add((destino, alvo.Id));
            return new ResultadoSaidaCursorOlho(Falha);
        }
    }

    private sealed class AtalhoEmMemoria(Action parar, int erro) : IAtalhoParadaOlho
    {
        public bool Registrado { get; private set; } = erro == 0;
        public int Erro { get; } = erro;
        public void Acionar() { if (Registrado) parar(); }
        public void Dispose() => Registrado = false;
    }
}

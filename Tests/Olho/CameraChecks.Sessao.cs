using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows.Controls;
using MaestriniDev.Apresentacao.Modulos.Olho;
using MaestriniDev.Infraestrutura.Visao;
using MaestriniDev.Nucleo.Olho;

internal static partial class CameraChecks
{
    internal static async Task HomologarSessaoAsync(TimeSpan duracao, string cenario, Action<bool, string> check)
    {
        if (duracao <= TimeSpan.Zero || cenario is not ("frontal" or "luz-baixa" or "mao-inclinada" or "sem-mao" or "quadros"))
            throw new ArgumentException("Uso: --sessao-olho SEGUNDOS frontal|luz-baixa|mao-inclinada|sem-mao|quadros");

        bool quadros = cenario == "quadros";
        var camera = quadros ? new CameraSimulada { Candidatas = [Primeira] } : null;
        var imagens = quadros ? OnnxChecks.CriarQuadrosHomologacao() : [];
        var janela = camera is null ? new JanelaOlho() : new JanelaOlho(camera, TimeProvider.System,
            prepararRastreador: RastreadorMaoOnnx.PrepararAsync, saidaCursor: new CursorSemTrajetoria(),
            registrarAtalho: (_, parar) => new AtalhoEmMemoria(parar, 0));
        janela.Title = $"Olho · homologação {cenario}";
        using var produzir = new CancellationTokenSource();
        Task produtor = Task.CompletedTask;
        janela.Show();
        try
        {
            var seletor = Obter<ComboBox>(janela, "SeletorCamera");
            await EsperarAsync(() => seletor.HasItems);
            seletor.SelectedIndex = 0;
            if (camera is null)
                await IniciarCapturaRealAsync(janela);
            else
            {
                Clicar(Obter<Button>(janela, "IniciarCamera"));
                await EsperarAsync(() => camera.Aberturas.Count == 1);
                var fonte = camera.Aberturas[0];
                fonte.Concluir();
                produtor = Task.Run(async () =>
                {
                    using var cadencia = new PeriodicTimer(TimeSpan.FromMilliseconds(1000d / 30));
                    int quadro = 0;
                    while (await cadencia.WaitForNextTickAsync(produzir.Token))
                        fonte.Enviar(imagens[quadro++ / 5 % imagens.Length]);
                });
            }

            var rastrear = Obter<Button>(janela, "RastrearMao");
            await EsperarAsync(() => rastrear.IsEnabled);
            Clicar(rastrear);
            var coordenador = janela.Coordenador;
            var ativar = Obter<Button>(janela, "AtivarControleCursor");
            await EsperarAsync(() => coordenador.RastreamentoAtivo ||
                coordenador.DetalheRastreamento.StartsWith("Rastreamento indisponível", StringComparison.Ordinal));
            check(coordenador.RastreamentoAtivo, $"ONNX pronto. Estado: {coordenador.DetalheRastreamento}");

            if (quadros)
            {
                Clicar(ativar);
            }
            else if (cenario != "sem-mao")
            {
                Console.WriteLine("PRONTO: mantenha uma mão visível e clique em Ativar controle do mouse quando o indicador aparecer.");
                var prazo = Stopwatch.StartNew();
                while (coordenador.DetalheCursor != "Cursor ativo" && prazo.Elapsed < TimeSpan.FromMinutes(2) && coordenador.Ocupado)
                    await Task.Delay(100);
                check(coordenador.DetalheCursor == "Cursor ativo", $"Ativação física. Estado: {coordenador.DetalheCursor}");
            }

            if (quadros)
                await EsperarAsync(() => coordenador.DetalheCursor == "Cursor ativo");

            var manifesto = ManifestoOnnxOlho.Ler();
            var formato = coordenador.Detalhe;
            var configuracao = coordenador.Calibracao.Configuracao;
            coordenador.ReiniciarDiagnostico();
            Console.WriteLine($"MEDINDO: {cenario}, {duracao.TotalSeconds:F0} s. {formato}");
            janela.Title = $"Olho · medindo {cenario} ({duracao.TotalSeconds:F0} s)";
            var cronometro = Stopwatch.StartNew();
            TimeSpan intervaloUi = TimeSpan.Zero;
            int pulsosUi = 0;
            while (cronometro.Elapsed < duracao && coordenador.Ocupado)
            {
                var anterior = cronometro.Elapsed;
                var restante = duracao - anterior;
                if (restante <= TimeSpan.Zero)
                    break;
                await Task.Delay(restante < TimeSpan.FromMilliseconds(250) ? restante : TimeSpan.FromMilliseconds(250));
                intervaloUi = TimeSpan.FromTicks(Math.Max(intervaloUi.Ticks, (cronometro.Elapsed - anterior).Ticks));
                pulsosUi++;
            }

            var resumo = coordenador.LerDiagnostico() ?? coordenador.UltimoDiagnostico ?? throw new InvalidOperationException("Sessão sem métricas.");
            var estadoFinal = coordenador.DetalheCursor;
            var inferenciasPorSegundo = resumo.Segundos > 0 ? resumo.Inferencias / resumo.Segundos : 0;
            double? inferenciasComMaoPorSegundo = resumo.SegundosComMaoObservada >= 1 ? resumo.InferenciasComMao / resumo.SegundosComMaoObservada : null;
            double? vencidasPercentual = resumo.ValidasComCursorAtivo > 0 ? 100d * resumo.VencidasComCursorAtivo / resumo.ValidasComCursorAtivo : null;
            double emissoesPorSegundo = resumo.Segundos > 0 ? resumo.Emissoes / resumo.Segundos : 0;
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                Cenario = cenario,
                Fonte = quadros ? "Quadros de referência a 30 Hz, cursor em memória" : seletor.Text,
                Formato = quadros ? "BGRA8 · 640 × 480 · 30 Hz (nominal)" : formato,
                VersaoApp = typeof(JanelaOlho).Assembly.GetName().Version?.ToString(),
                manifesto.OnnxRuntime,
                ModelosSha256 = new { Palma = manifesto.Palma.Sha256, Mao = manifesto.Mao.Sha256 },
                Configuracao = configuracao,
                Monitor = coordenador.Calibracao.Monitor?.Descricao,
                EstadoFinal = estadoFinal,
                PulsosUi = pulsosUi,
                MaiorIntervaloUiMs = intervaloUi.TotalMilliseconds,
                InferenciasPorSegundo = inferenciasPorSegundo,
                InferenciasComMaoPorSegundo = inferenciasComMaoPorSegundo,
                EmissoesPorSegundo = emissoesPorSegundo,
                VencidasPercentual = vencidasPercentual,
                Metas = new { Inferencias = inferenciasComMaoPorSegundo >= 10, EmissaoP95 = resumo.EmissaoMs.P95 is <= 150, Vencidas = vencidasPercentual is <= 5 },
                Resumo = resumo
            }, new JsonSerializerOptions { WriteIndented = true }));
            check(resumo.Segundos >= duracao.TotalSeconds - 1 && resumo.Recebidos > 0 && resumo.PicoLocacoes <= 4 && pulsosUi > 0,
                string.Create(CultureInfo.InvariantCulture, $"Sessão por {resumo.Segundos:F2} s, pico {resumo.PicoLocacoes} buffers e {pulsosUi} pulsos no dispatcher"));
        }
        finally
        {
            await produzir.CancelAsync();
            try { await produtor; }
            catch (OperationCanceledException) when (produzir.IsCancellationRequested) { }
            finally { await janela.RequestCloseAsync(); }
        }

        if (camera is not null)
            return;

        var segunda = new JanelaOlho();
        segunda.Show();
        try
        {
            var seletor = Obter<ComboBox>(segunda, "SeletorCamera");
            await EsperarAsync(() => seletor.HasItems);
            check(!segunda.Coordenador.CursorArmado && Obter<CheckBox>(segunda, "EspelharPrevia").IsChecked == true,
                "Na segunda abertura, o cursor começa desativado e a prévia mantém a orientação padrão");
            seletor.SelectedIndex = 0;
            await IniciarCapturaRealAsync(segunda);
            check(!segunda.Coordenador.CursorArmado, "A segunda janela reabriu a webcam com o cursor desativado");

        }
        finally { await segunda.RequestCloseAsync(); }
    }

    private sealed class CursorSemTrajetoria : ISaidaCursorOlho
    {
        public ResultadoSaidaCursorOlho Mover(PontoTelaOlho destino, AlvoCursorOlho alvo, Func<bool> autorizar)
        {
            autorizar();
            return default;
        }
    }
}

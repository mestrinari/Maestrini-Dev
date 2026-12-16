using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using MaestriniDev.Apresentacao.Modulos.Olho;
using MaestriniDev.Infraestrutura.Entrada;
using MaestriniDev.Infraestrutura.Video;
using MaestriniDev.Nucleo.Olho;

internal static partial class CameraChecks
{
    public static async Task HomologarCursorWindowsAsync(Action<bool, string> check)
    {
        var posicaoInicial = LerPosicaoFisica();
        var monitores = CatalogoMonitoresOlhoWindows.Listar();
        check(monitores.Count > 0, "O Windows forneceu os limites físicos dos monitores para o teste de cursor");

        using var fonteReserva = new HwndSource(new HwndSourceParameters("Reserva de atalho do teste Olho") { WindowStyle = 0 });
        using var reserva = new AtalhoParadaOlho(fonteReserva, () => { });
        check(reserva.Registrado, $"O atalho global pôde ser reservado pelo executor (Win32 {reserva.Erro})");
        var relogio = new RelogioManualOlho();
        var camera = new CameraSimulada { Candidatas = [Primeira] };
        var rastreador = new RastreadorSimulado();
        var saida = new CursorWindowsObservado();
        var janela = new JanelaOlho(camera, relogio, rastreador, saidaCursor: saida);
        Process? foco = null;

        try
        {
            janela.Show();
            var estadoAtalho = Obter<TextBlock>(janela, "EstadoAtalho");
            var ativar = Obter<Button>(janela, "AtivarControleCursor");
            check(estadoAtalho.Text.Contains("1409") && !ativar.IsEnabled, "O Windows recusou a combinação já ocupada e o Olho bloqueou a ativação");
            reserva.Dispose();
            Clicar(Obter<Button>(janela, "TentarAtalho"));
            check(estadoAtalho.Text.StartsWith("Parada global", StringComparison.Ordinal), "O atalho real foi registrado após liberar a reserva");

            var seletorCamera = Obter<ComboBox>(janela, "SeletorCamera");
            var seletorMonitor = Obter<ComboBox>(janela, "SeletorMonitor");
            var imagem = Obter<Image>(janela, "ImagemPrevia");
            var estadoCursor = Obter<TextBlock>(janela, "EstadoCursor");
            await EsperarAsync(() => seletorCamera.HasItems && seletorMonitor.HasItems);
            seletorCamera.SelectedIndex = 0;
            Clicar(Obter<Button>(janela, "IniciarCamera"));
            var abertura = camera.Aberturas.Single();
            var captura = abertura.Concluir();
            byte azul = 0;

            async Task EnviarAsync(PontoOlho ponto)
            {
                relogio.Avancar(50);
                byte cor = ++azul;
                abertura.Enviar(cor);
                var leitura = await rastreador.AguardarAsync();
                leitura.Concluir(new AmostraRastreamento(leitura.Quadro.Identidade, EstadoAmostra.Valida, ponto, .99));
                await EsperarAsync(() => imagem.Source is not null && LerAzul(imagem) == cor);
            }

            await EnviarAsync(new(.8, .2));
            check(saida.ChamadasAutorizadas == 0 && ativar.IsEnabled, "O caminho Win32 não foi acionado antes do botão de ativação");

            foreach (var monitor in monitores)
            {
                seletorMonitor.SelectedItem = seletorMonitor.Items.OfType<MonitorOlho>().Single(item => item.Id == monitor.Id);
                var confirmar = Obter<Button>(janela, "ConfirmarAreaAtiva");
                if (confirmar.IsEnabled)
                    Clicar(confirmar);

                Clicar(ativar);
                var limites = monitor.Limites;
                PontoOlho[] pontos = [new(.8, .2), new(.2, .2), new(.2, .8), new(.8, .8)];
                PontoTelaOlho[] cantos =
                [
                    new(limites.OrigemX, limites.OrigemY),
                    new(limites.OrigemX + (limites.Largura - 1), limites.OrigemY),
                    new(limites.OrigemX + (limites.Largura - 1), limites.OrigemY + (limites.Altura - 1)),
                    new(limites.OrigemX, limites.OrigemY + (limites.Altura - 1))
                ];
                await EnviarAsync(pontos[0]);
                await EnviarAsync(pontos[0]);
                for (int i = 0; i < pontos.Length; i++)
                {
                    await EnviarAsync(pontos[i]);
                    var observado = LerPosicaoFisica();
                    check(observado == cantos[i], $"{monitor.Descricao}, canto {i + 1}: cursor físico em {observado}, esperado {cantos[i]}");
                }
            }

            janela.WindowState = WindowState.Minimized;
            await janela.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (OutraAplicacaoEmFoco() == 0)
            {
                foco = AbrirAplicativoDeFoco();
                await EsperarAsync(() =>
                {
                    foco.Refresh();
                    return foco.MainWindowHandle != 0;
                });
                SetForegroundWindow(foco.MainWindowHandle);
            }

            await EsperarAsync(() => OutraAplicacaoEmFoco() != 0);
            nint hwndFoco = OutraAplicacaoEmFoco();
            int antesAtalho = saida.ChamadasAutorizadas;
            EnviarAtalhoReal();
            await EsperarAsync(() => estadoCursor.Text.Contains("atalho global", StringComparison.Ordinal));
            check(janela.WindowState == WindowState.Minimized && GetForegroundWindow() == hwndFoco,
                "O atalho real desarmou o Olho minimizado com outro processo em primeiro plano");
            await EnviarAsync(new(.2, .2));
            check(saida.ChamadasAutorizadas == antesAtalho, "Uma amostra nova não movimenta o cursor após o atalho Win32");

            await janela.RequestCloseAsync();
            using var liberado = new AtalhoParadaOlho(fonteReserva, () => { });
            check(liberado.Registrado && captura.Descartes == 1, "O fechamento liberou o registro Win32 e a captura do teste");
        }
        finally
        {
            await janela.RequestCloseAsync();
            if (saida.UltimoDestino is { } ultimo && LerPosicaoFisica() == ultimo)
                SetPhysicalCursorPos(posicaoInicial.X, posicaoInicial.Y);
            if (foco is not null)
                await FecharAplicativoDeFocoAsync(foco);
        }
    }

    private static Process AbrirAplicativoDeFoco()
    {
        string executavel = Environment.ProcessPath ?? throw new InvalidOperationException("Executável do teste indisponível.");
        var inicio = new ProcessStartInfo(executavel) { UseShellExecute = false };
        if (string.Equals(System.IO.Path.GetFileNameWithoutExtension(executavel), "dotnet", StringComparison.OrdinalIgnoreCase))
            inicio.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        inicio.ArgumentList.Add("--foco-teste-olho");
        return Process.Start(inicio) ?? throw new InvalidOperationException("O aplicativo de foco não abriu.");
    }

    private static async Task FecharAplicativoDeFocoAsync(Process processo)
    {
        using (processo)
        {
            if (processo.HasExited)
                return;

            processo.CloseMainWindow();
            try { await processo.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (TimeoutException)
            {
                processo.Kill();
                await processo.WaitForExitAsync();
            }
        }
    }

    private static PontoTelaOlho LerPosicaoFisica() => GetPhysicalCursorPos(out var ponto)
        ? new PontoTelaOlho(ponto.X, ponto.Y)
        : throw new InvalidOperationException($"Falha ao ler cursor físico (Win32 {Marshal.GetLastPInvokeError()}).");

    private static nint OutraAplicacaoEmFoco()
    {
        nint janela = GetForegroundWindow();
        if (janela == 0)
            return 0;

        GetWindowThreadProcessId(janela, out uint processo);
        return processo != 0 && processo != Environment.ProcessId ? janela : 0;
    }

    private static void EnviarAtalhoReal()
    {
        ushort[] teclas = [0x11, 0x12, 0x10, 0x79];
        if (teclas.Any(tecla => (GetAsyncKeyState(tecla) & 0x8000) != 0))
            throw new InvalidOperationException("O teste do atalho exige Ctrl, Alt, Shift e F10 soltos.");

        var soltar = teclas.Reverse().Select(tecla => EntradaTeclado.Criar(tecla, 2)).ToArray();
        EntradaTeclado[] entradas = [.. teclas.Select(tecla => EntradaTeclado.Criar(tecla, 0)), .. soltar];
        int tamanho = Marshal.SizeOf<EntradaTeclado>();
        if (SendInput((uint)entradas.Length, entradas, tamanho) == entradas.Length)
            return;

        int erro = Marshal.GetLastPInvokeError();
        SendInput((uint)soltar.Length, soltar, tamanho);
        throw new InvalidOperationException($"O Windows recusou o teste de envio do atalho (Win32 {erro}).");
    }

    private sealed class CursorWindowsObservado : ISaidaCursorOlho
    {
        private readonly ControladorCursorOlhoWindows _windows = new();
        public int ChamadasAutorizadas { get; private set; }
        public PontoTelaOlho? UltimoDestino { get; private set; }

        public ResultadoSaidaCursorOlho Mover(PontoTelaOlho destino, AlvoCursorOlho alvo, Func<bool> autorizar)
        {
            bool autorizado = false;
            var resultado = _windows.Mover(destino, alvo, () =>
            {
                autorizado = autorizar();
                if (autorizado)
                    ChamadasAutorizadas++;
                return autorizado;
            });

            if (autorizado && resultado.Erro is null)
                UltimoDestino = destino;
            return resultado;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PontoNativoTeste { public int X; public int Y; }

    // Layout INPUT para x64, incluindo o espaço da união nativa com MOUSEINPUT.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct EntradaTeclado
    {
        [FieldOffset(0)] public uint Tipo;
        [FieldOffset(8)] public ushort Tecla;
        [FieldOffset(12)] public uint Flags;
        public static EntradaTeclado Criar(ushort tecla, uint flags) => new() { Tipo = 1, Tecla = tecla, Flags = flags };
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicalCursorPos(out PontoNativoTeste ponto);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetPhysicalCursorPos(int x, int y);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processo);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int tecla);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint SendInput(uint quantidade, EntradaTeclado[] entradas, int tamanho);
}

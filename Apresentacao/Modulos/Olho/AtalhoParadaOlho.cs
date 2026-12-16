using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal interface IAtalhoParadaOlho : IDisposable
{
    bool Registrado { get; }
    int Erro { get; }
}

internal sealed class AtalhoParadaOlho : IAtalhoParadaOlho
{
    public const string Teclas = "Ctrl+Alt+Shift+F10";
    private const int Id = 0x4F4C;
    private const int MensagemAtalho = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModCtrl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkF10 = 0x79;

    private readonly HwndSource _fonte;
    private readonly nint _hwnd;
    private readonly Action _desarmar;

    public AtalhoParadaOlho(HwndSource fonte, Action desarmar)
    {
        _fonte = fonte;
        _hwnd = fonte.Handle;
        _desarmar = desarmar;
        Registrado = RegisterHotKey(_hwnd, Id, ModCtrl | ModAlt | ModShift | ModNoRepeat, VkF10);
        Erro = Registrado ? 0 : Marshal.GetLastPInvokeError();
        if (Registrado)
            _fonte.AddHook(ReceberMensagem);
    }

    public bool Registrado { get; private set; }
    public int Erro { get; }

    private nint ReceberMensagem(nint hwnd, int mensagem, nint wParam, nint lParam, ref bool tratada)
    {
        if (Registrado && mensagem == MensagemAtalho && wParam == Id)
        {
            tratada = true;
            _desarmar();
        }

        return 0;
    }

    public void Dispose()
    {
        if (!Registrado)
            return;

        Registrado = false;
        if (!UnregisterHotKey(_hwnd, Id))
            Trace.TraceWarning("Olho: falha ao liberar o atalho (Win32 {0}).", Marshal.GetLastPInvokeError());
        if (!_fonte.IsDisposed)
            _fonte.RemoveHook(ReceberMensagem);
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modificadores, uint tecla);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}

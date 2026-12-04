using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

public partial class ClipboardCacheModalWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;

    private readonly ClipboardCacheService _service;
    private List<ItemCacheRapidoVm> _itensAtuais = new();
    private bool _isPasting;
    private bool _atualizandoFontes;
    private bool _fechada;
    private string _statusBase = string.Empty;

    public ClipboardCacheModalWindow() : this(ClipboardCacheService.Instance)
    {
    }

    internal ClipboardCacheModalWindow(ClipboardCacheService service)
    {
        _service = service;
        InitializeComponent();
        _statusBase = StatusText.Text;

        ShowActivated = false;
        Topmost = true;

        _service.IniciarMonitoramento();
        _service.CacheAlterado += OnCacheAlterado;
        _service.SavesAlterados += OnSavesAlterados;
        _service.AvisoPersistenciaAlterado += OnAvisoPersistenciaAlterado;
        _service.EstadoCapturaAlterado += AtualizarEstadoCaptura;
        Closed += OnWindowClosed;

        RecarregarFontes();
        AtualizarStatusPersistencia();
        AtualizarEstadoCaptura();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var handle = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(handle, GWL_EXSTYLE, new IntPtr(exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));

        var source = HwndSource.FromHwnd(handle);
        source?.AddHook(WndProc);
    }

    private static IntPtr WndProc(
        IntPtr hwnd,
        int msg,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(MA_NOACTIVATE);
        }

        return IntPtr.Zero;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _fechada = true;
        _service.CacheAlterado -= OnCacheAlterado;
        _service.SavesAlterados -= OnSavesAlterados;
        _service.AvisoPersistenciaAlterado -= OnAvisoPersistenciaAlterado;
        _service.EstadoCapturaAlterado -= AtualizarEstadoCaptura;
    }

    private void OnAvisoPersistenciaAlterado() => Dispatcher.BeginInvoke(AtualizarStatusPersistencia);

    private void AtualizarEstadoCaptura()
    {
        EstadoCapturaText.Text = _service.CapturaPausada
            ? "Captura pausada"
            : _service.CapturaAtiva ? "Captura automática ativa" : "Captura automática indisponível";
    }

    private void OnCacheAlterado()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_fechada)
                return;

            if (FonteComboBox.SelectedItem is FonteOption { SaveId: null } fonte)
                CarregarItensDaFonte(fonte);

            AtualizarStatusPersistencia();
        });
    }

    private void OnSavesAlterados()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_fechada)
                return;

            RecarregarFontes();
            AtualizarStatusPersistencia();
        });
    }

    private void RecarregarFontes()
    {
        var anterior = FonteComboBox.SelectedItem as FonteOption;
        var fontes = new List<FonteOption>
        {
            new() { SaveId = null, Titulo = "Cache Atual (Copiar / Cortar)" }
        };

        foreach (var save in _service.ObterResumoDosSaves())
        {
            fontes.Add(new FonteOption
            {
                SaveId = save.Id,
                Titulo = $"Save: {save.Nome} ({save.Quantidade})"
            });
        }

        var alvo = fontes.FirstOrDefault(f => f.SaveId == anterior?.SaveId) ?? fontes[0];
        _atualizandoFontes = true;
        try
        {
            FonteComboBox.ItemsSource = fontes;
            FonteComboBox.SelectedItem = alvo;
        }
        finally
        {
            _atualizandoFontes = false;
        }

        if (anterior is null || anterior.SaveId != null)
            CarregarItensDaFonte(alvo);
    }

    private void FonteComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_atualizandoFontes && FonteComboBox.SelectedItem is FonteOption fonte)
            CarregarItensDaFonte(fonte);
    }

    private void CarregarItensDaFonte(FonteOption fonte)
    {
        var lista = fonte.SaveId is null
            ? _service.ObterItens()
            : _service.ObterItensDoSave(fonte.SaveId);

        _itensAtuais = lista.Select((item, i) => new ItemCacheRapidoVm(item, i + 1)).ToList();
        ItensControl.ItemsSource = _itensAtuais;
        ListaVaziaText.Visibility = _itensAtuais.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }
    }

    private void Fechar_Click(object sender, RoutedEventArgs e) => Close();

    private void AbrirGerenciador_Click(object sender, RoutedEventArgs e)
    {
        var existente = Application.Current.Windows.OfType<ClipboardCacheWindow>().FirstOrDefault();
        if (existente is not null)
        {
            if (existente.WindowState == WindowState.Minimized)
                existente.WindowState = WindowState.Normal;
            existente.Activate();
            return;
        }

        var janela = new ClipboardCacheWindow();
        janela.Show();
        janela.Activate();
    }

    private async void ColarItem_Click(object sender, RoutedEventArgs e)
    {
        if (_isPasting || sender is not Button { Tag: ItemCacheRapidoVm vm })
            return;

        _isPasting = true;
        try
        {
            if (!_service.DefinirTextoNoClipboardSemCapturar(vm.TextoCompleto))
            {
                DefinirStatus("Não foi possível definir o texto na área de transferência.");
                return;
            }

            await Task.Delay(30);
            var ok = await BotaoColarCacheWindow.SendCtrlVAsync();
            DefinirStatus(ok
                ? $"Colado: {vm.Preview}"
                : "Falha ao enviar Ctrl+V.");
        }
        finally
        {
            _isPasting = false;
        }
    }

    private void CriarBotaoItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ItemCacheRapidoVm vm })
            return;

        BotaoColarCacheWindow.CriarEmTela(vm.TextoCompleto, vm.Modelo.Apelido);
        DefinirStatus($"Botão criado em tela para: {vm.Preview}");
    }

    private void CriarBotoesTodos_Click(object sender, RoutedEventArgs e)
    {
        if (_itensAtuais.Count == 0)
        {
            DefinirStatus("Nenhum item disponível para gerar botões.");
            return;
        }

        var limite = Math.Min(_itensAtuais.Count, 12);
        for (var i = 0; i < limite; i++)
        {
            var vm = _itensAtuais[i];
            BotaoColarCacheWindow.CriarEmTela(vm.TextoCompleto, vm.Modelo.Apelido);
        }

        DefinirStatus($"{limite} {(limite == 1 ? "botão criado" : "botões criados")} em tela.");
    }

    private void DefinirStatus(string mensagem)
    {
        _statusBase = mensagem;
        AtualizarStatusPersistencia();
    }

    private void AtualizarStatusPersistencia()
    {
        var warning = _service.AvisoPersistencia;
        StatusText.Text = warning == null ? _statusBase : $"{warning} · {_statusBase}";
        StatusText.ToolTip = warning;
    }

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
        => IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        => IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    private sealed class FonteOption
    {
        public string? SaveId { get; init; }
        public string Titulo { get; init; } = string.Empty;
    }

    private sealed class ItemCacheRapidoVm
    {
        public ClipboardCacheItem Modelo { get; }
        public string IndiceTexto { get; }
        public string Preview => Modelo.PreviewTexto;
        public string TextoCompleto => Modelo.Texto;
        public string Origem => Modelo.Origem;

        public Brush CorOrigem => Modelo.Origem switch
        {
            "Cortar" => new SolidColorBrush(Color.FromRgb(153, 27, 27)),
            "Manual" => new SolidColorBrush(Color.FromRgb(109, 40, 217)),
            _ => new SolidColorBrush(Color.FromRgb(15, 76, 129))
        };

        public ItemCacheRapidoVm(ClipboardCacheItem modelo, int indice)
        {
            Modelo = modelo;
            IndiceTexto = $"#{indice}";
        }
    }
}


using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using MaestriniDev.Infraestrutura.Camera;
using MaestriniDev.Infraestrutura.Video;
using MaestriniDev.Infraestrutura.Visao;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

public partial class JanelaOlho : Window
{
    private readonly IServicoCameraOlho _camera;
    private readonly CoordenadorOlho _coordenador;
    private readonly RenderizadorPreviaOlho _renderizador;
    private readonly Func<IReadOnlyList<MonitorOlho>> _listarMonitores;
    private readonly bool _monitorarTopologia;
    private bool _atualizandoMonitores;
    private bool _listando;
    private bool _fechando;
    private bool _fecharConfirmado;
    private bool _fechada;
    private Task<bool>? _fechamento;

    public JanelaOlho() : this(new ServicoCameraWindows(), TimeProvider.System, prepararRastreador: RastreadorMaoOnnx.PrepararAsync) { }

    internal JanelaOlho(IServicoCameraOlho camera, TimeProvider relogio, IRastreadorMao? rastreador = null,
        Func<CancellationToken, Task<IRastreadorMao>>? prepararRastreador = null,
        Func<IReadOnlyList<MonitorOlho>>? listarMonitores = null)
    {
        InitializeComponent();
        _camera = camera;
        _listarMonitores = listarMonitores ?? CatalogoMonitoresOlhoWindows.Listar;
        _monitorarTopologia = listarMonitores is null;
        _renderizador = new RenderizadorPreviaOlho(ImagemPrevia, SobreposicaoPrevia, MarcadorIndicador,
            retanguloArea: RetanguloAreaAtiva);
        _coordenador = new CoordenadorOlho(camera, _renderizador, Dispatcher, relogio, rastreador, prepararRastreador);
        _coordenador.EstadoMudou += AtualizarControles;
        _coordenador.Calibracao.Alterada += AtualizarControles;
        EspelharPrevia.IsChecked = _coordenador.Calibracao.Configuracao.Espelhada;
        Loaded += JanelaCarregada;
        SeletorCamera.SelectionChanged += SelecaoAlterada;
        SeletorMonitor.SelectionChanged += MonitorAlterado;
    }

    private async void JanelaCarregada(object sender, RoutedEventArgs args)
    {
        Loaded -= JanelaCarregada;
        if (_monitorarTopologia)
            SystemEvents.DisplaySettingsChanged += TopologiaAlterada;
        AtualizarMonitores();
        await AtualizarCamerasAsync();
    }

    internal void AtualizarMonitores()
    {
        if (_fechando || _fechada)
            return;

        string? id = (SeletorMonitor.SelectedItem as MonitorOlho)?.Id;
        var monitores = _listarMonitores();
        _atualizandoMonitores = true;
        try
        {
            SeletorMonitor.ItemsSource = monitores;
            SeletorMonitor.SelectedItem = monitores.FirstOrDefault(monitor => monitor.Id == id) ??
                monitores.FirstOrDefault(monitor => monitor.Primario) ?? monitores.FirstOrDefault();
        }
        finally
        {
            _atualizandoMonitores = false;
        }

        _coordenador.Calibracao.SelecionarMonitor(SeletorMonitor.SelectedItem as MonitorOlho);
        AtualizarControles();
    }

    private void TopologiaAlterada(object? sender, EventArgs args) => _ = Dispatcher.InvokeAsync(AtualizarMonitores);

    private void MonitorAlterado(object sender, SelectionChangedEventArgs args)
    {
        if (!_atualizandoMonitores && !_fechando && !_fechada)
            _coordenador.Calibracao.SelecionarMonitor(SeletorMonitor.SelectedItem as MonitorOlho);
    }

    private void EspelharPrevia_Click(object sender, RoutedEventArgs args) =>
        _coordenador.Calibracao.AlterarEspelhamento(EspelharPrevia.IsChecked == true);

    private void CapturarCantoSuperior_Click(object sender, RoutedEventArgs args) => CapturarCanto(CantoCalibracaoOlho.SuperiorEsquerdo);

    private void CapturarCantoInferior_Click(object sender, RoutedEventArgs args) => CapturarCanto(CantoCalibracaoOlho.InferiorDireito);

    private void CapturarCanto(CantoCalibracaoOlho canto)
    {
        if (!_fechando && !_fechada && _coordenador.RastreamentoAtivo)
            _coordenador.Calibracao.CapturarCanto(canto);
    }

    private void RestaurarCalibracao_Click(object sender, RoutedEventArgs args) => _coordenador.Calibracao.RestaurarPadrao();

    private async void AtualizarCameras_Click(object sender, RoutedEventArgs args) => await AtualizarCamerasAsync();

    internal async Task AtualizarCamerasAsync()
    {
        if (_listando || _coordenador.Ocupado || _fechando || _fechada)
            return;

        var selecionada = SeletorCamera.SelectedItem as CameraOlho;
        _listando = true;
        EstadoLista.Text = "Procurando câmeras…";
        AtualizarControles();
        try
        {
            var cameras = await _camera.ListarAsync();
            if (_fechando || _fechada)
                return;

            SeletorCamera.ItemsSource = cameras;
            var atual = selecionada is null ? null : cameras.FirstOrDefault(camera =>
                camera.GrupoId == selecionada.GrupoId && camera.FonteId == selecionada.FonteId);
            SeletorCamera.SelectedItem = atual;
            EstadoLista.Text = cameras.Count switch
            {
                0 => "Nenhuma câmera com vídeo colorido disponível. Conecte uma câmera e atualize a lista.",
                _ when selecionada is not null && atual is null => "A câmera selecionada saiu da lista. Escolha uma câmera.",
                _ => ""
            };
        }
        catch (Exception erro)
        {
            Trace.TraceWarning("Olho: falha ao listar câmeras. {0}", erro);
            if (!_fechando && !_fechada)
                EstadoLista.Text = CoordenadorOlho.DescreverFalha(erro);
        }
        finally
        {
            _listando = false;
            if (!_fechada)
                AtualizarControles();
        }
    }

    private async void SelecaoAlterada(object sender, SelectionChangedEventArgs args)
    {
        if (_listando || _fechando || _fechada)
            return;

        EstadoLista.Text = "";
        await _coordenador.PararAsync();
        AtualizarControles();
    }

    private void IniciarCamera_Click(object sender, RoutedEventArgs args)
    {
        if (!_listando && !_fechando && !_fechada && SeletorCamera.SelectedItem is CameraOlho camera)
            _coordenador.Iniciar(camera);
    }

    private async void PararCamera_Click(object sender, RoutedEventArgs args) => await _coordenador.PararAsync();

    private async void RastrearMao_Click(object sender, RoutedEventArgs args) => await _coordenador.RastrearMaoAsync();

    private void AtualizarControles()
    {
        var estado = _coordenador.Estado;
        EstadoCamera.Text = estado switch
        {
            EstadoCapturaOlho.Iniciando => "Iniciando câmera…",
            EstadoCapturaOlho.Capturando => "Capturando",
            EstadoCapturaOlho.Parando => "Parando câmera…",
            EstadoCapturaOlho.Falha => "Falha na câmera",
            _ => "Câmera parada"
        };
        DetalheCamera.Text = _coordenador.Detalhe;
        EstadoRastreamento.Text = _coordenador.DetalheRastreamento;
        EstadoRastreamento.Visibility = string.IsNullOrEmpty(EstadoRastreamento.Text) ? Visibility.Collapsed : Visibility.Visible;
        bool interativo = !_fechando && !_listando;
        SeletorCamera.IsEnabled = interativo && estado != EstadoCapturaOlho.Parando && SeletorCamera.HasItems;
        AtualizarCameras.IsEnabled = interativo && !_coordenador.Ocupado;
        IniciarCamera.IsEnabled = AtualizarCameras.IsEnabled && SeletorCamera.SelectedItem is CameraOlho;
        PararCamera.IsEnabled = interativo && estado is EstadoCapturaOlho.Iniciando or EstadoCapturaOlho.Capturando;
        RastrearMao.IsEnabled = interativo && _coordenador.PodeRastrear;
        var calibracao = _coordenador.Calibracao;
        _renderizador.Configurar(calibracao.Configuracao);
        SeletorMonitor.IsEnabled = !_fechando && SeletorMonitor.HasItems;
        EspelharPrevia.IsEnabled = !_fechando;
        CapturarCantoSuperior.IsEnabled = !_fechando && _coordenador.RastreamentoAtivo;
        CapturarCantoInferior.IsEnabled = CapturarCantoSuperior.IsEnabled && calibracao.TemCantoSuperior;
        RestaurarCalibracao.IsEnabled = !_fechando;
        EstadoCalibracao.Text = SeletorMonitor.HasItems || !string.IsNullOrEmpty(calibracao.Mensagem)
            ? calibracao.Mensagem : "Nenhum monitor de destino disponível.";
        DestinoPrevisto.Text = calibracao.Destino is { } destino ? $"Destino previsto: ({destino.X}, {destino.Y}) px" : "Destino previsto: —";
    }

    protected override void OnClosing(CancelEventArgs args)
    {
        base.OnClosing(args);
        if (args.Cancel || _fecharConfirmado || (!_fechando && !_coordenador.Ocupado))
            return;

        args.Cancel = true;
        _ = RequestCloseAsync();
    }

    internal Task<bool> RequestCloseAsync()
    {
        if (_fechada)
            return Task.FromResult(true);
        if (_fechamento is not null)
            return _fechamento;

        _fechando = true;
        AtualizarControles();
        _fechamento = FecharAsync(_coordenador.PararAsync());
        return _fechamento;
    }

    private async Task<bool> FecharAsync(Task parada)
    {
        await Dispatcher.Yield();
        await parada;
        _fecharConfirmado = true;
        try
        {
            Close();
            return _fechada;
        }
        finally
        {
            _fecharConfirmado = false;
            _fechando = false;
            _fechamento = null;
            if (!_fechada)
                AtualizarControles();
        }
    }

    protected override void OnClosed(EventArgs args)
    {
        _fechada = true;
        if (_monitorarTopologia)
            SystemEvents.DisplaySettingsChanged -= TopologiaAlterada;
        _coordenador.EstadoMudou -= AtualizarControles;
        _coordenador.Calibracao.Alterada -= AtualizarControles;
        base.OnClosed(args);
    }
}

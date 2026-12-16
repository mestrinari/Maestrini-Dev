using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Infraestrutura.Camera;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

public partial class JanelaOlho : Window
{
    private readonly IServicoCameraOlho _camera;
    private readonly CoordenadorOlho _coordenador;
    private bool _listando;
    private bool _fechando;
    private bool _fecharConfirmado;
    private bool _fechada;
    private Task<bool>? _fechamento;

    public JanelaOlho() : this(new ServicoCameraWindows(), TimeProvider.System) { }

    internal JanelaOlho(IServicoCameraOlho camera, TimeProvider relogio)
    {
        InitializeComponent();
        _camera = camera;
        _coordenador = new CoordenadorOlho(camera, new RenderizadorPreviaOlho(ImagemPrevia), Dispatcher, relogio);
        _coordenador.EstadoMudou += AtualizarControles;
        Loaded += JanelaCarregada;
        SeletorCamera.SelectionChanged += SelecaoAlterada;
    }

    private async void JanelaCarregada(object sender, RoutedEventArgs args)
    {
        Loaded -= JanelaCarregada;
        await AtualizarCamerasAsync();
    }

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
            var atual = cameras.FirstOrDefault(camera => camera.GrupoId == selecionada?.GrupoId &&
                camera.FonteId == selecionada.FonteId);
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
        bool interativo = !_fechando && !_listando;
        SeletorCamera.IsEnabled = interativo && estado != EstadoCapturaOlho.Parando && SeletorCamera.HasItems;
        AtualizarCameras.IsEnabled = interativo && !_coordenador.Ocupado;
        IniciarCamera.IsEnabled = AtualizarCameras.IsEnabled && SeletorCamera.SelectedItem is CameraOlho;
        PararCamera.IsEnabled = interativo && estado is EstadoCapturaOlho.Iniciando or EstadoCapturaOlho.Capturando;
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
        _coordenador.EstadoMudou -= AtualizarControles;
        base.OnClosed(args);
    }
}

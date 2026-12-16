using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using MaestriniDev.Infraestrutura.Camera;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal partial class JanelaAssistenteOlho : Window
{
    private enum Passo { Preparacao, Fundo, Indicador, CantoSuperior, CantoInferior, Ensaio, Engate, Real, Homologacao, Revisao }

    private readonly JanelaOlho _olho;
    private readonly CoordenadorOlho _coordenador;
    private readonly DispatcherTimer _temporizador;
    private TesteFundoOlho? _teste;
    private ResultadoTesteFundoOlho? _resultado;
    private Passo _passo;
    private int _versaoPreparada;

    public JanelaAssistenteOlho(JanelaOlho olho)
    {
        InitializeComponent();
        _olho = olho;
        _coordenador = olho.Coordenador;
        _coordenador.AmostraExibida += ReceberAmostraEnsaio;
        _coordenador.CursorEmitido += RegistrarDestinoReal;
        _coordenador.CursorDesativado += RegistrarParadaReal;
        Video.Fill = new VisualBrush(olho.PreviaOlho) { Stretch = Stretch.Uniform };
        VincularSelecao(Camera, olho.SeletorCamera);
        VincularSelecao(Monitor, olho.SeletorMonitor);
        Espelhar.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(ToggleButton.IsChecked))
            { Source = olho.EspelharPrevia, Mode = BindingMode.TwoWay });

        _temporizador = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(150) };
        _temporizador.Tick += (_, _) => AtualizarTela();
        Loaded += (_, _) =>
        {
            AtualizarTela();
            _temporizador.Start();
            if (!Camera.Focus())
                Cancelar.Focus();
        };
    }

    public bool IniciouCaptura { get; private set; }

    private bool PreparacaoPronta => _coordenador.Estado == EstadoCapturaOlho.Capturando &&
        _coordenador.Calibracao.Monitor?.Limites.Valido == true && _olho.SeletorCamera.SelectedItem is CameraOlho;

    private static void VincularSelecao(ComboBox destino, ComboBox origem)
    {
        destino.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(ItemsControl.ItemsSource)) { Source = origem });
        destino.SetBinding(Selector.SelectedItemProperty, new Binding(nameof(Selector.SelectedItem))
            { Source = origem, Mode = BindingMode.TwoWay });
    }

    private void IniciarVideo_Click(object sender, RoutedEventArgs args)
    {
        IniciouCaptura |= _olho.IniciarCapturaSelecionada();
        AtualizarTela();
    }

    private async void PararVideo_Click(object sender, RoutedEventArgs args) => await _coordenador.PararAsync();

    private async void AtualizarLista_Click(object sender, RoutedEventArgs args) => await _olho.AtualizarCamerasAsync();

    private void Espelhar_Click(object sender, RoutedEventArgs args) =>
        _coordenador.Calibracao.AlterarEspelhamento(Espelhar.IsChecked == true);

    private async void Continuar_Click(object sender, RoutedEventArgs args)
    {
        if (!PreparacaoPronta)
            return;

        _versaoPreparada = _coordenador.VersaoContextoFundo;
        AvisoPreparacao.Text = "";
        MostrarEtapa(Passo.Fundo);
        Voltar.Focus();
        await _coordenador.RastrearMaoAsync();
    }

    private async void PrepararModelo_Click(object sender, RoutedEventArgs args) => await _coordenador.RastrearMaoAsync();

    private void IniciarFundo_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Fundo || _teste is not null || !PreparacaoPronta || _versaoPreparada != _coordenador.VersaoContextoFundo)
            return;

        _teste = _coordenador.IniciarTesteFundo();
        AtualizarTela();
        if (_teste is not null)
            Voltar.Focus();
    }

    private void Repetir_Click(object sender, RoutedEventArgs args)
    {
        LimparTeste();
        AtualizarTela();
        IniciarFundo.Focus();
    }

    private void Voltar_Click(object sender, RoutedEventArgs args)
    {
        if (_passo is Passo.Real or Passo.Homologacao)
        {
            _coordenador.PermitirEnsaioReal(false);
            if (_passo == Passo.Homologacao)
            {
                CapturarMetricasHomologacao();
                MostrarEtapa(Passo.Real);
            }
            else
            {
                _areaAplicada = false;
                _alvosReais = 0;
                _atalhoHomologado = false;
                _inicioHomologacao = null;
                _metricasHomologacao = null;
                LimparTeste();
                MostrarEtapa(Passo.Preparacao);
                AvisoPreparacao.Text = "Confira a configuração para iniciar uma nova sequência de calibração.";
            }
            return;
        }

        if (_passo == Passo.Engate)
        {
            _engate = null;
            PrepararEnsaio();
            MostrarEtapa(Passo.Ensaio);
            RepetirEnsaio.Focus();
            return;
        }

        if (_passo == Passo.Ensaio)
        {
            LimparEnsaio();
            MostrarEtapa(Passo.CantoInferior);
            EnsaiarArea.Focus();
            return;
        }

        if (_passo == Passo.CantoInferior)
        {
            LimparRevisaoArea();
            MostrarEtapa(Passo.CantoSuperior);
            PrepararCantoInferior.Focus();
            return;
        }

        if (_passo == Passo.CantoSuperior)
        {
            LimparCantoAssistente();
            MostrarEtapa(Passo.Indicador);
            PrepararCantoSuperior.Focus();
            return;
        }

        if (_passo == Passo.Indicador)
        {
            MostrarEtapa(Passo.Fundo);
            ConferirIndicador.Focus();
            return;
        }

        LimparTeste();
        MostrarEtapa(Passo.Preparacao);
        Camera.Focus();
    }

    private void Concluir_Click(object sender, RoutedEventArgs args)
    {
        if (_passo == Passo.Revisao && !_coordenador.Ocupado)
        {
            _coordenador.PermitirEnsaioReal(false);
            DialogResult = true;
        }
        else
            AtualizarTela();
    }

    private void LimparTeste()
    {
        _coordenador.CancelarTesteFundo();
        _teste = null;
        _resultado = null;
        Ocorrencias.Items.Clear();
    }

    private bool ContextoPreparado => PreparacaoPronta && _versaoPreparada == _coordenador.VersaoContextoFundo;

    private void MostrarEtapa(Passo passo)
    {
        _passo = passo;
        Etapa.Text = $"Etapa {(int)passo + 1} de 10";
        TituloEtapa.Text = passo switch
        {
            Passo.Fundo => "Testar fundo sem mão",
            Passo.Indicador => "Conferir indicador",
            Passo.CantoSuperior => "Capturar canto superior esquerdo",
            Passo.CantoInferior => "Capturar canto inferior direito",
            Passo.Ensaio => "Ensaiar cursor virtual",
            Passo.Engate => "Ensaiar engate e parada",
            Passo.Real => "Testar cursor real e atalho",
            Passo.Homologacao => "Homologar condições de uso",
            Passo.Revisao => "Revisar e concluir",
            _ => "Preparar câmera e tela"
        };
        PainelPreparacao.Visibility = passo == Passo.Preparacao ? Visibility.Visible : Visibility.Collapsed;
        PainelFundo.Visibility = passo == Passo.Fundo ? Visibility.Visible : Visibility.Collapsed;
        PainelIndicador.Visibility = passo == Passo.Indicador ? Visibility.Visible : Visibility.Collapsed;
        PainelCantoSuperior.Visibility = passo == Passo.CantoSuperior ? Visibility.Visible : Visibility.Collapsed;
        PainelCantoInferior.Visibility = passo == Passo.CantoInferior ? Visibility.Visible : Visibility.Collapsed;
        PainelEnsaio.Visibility = passo == Passo.Ensaio ? Visibility.Visible : Visibility.Collapsed;
        PainelEngate.Visibility = passo == Passo.Engate ? Visibility.Visible : Visibility.Collapsed;
        PainelReal.Visibility = passo == Passo.Real ? Visibility.Visible : Visibility.Collapsed;
        PainelHomologacao.Visibility = passo == Passo.Homologacao ? Visibility.Visible : Visibility.Collapsed;
        PainelRevisao.Visibility = passo == Passo.Revisao ? Visibility.Visible : Visibility.Collapsed;
        Continuar.Visibility = PainelPreparacao.Visibility;
        Voltar.Visibility = passo is Passo.Preparacao or Passo.Revisao ? Visibility.Collapsed : Visibility.Visible;
        AtualizarTela();
    }

    internal void AtualizarTela()
    {
        if (_passo != Passo.Preparacao && _passo != Passo.Revisao && !ContextoPreparado && _passo != Passo.Homologacao)
        {
            _coordenador.PermitirEnsaioReal(false);
            _areaAplicada = false;
            _alvosReais = 0;
            _atalhoHomologado = false;
            _inicioHomologacao = null;
            _metricasHomologacao = null;
            _engate = null;
            LimparEnsaio();
            LimparRevisaoArea();
            LimparCantoAssistente();
            LimparTeste();
            AvisoPreparacao.Text = "A captura ou a configuração mudou. Confira a prévia e volte ao teste do fundo.";
            MostrarEtapa(Passo.Preparacao);
            Camera.Focus();
            return;
        }

        EstadoVideo.Text = string.IsNullOrEmpty(_coordenador.Detalhe)
            ? _olho.EstadoCamera.Text : $"{_olho.EstadoCamera.Text} · {_coordenador.Detalhe}";
        Camera.IsEnabled = _olho.SeletorCamera.IsEnabled;
        Monitor.IsEnabled = _olho.SeletorMonitor.IsEnabled;
        IniciarVideo.IsEnabled = _olho.IniciarCamera.IsEnabled;
        PararVideo.IsEnabled = _olho.PararCamera.IsEnabled;
        AtualizarLista.IsEnabled = _olho.AtualizarCameras.IsEnabled;
        EstadoListaCamera.Text = _olho.EstadoLista.Text;
        Continuar.IsEnabled = PreparacaoPronta;

        PrepararCantoSuperior.Visibility = _passo == Passo.Indicador && IndicadorConferido ? Visibility.Visible : Visibility.Collapsed;
        PrepararCantoInferior.Visibility = _passo == Passo.CantoSuperior && CantoAssistenteCapturado ? Visibility.Visible : Visibility.Collapsed;
        EnsaiarArea.Visibility = _passo == Passo.CantoInferior && AreaPronta ? Visibility.Visible : Visibility.Collapsed;
        PrepararEngate.Visibility = _passo == Passo.Ensaio && _ensaio?.Concluido == true ? Visibility.Visible : Visibility.Collapsed;
        PrepararReal.Visibility = _passo == Passo.Engate && _engate?.Concluido == true ? Visibility.Visible : Visibility.Collapsed;
        Concluir.Visibility = _passo == Passo.Revisao ? Visibility.Visible : Visibility.Collapsed;
        Concluir.IsEnabled = !_coordenador.Ocupado;
        AtivarReal.Visibility = _passo is Passo.Real or Passo.Homologacao ? Visibility.Visible : Visibility.Collapsed;
        PararReal.Visibility = AtivarReal.Visibility;
        if (_passo == Passo.Fundo)
            AtualizarFundo();
        else
        {
            IniciarFundo.Visibility = Visibility.Collapsed;
            ConferirIndicador.Visibility = Visibility.Collapsed;
            Repetir.Visibility = Visibility.Collapsed;
            if (_passo == Passo.Indicador)
                AtualizarIndicador();
            else if (_passo == Passo.CantoSuperior)
                AtualizarCantoSuperior();
            else if (_passo == Passo.CantoInferior)
                AtualizarCantoInferior();
            else if (_passo == Passo.Ensaio)
            {
                _ensaio?.Expirar();
                AtualizarEnsaio();
            }
            else if (_passo == Passo.Engate)
                AtualizarEngate();
            else if (_passo is Passo.Real or Passo.Homologacao or Passo.Revisao)
                AtualizarHomologacao();
        }
    }

    private void AtualizarFundo()
    {
        _resultado = _teste?.Ler();
        var estado = _resultado?.Estado;
        EstadoModelo.Text = _coordenador.RastreamentoAtivo ? "Rastreamento pronto · cursor desativado" : _coordenador.DetalheRastreamento;
        PrepararModelo.Visibility = _coordenador.PodeRastrear ? Visibility.Visible : Visibility.Collapsed;
        IniciarFundo.Visibility = estado is null ? Visibility.Visible : Visibility.Collapsed;
        IniciarFundo.IsEnabled = _coordenador.RastreamentoAtivo;
        ConferirIndicador.Visibility = estado == EstadoTesteFundoOlho.Aprovado ? Visibility.Visible : Visibility.Collapsed;
        Concluir.Visibility = Visibility.Collapsed;
        Repetir.Visibility = estado is null ? Visibility.Collapsed : Visibility.Visible;

        var decorrido = _resultado?.Decorrido ?? TimeSpan.Zero;
        var restantes = TimeSpan.FromSeconds(Math.Ceiling((TesteFundoOlho.Duracao - decorrido).TotalSeconds));
        TempoFundo.Text = $"{restantes:mm\\:ss} restantes";
        ProgressoFundo.Value = decorrido.TotalSeconds;
        ContagemFundo.Text = _resultado is { } resultado
            ? $"{resultado.Analisados} quadros analisados · {resultado.Marcacoes} marcações · {resultado.Ambiguidades} ambiguidades"
            : "";
        EstadoFundo.Text = estado switch
        {
            EstadoTesteFundoOlho.Aprovado => "Fundo aprovado nesta configuração. Prossiga para conferir o indicador.",
            EstadoTesteFundoOlho.Revisar => "Houve detecções. Confira as ocorrências, ajuste o fundo e repita com o quadro livre.",
            EstadoTesteFundoOlho.Inconclusivo => "O rastreamento teve uma falha ou ficou sem análises por dois segundos. Repita o teste.",
            EstadoTesteFundoOlho.Interrompido => "O teste foi interrompido. Inicie uma nova observação.",
            EstadoTesteFundoOlho.EmAndamento when _resultado!.Ocorrencias.Count > 0 => "Detecção registrada. Informe o que viu na prévia, se conseguiu verificar.",
            EstadoTesteFundoOlho.EmAndamento => "Observando o fundo…",
            _ => "Inicie quando o quadro estiver sem mãos."
        };

        if (_resultado is { } atual)
        {
            for (int i = Ocorrencias.Items.Count; i < atual.Ocorrencias.Count; i++)
            {
                var ocorrencia = atual.Ocorrencias[i];
                string tipo = ocorrencia.Estado == EstadoAmostra.Ambigua ? "Detecção ambígua" : "Marcação";
                Ocorrencias.Items.Add($"{ocorrencia.Instante:mm\\:ss\\.f} · {tipo}");
            }

            if (Ocorrencias.Items.Count > 0 && Ocorrencias.SelectedIndex < 0)
                Ocorrencias.SelectedIndex = 0;
        }

        PainelOcorrencias.Visibility = Ocorrencias.HasItems ? Visibility.Visible : Visibility.Collapsed;
        AtualizarObservacao();
    }

    private void OcorrenciaSelecionada(object sender, SelectionChangedEventArgs args) => AtualizarObservacao();

    private void AtualizarObservacao()
    {
        int indice = Ocorrencias.SelectedIndex;
        ObservacaoSelecionada.Text = _resultado is { } resultado && indice >= 0 && indice < resultado.Ocorrencias.Count
            ? resultado.Ocorrencias[indice].Observacao switch
            {
                ObservacaoFundoOlho.HaviaMao => "Registrado: havia uma mão.",
                ObservacaoFundoOlho.SemMao => "Registrado: o quadro estava sem mãos.",
                ObservacaoFundoOlho.Incerta => "Registrado: não foi possível verificar.",
                _ => "O que você viu quando ocorreu a detecção?"
            } : "";
    }

    private void HaviaMao_Click(object sender, RoutedEventArgs args) => Classificar(ObservacaoFundoOlho.HaviaMao);
    private void QuadroSemMao_Click(object sender, RoutedEventArgs args) => Classificar(ObservacaoFundoOlho.SemMao);
    private void ObservacaoIncerta_Click(object sender, RoutedEventArgs args) => Classificar(ObservacaoFundoOlho.Incerta);

    private void Classificar(ObservacaoFundoOlho observacao)
    {
        _teste?.Classificar(Ocorrencias.SelectedIndex, observacao);
        AtualizarTela();
    }

    protected override void OnClosed(EventArgs args)
    {
        _temporizador.Stop();
        _coordenador.PermitirEnsaioReal(false);
        _coordenador.CursorEmitido -= RegistrarDestinoReal;
        _coordenador.CursorDesativado -= RegistrarParadaReal;
        _coordenador.AmostraExibida -= ReceberAmostraEnsaio;
        LimparEnsaio();
        LimparRevisaoArea();
        LimparCantoAssistente();
        _coordenador.CancelarTesteFundo();
        Video.Fill = null;
        base.OnClosed(args);
    }
}

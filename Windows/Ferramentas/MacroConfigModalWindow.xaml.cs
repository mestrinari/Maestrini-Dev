using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

public partial class MacroConfigModalWindow : Window
{
    private readonly ObservableCollection<PassoItemViewModel> _passos = new();
    private readonly HashSet<ushort> _modificadoresAtivosNaGravacao = new();
    private bool _gravando;
    private bool _usouModificadorEmCombo;

    public MacroTecladoConfig ResultadoConfig { get; private set; }

    public MacroConfigModalWindow(MacroTecladoConfig? configInicial = null)
    {
        InitializeComponent();

        ResultadoConfig = configInicial?.Clonar() ?? new MacroTecladoConfig();
        NomeBotaoTextBox.Text = ResultadoConfig.NomeBotao;
        LarguraBotaoTextBox.Text = ((int)Math.Round(ResultadoConfig.LarguraBotao > 0 ? ResultadoConfig.LarguraBotao : 116)).ToString();
        AlturaBotaoTextBox.Text = ((int)Math.Round(ResultadoConfig.AlturaBotao > 0 ? ResultadoConfig.AlturaBotao : 58)).ToString();

        TeclaComboBox.ItemsSource = CatalogoTeclasVirtuais.TodasTeclasTeclado;
        if (CatalogoTeclasVirtuais.TodasTeclasTeclado.Count > 0)
            TeclaComboBox.SelectedIndex = 0;

        foreach (var passo in ResultadoConfig.Passos)
            _passos.Add(new PassoItemViewModel(passo.Clonar()));

        PassosItemsControl.ItemsSource = _passos;
        AtualizarIndicesEContadores();
        CarregarMacrosSalvos();
    }

    private void CarregarMacrosSalvos()
    {
        var salvos = MacroTecladoConfig.CarregarTodosSalvos();
        MacrosSalvosComboBox.ItemsSource = salvos;
        MacrosSalvosPanel.Visibility = salvos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MacrosSalvosComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MacrosSalvosComboBox.SelectedItem is not MacroTecladoConfig selecionado)
            return;

        if (_gravando)
            DefinirGravacao(false);

        ResultadoConfig = selecionado.Clonar();
        NomeBotaoTextBox.Text = ResultadoConfig.NomeBotao;
        LarguraBotaoTextBox.Text = ((int)Math.Round(ResultadoConfig.LarguraBotao > 0 ? ResultadoConfig.LarguraBotao : 116)).ToString();
        AlturaBotaoTextBox.Text = ((int)Math.Round(ResultadoConfig.AlturaBotao > 0 ? ResultadoConfig.AlturaBotao : 58)).ToString();

        _passos.Clear();
        foreach (var passo in ResultadoConfig.Passos)
            _passos.Add(new PassoItemViewModel(passo.Clonar()));

        AtualizarIndicesEContadores();
    }

    private void ExcluirMacroSalvo_Click(object sender, RoutedEventArgs e)
    {
        if (MacrosSalvosComboBox.SelectedItem is not MacroTecladoConfig selecionado)
            return;

        MacroTecladoConfig.RemoverDoRepositorio(selecionado.Id);
        MacrosSalvosComboBox.SelectedItem = null;
        CarregarMacrosSalvos();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void Gravar_Click(object sender, RoutedEventArgs e)
    {
        DefinirGravacao(!_gravando);
    }

    private void DefinirGravacao(bool ativo)
    {
        _gravando = ativo;
        _modificadoresAtivosNaGravacao.Clear();
        _usouModificadorEmCombo = false;

        if (_gravando)
        {
            GravarButton.Content = "■ Parar Gravação";
            GravarButton.Background = new SolidColorBrush(Color.FromRgb(220, 38, 38));
            GravacaoCard.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            GravacaoCard.Background = new SolidColorBrush(Color.FromRgb(40, 16, 24));
            StatusGravacaoText.Text = "GRAVANDO... Pressione teclas ou combinações no teclado agora";
            StatusGravacaoText.Foreground = new SolidColorBrush(Color.FromRgb(252, 165, 165));
            PreviewTeclaText.Text = "Aguardando tecla...";
            Keyboard.ClearFocus();
            Focus();
        }
        else
        {
            GravarButton.Content = "● Gravar Teclas";
            GravarButton.Background = new SolidColorBrush(Color.FromRgb(153, 27, 27));
            GravacaoCard.BorderBrush = new SolidColorBrush(Color.FromRgb(45, 74, 104));
            GravacaoCard.Background = new SolidColorBrush(Color.FromRgb(16, 29, 48));
            StatusGravacaoText.Text = "Clique em Gravar e pressione as teclas ou atalhos no teclado";
            StatusGravacaoText.Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225));
            PreviewTeclaText.Text = _passos.Count > 0
                ? string.Join(" → ", _passos.Select(p => p.Resumo))
                : "Ex: Ctrl + C → Tab → Ctrl + V → Enter";
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_gravando)
            return;

        e.Handled = true;

        if (e.IsRepeat)
            return;

        var wpfKey = e.Key == Key.System ? e.SystemKey : e.Key;
        var codigo = CatalogoTeclasVirtuais.ConverterDeWpfKey(wpfKey);
        if (codigo is not ushort vk)
            return;

        if (CatalogoTeclasVirtuais.EhModificador(vk))
        {
            _modificadoresAtivosNaGravacao.Add(vk);
            PreviewTeclaText.Text = $"Segurando: {CatalogoTeclasVirtuais.FormatarCombinacao(OrdenarModificadores(_modificadoresAtivosNaGravacao))} + ...";
            return;
        }

        var teclasPasso = OrdenarModificadores(_modificadoresAtivosNaGravacao);
        if (teclasPasso.Count > 0)
            _usouModificadorEmCombo = true;

        if (!teclasPasso.Contains(vk))
            teclasPasso.Add(vk);

        AdicionarPasso(teclasPasso, ObterDelayPadrao());
        PreviewTeclaText.Text = $"Capturado: {CatalogoTeclasVirtuais.FormatarCombinacao(teclasPasso)}";
    }

    private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (!_gravando)
            return;

        e.Handled = true;

        var wpfKey = e.Key == Key.System ? e.SystemKey : e.Key;
        var codigo = CatalogoTeclasVirtuais.ConverterDeWpfKey(wpfKey);
        if (codigo is not ushort vk)
            return;

        if (!CatalogoTeclasVirtuais.EhModificador(vk))
            return;

        // Se o usuário pressionou e soltou um modificador sozinho (ex: Win ou Shift)
        if (_modificadoresAtivosNaGravacao.Remove(vk) &&
            !_usouModificadorEmCombo &&
            _modificadoresAtivosNaGravacao.Count == 0)
        {
            var teclasPasso = new List<ushort> { vk };
            AdicionarPasso(teclasPasso, ObterDelayPadrao());
            PreviewTeclaText.Text = $"Capturado: {CatalogoTeclasVirtuais.FormatarCombinacao(teclasPasso)}";
        }

        if (_modificadoresAtivosNaGravacao.Count == 0)
            _usouModificadorEmCombo = false;
    }

    private static List<ushort> OrdenarModificadores(IEnumerable<ushort> modificadores)
    {
        static int Ordem(ushort vk) => vk switch
        {
            TeclasVirtuais.TECLA_CTRL or TeclasVirtuais.TECLA_CTRL_ESQUERDO or TeclasVirtuais.TECLA_CTRL_DIREITO => 0,
            TeclasVirtuais.TECLA_SHIFT or TeclasVirtuais.TECLA_SHIFT_ESQUERDO or TeclasVirtuais.TECLA_SHIFT_DIREITO => 1,
            TeclasVirtuais.TECLA_ALT or TeclasVirtuais.TECLA_ALT_ESQUERDO or TeclasVirtuais.TECLA_ALT_DIREITO => 2,
            TeclasVirtuais.TECLA_WINDOWS_ESQUERDO or TeclasVirtuais.TECLA_WINDOWS_DIREITO => 3,
            _ => 4
        };

        return modificadores.OrderBy(Ordem).ToList();
    }

    private void AdicionarManual_Click(object sender, RoutedEventArgs e)
    {
        if (_gravando)
            DefinirGravacao(false);

        var teclas = new List<ushort>();
        if (ModCtrlToggle.IsChecked == true)
            teclas.Add(TeclasVirtuais.TECLA_CTRL_ESQUERDO);
        if (ModShiftToggle.IsChecked == true)
            teclas.Add(TeclasVirtuais.TECLA_SHIFT_ESQUERDO);
        if (ModAltToggle.IsChecked == true)
            teclas.Add(TeclasVirtuais.TECLA_ALT_ESQUERDO);
        if (ModWinToggle.IsChecked == true)
            teclas.Add(TeclasVirtuais.TECLA_WINDOWS_ESQUERDO);

        if (TeclaComboBox.SelectedItem is TeclaVirtualInfo selecionada)
        {
            if (!teclas.Contains(selecionada.Codigo))
                teclas.Add(selecionada.Codigo);
        }

        if (teclas.Count == 0)
            return;

        AdicionarPasso(teclas, ObterDelayPadrao());

        ModCtrlToggle.IsChecked = false;
        ModShiftToggle.IsChecked = false;
        ModAltToggle.IsChecked = false;
        ModWinToggle.IsChecked = false;
    }

    private void AdicionarPasso(List<ushort> teclas, int atrasoMs)
    {
        _passos.Add(new PassoItemViewModel(new PassoMacroTeclado
        {
            Teclas = teclas,
            AtrasoMs = atrasoMs
        }));
        AtualizarIndicesEContadores();
    }

    private int ObterDelayPadrao()
    {
        if (int.TryParse(DelayPadraoTextBox.Text, out var ms) && ms >= 0 && ms <= 10000)
            return ms;

        return 35;
    }

    private void MoverCima_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PassoItemViewModel item })
            return;

        var idx = _passos.IndexOf(item);
        if (idx <= 0)
            return;

        _passos.Move(idx, idx - 1);
        AtualizarIndicesEContadores();
    }

    private void MoverBaixo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PassoItemViewModel item })
            return;

        var idx = _passos.IndexOf(item);
        if (idx < 0 || idx >= _passos.Count - 1)
            return;

        _passos.Move(idx, idx + 1);
        AtualizarIndicesEContadores();
    }

    private void RemoverPasso_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PassoItemViewModel item })
            return;

        _passos.Remove(item);
        AtualizarIndicesEContadores();
    }

    private void LimparTudo_Click(object sender, RoutedEventArgs e)
    {
        _passos.Clear();
        AtualizarIndicesEContadores();
    }

    private void AtualizarIndicesEContadores()
    {
        for (var i = 0; i < _passos.Count; i++)
            _passos[i].Indice = i + 1;

        var plural = _passos.Count == 1 ? "passo" : "passos";
        ContadorPassosText.Text = $"Sequência de teclas ({_passos.Count} {plural})";
        ListaVaziaText.Visibility = _passos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Numero_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !e.Text.All(char.IsDigit);
    }

    private double ObterDimensao(TextBox box, double padrao, double min, double max)
    {
        if (double.TryParse(box.Text?.Trim(), out var valor))
            return Math.Clamp(valor, min, max);

        return padrao;
    }

    private void Salvar_Click(object sender, RoutedEventArgs e)
    {
        if (_gravando)
            DefinirGravacao(false);

        ResultadoConfig = new MacroTecladoConfig
        {
            Id = string.IsNullOrWhiteSpace(ResultadoConfig.Id)
                ? Guid.NewGuid().ToString("N")
                : ResultadoConfig.Id,
            NomeBotao = NomeBotaoTextBox.Text?.Trim() ?? string.Empty,
            LarguraBotao = ObterDimensao(LarguraBotaoTextBox, 116, 60, 600),
            AlturaBotao = ObterDimensao(AlturaBotaoTextBox, 58, 36, 300),
            Passos = _passos.Select(p => p.ParaModelo()).ToList()
        };

        DialogResult = true;
        Close();
    }

    private void Cancelar_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private sealed class PassoItemViewModel : INotifyPropertyChanged
    {
        private readonly PassoMacroTeclado _modelo;
        private int _indice;

        public PassoItemViewModel(PassoMacroTeclado modelo)
        {
            _modelo = modelo;
        }

        public int Indice
        {
            get => _indice;
            set
            {
                if (_indice == value) return;
                _indice = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IndiceTexto));
            }
        }

        public string IndiceTexto => $"#{Indice}";
        public string Resumo => _modelo.Resumo;
        public string ConstantesTexto => _modelo.ConstantesTexto;

        public int AtrasoMs
        {
            get => _modelo.AtrasoMs;
            set
            {
                var ajustado = Math.Clamp(value, 0, 10000);
                if (_modelo.AtrasoMs == ajustado) return;
                _modelo.AtrasoMs = ajustado;
                OnPropertyChanged();
            }
        }

        public PassoMacroTeclado ParaModelo() => _modelo.Clonar();

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? nome = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nome));
    }
}


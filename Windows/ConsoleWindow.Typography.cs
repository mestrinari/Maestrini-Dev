using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using System.Windows.Threading;
using MaestriniDev.Services;
using MaestriniDev.Tipografia.Aplicacao.Coordenadores;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Apresentacao.AvalonEdit;
using MaestriniDev.Tipografia.Apresentacao.Janelas;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;
using MaestriniDev.Tipografia.Infraestrutura;
using MaestriniDev.Tipografia.Infraestrutura.Css;
using MaestriniDev.Tipografia.Infraestrutura.JavaScript;
using MaestriniDev.Tipografia.Infraestrutura.Json;
using MaestriniDev.Tipografia.Infraestrutura.Markdown;
using MaestriniDev.Tipografia.Infraestrutura.Persistencia;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private sealed class TypographySettings
    {
        public string? Family { get; set; }
        public double? Size { get; set; }
        public FontWeight? Weight { get; set; }
        public Color? Color { get; set; }

        public TypographySettings Copy() => new() { Family = Family, Size = Size, Weight = Weight, Color = Color };
    }

    private sealed record SelectionStyle(int Start, int End, TypographySettings Settings);

    private readonly Dictionary<string, TypographySettings> _tokenStyles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SelectionStyle> _selectionStyles = new();
    private TokenTypographyTransformer? _typographyTransformer;
    private readonly Dictionary<string, PerfilTipografia> _perfisTipograficos = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _linguagensComEscolhaManual = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _padroesConsultados = new(StringComparer.OrdinalIgnoreCase);
    private IntegradorEditorAvalonEdit? _integradorTipografia;
    private CoordenadorTipografiaDocumento? _coordenadorTipografia;
    private long _versaoTipografia;
    internal ResultadoClassificacao? ClassificacaoTipograficaAtual =>
        _integradorTipografia?.Coordenador.UltimoResultado ?? _coordenadorTipografia?.UltimoResultado;
    private Window? _typographyDialog;
    private static readonly string TypographyPreferencesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev", "EditorTypography.json");
    private sealed class SavedTypography
    {
        public string? Family { get; set; }
        public double? Size { get; set; }
        public string? Weight { get; set; }
        public string? Color { get; set; }
    }
    private static FontWeight ParseWeight(string? name) => name switch
    {
        "Thin" => FontWeights.Thin, "ExtraLight" => FontWeights.ExtraLight,
        "Light" => FontWeights.Light, "Medium" => FontWeights.Medium,
        "SemiBold" => FontWeights.SemiBold, "Bold" => FontWeights.Bold,
        "ExtraBold" => FontWeights.ExtraBold, "Black" => FontWeights.Black,
        _ => FontWeights.Normal
    };
    private void LoadTypographyPreferences()
    {
        try
        {
            if (!File.Exists(TypographyPreferencesPath)) return;
            var saved = JsonSerializer.Deserialize<Dictionary<string, SavedTypography>>(
                File.ReadAllText(TypographyPreferencesPath));
            if (saved == null) return;
            foreach (var (kind, value) in saved)
            {
                if (!TypographyTypes.Contains(kind)) continue;
                Color? color = null;
                if (!string.IsNullOrWhiteSpace(value.Color))
                    color = (Color)ColorConverter.ConvertFromString(value.Color);
                _tokenStyles[kind] = new TypographySettings
                {
                    Family = value.Family,
                    Size = value.Size is >= 6 and <= 128 ? value.Size : null,
                    Weight = value.Weight == null ? null : ParseWeight(value.Weight),
                    Color = color
                };
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine($"Erro ao carregar fontes: {exception}");
        }
    }
    private bool SaveTypographyPreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TypographyPreferencesPath)!);
            var saved = _tokenStyles.ToDictionary(entry => entry.Key, entry => new SavedTypography
            {
                Family = entry.Value.Family,
                Size = entry.Value.Size,
                Weight = entry.Value.Weight?.ToString(),
                Color = entry.Value.Color?.ToString()
            });
            var temporary = TypographyPreferencesPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(saved, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, TypographyPreferencesPath, true);
            return true;
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"Não foi possível persistir as fontes por tipo: {exception.Message}");
            return false;
        }
    }

    private static string[] TypographyTypes =>
    [
        "Texto comum", "Palavras-chave", "Tipos e classes", "Strings", "Números",
        "Comentários", "Operadores", "Propriedades e métodos", ClassificadorJavaScript.CategoriaTag,
        ClassificadorJavaScript.CategoriaAtributo, ClassificadorMarkdown.CategoriaCabecalho, ClassificadorMarkdown.CategoriaLink, ClassificadorMarkdown.CategoriaCodigo,
        ClassificadorJson.CategoriaPropriedade, ClassificadorCss.CategoriaVariavel,
        .. ManualTypographyRules
            .Select(rule => rule.Category)
            .Distinct(StringComparer.OrdinalIgnoreCase)
    ];

    internal void InitializeAdvancedTypography()
    {
        LoadTypographyPreferences();
        _typographyTransformer = new TokenTypographyTransformer(this);
        EnsureTypographyTransformerLast();
        EditorTextBox.Document.Changed += (_, _) =>
        {
            if (_selectionStyles.Count > 0)
            {
                _selectionStyles.Clear();
                RefreshTypography();
            }
        };
    }

    private void AbrirConfiguracaoTipografica()
    {
        var janela = CriarConfiguracaoTipografica();
        janela.Owner = this;
        janela.Show();
    }

    internal JanelaConfiguracaoTipografia CriarConfiguracaoTipografica()
    {
        var alvo = SelectedLanguage;
        _perfisTipograficos.TryGetValue(alvo, out var perfilAtual);
        var janela = new JanelaConfiguracaoTipografia(perfilAtual?.Clonar(perfilAtual.Nome));
        janela.HabilitarAplicacaoNoEditor(alvo, alvo == "CS" ? string.Empty : DocumentText);
        janela.PerfilAplicado += (_, perfil) => DefinirPerfilTipografico(alvo, perfil);
        return janela;
    }

    internal void DefinirPerfilTipograficoCSharp(PerfilTipografia? perfil) =>
        DefinirPerfilTipografico("CS", perfil);

    internal void DefinirPerfilTipografico(string linguagem, PerfilTipografia? perfil)
    {
        linguagem = NoteLanguages.Get(linguagem).Id;
        _linguagensComEscolhaManual.Add(linguagem);
        GuardarPerfilTipografico(linguagem, perfil);
    }

    private async void CarregarPadraoDaLinguagemAtual()
    {
        var linguagem = SelectedLanguage;
        var repositorio = new RepositorioPerfilTipografiaJson();
        await CarregarPerfilPadraoAsync(linguagem, token =>
            repositorio.CarregarPadraoAsync(RepositorioPerfilTipografiaJson.CaminhoPadrao(linguagem), linguagem, token));
    }

    internal async Task CarregarPerfilPadraoAsync(string linguagem, Func<CancellationToken, Task<PerfilTipografia?>> carregar)
    {
        linguagem = NoteLanguages.Get(linguagem).Id;
        if (_linguagensComEscolhaManual.Contains(linguagem) || _lifetime.IsCancellationRequested || !_padroesConsultados.Add(linguagem))
            return;
        PerfilTipografia? perfil;
        try
        {
            perfil = await carregar(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
        catch (Exception erro) when (erro is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            System.Diagnostics.Debug.WriteLine($"Erro ao carregar o perfil padrão de {linguagem}: {erro.Message}");
            return;
        }

        if (perfil is not null && !_linguagensComEscolhaManual.Contains(linguagem) && !_lifetime.IsCancellationRequested)
            GuardarPerfilTipografico(linguagem, perfil);
    }

    private void GuardarPerfilTipografico(string linguagem, PerfilTipografia? perfil)
    {
        if (perfil is null)
            _perfisTipograficos.Remove(linguagem);
        else
            _perfisTipograficos[linguagem] = perfil.Clonar(perfil.Nome);

        if (SelectedLanguage == linguagem) AtualizarTipografiaDoEditor();
    }

    private void AtualizarTipografiaDoEditor()
    {
        if (_perfisTipograficos.TryGetValue(SelectedLanguage, out var perfil))
        {
            EncerrarTipografiaEspecializada();
            if (_integradorTipografia is null)
                _integradorTipografia = new IntegradorEditorAvalonEdit(EditorTextBox,
                    () => SelectedLanguage == "CS" ? "C#" : SelectedLanguage, perfil);
            else
                _integradorTipografia.DefinirPerfil(perfil);
        }
        else
        {
            EncerrarIntegradorTipografico();
            AtualizarTipografiaEspecializada();
        }
        EnsureTypographyTransformerLast();
    }

    private void EncerrarIntegradorTipografico()
    {
        _integradorTipografia?.Dispose();
        _integradorTipografia = null;
    }

    private void AtualizarTipografiaEspecializada()
    {
        var linguagem = SelectedLanguage;
        if (!CatalogoClassificadoresTipografia.SemRoslyn.Any(classificador => classificador.SuportaLinguagem(linguagem)))
        {
            EncerrarTipografiaEspecializada();
            return;
        }

        if (_coordenadorTipografia is not null)
        {
            SolicitarTipografiaEspecializada(imediata: true);
            return;
        }

        var servico = new ServicoClassificacaoTipografia(CatalogoClassificadoresTipografia.SemRoslyn, new MotorRegrasManuaisRegex());
        _coordenadorTipografia = new CoordenadorTipografiaDocumento(servico, PerfilTipografia.CriarVazio("Notes"));
        _coordenadorTipografia.ClassificacaoAtualizada += AoAtualizarClassificacaoTipografica;
        SolicitarTipografiaEspecializada(imediata: true);
    }

    private void SolicitarTipografiaEspecializada(bool imediata = false)
    {
        if (_coordenadorTipografia is null) return;
        var tinhaClassificacao = _coordenadorTipografia.UltimoResultado.Trechos.Count > 0;
        _coordenadorTipografia.SolicitarAtualizacao(
            new InstantaneoDocumento(EditorTextBox.Text, SelectedLanguage, ++_versaoTipografia), imediata);
        if (tinhaClassificacao) EditorTextBox.TextArea.TextView.Redraw();
    }

    private void AoAtualizarClassificacaoTipografica(object? sender, ResultadoClassificacao resultado)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            if (sender is CoordenadorTipografiaDocumento coordenador && ReferenceEquals(_coordenadorTipografia, coordenador)
                && coordenador.EhResultadoAtual(resultado))
                EditorTextBox.TextArea.TextView.Redraw();
        });
    }

    private void EncerrarTipografiaEspecializada()
    {
        if (_coordenadorTipografia is null) return;
        _coordenadorTipografia.ClassificacaoAtualizada -= AoAtualizarClassificacaoTipografica;
        _coordenadorTipografia.Dispose();
        _coordenadorTipografia = null;
    }

    internal void ClearSelectionStyle()
    {
        _selectionStyles.Clear();
        RefreshTypography();
    }

    internal void ResetTypeStyles()
    {
        _tokenStyles.Clear();
        _selectionStyles.Clear();
        SaveTypographyPreferences();
        RefreshTypography();
    }

    private void RefreshTypography()
    {
        EditorTextBox.TextArea.TextView.Redraw();
        EditorTextBox.TextArea.TextView.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => EditorTextBox.TextArea.TextView.Redraw()));
        EditorTextBox.TextArea.TextView.InvalidateMeasure();
        EditorTextBox.TextArea.TextView.InvalidateVisual();
        EditorTextBox.TextArea.TextView.UpdateLayout();
    }

    internal void EnsureTypographyTransformerLast()
    {
        if (_typographyTransformer == null) return;
        var transformers = EditorTextBox.TextArea.TextView.LineTransformers;
        if (transformers.Contains(_typographyTransformer)) transformers.Remove(_typographyTransformer);
        transformers.Add(_typographyTransformer);
        RefreshTypography();
    }

    private static readonly (string Name, string Hex)[] Palette =
    [
        ("Branco", "#FFFFFF"), ("Texto suave", "#F2F6FF"), ("Verde", "#8DE6A6"),
        ("Ciano", "#56CCF2"), ("Âmbar", "#FFCA7A"), ("Roxo", "#D8A2FF"),
        ("Rosa", "#FF7F90"), ("Cinza", "#AAB7C8"), ("Preto", "#000000"),
        ("Azul", "#387FF8"), ("Laranja", "#FF9651"), ("Vermelho", "#FF5555")
    ];

    private static bool TryParseHexColor(string text, out Color result)
    {
        result = Colors.Transparent;
        var candidate = text.Trim();
        if (!Regex.IsMatch(candidate, @"^#[0-9a-fA-F]{6}$")) return false;
        result = (Color)ColorConverter.ConvertFromString(candidate);
        return true;
    }

    private TypographySettings CurrentTypography(string? category = null)
    {
        var current = new TypographySettings
        {
            Family = EditorTextBox.FontFamily.Source, Size = EditorTextBox.FontSize,
            Weight = EditorTextBox.FontWeight, Color = (EditorTextBox.Foreground as SolidColorBrush)?.Color ?? Colors.White
        };
        void Merge(TypographySettings value)
        {
            current.Family = value.Family ?? current.Family;
            current.Size = value.Size ?? current.Size;
            current.Weight = value.Weight ?? current.Weight;
            current.Color = value.Color ?? current.Color;
        }
        if (category != null)
        {
            string[] names = category switch
            {
                "Comentários" => ["Comment"], "Strings" => ["String"],
                "Números" => ["Number"], "Palavras-chave" => ["Keywords", "Keyword"],
                "Tipos e classes" => ["Type", "Types"], "Operadores" => ["Operator"],
                "Propriedades e métodos" => ["MethodCall", "Property"],
                "Tags JSX" => ["XmlTag", "Tag"], "Atributos JSX" => ["XmlAttribute", "Attribute"],
                "Cabeçalhos Markdown" => ["Heading", "Header"], "Links Markdown" => ["Link"],
                "Código Markdown" => ["Code"], _ => []
            };
            var definition = EditorTextBox.SyntaxHighlighting;
            var syntax = names.Select(name => definition?.GetNamedColor(name)).FirstOrDefault(color => color != null);
            if (syntax != null)
            {
                current.Color = syntax.Foreground?.GetColor(null) ?? current.Color;
                current.Weight = syntax.FontWeight ?? current.Weight;
            }
            // The plain override is applied after syntax highlighting in the renderer.
            if (_tokenStyles.TryGetValue("Texto comum", out var plain)) Merge(plain);
            if (_tokenStyles.TryGetValue(category, out var specific)) Merge(specific);
        }
        return current;
    }

    internal void OpenTypographyDialog(string section)
    {
        if (_typographyDialog is { IsLoaded: true }) _typographyDialog.Close();

        var dialog = new Window
        {
            Title = "Fonte por categoria — Maestrini Dev",
            Owner = this,
            Width = 520, Height = 660, MinWidth = 450, MinHeight = 540,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.ToolWindow,
            Background = new SolidColorBrush(Color.FromRgb(18, 30, 45)),
            Foreground = Brushes.White, ShowInTaskbar = false,
            ResizeMode = ResizeMode.CanResize
        };
        _typographyDialog = dialog;
        dialog.Closed += (_, _) => _typographyDialog = null;

        var root = new DockPanel { Margin = new Thickness(16) };
        dialog.Content = root;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        var controls = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = controls, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        controls.Children.Add(new TextBlock { Text = "Escopo de aplicação", FontWeight = FontWeights.SemiBold });
        var scope = new ComboBox { Height = 32, Margin = new Thickness(0, 5, 0, 12) };
        scope.Items.Add("Todo o editor");
        scope.Items.Add("Somente o trecho selecionado");
        foreach (var kind in TypographyTypes) scope.Items.Add($"Tipo: {kind}");
        controls.Children.Add(scope);

        controls.Children.Add(new TextBlock { Text = "Família da fonte" });
        var family = new ComboBox { Height = 32, IsEditable = true, Margin = new Thickness(0, 5, 0, 12) };
        foreach (var font in Fonts.SystemFontFamilies.OrderBy(font => font.Source)) family.Items.Add(font.Source);
        controls.Children.Add(family);

        controls.Children.Add(new TextBlock { Text = "Tamanho da fonte (6 a 128)" });
        var size = new ComboBox { Height = 32, IsEditable = true, Margin = new Thickness(0, 5, 0, 12) };
        foreach (var number in new[] { 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 24, 28, 32, 40, 48, 64, 96, 128 })
            size.Items.Add(number.ToString(CultureInfo.InvariantCulture));
        controls.Children.Add(size);

        controls.Children.Add(new TextBlock { Text = "Peso da fonte" });
        var weight = new ComboBox { Height = 32, Margin = new Thickness(0, 5, 0, 12) };
        foreach (var option in new[] { "Thin", "ExtraLight", "Light", "Normal", "Medium", "SemiBold", "Bold", "ExtraBold", "Black" }) weight.Items.Add(option);
        controls.Children.Add(weight);

        controls.Children.Add(new TextBlock { Text = "Paleta de cores — clique para escolher" });
        var palette = new ComboBox { Height = 32, Margin = new Thickness(0, 5, 0, 8) };
        controls.Children.Add(palette);
        foreach (var (name, hex) in Palette)
        {
            var itemRow = new StackPanel { Orientation = Orientation.Horizontal };
            itemRow.Children.Add(new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                Width = 20, Height = 20, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0)
            });
            itemRow.Children.Add(new TextBlock { Text = $"{name}   {hex}", VerticalAlignment = VerticalAlignment.Center });
            palette.Items.Add(new ComboBoxItem { Content = itemRow, Tag = hex });
        }

        controls.Children.Add(new TextBlock { Text = "Cor hexadecimal — edição manual e prévia ao vivo" });
        var colorRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 5, 0, 10) };
        var colorSwatch = new Border { Width = 42, Height = 32, BorderThickness = new Thickness(1), BorderBrush = Brushes.LightGray, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(colorSwatch, Dock.Right);
        colorRow.Children.Add(colorSwatch);
        var color = new TextBox { Height = 32, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) };
        colorRow.Children.Add(color);
        controls.Children.Add(colorRow);

        var sample = new TextBlock { Text = "Aa Bb 123  —  Exemplo de estilo", FontSize = 18, Margin = new Thickness(4, 12, 4, 12) };
        controls.Children.Add(sample);
        var feedback = new TextBlock { Foreground = Brushes.LightGreen, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 9) };
        controls.Children.Add(feedback);

        var close = new Button { Content = "Fechar", Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(4) };
        close.Click += (_, _) => dialog.Close();
        var apply = new Button { Content = "Aplicar e continuar", Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(4) };
        buttons.Children.Add(close);
        buttons.Children.Add(apply);

        void RefreshSample()
        {
            if (TryParseHexColor(color.Text, out var parsed))
            {
                colorSwatch.Background = new SolidColorBrush(parsed);
                colorSwatch.BorderBrush = Brushes.LightGray;
                sample.Foreground = new SolidColorBrush(parsed);
            }
            else
            {
                colorSwatch.Background = Brushes.Transparent;
                colorSwatch.BorderBrush = Brushes.Red;
            }
            if (double.TryParse(size.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) && amount is >= 6 and <= 128)
                sample.FontSize = Math.Min(amount, 52);
            if (!string.IsNullOrWhiteSpace(family.Text))
                sample.FontFamily = new FontFamily(family.Text);
            sample.FontWeight = ParseWeight(weight.SelectedItem?.ToString());
        }
        color.TextChanged += (_, _) => RefreshSample();
        size.SelectionChanged += (_, _) => dialog.Dispatcher.BeginInvoke((Action)RefreshSample);
        size.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new System.Windows.Controls.TextChangedEventHandler((_, _) => RefreshSample()));
        family.SelectionChanged += (_, _) => dialog.Dispatcher.BeginInvoke((Action)RefreshSample);
        weight.SelectionChanged += (_, _) => RefreshSample();
        palette.SelectionChanged += (_, _) =>
        {
            if (palette.SelectedItem is ComboBoxItem { Tag: string hex }) color.Text = hex;
        };

        void LoadScope()
        {
            var category = scope.SelectedIndex >= 2 ? TypographyTypes[scope.SelectedIndex - 2] : null;
            var values = CurrentTypography(category);
            if (scope.SelectedIndex == 1)
            {
                var selectionStart = EditorTextBox.SelectionStart;
                foreach (var span in _selectionStyles.Where(span => span.Start <= selectionStart && span.End > selectionStart))
                {
                    values.Family = span.Settings.Family ?? values.Family;
                    values.Size = span.Settings.Size ?? values.Size;
                    values.Weight = span.Settings.Weight ?? values.Weight;
                    values.Color = span.Settings.Color ?? values.Color;
                }
            }
            family.Text = values.Family ?? EditorTextBox.FontFamily.Source;
            size.Text = (values.Size ?? EditorTextBox.FontSize).ToString(CultureInfo.InvariantCulture);
            weight.SelectedItem = values.Weight?.ToString() ?? EditorTextBox.FontWeight.ToString();
            var selectedColor = values.Color ?? (EditorTextBox.Foreground as SolidColorBrush)?.Color ?? Colors.White;
            color.Text = $"#{selectedColor.R:X2}{selectedColor.G:X2}{selectedColor.B:X2}";
            feedback.Text = category == null ? "Valores atuais do editor." : $"{category} · {SelectedLanguage} · valores atuais, incluindo estilos herdados.";
            palette.SelectedItem = palette.Items.OfType<ComboBoxItem>().FirstOrDefault(item => string.Equals(item.Tag as string, color.Text, StringComparison.OrdinalIgnoreCase));
            RefreshSample();
        }
        family.IsEnabled = section is "all" or "family";
        size.IsEnabled = section is "all" or "size";
        weight.IsEnabled = section is "all" or "weight";
        color.IsEnabled = palette.IsEnabled = section is "all" or "color";
        scope.SelectionChanged += (_, _) => LoadScope();
        scope.SelectedIndex = EditorTextBox.SelectionLength > 0 ? 1 : 2;

        apply.Click += (_, _) =>
        {
            if (!double.TryParse(size.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) || amount is < 6 or > 128)
            {
                feedback.Text = "Tamanho inválido: use um número entre 6 e 128.";
                return;
            }
            if (!TryParseHexColor(color.Text, out var chosenColor))
            {
                feedback.Text = "Cor inválida. Digite #RRGGBB.";
                return;
            }
            var chosenFamily = Fonts.SystemFontFamilies.FirstOrDefault(f =>
                f.Source.Equals(family.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            if (chosenFamily == null)
            {
                feedback.Text = "Selecione uma fonte instalada no Windows.";
                return;
            }
            var settings = new TypographySettings
            {
                Family = section is "all" or "family" ? chosenFamily.Source : null,
                Size = section is "all" or "size" ? amount : null,
                Weight = section is "all" or "weight" ? ParseWeight(weight.SelectedItem?.ToString()) : null,
                Color = section is "all" or "color" ? chosenColor : null
            };

            if (scope.SelectedIndex == 0)
            {
                if (settings.Family != null) ChooseFont(settings.Family);
                if (settings.Size.HasValue) ChooseFontSize(settings.Size.Value);
                if (settings.Weight.HasValue) ChooseFontWeight(settings.Weight.Value);
                if (settings.Color.HasValue) ChooseFontColor(settings.Color.Value);
            }
            else if (scope.SelectedIndex == 1)
            {
                if (EditorTextBox.SelectionLength == 0)
                {
                    feedback.Text = "Selecione um trecho antes de aplicar o estilo.";
                    return;
                }
                _selectionStyles.Add(new SelectionStyle(EditorTextBox.SelectionStart,
                    EditorTextBox.SelectionStart + EditorTextBox.SelectionLength, settings));
            }
            else
            {
                var kind = TypographyTypes[scope.SelectedIndex - 2];
                if (!_tokenStyles.TryGetValue(kind, out var existing)) existing = new TypographySettings();
                if (settings.Family != null) existing.Family = settings.Family;
                if (settings.Size.HasValue) existing.Size = settings.Size;
                if (settings.Weight.HasValue) existing.Weight = settings.Weight;
                if (settings.Color.HasValue) existing.Color = settings.Color;
                _tokenStyles[kind] = existing;
                if (!SaveTypographyPreferences()) { feedback.Text = "Falha ao salvar as preferências."; return; }
            }

            EnsureTypographyTransformerLast();
            feedback.Text = scope.SelectedIndex >= 2
                ? $"Salvo: {TypographyTypes[scope.SelectedIndex - 2]} — selecione outra categoria para continuar."
                : "Alteração aplicada. A janela permanecerá aberta.";
        };
        dialog.Show();
    }

    private sealed class TokenTypographyTransformer(ConsoleWindow editor) : DocumentColorizingTransformer
    {
        private static readonly Regex CodeTokens = new(
            @"(?<Comentários>//[^\r\n]*|/\*.*?\*/)|(?<Strings>""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*`)|(?<Números>\b\d+(?:\.\d+)?\b)|(?<PalavrasChave>\b(?:public|private|protected|internal|class|interface|struct|record|return|new|using|namespace|const|static|async|await|void|if|else|switch|case|default|for|foreach|while|break|continue|var|let|function|import|export|from|extends|implements|readonly|true|false|null|undefined|try|catch|finally|throw|this|typeof)\b)|(?<Tipos>\b[A-Z][A-Za-z_0-9]*\b)|(?<Operadores>[=+*/%!?&|<>-]+)", RegexOptions.Compiled);
        private static readonly Regex MemberTokens = new(@"\b[a-zA-Z_][\w]*(?=\s*\()|(?<=\.)[a-zA-Z_][\w]*", RegexOptions.Compiled);

        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.Length == 0) return;
            if (editor._integradorTipografia is not null)
            {
                ApplySelectionStyles(line);
                return;
            }
            var text = CurrentContext.Document.GetText(line);
            var language = editor.SelectedLanguage;
            var usesLegacyCodeTokens = language is "CS" or "C#" or ".cs" or "C#LogTOJSON";
            var analysis = editor.ClassificacaoTipograficaAtual;
            var classified = analysis?.ObterTrechosNoIntervalo(line.Offset, line.EndOffset) ?? [];
            if (editor._tokenStyles.TryGetValue("Texto comum", out var plain))
                ApplyRange(line.Offset, line.EndOffset, plain);
            if (usesLegacyCodeTokens)
            {
                foreach (Match match in CodeTokens.Matches(text))
                {
                    var category = match.Groups["Comentários"].Success ? "Comentários" :
                        match.Groups["Strings"].Success ? "Strings" :
                        match.Groups["Números"].Success ? "Números" :
                        match.Groups["PalavrasChave"].Success ? "Palavras-chave" :
                        match.Groups["Tipos"].Success ? "Tipos e classes" : "Operadores";
                    if (editor._tokenStyles.TryGetValue(category, out var custom))
                        ApplyRange(line.Offset + match.Index, line.Offset + match.Index + match.Length, custom);
                }
                if (editor._tokenStyles.TryGetValue("Propriedades e métodos", out var members))
                    foreach (Match match in MemberTokens.Matches(text))
                        ApplyRange(line.Offset + match.Index, line.Offset + match.Index + match.Length, members);
            }
            else
            {
                foreach (var trecho in classified)
                {
                    if (editor._tokenStyles.TryGetValue(trecho.CategoriaId.Valor, out var custom)
                        && trecho.Intervalo.Recortar(line.Offset, line.EndOffset) is { } intervalo)
                        ApplyRange(intervalo.Inicio, intervalo.Fim, custom);
                }
            }
            var hasCurrentAnalysis = analysis?.Linguagem == language
                && CurrentContext.Document.TextLength <= OpcoesCoordenadorTipografia.Padrao.LimiteCaracteres;
            ApplyManualTypographyRules(line, text, language, hasCurrentAnalysis, classified);
            ApplySelectionStyles(line);
        }

        private void ApplySelectionStyles(DocumentLine line)
        {
            foreach (var span in editor._selectionStyles)
            {
                var start = Math.Max(line.Offset, span.Start);
                var end = Math.Min(line.EndOffset, span.End);
                if (start < end) ApplyRange(start, end, span.Settings);
            }
        }

        private void ApplyManualTypographyRules(DocumentLine line, string text, string language,
            bool hasCurrentAnalysis, IReadOnlyList<TrechoClassificado> classified)
        {
            var hasSpecializedRegions = CatalogoClassificadoresTipografia.SemRoslyn.Any(classifier =>
                classifier.IdentificaRegioesSintaticas && classifier.SuportaLinguagem(language));
            var activeRules = ManualTypographyRules
                .Where(rule => rule.Languages.Contains(language, StringComparer.OrdinalIgnoreCase))
                .Where(rule => editor._tokenStyles.ContainsKey(rule.Category))
                .Where(rule => !hasSpecializedRegions || hasCurrentAnalysis || rule.Region == TypographyRegion.Any)
                .OrderBy(rule => rule.Priority)
                .ToArray();

            if (activeRules.Length == 0)
                return;

            var regions = hasSpecializedRegions
                ? classified.Where(token => token.CategoriaId.Valor is "Strings" or "Comentários")
                    .Select(token => (
                        Start: token.Intervalo.Inicio - line.Offset,
                        End: token.Intervalo.Fim - line.Offset,
                        IsComment: token.CategoriaId.Valor == "Comentários",
                        IsString: token.CategoriaId.Valor == "Strings"
                    ))
                    .ToArray()
                : CodeTokens.Matches(text)
                .Cast<Match>()
                .Where(token => token.Groups["Comentários"].Success || token.Groups["Strings"].Success)
                .Select(token => (
                    Start: token.Index,
                    End: token.Index + token.Length,
                    IsComment: token.Groups["Comentários"].Success,
                    IsString: token.Groups["Strings"].Success
                ))
                .ToArray();

            foreach (var rule in activeRules)
            {
                var settings = editor._tokenStyles[rule.Category];

                try
                {
                    foreach (Match match in rule.Expression.Matches(text))
                    {
                        var start = match.Index;
                        var end = match.Index + match.Length;

                        if (rule.CaptureGroup != null)
                        {
                            var group = match.Groups[rule.CaptureGroup];
                            if (!group.Success)
                                continue;

                            start = group.Index;
                            end = group.Index + group.Length;
                        }

                        if (start >= end)
                            continue;

                        var allowed = rule.Region switch
                        {
                            TypographyRegion.Any => true,
                            TypographyRegion.Comment => regions.Any(region =>
                                region.IsComment && start >= region.Start && end <= region.End),
                            TypographyRegion.String => regions.Any(region =>
                                region.IsString && start >= region.Start && end <= region.End),
                            TypographyRegion.Code => !regions.Any(region =>
                                start < region.End && end > region.Start),
                            _ => false
                        };

                        if (allowed)
                            ApplyRange(line.Offset + start, line.Offset + end, settings);
                    }
                }
                catch (RegexMatchTimeoutException exception)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[TypographyRule] {rule.Category}: {exception.Message}");
                }
            }
        }

        private void ApplyRange(int start, int end, TypographySettings settings)
        {
            if (start >= end) return;
            SolidColorBrush? brush = null;
            if (settings.Color.HasValue)
            {
                brush = new SolidColorBrush(settings.Color.Value);
                brush.Freeze();
            }
            ChangeLinePart(start, end, element =>
            {
                if (brush != null) element.TextRunProperties.SetForegroundBrush(brush);
                if (settings.Size.HasValue)
                {
                    element.TextRunProperties.SetFontRenderingEmSize(settings.Size.Value);
                }
                if (settings.Family != null || settings.Weight.HasValue)
                {
                    var typeface = element.TextRunProperties.Typeface;
                    element.TextRunProperties.SetTypeface(new Typeface(
                        settings.Family == null ? typeface.FontFamily : new FontFamily(settings.Family),
                        typeface.Style, settings.Weight ?? typeface.Weight, typeface.Stretch));
                }
            });
        }
    }
}

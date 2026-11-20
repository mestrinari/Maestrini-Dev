using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private Window? _categoryColorsDialog;

    internal void OpenCategoryColorsDialog()
    {
        if (_categoryColorsDialog is { IsLoaded: true })
        {
            _categoryColorsDialog.Activate();
            return;
        }

        if (_typographyDialog is { IsLoaded: true })
            _typographyDialog.Close();

        static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

        var windowHeight = Math.Min(780, Math.Max(440, SystemParameters.WorkArea.Height - 20));
        var dialog = new Window
        {
            Title = "Cores por categoria — Maestrini Dev",
            Owner = this,
            Width = 560,
            Height = windowHeight,
            MinWidth = 480,
            MinHeight = Math.Min(440, windowHeight),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.ToolWindow,
            ResizeMode = ResizeMode.CanResize,
            Background = new SolidColorBrush(Color.FromRgb(18, 30, 45)),
            Foreground = Brushes.White,
            ShowInTaskbar = false
        };

        _categoryColorsDialog = dialog;
        dialog.Closed += (_, _) => _categoryColorsDialog = null;

        var root = new DockPanel { Margin = new Thickness(18) };
        dialog.Content = root;

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var feedback = new TextBlock
        {
            Foreground = Brushes.OrangeRed,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(feedback);

        var cancelButton = new Button
        {
            Content = "Cancelar",
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(0, 0, 8, 0),
            MinWidth = 90
        };
        cancelButton.Click += (_, _) => dialog.Close();
        buttons.Children.Add(cancelButton);

        var saveButton = new Button
        {
            Content = "Salvar cores",
            Padding = new Thickness(14, 7, 14, 7),
            MinWidth = 110,
            IsDefault = true
        };
        buttons.Children.Add(saveButton);

        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);

        heading.Children.Add(new TextBlock
        {
            Text = "Cores por categoria",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White
        });
        heading.Children.Add(new TextBlock
        {
            Text = "Edite o hexadecimal ou clique na amostra para abrir a paleta.",
            Foreground = new SolidColorBrush(Color.FromRgb(170, 183, 200)),
            Margin = new Thickness(0, 5, 0, 14),
            TextWrapping = TextWrapping.Wrap
        });

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(162) });

        var typeHeader = new TextBlock
        {
            Text = "TIPO",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.LightGray
        };
        header.Children.Add(typeHeader);

        var colorHeader = new TextBlock
        {
            Text = "COR",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.LightGray
        };
        Grid.SetColumn(colorHeader, 1);
        header.Children.Add(colorHeader);
        heading.Children.Add(header);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        root.Children.Add(scroll);

        var list = new StackPanel();
        scroll.Content = list;

        var colorEditors = new Dictionary<string, (TextBox Input, Color Original)>(StringComparer.OrdinalIgnoreCase);

        void ValidateInputs()
        {
            var invalid = colorEditors.FirstOrDefault(entry =>
                !TryParseHexColor(entry.Value.Input.Text, out _));

            saveButton.IsEnabled = invalid.Key == null;
            feedback.Text = invalid.Key == null
                ? string.Empty
                : $"Cor inválida em '{invalid.Key}'. Use #RRGGBB.";
        }

        foreach (var category in TypographyTypes)
        {
            var effectiveColor = CurrentTypography(category).Color ?? Colors.White;

            if (category == "Marcadores TODO" &&
                (!_tokenStyles.TryGetValue(category, out var existingTodo) || !existingTodo.Color.HasValue))
            {
                effectiveColor = CurrentTypography("Comentários").Color ?? effectiveColor;
            }

            var rowBorder = new Border
            {
                Padding = new Thickness(0, 2, 0, 2),
                BorderBrush = new SolidColorBrush(Color.FromRgb(42, 56, 70)),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            list.Children.Add(rowBorder);

            var row = new Grid { MinHeight = 29 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(162) });
            rowBorder.Child = row;

            var name = new TextBlock
            {
                Text = category,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.White,
                FontSize = 13
            };
            row.Children.Add(name);

            var colorControls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(colorControls, 1);
            row.Children.Add(colorControls);

            var swatch = new Button
            {
                Width = 38,
                Height = 26,
                Margin = new Thickness(0, 0, 10, 0),
                Background = new SolidColorBrush(effectiveColor),
                BorderBrush = Brushes.LightGray,
                BorderThickness = new Thickness(1),
                ToolTip = $"Escolher a cor de {category}"
            };
            colorControls.Children.Add(swatch);

            var input = new TextBox
            {
                Text = ToHex(effectiveColor),
                Width = 105,
                Height = 26,
                MaxLength = 7,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                FontSize = 13,
                Background = new SolidColorBrush(Color.FromRgb(26, 40, 55)),
                Foreground = Brushes.White,
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
                ToolTip = "Cor hexadecimal no formato #RRGGBB"
            };
            colorControls.Children.Add(input);

            colorEditors.Add(category, (input, effectiveColor));

            var menu = new ContextMenu();
            foreach (var (colorName, hex) in Palette)
            {
                var menuItem = new MenuItem
                {
                    Header = $"{colorName}  {hex}",
                    Icon = new Border
                    {
                        Width = 16,
                        Height = 16,
                        Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                        BorderBrush = Brushes.Gray,
                        BorderThickness = new Thickness(1)
                    }
                };

                menuItem.Click += (_, _) => input.Text = hex;
                menu.Items.Add(menuItem);
            }

            swatch.ContextMenu = menu;
            swatch.Click += (_, _) =>
            {
                menu.PlacementTarget = swatch;
                menu.IsOpen = true;
            };

            input.TextChanged += (_, _) =>
            {
                if (TryParseHexColor(input.Text, out var parsedColor))
                {
                    swatch.Background = new SolidColorBrush(parsedColor);
                    input.BorderBrush = Brushes.Gray;
                }
                else
                {
                    swatch.Background = Brushes.Transparent;
                    input.BorderBrush = Brushes.IndianRed;
                }

                ValidateInputs();
            };
        }

        saveButton.Click += (_, _) =>
        {
            ValidateInputs();
            if (!saveButton.IsEnabled)
                return;

            var backup = _tokenStyles.ToDictionary(
                entry => entry.Key,
                entry => entry.Value.Copy(),
                StringComparer.OrdinalIgnoreCase);

            var changed = 0;
            foreach (var (category, editor) in colorEditors)
            {
                if (!TryParseHexColor(editor.Input.Text, out var chosenColor))
                    return;

                if (chosenColor == editor.Original)
                    continue;

                if (!_tokenStyles.TryGetValue(category, out var settings))
                    settings = new TypographySettings();

                settings.Color = chosenColor;
                _tokenStyles[category] = settings;
                changed++;
            }

            if (changed > 0)
            {
                if (!SaveTypographyPreferences())
                {
                    _tokenStyles.Clear();
                    foreach (var entry in backup)
                        _tokenStyles[entry.Key] = entry.Value;
                    return;
                }

                EnsureTypographyTransformerLast();
            }

            dialog.Close();
        };

        dialog.Show();
    }
}

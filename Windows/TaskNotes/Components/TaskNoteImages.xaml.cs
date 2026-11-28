
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MaestriniDev.Models;
using MaestriniDev.Services;
using MaestriniDev.Windows;
using Microsoft.Win32;

namespace MaestriniDev.Windows.TaskNotes.Components;

public partial class TaskNoteImages : UserControl
{
    private TaskNoteSession? _session;
    private IReadOnlyList<TaskNoteImageLink>? _renderedImages;
    private DispatcherOperation? _projectRefresh;

    public Func<Guid?>? FocusedStepIdProvider { get; set; }

    public TaskNoteImages()
    {
        InitializeComponent();
    }

    public void BindSession(TaskNoteSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (ReferenceEquals(_session, session))
        {
            RefreshFromSession();
            return;
        }

        UnbindSession();
        _session = session;
        _session.Changed += OnSessionChanged;
        ImageFiles.ProjectSaved += OnImageProjectSaved;

        RefreshFromSession();
    }

    public void UnbindSession()
    {
        if (_session != null)
        {
            _session.Changed -= OnSessionChanged;
            ImageFiles.ProjectSaved -= OnImageProjectSaved;
            _session = null;
        }

        _projectRefresh?.Abort();
        _projectRefresh = null;
        _renderedImages = null;
        ImagesHostPanel.Children.Clear();
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => RefreshImages(force: false));
            return;
        }

        RefreshImages(force: false);
    }

    private void OnImageProjectSaved(string path)
    {
        if (Dispatcher.HasShutdownStarted)
            return;

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnImageProjectSaved(path));
            return;
        }

        if (_session == null || _projectRefresh != null ||
            !_session.Document.Images.Any(image => PathsMatch(image.FilePath, path)))
        {
            return;
        }

        _projectRefresh = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _projectRefresh = null;
            RefreshImages(force: true);
        });
    }

    private static bool PathsMatch(string linkedPath, string savedPath)
    {
        try
        {
            return string.Equals(Path.GetFullPath(linkedPath), savedPath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    public void RefreshFromSession() => RefreshImages(force: true);

    private void RefreshImages(bool force)
    {
        if (_session == null)
            return;

        var images = _session.Document.Images;
        if (!force && _renderedImages != null && _renderedImages.SequenceEqual(images))
            return;

        _projectRefresh?.Abort();
        _projectRefresh = null;
        _renderedImages = images;

        ImagesCountText.Text = images.Count == 1
            ? "1 imagem"
            : $"{images.Count} imagens";

        EmptyImagesText.Visibility = images.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        ImagesHostPanel.Children.Clear();

        foreach (var link in images)
        {
            ImagesHostPanel.Children.Add(CreateImageCard(link));
        }
    }

    private Border CreateImageCard(TaskNoteImageLink link)
    {
        var grid = new Grid();

        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(240)
        });

        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1, GridUnitType.Star)
        });

        // Preview da imagem
        var thumbBorder = new Border
        {
            Width = 230,
            Height = 150,
            CornerRadius = new CornerRadius(8),

            Background = new SolidColorBrush(
                Color.FromRgb(11, 17, 32)),

            BorderBrush = new SolidColorBrush(
                Color.FromRgb(42, 56, 84)),

            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 12, 0),
            ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };

        var thumbBitmap = TaskNoteImageBridge.RenderThumbnail(
            link, 460, 300);

        if (thumbBitmap != null)
        {
            thumbBorder.Child = new Image
            {
                Source = thumbBitmap,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
        }
        else
        {
            thumbBorder.Child = new TextBlock
            {
                Text = "🖼",
                FontSize = 44,

                Foreground = new SolidColorBrush(
                    Color.FromRgb(100, 116, 139)),

                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        Grid.SetColumn(thumbBorder, 0);

        // Informações e botões
        var rightStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 4)
        };

        var titleText = new TextBlock
        {
            Text = link.Title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,

            Foreground = new SolidColorBrush(
                Color.FromRgb(241, 245, 249)),

            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 5)
        };

        var metaText = new TextBlock
        {
            Text = $"{link.Width} × {link.Height} px · " +
                   $"{link.LayerCount} camada(s) · " +
                   $"{link.UpdatedAt.ToLocalTime():dd/MM HH:mm}",

            FontSize = 11,

            Foreground = new SolidColorBrush(
                Color.FromRgb(148, 163, 184)),

            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 10),
            ToolTip = link.FilePath
        };

        // Ações
        var actions = new WrapPanel
        {
            Orientation = Orientation.Horizontal
        };

        var openEditorBtn = CreateCardButton(
            "🖼 Editor",
            "Abrir no Editor de Imagem completo",
            false);

        var openCanvasBtn = CreateCardButton(
            "◫ Canvas",
            "Abrir no Canvas Flutuante",
            false);

        var captureBtn = CreateCardButton(
            "📸 Capturar",
            "Capturar tela no Canvas Flutuante vinculado",
            false);

        var removeBtn = CreateCardButton(
            "✕",
            "Desvincular imagem da tarefa (o arquivo .maimage é preservado no disco)",
            true);

        openEditorBtn.Click += (_, _) =>
            OpenImageInEditor(link.Id);

        openCanvasBtn.Click += (_, _) =>
            OpenImageInCanvas(link.Id);

        captureBtn.Click += async (_, _) =>
            await CaptureIntoImageAsync(link.Id);

        removeBtn.Click += (_, _) =>
            _session?.RemoveImageLink(link.Id, this);

        actions.Children.Add(openEditorBtn);
        actions.Children.Add(openCanvasBtn);
        actions.Children.Add(captureBtn);
        actions.Children.Add(removeBtn);

        rightStack.Children.Add(titleText);
        rightStack.Children.Add(metaText);
        rightStack.Children.Add(actions);

        Grid.SetColumn(rightStack, 1);

        grid.Children.Add(thumbBorder);
        grid.Children.Add(rightStack);

        return new Border
        {
            CornerRadius = new CornerRadius(9),

            Background = new SolidColorBrush(
                Color.FromRgb(21, 31, 52)),

            BorderBrush = new SolidColorBrush(
                Color.FromRgb(42, 56, 84)),

            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 8),
            Child = grid
        };
    }

    private static Button CreateCardButton(
        string content,
        string tooltip,
        bool isDanger)
    {
        return new Button
        {
            Content = content,
            ToolTip = tooltip,

            Height = 30,
            MinWidth = 34,

            Margin = new Thickness(0, 0, 7, 3),
            Padding = new Thickness(10, 2, 10, 2),

            FontSize = 11,
            FontWeight = FontWeights.SemiBold,

            Cursor = Cursors.Hand,

            Foreground = isDanger
                ? new SolidColorBrush(Color.FromRgb(253, 164, 175))
                : new SolidColorBrush(Color.FromRgb(226, 232, 240)),

            Background = isDanger
                ? new SolidColorBrush(Color.FromRgb(58, 22, 36))
                : new SolidColorBrush(Color.FromRgb(26, 39, 64)),

            BorderBrush = isDanger
                ? new SolidColorBrush(Color.FromRgb(136, 19, 55))
                : new SolidColorBrush(Color.FromRgb(51, 65, 85)),

            BorderThickness = new Thickness(1)
        };
    }

    private void OpenImageInEditor(Guid? imageId)
    {
        if (_session == null)
            return;

        try
        {
            TaskNoteImageBridge.OpenInImageEditor(
                _session,
                imageId,
                focusedStepId: FocusedStepIdProvider?.Invoke());
        }
        catch (Exception error)
        {
            ShowError("abrir a imagem no Editor de Imagem", error);
        }
    }

    private void OpenImageInCanvas(Guid? imageId)
    {
        if (_session == null)
            return;

        try
        {
            TaskNoteImageBridge.OpenInFloatingCanvas(
                _session,
                imageId,
                focusedStepId: FocusedStepIdProvider?.Invoke());
        }
        catch (Exception error)
        {
            ShowError("abrir a imagem no Canvas Flutuante", error);
        }
    }

    private async Task CaptureIntoImageAsync(Guid imageId)
    {
        if (_session == null)
            return;

        try
        {
            var canvas = TaskNoteImageBridge.OpenInFloatingCanvas(
                _session,
                imageId,
                focusedStepId: FocusedStepIdProvider?.Invoke());

            await canvas.TriggerCapture();
        }
        catch (Exception error)
        {
            ShowError(
                "capturar tela para a imagem vinculada",
                error);
        }
    }

    public void LinkExistingImageDialog()
    {
        if (_session == null)
            return;

        var dialog = new OpenFileDialog
        {
            Title = "Vincular Projeto de Imagem (.maimage)",

            Filter =
                "Projeto de Imagem (*.maimage)|*.maimage|" +
                "Todos os arquivos (*.*)|*.*",

            DefaultExt = TaskNoteImageBridge.ImageProjectExtension
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;

        try
        {
            TaskNoteImageBridge.LinkExistingImageFile(
                _session,
                dialog.FileName);
        }
        catch (Exception error)
        {
            ShowError("vincular o arquivo .maimage", error);
        }
    }

    private void NewImageEditorButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        OpenImageInEditor(null);
    }

    private void NewFloatingCanvasButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        OpenImageInCanvas(null);
    }

    private void LinkExistingImageButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        LinkExistingImageDialog();
    }

    private void ShowError(string action, Exception error)
    {
        var owner = Window.GetWindow(this);

        MessageBox.Show(
            owner,
            $"Não foi possível {action}.\n{error.Message}",
            "Imagens da Tarefa",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}

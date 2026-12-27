using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Maestrini_Dev;
using MaestriniDev.Apresentacao.Modulos.Olho;
using MaestriniDev.Models;
using MaestriniDev.Windows.MusicStudio;
using MaestriniDev.Windows.VoiceStudio;
using MaestriniDev.Services;
using MaestriniDev.Windows.TaskNotes;

namespace MaestriniDev.Windows;

public partial class PetWindow : Window
{

    private const int SheetColumns = 8;
    private const int SheetRows = 11;
    private const double BaseWidth = 192.0;
    private const double BaseHeight = 208.0;
    private const int TransformationFrameCount = 8;
    private const int TransformationPulseCount = 6;
    private static readonly TimeSpan HoldThreshold = TimeSpan.FromMilliseconds(380);
    private static readonly TimeSpan TransformationFrameDuration = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan TransformationPulseDuration = TimeSpan.FromMilliseconds(60);

    private enum PetState
    {
        Idle,
        WalkRight,
        WalkLeft,
        Wave,
        Jump,
        Grumpy,
        Wait,
        Review,
        Glasses
    }

    private sealed record AnimationDef(int Row, int FrameCount, int Fps, bool Loop);

    private static readonly Dictionary<PetState, AnimationDef> Animations = new()
    {
        [PetState.Idle] = new(0, 7, 7, true),
        [PetState.WalkRight] = new(1, 8, 10, true),
        [PetState.WalkLeft] = new(2, 8, 10, true),
        [PetState.Wave] = new(3, 4, 8, false),
        [PetState.Jump] = new(4, 5, 10, false),
        [PetState.Grumpy] = new(5, 8, 8, false),
        [PetState.Wait] = new(6, 6, 7, false),
        [PetState.Review] = new(7, 6, 7, false),
        [PetState.Glasses] = new(8, 6, 8, false)
    };

    private readonly Random _random = new();
    private readonly IReadOnlyList<PetDefinition> _pets;
    private readonly PetPreferences _preferences;
    private PetDefinition? _currentPet;

    private readonly Dictionary<int, BitmapSource[]> _framesByRow = new();
    private readonly DispatcherTimer _animTimer = new();
    private readonly DispatcherTimer _behaviorTimer = new();
    private readonly DispatcherTimer _holdTimer = new() { Interval = HoldThreshold };
    private readonly DispatcherTimer _singleClickReactionTimer = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private readonly PetDoubleClickTracker _doubleClickTracker = new();

    private PetState _state = PetState.Idle;
    private int _frameIndex;
    private double _walkSpeedPxPerTick = 4.5;
    private int _walkTicksRemaining;
    private bool _didDrag;
    private bool _speaking;
    private bool _capturingRegion;
    private Point? _bellyPress;
    private Point? _dragPress;
    private bool _suppressNextLeftButtonUp;
    private PetVoiceWindow? _heldVoice;
    private BitmapImage[]? _transformationFrames;
    private int _transformationIndex = -1;
    private int _transformationPulse;

    private MenuItem? _pinTopmostItem;
    private MenuItem? _lockPositionItem;
    private MenuItem? _walkItem;
    private readonly Dictionary<string, MenuItem> _petMenuItems = new();

    public PetWindow()
    {
        InitializeComponent();

        _pets = PetCatalogService.DiscoverPets();
        _preferences = PetCatalogService.LoadPreferences();

        ApplyPreferences();
        BuildContextMenu();
        SelectInitialPet();

        _animTimer.Tick += OnAnimationTick;
        _behaviorTimer.Tick += OnBehaviorTick;
        _holdTimer.Tick += AdvanceHeldRecording;
        _singleClickReactionTimer.Tick += OnSingleClickReactionTick;
        _behaviorTimer.Interval = TimeSpan.FromSeconds(5);

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PositionWindowOnLoad();
        SetState(PetState.Wave);
        _animTimer.Start();
        _behaviorTimer.Start();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _singleClickReactionTimer.Stop();
        _doubleClickTracker.Reset();
        _dragPress = null;
        var voice = ClearBellyPress();
        if (voice is { IsVisible: false })
            _ = voice.RequestCloseAsync();
        else if (voice?.IsRecording == true)
            _ = voice.FinishRecordingAsync();
        _animTimer.Stop();
        _behaviorTimer.Stop();
        _preferences.Left = Left;
        _preferences.Top = Top;
        PetCatalogService.SavePreferences(_preferences);
    }

    private void ApplyPreferences()
    {
        Topmost = _preferences.Topmost;
        Opacity = _preferences.Opacity;
        Width = Math.Round(BaseWidth * _preferences.Scale);
        Height = Math.Round(BaseHeight * _preferences.Scale);
        UpdateCursor();
    }

    private void PositionWindowOnLoad()
    {
        var workArea = SystemParameters.WorkArea;
        if (_preferences.Left.HasValue && _preferences.Top.HasValue)
        {
            Left = Math.Clamp(_preferences.Left.Value, workArea.Left, Math.Max(workArea.Left, workArea.Right - Width));
            Top = Math.Clamp(_preferences.Top.Value, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - Height));
        }
        else
        {
            MoveToBottomRight();
        }
    }

    private void MoveToBottomRight()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 28;
        Top = workArea.Bottom - Height - 12;
    }

    private void CenterOnScreen()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = workArea.Top + (workArea.Height - Height) / 2;
    }

    private void SelectInitialPet()
    {
        if (_pets.Count == 0)
            return;

        PetDefinition chosen;
        if (!string.IsNullOrWhiteSpace(_preferences.SelectedPetId))
        {
            chosen = _pets.FirstOrDefault(p => p.Id.Equals(_preferences.SelectedPetId, StringComparison.OrdinalIgnoreCase))
                     ?? _pets[_random.Next(_pets.Count)];
        }
        else
        {
            chosen = _pets[_random.Next(_pets.Count)];
        }

        LoadPet(chosen, savePreference: false);
    }

    private static BitmapSource LoadTransparentSpritesheet(string path)
    {
        var uri = new Uri(path, UriKind.Absolute);
        var decoder = BitmapDecoder.Create(
            uri,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];

        if (frame.Format == PixelFormats.Bgra32 || frame.Format == PixelFormats.Pbgra32)
        {
            frame.Freeze();
            return frame;
        }

        if (frame.Format == PixelFormats.Default)
        {
            // O decodificador WIC WebP do Windows expõe WebP com transparência como 32bpp RGBA (Format = Default).
            // Convertemos RGBA -> BGRA preservando integralmente o canal alpha.
            var width = frame.PixelWidth;
            var height = frame.PixelHeight;
            var stride = width * 4;
            var pixels = new byte[stride * height];
            frame.CopyPixels(pixels, stride, 0);

            for (var i = 0; i < pixels.Length; i += 4)
            {
                (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            }

            var bgra = BitmapSource.Create(
                width,
                height,
                frame.DpiX > 0 ? frame.DpiX : 96,
                frame.DpiY > 0 ? frame.DpiY : 96,
                PixelFormats.Bgra32,
                null,
                pixels,
                stride);
            bgra.Freeze();
            return bgra;
        }

        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        converted.Freeze();
        return converted;
    }

    private void LoadPet(PetDefinition pet, bool savePreference = true)
    {
        try
        {
            var bitmap = LoadTransparentSpritesheet(pet.SpritesheetFullPath);

            var cellWidth = bitmap.PixelWidth / SheetColumns;
            var cellHeight = bitmap.PixelHeight / SheetRows;

            _framesByRow.Clear();
            foreach (var anim in Animations.Values)
            {
                if (_framesByRow.ContainsKey(anim.Row))
                    continue;

                var frames = new BitmapSource[anim.FrameCount];
                for (var col = 0; col < anim.FrameCount; col++)
                {
                    var rect = new Int32Rect(col * cellWidth, anim.Row * cellHeight, cellWidth, cellHeight);
                    var cropped = new CroppedBitmap(bitmap, rect);
                    cropped.Freeze();
                    frames[col] = cropped;
                }
                _framesByRow[anim.Row] = frames;
            }

            _currentPet = pet;
            Title = $"{pet.DisplayName} — Maestrini Dev";
            PetImage.ToolTip = $"{pet.DisplayName}\nClique direito: menu\nDuplo clique: Cabeça = Cubo de Voz · Mão dir. = Texto · Mão esq. = Imagem\nPerna dir. = Tarefas · Perna esq. = HTTP · Tronco = Print";

            foreach (var (id, item) in _petMenuItems)
                item.IsChecked = id.Equals(pet.Id, StringComparison.OrdinalIgnoreCase);

            if (savePreference)
            {
                _preferences.SelectedPetId = pet.Id;
                PetCatalogService.SavePreferences(_preferences);
            }

            SetState(PetState.Wave);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Não foi possível carregar o pet {pet.DisplayName}: {ex.Message}", "Maestrini Dev — Pet");
        }
    }

    private void SetState(PetState nextState)
    {
        if (_speaking)
            return;

        _state = nextState;
        _frameIndex = 0;

        var def = Animations[nextState];
        _animTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, 1000.0 / def.Fps));
        RenderCurrentFrame();
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        if (_speaking || _framesByRow.Count == 0)
            return;

        var def = Animations[_state];

        if (_state is PetState.WalkLeft or PetState.WalkRight)
        {
            if (_preferences.PositionLocked || !_preferences.AutonomousWalk)
            {
                SetState(PetState.Idle);
                return;
            }

            var workArea = SystemParameters.WorkArea;
            var step = _state == PetState.WalkRight ? _walkSpeedPxPerTick : -_walkSpeedPxPerTick;
            var nextLeft = Left + step;

            if (nextLeft < workArea.Left + 8)
            {
                Left = workArea.Left + 8;
                _state = PetState.WalkRight;
            }
            else if (nextLeft > workArea.Right - Width - 8)
            {
                Left = workArea.Right - Width - 8;
                _state = PetState.WalkLeft;
            }
            else
            {
                Left = nextLeft;
            }

            _walkTicksRemaining--;
            if (_walkTicksRemaining <= 0)
            {
                SetState(PetState.Idle);
                return;
            }
        }

        _frameIndex++;
        if (_frameIndex >= def.FrameCount)
        {
            if (def.Loop)
            {
                _frameIndex = 0;
            }
            else
            {
                SetState(PetState.Idle);
                return;
            }
        }

        RenderCurrentFrame();
    }

    internal void BeginSpeechAnimation()
    {
        SetState(PetState.Idle);
        _speaking = true;
    }

    internal void SetSpeechLevel(double level)
    {
        if (!_speaking)
            return;

        var target = 1 + Math.Clamp(level, 0, 1) * 0.085;
        SpeechScale.ScaleY += (target - SpeechScale.ScaleY) * 0.65;
        SpeechScale.ScaleX = 1 - (SpeechScale.ScaleY - 1) * 0.35;
    }

    internal void EndSpeechAnimation()
    {
        _speaking = false;
        SpeechScale.ScaleX = 1;
        SpeechScale.ScaleY = 1;
        SetState(PetState.Idle);
    }

    private void RenderCurrentFrame()
    {
        var def = Animations[_state];
        if (!_framesByRow.TryGetValue(def.Row, out var frames) || frames.Length == 0)
            return;

        var idx = Math.Clamp(_frameIndex, 0, frames.Length - 1);
        PetImage.Source = frames[idx];
    }

    private void OnBehaviorTick(object? sender, EventArgs e)
    {
        _behaviorTimer.Interval = TimeSpan.FromSeconds(_random.Next(4, 10));

        if (_speaking || _bellyPress is not null || _dragPress is not null || _capturingRegion || _state != PetState.Idle)
            return;

        var roll = _random.Next(100);
        if (!_preferences.PositionLocked && _preferences.AutonomousWalk && roll < 38)
        {
            _walkTicksRemaining = _random.Next(22, 55);
            SetState(_random.Next(2) == 0 ? PetState.WalkLeft : PetState.WalkRight);
        }
        else if (roll < 10)
        {
            SetState(PetState.Wait);
        }
        else if (roll < 70)
        {
            SetState(PetState.Review);
        }
        else if (roll < 84)
        {
            SetState(PetState.Glasses);
        }
        else if (roll < 93)
        {
            SetState(PetState.Wave);
        }
        else
        {
            SetState(PetState.Jump);
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    private static TimeSpan ResolveDoubleClickWindow() =>
        TimeSpan.FromMilliseconds(Math.Clamp((int)GetDoubleClickTime(), 400, 650));

    private void PetImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _singleClickReactionTimer.Stop();
        var point = e.GetPosition(PetImage);
        var width = PetImage.ActualWidth;
        var height = PetImage.ActualHeight;
        var zone = PetBodyHitTest.ResolveZone(point.X, point.Y, width, height);

        if (_doubleClickTracker.RegisterClick(DateTime.UtcNow, point.X, point.Y, zone, e.ClickCount, ResolveDoubleClickWindow()))
        {
            _suppressNextLeftButtonUp = true;
            _dragPress = null;
            ClearBellyPress();
            ExecuteDoubleClickZone(zone);
            e.Handled = true;
            return;
        }

        _suppressNextLeftButtonUp = false;
        _didDrag = false;
        if (_state is PetState.WalkLeft or PetState.WalkRight)
            SetState(PetState.Idle);

        var belly = new Point(width * 0.5, height * 0.58);
        if ((point - belly).Length <= Math.Min(width, height) * 0.17 && PetImage.CaptureMouse())
        {
            _bellyPress = point;
            _dragPress = null;
            _holdTimer.Interval = HoldThreshold;
            _holdTimer.Start();
            e.Handled = true;
            return;
        }

        if (!_preferences.PositionLocked && PetImage.CaptureMouse())
        {
            _dragPress = point;
            e.Handled = true;
            return;
        }

        e.Handled = true;
    }

    private void DragPet()
    {
        if (_preferences.PositionLocked)
            return;

        var startLeft = Left;
        var startTop = Top;

        try
        {
            DragMove();
        }
        catch
        {
            // Ignora se o botão foi solto antes do DragMove iniciar
        }

        if (Math.Abs(Left - startLeft) > 3 || Math.Abs(Top - startTop) > 3)
        {
            _didDrag = true;
            _doubleClickTracker.Reset();
            _preferences.Left = Left;
            _preferences.Top = Top;
            PetCatalogService.SavePreferences(_preferences);
        }
    }

    private void PetImage_MouseMove(object sender, MouseEventArgs e)
    {
        if (_bellyPress is { } bellyStart && _transformationIndex < 0)
        {
            var offset = e.GetPosition(PetImage) - bellyStart;
            if (offset.Length <= 8)
                return;

            _doubleClickTracker.Reset();
            ClearBellyPress();
            DragPet();
            return;
        }

        if (_dragPress is { } dragStart)
        {
            var offset = e.GetPosition(PetImage) - dragStart;
            if (offset.Length <= 6)
                return;

            _dragPress = null;
            _doubleClickTracker.Reset();
            if (PetImage.IsMouseCaptured)
                PetImage.ReleaseMouseCapture();
            DragPet();
        }
    }

    private void AdvanceHeldRecording(object? sender, EventArgs e)
    {
        _holdTimer.Stop();
        if (_bellyPress is null || !PetImage.IsMouseCaptured || Mouse.LeftButton != MouseButtonState.Pressed)
            return;

        var voice = Application.Current.Windows.OfType<PetVoiceWindow>()
            .FirstOrDefault(window => !window.IsDetachedStudioHost);
        if (voice is { CanStartRecording: false })
        {
            ClearBellyPress();
            return;
        }

        var hasNextFrame = _transformationIndex + 1 < TransformationFrameCount;
        if (_transformationIndex >= 0 && hasNextFrame && _transformationPulse < TransformationPulseCount)
        {
            // Each pair shows the next frame, then returns to the current one.
            var offset = _transformationPulse % 2 == 0 ? 1 : 0;
            TransformationImage.Source = _transformationFrames![_transformationIndex + offset];
            _transformationPulse++;
            _holdTimer.Interval = TransformationPulseDuration;
            _holdTimer.Start();
            return;
        }

        if (hasNextFrame)
        {
            _doubleClickTracker.Reset();
            _singleClickReactionTimer.Stop();
            _transformationFrames ??= LoadTransformationFrames();
            TransformationImage.Source = _transformationFrames[++_transformationIndex];
            _transformationPulse = 0;
            TransformationImage.Visibility = Visibility.Visible;
            // Keep the original image in the hit-test tree while it owns mouse capture.
            PetImage.Opacity = 0;
            _holdTimer.Interval = TransformationFrameDuration;
            _holdTimer.Start();
            return;
        }

        _doubleClickTracker.Reset();
        _singleClickReactionTimer.Stop();
        _heldVoice = voice ?? new PetVoiceWindow();
        _heldVoice.RecordingFinished += HeldVoice_RecordingFinished;
        _heldVoice.StartRecording();
        if (_heldVoice.IsRecording)
            RecordingBadge.Visibility = Visibility.Visible;
    }

    private static BitmapImage[] LoadTransformationFrames()
    {
        return Enumerable.Range(1, TransformationFrameCount).Select(number =>
        {
            var frame = new BitmapImage();
            frame.BeginInit();
            frame.UriSource = new Uri($"pack://application:,,,/assets/Panda/super-panda/super_panda_{number:00}.png");
            frame.CacheOption = BitmapCacheOption.OnLoad;
            frame.DecodePixelWidth = 512;
            frame.EndInit();
            frame.Freeze();
            return frame;
        }).ToArray();
    }

    private void HeldVoice_RecordingFinished(object? sender, EventArgs e) =>
        RecordingBadge.Visibility = Visibility.Collapsed;

    private PetVoiceWindow? ClearBellyPress()
    {
        _holdTimer.Stop();
        _bellyPress = null;
        _dragPress = null;
        var voice = _heldVoice;
        _heldVoice = null;
        if (voice is not null)
            voice.RecordingFinished -= HeldVoice_RecordingFinished;
        _transformationIndex = -1;
        _transformationPulse = 0;
        TransformationImage.Visibility = Visibility.Collapsed;
        TransformationImage.Source = null;
        PetImage.Opacity = 1;
        RecordingBadge.Visibility = Visibility.Collapsed;
        if (PetImage.IsMouseCaptured)
            PetImage.ReleaseMouseCapture();
        return voice;
    }

    private static bool IsVoiceWindowAlive(PetVoiceWindow voice) =>
        Application.Current?.Windows.OfType<PetVoiceWindow>().Contains(voice) == true;

    private async void PetImage_LostMouseCapture(object sender, MouseEventArgs e)
    {
        try
        {
            _dragPress = null;
            if (_bellyPress is null)
                return;

            var voice = ClearBellyPress();
            if (voice is null)
                return;

            await voice.FinishRecordingAsync();
            if (!voice.IsVisible && IsVoiceWindowAlive(voice))
                voice.Close();
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Falha ao encerrar gravação no Pet: {error}");
        }
    }

    private async void PetImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        try
        {
            _dragPress = null;
            if (_suppressNextLeftButtonUp)
            {
                _suppressNextLeftButtonUp = false;
                ClearBellyPress();
                e.Handled = true;
                return;
            }

            var wasTransforming = _transformationIndex >= 0;
            var voice = ClearBellyPress();
            if (voice is not null)
            {
                _doubleClickTracker.Reset();
                e.Handled = true;
                if (!IsVoiceWindowAlive(voice))
                    return;
                if (!voice.IsVisible)
                    voice.Show();
                if (voice.WindowState == WindowState.Minimized)
                    voice.WindowState = WindowState.Normal;
                voice.Activate();
                await voice.FinishRecordingAsync(transcribe: true);
                return;
            }

            if (wasTransforming)
            {
                _doubleClickTracker.Reset();
                e.Handled = true;
                return;
            }

            if (_didDrag)
            {
                _didDrag = false;
                _doubleClickTracker.Reset();
                return;
            }

            _singleClickReactionTimer.Stop();
            _singleClickReactionTimer.Start();
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Falha ao tratar clique no Pet: {error}");
        }
    }

    private void OnSingleClickReactionTick(object? sender, EventArgs e)
    {
        _singleClickReactionTimer.Stop();
        if (_bellyPress is not null || _dragPress is not null || _speaking || _capturingRegion || _transformationIndex >= 0)
            return;

        PetState[] reactions = [PetState.Wave, PetState.Jump, PetState.Glasses, PetState.Review, PetState.Grumpy];
        SetState(reactions[_random.Next(reactions.Length)]);
    }

    private void UpdateCursor()
    {
        PetImage.Cursor = _preferences.PositionLocked ? Cursors.Arrow : Cursors.Hand;
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();
        _petMenuItems.Clear();
        menu.Items.Add(CreateMenuItem("Pet AI · Voz e transcrição", () => AbrirOuFocarJanela<PetVoiceWindow>()));
        menu.Items.Add(CreateMenuItem("🎸 Tutor de Violão", () => AbrirOuFocarJanela<GuitarTutorWindow>()));
        menu.Items.Add(CreateMenuItem("🎤 Karaokê Panda", KaraokeWindow.OpenOrFocus));
        menu.Items.Add(new Separator());

        // === CUBOS 3D (acesso direto em 1 clique) ===
        menu.Items.Add(CreateMenuItem("🧊 Abrir Cubo Principal (Módulos)", AbrirCuboPrincipal));
        menu.Items.Add(CreateMenuItem("🎙️ Abrir Cubo da IA de Voz (3D)", AbrirCuboIaVoz));
        menu.Items.Add(CreateMenuItem("🎸 Abrir Cubo da IA de Música (3D)", AbrirCuboIaMusica));
        menu.Items.Add(CreateMenuItem("📝 Abrir Cubo do Editor de Texto (3D)", AbrirCuboEditorTexto));
        menu.Items.Add(CreateMenuItem("🎨 Abrir Cubo do Editor de Imagem (3D)", AbrirCuboEditorImagem));
        menu.Items.Add(new Separator());

        // === FERRAMENTAS RÁPIDAS ===
        var ferramentasMenu = new MenuItem { Header = "⚡ Ferramentas Rápidas" };
        ferramentasMenu.Items.Add(CreateMenuItem("📋 Caches Rápidos (Colar / Botões)", AbrirClipboardCacheModal));
        ferramentasMenu.Items.Add(CreateMenuItem("💾 Gerenciar Cache & Saves", AbrirClipboardCacheGerenciador));
        ferramentasMenu.Items.Add(CreateMenuItem("📝 Abrir Editor de Texto", AbrirEditorTextoDoPanda));
        ferramentasMenu.Items.Add(CreateMenuItem("🖼️ Abrir Editor de Imagem", () => AbrirOuFocarJanela<Page1Window>()));
        ferramentasMenu.Items.Add(CreateMenuItem("🎬 Conversor Áudio / Vídeo (FFmpeg)", () => AbrirOuFocarJanela<MediaConverterWindow>()));
        ferramentasMenu.Items.Add(CreateMenuItem("🪟 Integração com o Windows…", () => AbrirOuFocarJanela<WindowsIntegrationWindow>()));
        var controlePorMao = CreateMenuItem("Controle por mão", AbrirOuFocarJanela<JanelaOlho>);
        AutomationProperties.SetAutomationId(controlePorMao, "controle-por-mao");
        ferramentasMenu.Items.Add(controlePorMao);
        menu.Items.Add(ferramentasMenu);
        menu.Items.Add(new Separator());

        // === TROCAR PET ===
        var petsMenu = new MenuItem { Header = "🐼 Trocar Pet" };
        petsMenu.Items.Add(CreateMenuItem("🎲 Pet Aleatório", EscolherPetAleatorio));
        petsMenu.Items.Add(new Separator());
        foreach (var pet in _pets)
        {
            var capturedPet = pet;
            var petItem = new MenuItem
            {
                Header = capturedPet.DisplayName,
                ToolTip = capturedPet.Description,
                IsCheckable = true,
                IsChecked = _currentPet?.Id.Equals(capturedPet.Id, StringComparison.OrdinalIgnoreCase) == true
            };
            petItem.Click += (_, _) => LoadPet(capturedPet);
            _petMenuItems[capturedPet.Id] = petItem;
            petsMenu.Items.Add(petItem);
        }
        menu.Items.Add(petsMenu);

        // === AÇÕES DO PET ===
        var acoesMenu = new MenuItem { Header = "🎭 Ações do Pet" };
        acoesMenu.Items.Add(CreateMenuItem("🤘 Acenar / Rock", () => SetState(PetState.Wave)));
        acoesMenu.Items.Add(CreateMenuItem("🦘 Pular", () => SetState(PetState.Jump)));
        acoesMenu.Items.Add(CreateMenuItem("🕶️ Ajeitar Óculos", () => SetState(PetState.Glasses)));
        acoesMenu.Items.Add(CreateMenuItem("🤔 Pensar / Revisar", () => SetState(PetState.Review)));
        acoesMenu.Items.Add(CreateMenuItem("😤 Reagir", () => SetState(PetState.Grumpy)));
        acoesMenu.Items.Add(CreateMenuItem("🚶 Passear agora", () =>
        {
            if (_preferences.PositionLocked) return;
            _walkTicksRemaining = 40;
            SetState(_random.Next(2) == 0 ? PetState.WalkLeft : PetState.WalkRight);
        }));
        menu.Items.Add(acoesMenu);
        menu.Items.Add(new Separator());

        // === FIXAÇÃO E COMPORTAMENTO ===
        _pinTopmostItem = new MenuItem
        {
            Header = "📌 Fixar Pet no Topo",
            IsCheckable = true,
            IsChecked = _preferences.Topmost
        };
        _pinTopmostItem.Click += (_, _) =>
        {
            _preferences.Topmost = !Topmost;
            Topmost = _preferences.Topmost;
            _pinTopmostItem.IsChecked = Topmost;
            PetCatalogService.SavePreferences(_preferences);
        };
        menu.Items.Add(_pinTopmostItem);

        _lockPositionItem = new MenuItem
        {
            Header = "🔒 Fixar Posição do Pet",
            IsCheckable = true,
            IsChecked = _preferences.PositionLocked
        };
        _lockPositionItem.Click += (_, _) =>
        {
            _preferences.PositionLocked = !_preferences.PositionLocked;
            _lockPositionItem.IsChecked = _preferences.PositionLocked;
            if (_preferences.PositionLocked && _state is PetState.WalkLeft or PetState.WalkRight)
                SetState(PetState.Idle);
            UpdateCursor();
            PetCatalogService.SavePreferences(_preferences);
        };
        menu.Items.Add(_lockPositionItem);

        _walkItem = new MenuItem
        {
            Header = "🚶 Passear pela Tela",
            IsCheckable = true,
            IsChecked = _preferences.AutonomousWalk
        };
        _walkItem.Click += (_, _) =>
        {
            _preferences.AutonomousWalk = !_preferences.AutonomousWalk;
            _walkItem.IsChecked = _preferences.AutonomousWalk;
            if (!_preferences.AutonomousWalk && _state is PetState.WalkLeft or PetState.WalkRight)
                SetState(PetState.Idle);
            PetCatalogService.SavePreferences(_preferences);
        };
        menu.Items.Add(_walkItem);

        // === TAMANHO ===
        var sizeMenu = new MenuItem { Header = "🔍 Tamanho do Pet" };
        foreach (var pct in new[] { 50, 70, 85, 100, 125, 150 })
        {
            var factor = pct / 100.0;
            sizeMenu.Items.Add(CreateMenuItem($"{pct}%", () => SetPetScale(factor)));
        }
        menu.Items.Add(sizeMenu);

        // === OPACIDADE ===
        var opacityMenu = new MenuItem { Header = "👁️ Opacidade" };
        foreach (var pct in new[] { 100, 90, 80, 70, 60, 50, 40, 30 })
        {
            var alpha = pct / 100.0;
            opacityMenu.Items.Add(CreateMenuItem($"{pct}%", () =>
            {
                _preferences.Opacity = alpha;
                Opacity = alpha;
                PetCatalogService.SavePreferences(_preferences);
            }));
        }
        menu.Items.Add(opacityMenu);

        // === POSIÇÃO ===
        var posMenu = new MenuItem { Header = "📍 Posição" };
        posMenu.Items.Add(CreateMenuItem("Canto Inferior Direito", () =>
        {
            MoveToBottomRight();
            _preferences.Left = Left;
            _preferences.Top = Top;
            PetCatalogService.SavePreferences(_preferences);
        }));
        posMenu.Items.Add(CreateMenuItem("Centralizar na Tela", () =>
        {
            CenterOnScreen();
            _preferences.Left = Left;
            _preferences.Top = Top;
            PetCatalogService.SavePreferences(_preferences);
        }));
        menu.Items.Add(posMenu);

        menu.Items.Add(new Separator());
        menu.Items.Add(CreateMenuItem("➖ Minimizar Pet", () => WindowState = WindowState.Minimized));
        menu.Items.Add(CreateMenuItem("❌ Fechar Aplicação", CloseApplication));

        RootGrid.ContextMenu = menu;
        PetImage.ContextMenu = menu;
    }

    private void CloseApplication()
    {
        if (Application.Current is App app)
        {
            ClearBellyPress();
            app.RequestExit();
        }
    }

    private void SetPetScale(double scale)
    {
        var bottom = Top + Height;
        var centerX = Left + Width / 2;

        _preferences.Scale = Math.Clamp(scale, 0.4, 2.0);
        Width = Math.Round(BaseWidth * _preferences.Scale);
        Height = Math.Round(BaseHeight * _preferences.Scale);

        var workArea = SystemParameters.WorkArea;
        Left = Math.Clamp(centerX - Width / 2, workArea.Left, Math.Max(workArea.Left, workArea.Right - Width));
        Top = Math.Clamp(bottom - Height, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - Height));

        _preferences.Left = Left;
        _preferences.Top = Top;
        PetCatalogService.SavePreferences(_preferences);
    }

    private void EscolherPetAleatorio()
    {
        if (_pets.Count == 0)
            return;

        if (_pets.Count == 1)
        {
            LoadPet(_pets[0]);
            return;
        }

        var candidatos = _pets.Where(p => !p.Id.Equals(_currentPet?.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        LoadPet(candidatos[_random.Next(candidatos.Count)]);
    }

    private void ExecuteDoubleClickZone(PetBodyZone? zone)
    {
        switch (zone)
        {
            case PetBodyZone.Head:
                AbrirCuboIaVoz();
                break;
            case PetBodyZone.RightHand:
                AbrirEditorTextoDoPanda();
                break;
            case PetBodyZone.LeftHand:
                AbrirOuFocarJanela<Page1Window>();
                break;
            case PetBodyZone.RightLeg:
                AbrirOuFocarJanela<TaskNotesListWindow>();
                break;
            case PetBodyZone.LeftLeg:
                AbrirOuFocarJanela<ApiWindow>();
                break;
            case PetBodyZone.Torso:
                Dispatcher.BeginInvoke(CapturarRegiaoSemPet);
                break;
            default:
                AbrirCuboPrincipal();
                break;
        }
    }

    private async void CapturarRegiaoSemPet()
    {
        _singleClickReactionTimer.Stop();
        if (_capturingRegion)
            return;

        var coordinator = (Application.Current as App)?.ScreenshotCoordinator;
        if (coordinator is null)
            return;

        _capturingRegion = true;
        var wasVisible = Visibility == Visibility.Visible;
        try
        {
            if (wasVisible)
            {
                Visibility = Visibility.Hidden;
                await Task.Delay(120);
            }

            coordinator.CaptureRegion();
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Falha ao capturar região pelo Pet: {error}");
        }
        finally
        {
            if (wasVisible && IsLoaded)
                Visibility = Visibility.Visible;
            _capturingRegion = false;
        }
    }

    private static void AbrirCuboPrincipal() => AbrirOuFocarJanela<MainWindow>();

    private static void AbrirCuboIaMusica() => AbrirOuFocarJanela<MusicAiCubeWindow>();

    private static void AbrirCuboIaVoz() => AbrirOuFocarJanela<PetVoiceCubeWindow>();

    private static void AbrirCuboEditorTexto()
    {
        var cuboExistente = Application.Current.Windows.OfType<EditorCubeWindow>().FirstOrDefault();
        if (cuboExistente is not null)
        {
            if (cuboExistente.WindowState == WindowState.Minimized)
                cuboExistente.WindowState = WindowState.Normal;
            cuboExistente.Activate();
            return;
        }

        var editor = ConsoleWindow.AvailableEditors.FirstOrDefault()
                     ?? Application.Current.Windows.OfType<ConsoleWindow>().FirstOrDefault();

        if (editor is null)
        {
            editor = new ConsoleWindow();
            editor.Show();
        }

        editor.ExecuteEditorCommand("cube");
    }

    private static void AbrirEditorTextoDoPanda()
    {
        var existente = Application.Current.Windows.OfType<ConsoleWindow>().FirstOrDefault();
        if (existente is not null)
        {
            if (existente.WindowState == WindowState.Minimized)
                existente.WindowState = WindowState.Normal;
            existente.Activate();
            if (string.IsNullOrWhiteSpace(existente.DocumentText))
                existente.PasteClipboardIfAvailable();
            return;
        }

        var editor = new ConsoleWindow();
        void OnLoaded(object? sender, RoutedEventArgs args)
        {
            editor.Loaded -= OnLoaded;
            editor.PasteClipboardIfAvailable();
        }
        editor.Loaded += OnLoaded;
        editor.Show();
        editor.Activate();
    }

    private static void AbrirCuboEditorImagem() => AbrirOuFocarJanela<Page2Window>();

    private static void AbrirClipboardCacheModal()
    {
        var existente = Application.Current.Windows.OfType<ClipboardCacheModalWindow>().FirstOrDefault();
        if (existente is not null)
        {
            if (existente.WindowState == WindowState.Minimized)
                existente.WindowState = WindowState.Normal;
            existente.Topmost = true;
            return;
        }

        var janela = new ClipboardCacheModalWindow();
        janela.Show();
    }

    private static void AbrirClipboardCacheGerenciador() => AbrirOuFocarJanela<ClipboardCacheWindow>();

    private static void AbrirOuFocarJanela<TWindow>() where TWindow : Window, new()
    {
        var existente = Application.Current.Windows
            .OfType<TWindow>()
            .FirstOrDefault(window => window is not GuitarTutorWindow { IsDetachedStudioHost: true }
                                   && window is not PetVoiceWindow { IsDetachedStudioHost: true });
        if (existente is not null)
        {
            if (existente.WindowState == WindowState.Minimized)
                existente.WindowState = WindowState.Normal;
            existente.Activate();
            return;
        }

        var janela = new TWindow();
        janela.Show();
        janela.Activate();
    }

    private static MenuItem CreateMenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }
}

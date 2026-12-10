using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using ScreenRectangle = System.Drawing.Rectangle;

namespace DynamicIsland;

public partial class IslandWindow : Window
{
    private const double CompactWidth = 248;
    private const double CompactHeight = 41;
    private const double PeekWidth = 104;
    private const double PeekHeight = 9;
    private const double CalendarWidth = 480;
    private const double CalendarHeight = 290;
    private const double MusicWidth = 366;
    private const double MusicHeight = 182;
    private const double CompactBackgroundOpacity = 0.60;
    private const double ExpandedBackgroundOpacity = 0.85;
    private static readonly (double MinimumScale, double Frequency, double Phase)[] WaveformMotion =
        [(0.38, 2.05, 0), (0.24, 1.65, 0.45), (0.28, 1.90, 0.28), (0.30, 1.60, 0.74), (0.40, 2.23, 0.53)];

    private enum IslandView
    {
        Compact,
        Peek,
        Calendar,
        Music
    }

    private readonly FocusTimer _focusTimer = new(TimeProvider.System);
    private SoundPlayer? _focusCompletionSound;
    private readonly MediaSession _media;
    private readonly DispatcherTimer _tick;
    private readonly DispatcherTimer _collapseDelay;
    private HwndSource? _source;
    private readonly DispatcherTimer _waveformTick;
    private readonly Brush _notchBackground;
    private readonly ScaleTransform[] _waveformTransforms;
    private ScreenRectangle _islandArea;
    private long _waveformStartedAt;
    private nint _previousForeground;
    private IslandView _view;
    private bool _foregroundCoversIsland;
    private bool _revealedByPointer;
    private bool _hotkeyRegistered;
    private bool _sendingMediaCommand;
    private int _savedDurationMinutes;
    private string _timerDisplay = "";
    private bool IsExpanded => _view is IslandView.Calendar or IslandView.Music;
    private bool _closing;
    private IReadOnlyList<DesktopApp> _fixedIslandApps = [];
    private nint _checkedForeground;
    private bool _foregroundIsFixed;

    internal void SetFixedApps(IReadOnlyList<DesktopApp> apps)
    {
        _fixedIslandApps = apps;
        _checkedForeground = 0;
        _foregroundIsFixed = false;
        RefreshForegroundOverlap();
    }

    public IslandWindow()
    {
        InitializeComponent();

        _savedDurationMinutes = FocusDurationPreference.Load();
        _focusTimer.SetDuration(_savedDurationMinutes);
        DurationInput.Text = _savedDurationMinutes.ToString(CultureInfo.InvariantCulture);
        DurationInput.TextChanged += OnDurationChanged;

        _media = new MediaSession(Dispatcher);
        _media.Changed += RefreshMedia;
        _volumeTick.Tick += (_, _) => RefreshVolume(rescan: !MusicVolumeSlider.IsMouseCaptureWithin);
        _tick = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _tick.Tick += (_, _) => RefreshStatus();
        _collapseDelay = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(360)
        };
        _collapseDelay.Tick += (_, _) =>
        {
            _collapseDelay.Stop();
            if (Surface.IsMouseOver)
                return;

            _revealedByPointer = false;
            if (!IsExpanded || !IsActive)
                ShowView(IslandView.Compact);
        };

        _notchBackground = Surface.Background.Clone();
        Surface.Background = _notchBackground;
        _waveformTransforms = new ScaleTransform[CompactWaveform.Children.Count];
        for (int index = 0; index < _waveformTransforms.Length; index++)
        {
            var transform = new ScaleTransform();
            _waveformTransforms[index] = transform;
            CompactWaveform.Children[index].RenderTransform = transform;
        }

        _waveformTick = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(1000.0 / 30)
        };
        _waveformTick.Tick += (_, _) => DrawWaveform();
        CompactWaveform.IsVisibleChanged += (_, _) => UpdateWaveformAnimation();
        Loaded += OnLoaded;
        Deactivated += (_, _) => ShowView(IslandView.Compact);
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(PositionWindow);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _source = (HwndSource)PresentationSource.FromVisual(this);
        _source.AddHook(WindowMessage);
        NativeWindow.HideFromTaskSwitcher(_source.Handle);
        _hotkeyRegistered = NativeWindow.RegisterKeyboardShortcut(_source.Handle);
        if (_hotkeyRegistered)
            AutomationProperties.SetAcceleratorKey(CalendarButton, "Ctrl+Alt+I");

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        PositionWindow();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        RefreshMedia();
        RefreshStatus();
        _tick.Start();
        await _media.InitializeAsync();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(PositionWindow);

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.WorkArea))
            Dispatcher.InvokeAsync(PositionWindow);
    }

    private void PositionWindow()
    {
        var screen = Forms.Screen.PrimaryScreen;
        if (screen is null || _source?.CompositionTarget is not { } target)
            return;

        var area = screen.WorkingArea;
        Point center = target.TransformFromDevice.Transform(new Point(area.Left + area.Width / 2.0, area.Top));
        Left = center.X - Width / 2;
        Top = center.Y;

        Vector sizeInPixels = target.TransformToDevice.Transform(new Vector(CompactWidth, CompactHeight));
        int width = (int)Math.Ceiling(sizeInPixels.X);
        int height = (int)Math.Ceiling(sizeInPixels.Y);
        _islandArea = new ScreenRectangle(area.Left + (area.Width - width) / 2, area.Top, width, height);
    }

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == NativeWindow.MouseActivateMessage)
        {
            handled = true;
            return NativeWindow.DoNotActivate;
        }

        if (message == NativeWindow.HotkeyMessage && wParam == NativeWindow.KeyboardShortcut)
        {
            handled = true;
            if (IsExpanded && IsActive)
                ClosePanel();
            else
                OpenFromKeyboard();
        }

        return 0;
    }

    internal void OpenFromKeyboard()
    {
        if (_closing)
            return;

        RefreshForegroundOverlap();
        ShowView(IslandView.Calendar);
        if (!IsActive)
        {
            _previousForeground = NativeWindow.GetForegroundWindow();
            Activate();
        }

        CalendarButton.Focus();
    }

    private void OnCalendarClick(object sender, RoutedEventArgs e) => OnHeaderClick(IslandView.Calendar);

    private void OnMusicClick(object sender, RoutedEventArgs e) => OnHeaderClick(IslandView.Music);

    private void OnHeaderClick(IslandView view)
    {
        if (IsExpanded)
            ClosePanel();
        else
            ShowView(view);
    }

    private void OnCollapseClick(object sender, RoutedEventArgs e) => ClosePanel();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && IsExpanded)
        {
            if (IsEditingDuration)
            {
                CloseDurationEditor();
                EditDurationButton.Focus();
            }
            else
            {
                ClosePanel();
            }

            e.Handled = true;
        }
    }

    private void ClosePanel()
    {
        ShowView(IslandView.Compact);
        if (!IsActive)
            return;

        var foreground = _previousForeground;
        _previousForeground = 0;
        if (foreground == 0 || foreground == _source?.Handle || !NativeWindow.SetForegroundWindow(foreground))
            CalendarButton.Focus();
    }

    private void OnSurfaceMouseEnter(object sender, MouseEventArgs e)
    {
        _collapseDelay.Stop();
        _revealedByPointer = true;
        if (!IsExpanded)
            ShowView(IslandView.Compact);
    }

    private void OnSurfaceMouseLeave(object sender, MouseEventArgs e)
    {
        if (_revealedByPointer || (IsExpanded && !IsActive))
            _collapseDelay.Start();
    }

    private void ShowView(IslandView requested)
    {
        var view = requested == IslandView.Compact && _foregroundCoversIsland && !_revealedByPointer
            ? IslandView.Peek
            : requested;
        if (_view == view)
            return;

        if (_view == IslandView.Calendar && IsEditingDuration)
            FinishDurationEdit();

        var previous = _view;
        bool wasExpanded = IsExpanded;
        _view = view;
        if (previous == IslandView.Music)
            ShowVolume(false, animated: false);

        CollapseButton.Visibility = IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        RefreshHeaderActions();
        var (width, height) = view switch
        {
            IslandView.Calendar => (CalendarWidth, CalendarHeight),
            IslandView.Music => (MusicWidth, MusicHeight),
            IslandView.Peek => (PeekWidth, PeekHeight),
            _ => (CompactWidth, CompactHeight)
        };

        var duration = TimeSpan.FromMilliseconds(view == IslandView.Peek || !IsExpanded ? 250 : 285);
        AnimateSize(FrameworkElement.WidthProperty, width, duration);
        AnimateSize(FrameworkElement.HeightProperty, height, duration);
        double backgroundOpacity = view switch
        {
            IslandView.Compact => CompactBackgroundOpacity,
            IslandView.Peek => 1,
            _ => ExpandedBackgroundOpacity
        };
        AnimateBackground(backgroundOpacity, duration);

        bool switchingPanels = wasExpanded && IsExpanded;
        if (view == IslandView.Peek || previous == IslandView.Peek)
            TransitionContent(IslandHeader, view != IslandView.Peek, switchingPanels: false);

        TransitionContent(CalendarContent, view == IslandView.Calendar, switchingPanels);
        TransitionContent(MusicContent, view == IslandView.Music, switchingPanels);
    }

    private void TransitionContent(FrameworkElement content, bool show, bool switchingPanels)
    {
        bool wasVisible = content.Visibility == Visibility.Visible;
        if (!wasVisible && !show)
            return;

        var translation = (TranslateTransform)content.RenderTransform;
        double currentHeight = wasVisible
            ? (content.Clip as RectangleGeometry)?.Rect.Height ?? content.Height
            : 0;
        double currentY = wasVisible ? translation.Y : -6;
        double width = double.IsNaN(content.Width) ? Width : content.Width;
        var start = new Rect(0, 0, width, currentHeight);
        var end = new Rect(0, 0, width, show ? content.Height : 0);
        var reveal = new RectangleGeometry(start);
        content.Clip = reveal;
        content.IsHitTestVisible = show;
        KeyboardNavigation.SetTabNavigation(content, show ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);
        content.Visibility = Visibility.Visible;

        var delay = TimeSpan.FromMilliseconds(show ? (switchingPanels ? 105 : 24) : 0);
        var duration = TimeSpan.FromMilliseconds(show ? (switchingPanels ? 165 : 210) : (switchingPanels ? 105 : 150));
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var clipAnimation = new RectAnimation(start, end, duration)
        {
            BeginTime = delay,
            EasingFunction = easing
        };
        clipAnimation.Completed += (_, _) =>
        {
            if (!ReferenceEquals(content.Clip, reveal))
                return;

            if (!show)
                content.Visibility = Visibility.Collapsed;

            content.Clip = null;
            translation.BeginAnimation(TranslateTransform.YProperty, null);
            translation.Y = show ? 0 : -6;
        };

        translation.BeginAnimation(TranslateTransform.YProperty, null);
        translation.Y = currentY;
        translation.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(currentY, show ? 0 : -6, duration)
        {
            BeginTime = delay,
            EasingFunction = easing
        });
        reveal.BeginAnimation(RectangleGeometry.RectProperty, clipAnimation);
    }

    private void OnSurfaceSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double width = e.NewSize.Width;
        double height = e.NewSize.Height;
        double scaleY = Math.Min(1, height / CompactHeight);
        double scaleX = Math.Max(0.6, scaleY);

        var silhouette = new StreamGeometry();
        using (var outline = silhouette.Open())
        {
            // Keep the shoulders and radii the same size as the panel expands.
            outline.BeginFigure(new Point(0, 0), isFilled: true, isClosed: true);
            outline.LineTo(new Point(width, 0), isStroked: false, isSmoothJoin: false);
            outline.BezierTo(new Point(width - 6 * scaleX, 0), new Point(width - 12 * scaleX, 5 * scaleY),
                new Point(width - 12 * scaleX, 13 * scaleY), true, true);
            outline.LineTo(new Point(width - 12 * scaleX, height - 21 * scaleY), true, true);
            outline.BezierTo(new Point(width - 12 * scaleX, height - 8 * scaleY), new Point(width - 20 * scaleX, height),
                new Point(width - 35 * scaleX, height), true, true);
            outline.LineTo(new Point(35 * scaleX, height), true, true);
            outline.BezierTo(new Point(20 * scaleX, height), new Point(12 * scaleX, height - 8 * scaleY),
                new Point(12 * scaleX, height - 21 * scaleY), true, true);
            outline.LineTo(new Point(12 * scaleX, 13 * scaleY), true, true);
            outline.BezierTo(new Point(12 * scaleX, 5 * scaleY), new Point(6 * scaleX, 0), new Point(0, 0), true, true);
        }

        silhouette.Freeze();
        Surface.Clip = silhouette;
        NotchEdge.Data = silhouette;
    }

    private static DoubleAnimation Morph(double current, double target, TimeSpan duration) =>
        new(current, target, duration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop
        };

    private void AnimateSize(DependencyProperty property, double target, TimeSpan duration)
    {
        double current = (double)Surface.GetValue(property);
        Surface.BeginAnimation(property, null);
        Surface.SetValue(property, target);
        if (current != target)
            Surface.BeginAnimation(property, Morph(current, target, duration));
    }

    private void AnimateBackground(double target, TimeSpan duration)
    {
        double current = _notchBackground.Opacity;
        _notchBackground.BeginAnimation(Brush.OpacityProperty, null);
        _notchBackground.Opacity = target;
        if (current != target)
            _notchBackground.BeginAnimation(Brush.OpacityProperty, Morph(current, target, duration));
    }

    private void RefreshForegroundOverlap()
    {
        if (_source is null || _islandArea.IsEmpty || _closing)
            return;

        nint foreground = NativeWindow.GetForegroundWindow();
        if (foreground == _source.Handle)
            return;

        bool overlaps = NativeWindow.Overlaps(foreground, _islandArea);
        if (overlaps && _fixedIslandApps.Count != 0)
        {
            if (foreground != _checkedForeground)
            {
                _checkedForeground = foreground;
                var identity = DesktopAppIdentity.IdentifyWindow(foreground);
                _foregroundIsFixed = _fixedIslandApps.Any(app => app.Matches(identity));
            }
            overlaps = !_foregroundIsFixed;
        }
        else
        {
            _checkedForeground = 0;
        }
        if (overlaps == _foregroundCoversIsland)
            return;

        _foregroundCoversIsland = overlaps;
        if (!IsExpanded)
            ShowView(IslandView.Compact);
    }

    private void RefreshStatus()
    {
        if (_closing)
            return;

        RefreshForegroundOverlap();
        CalendarView.RefreshToday();
        RefreshTimer();
    }

    private void RefreshTimer()
    {
        var lastPhase = _focusTimer.Phase;
        _focusTimer.Update();
        if (lastPhase == FocusPhase.Running && _focusTimer.Phase == FocusPhase.Finished)
            PlayFocusCompletionSound();

        long seconds = (long)Math.Ceiling(_focusTimer.Remaining.TotalSeconds);
        long minutes = seconds / 60;
        string left = minutes >= 60
            ? FormattableString.Invariant($"{minutes / 60}:{minutes % 60:00}")
            : minutes.ToString("00", CultureInfo.InvariantCulture);
        string right = (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
        string display = $"{left}:{right}";
        if (_timerDisplay != display)
        {
            _timerDisplay = display;
            TimerMinutes.Text = left.Length == 2 ? left.Insert(1, "\u2009") : left;
            TimerSeconds.Text = right.Insert(1, "\u2009");
            AutomationProperties.SetName(TimerText, $"Tiempo restante. {display}");
        }

        bool running = _focusTimer.Phase == FocusPhase.Running;
        bool editable = CanEditDuration;
        bool invalid = IsEditingDuration && !FocusDurationPreference.TryParse(DurationInput.Text, out _);
        FocusHint.Text = _focusTimer.Phase switch
        {
            FocusPhase.Running => "Concentración",
            FocusPhase.Paused => "En pausa",
            _ => "Clic para editar"
        };
        FocusActionLabel.Text = _focusTimer.Phase switch
        {
            FocusPhase.Running => "Pausar",
            FocusPhase.Paused => "Reanudar",
            _ => "Iniciar"
        };
        FocusActionIcon.Data = (Geometry)FindResource(running ? "Pause" : "Play");
        AutomationProperties.SetName(TimerButton, FocusActionLabel.Text);
        EditDurationButton.IsEnabled = editable;
        DurationError.Visibility = invalid ? Visibility.Visible : Visibility.Collapsed;
        TimerButton.IsEnabled = !invalid;
        ResetButton.IsEnabled = _focusTimer.Phase != FocusPhase.Ready;

        DurationPresets.IsEnabled = editable;
        foreach (RadioButton preset in DurationPresets.Children)
            preset.IsChecked = (string)preset.Tag == _focusTimer.DurationMinutes.ToString(CultureInfo.InvariantCulture);

        RefreshCompact();
    }

    private bool CanEditDuration => _focusTimer.Phase is FocusPhase.Ready or FocusPhase.Finished;

    private bool IsEditingDuration => DurationEditor.Visibility == Visibility.Visible;

    private void OnEditDurationClick(object sender, RoutedEventArgs e)
    {
        if (!CanEditDuration)
            return;

        if (!IsActive)
        {
            _previousForeground = NativeWindow.GetForegroundWindow();
            Activate();
        }

        DurationInput.Text = _focusTimer.DurationMinutes.ToString(CultureInfo.InvariantCulture);
        DurationEditor.Visibility = Visibility.Visible;
        EditDurationButton.Visibility = Visibility.Collapsed;
        DurationInput.Focus();
        DurationInput.SelectAll();
        RefreshTimer();
    }

    private void OnDurationChanged(object sender, TextChangedEventArgs e) => RefreshTimer();

    private void OnDurationLostFocus(object sender, KeyboardFocusChangedEventArgs e) => FinishDurationEdit();

    private void FinishDurationEdit()
    {
        if (IsEditingDuration && !TryCommitDurationEdit())
            CloseDurationEditor();
    }

    private bool TryCommitDurationEdit()
    {
        if (!IsEditingDuration)
            return true;

        if (!FocusDurationPreference.TryParse(DurationInput.Text, out int minutes))
            return false;

        if (minutes != _focusTimer.DurationMinutes)
            _focusTimer.SetDuration(minutes);

        CloseDurationEditor();
        return true;
    }

    private void CloseDurationEditor()
    {
        EditDurationButton.Visibility = Visibility.Visible;
        DurationEditor.Visibility = Visibility.Collapsed;
        RefreshTimer();
    }

    private void OnDurationKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !CanEditDuration)
            return;

        e.Handled = true;
        ToggleFocusTimer();
        if (IsActive && !CanEditDuration)
            TimerButton.Focus();
    }

    private void OnDurationPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string value } ||
            !FocusDurationPreference.TryParse(value, out int minutes) || !CanEditDuration)
            return;

        _focusTimer.SetDuration(minutes);
        if (IsEditingDuration)
            CloseDurationEditor();
        else
            RefreshTimer();
    }

    private void OnToggleTimer(object sender, RoutedEventArgs e) => ToggleFocusTimer();

    private void ToggleFocusTimer()
    {
        if (CanEditDuration)
        {
            if (!TryCommitDurationEdit())
                return;

            int minutes = _focusTimer.DurationMinutes;
            if (_savedDurationMinutes != minutes && FocusDurationPreference.Save(minutes))
                _savedDurationMinutes = minutes;
        }

        _focusTimer.Toggle();
        RefreshTimer();
    }

    private void OnResetTimer(object sender, RoutedEventArgs e)
    {
        _focusTimer.Reset();
        RefreshTimer();
    }

    private void PlayFocusCompletionSound()
    {
        try
        {
            if (_focusCompletionSound is null)
            {
                var sound = Application.GetResourceStream(new Uri("Sounds/FocusComplete.wav", UriKind.Relative));
                _focusCompletionSound = new SoundPlayer(sound.Stream);
            }
            _focusCompletionSound.Play();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException)
        {
            SystemSounds.Asterisk.Play();
        }
    }

    private void RefreshCompact()
    {
        CompactText.Text = _focusTimer.Phase switch
        {
            FocusPhase.Running => _timerDisplay,
            FocusPhase.Paused => $"{_timerDisplay} · Pausa",
            FocusPhase.Finished => "Sesión terminada",
            _ => DateTime.Now.ToString("h:mm tt", CultureInfo.InvariantCulture)
        };

        RefreshHeaderActions();
    }

    private void RefreshHeaderActions()
    {
        string title = _media.State.Title;
        const string closeAction = "Plegar isla";
        const string musicAction = "Abrir música";

        AutomationProperties.SetName(CalendarButton, IsExpanded ? closeAction : $"Abrir calendario. {CompactText.Text}");
        AutomationProperties.SetName(MusicButton, IsExpanded ? closeAction :
            title.Length == 0 ? musicAction : $"{musicAction}. {title}");
        MusicButton.ToolTip = IsExpanded ? closeAction : musicAction;
    }

    private void RefreshCompactMedia(MediaState state)
    {
        var playbackVisibility = state.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
        CompactWaveform.Visibility = playbackVisibility;
        MusicButton.Visibility = playbackVisibility;
        CompactCover.ImageSource = state.Cover;
        CompactArtwork.Visibility = state.Cover is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateWaveformAnimation()
    {
        if (!CompactWaveform.IsVisible)
        {
            _waveformTick.Stop();
            return;
        }

        _waveformStartedAt = Stopwatch.GetTimestamp();
        DrawWaveform();
        _waveformTick.Start();
    }

    private void DrawWaveform()
    {
        double elapsed = Stopwatch.GetElapsedTime(_waveformStartedAt).TotalSeconds;
        for (int index = 0; index < _waveformTransforms.Length; index++)
        {
            var (minimum, frequency, phase) = WaveformMotion[index];
            double pulse = (Math.Sin(Math.Tau * (elapsed * frequency + phase)) + 1) / 2;
            _waveformTransforms[index].ScaleY = minimum + (1 - minimum) * pulse;
        }
    }

    private void RefreshMedia()
    {
        var state = _media.State;
        TrackTitle.Text = state.Title.Length != 0 ? state.Title : "Sin reproducción";
        TrackTitle.ToolTip = state.Title.Length != 0 ? state.Title : null;
        TrackSubtitle.Text = _media.IsUnavailable ? "Sesiones multimedia no disponibles"
            : state.Title.Length != 0 ? state.Artist
            : "Abrí un reproductor compatible";
        TrackSubtitle.ToolTip = state.Artist.Length != 0 ? state.Artist : null;
        RefreshCompactMedia(state);
        PanelCover.ImageSource = state.Cover;
        PanelArtwork.Visibility = state.Cover is null ? Visibility.Collapsed : Visibility.Visible;

        PreviousButton.IsEnabled = !_sendingMediaCommand && state.CanPrevious;
        PlaybackButton.IsEnabled = !_sendingMediaCommand && state.CanToggle;
        NextButton.IsEnabled = !_sendingMediaCommand && state.CanNext;
        PlaybackIcon.Data = (Geometry)FindResource(state.IsPlaying ? "Pause" : "Play");
        AutomationProperties.SetName(PlaybackButton, state.IsPlaying ? "Pausar reproducción" : "Reproducir");
        if (_volumeOpen && _volumeSource != state.SourceAppId)
            RefreshVolume(rescan: true);
        RefreshCompact();
    }

    private async void OnPreviousClick(object sender, RoutedEventArgs e) => await SendMediaAsync(MediaCommand.Previous);
    private async void OnPlaybackClick(object sender, RoutedEventArgs e) => await SendMediaAsync(MediaCommand.Toggle);
    private async void OnNextClick(object sender, RoutedEventArgs e) => await SendMediaAsync(MediaCommand.Next);

    private async Task SendMediaAsync(MediaCommand command)
    {
        if (_sendingMediaCommand)
            return;

        _sendingMediaCommand = true;
        RefreshMedia();
        bool accepted = await _media.SendAsync(command);
        _sendingMediaCommand = false;
        if (!_closing)
        {
            RefreshMedia();
            if (!accepted)
                TrackSubtitle.Text = "El reproductor no aceptó el control";
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closing = true;
        if (_focusCompletionSound is { } sound)
        {
            sound.Stop();
            sound.Stream?.Dispose();
            sound.Dispose();
        }
        _tick.Stop();
        _waveformTick.Stop();
        _collapseDelay.Stop();
        ShowVolume(false, animated: false);
        _media.Changed -= RefreshMedia;
        _media.Dispose();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        if (_source is { IsDisposed: false })
        {
            if (_hotkeyRegistered)
                NativeWindow.UnregisterKeyboardShortcut(_source.Handle);

            _source.RemoveHook(WindowMessage);
        }

        base.OnClosed(e);
    }
}

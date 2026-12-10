using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DynamicIsland;

public partial class IslandWindow
{
    private const double VolumeClosedScale = 0.92;
    private readonly DispatcherTimer _volumeTick = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(850)
    };
    private AppVolume? _appVolume;
    private string _volumeSource = "";
    private bool _volumeOpen;
    private bool _volumeKeyboardAccess;
    private bool _renderingVolume;

    private void OnVolumeMouseEnter(object sender, MouseEventArgs e)
    {
        if (e.StylusDevice is null)
            ShowVolume(true, animated: true);
    }

    private void OnVolumeMouseLeave(object sender, MouseEventArgs e) => DismissVolumeWhenIdle();

    private void OnVolumeCaptureChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        DismissVolumeWhenIdle();

    private void OnVolumeFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _volumeKeyboardAccess = VolumeArea.IsKeyboardFocusWithin &&
            InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        if (_volumeKeyboardAccess)
            ShowVolume(true, animated: false);
        else
            DismissVolumeWhenIdle();
    }

    private void OnVolumeClick(object sender, RoutedEventArgs e)
    {
        bool keyboard = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        ShowVolume(true, animated: !keyboard);
        if (VolumeControls.Visibility == Visibility.Visible)
            MusicVolumeSlider.Focus();
    }

    private void DismissVolumeWhenIdle()
    {
        if (_volumeOpen && !VolumeArea.IsMouseOver && !_volumeKeyboardAccess && !VolumeArea.IsMouseCaptureWithin)
            ShowVolume(false, animated: true);
    }

    private void ShowVolume(bool show, bool animated)
    {
        if (_volumeOpen == show || (show && (_closing || _view != IslandView.Music)))
            return;

        _volumeOpen = show;
        VolumeReveal.IsEnabled = show;
        VolumeReveal.IsHitTestVisible = show;
        VolumeArea.Background = show ? Brushes.Transparent : null;
        VolumeReveal.Visibility = show || animated ? Visibility.Visible : Visibility.Hidden;

        var scale = (ScaleTransform)VolumeReveal.RenderTransform;
        double currentOpacity = VolumeReveal.Opacity;
        double currentScale = scale.ScaleY;
        VolumeReveal.BeginAnimation(OpacityProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        VolumeReveal.Opacity = show ? 1 : 0;
        scale.ScaleY = show ? 1 : VolumeClosedScale;

        if (animated)
        {
            var duration = TimeSpan.FromMilliseconds(show ? 160 : 125);
            var fade = VolumeAnimation(currentOpacity, VolumeReveal.Opacity, duration);
            fade.Completed += (_, _) =>
            {
                if (!_volumeOpen)
                    VolumeReveal.Visibility = Visibility.Hidden;
            };
            VolumeReveal.BeginAnimation(OpacityProperty, fade);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, VolumeAnimation(currentScale, scale.ScaleY, duration));
        }

        if (show)
        {
            RefreshVolume(rescan: true);
            _volumeTick.Start();
        }
        else
        {
            _volumeTick.Stop();
            _appVolume?.Dispose();
            _appVolume = null;
            _volumeKeyboardAccess = false;
        }
    }

    private static DoubleAnimation VolumeAnimation(double from, double to, TimeSpan duration) =>
        new(from, to, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    private void RefreshVolume(bool rescan)
    {
        var source = _media.State.SourceAppId;
        if (!rescan && source == _volumeSource)
            return;

        _appVolume?.Dispose();
        _volumeSource = source;
        _appVolume = AppVolume.Open(_volumeSource);
        RenderVolume(_appVolume.Read());
    }

    private void RenderVolume(int? level)
    {
        VolumeControls.Visibility = level.HasValue ? Visibility.Visible : Visibility.Collapsed;
        VolumeUnavailable.Visibility = level.HasValue ? Visibility.Collapsed : Visibility.Visible;
        if (level is not int volume)
            return;

        _renderingVolume = true;
        MusicVolumeSlider.Value = volume;
        _renderingVolume = false;
        SetVolumeLabel(volume);
    }

    private void OnMusicVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_renderingVolume || !_volumeOpen || _appVolume is null || _volumeSource != _media.State.SourceAppId)
            return;

        int volume = (int)Math.Round(e.NewValue);
        if (_appVolume.Set(volume))
            SetVolumeLabel(volume);
        else
            RefreshVolume(rescan: true);
    }

    private void SetVolumeLabel(int level) =>
        VolumeValue.Text = level.ToString(CultureInfo.InvariantCulture) + "%";
}

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DynamicIsland;

internal enum MediaCommand
{
    Previous,
    Toggle,
    Next
}

internal sealed record MediaState(
    string Title, string Artist, BitmapSource? Cover,
    bool IsPlaying, bool CanToggle, bool CanPrevious, bool CanNext)
{
    public string SourceAppId { get; init; } = "";
    public static MediaState Empty { get; } = new("", "", null, false, false, false, false);
}

internal sealed class MediaSession(Dispatcher dispatcher) : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private int _metadataRevision;
    private bool _disposed;

    public MediaState State { get; private set; } = MediaState.Empty;
    public bool IsUnavailable { get; private set; }
    public event Action? Changed;

    public async Task InitializeAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_disposed)
                return;

            _manager = manager;
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            await SelectSessionAsync();
        }
        catch (Exception error) when (IsSessionError(error))
        {
            IsUnavailable = true;
            Publish(MediaState.Empty);
        }
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender,
        CurrentSessionChangedEventArgs args)
    {
        dispatcher.InvokeAsync(SelectSessionAsync);
    }

    private async Task SelectSessionAsync()
    {
        if (_disposed || _manager is null)
            return;

        GlobalSystemMediaTransportControlsSession? session;
        try
        {
            session = _manager.GetCurrentSession();
        }
        catch (Exception error) when (IsSessionError(error))
        {
            session = null;
        }

        if (Equals(_session, session))
            return;

        Unsubscribe();
        _metadataRevision++;
        _session = session;
        Publish(MediaState.Empty);
        if (session is null)
            return;

        session.MediaPropertiesChanged += OnMediaPropertiesChanged;
        session.PlaybackInfoChanged += OnPlaybackInfoChanged;
        await ReadMetadataAsync(session);
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender,
        MediaPropertiesChangedEventArgs args)
    {
        dispatcher.InvokeAsync(() => ReadMetadataAsync(sender));
    }

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender,
        PlaybackInfoChangedEventArgs args)
    {
        dispatcher.InvokeAsync(() =>
        {
            if (!_disposed && Equals(sender, _session))
                Publish(ReadControls(sender, State));
        });
    }

    private async Task ReadMetadataAsync(GlobalSystemMediaTransportControlsSession session)
    {
        if (_disposed || !Equals(session, _session))
            return;

        int revision = ++_metadataRevision;
        try
        {
            var metadata = await session.TryGetMediaPropertiesAsync();
            var cover = await ReadCoverAsync(metadata?.Thumbnail);
            if (revision != _metadataRevision)
                return;

            var state = State with
            {
                Title = metadata?.Title?.Trim() ?? "",
                Artist = (string.IsNullOrWhiteSpace(metadata?.Artist) ? metadata?.AlbumArtist : metadata.Artist)
                    ?.Trim() ?? "",
                Cover = cover
            };
            Publish(ReadControls(session, state));
        }
        catch (Exception error) when (IsSessionError(error))
        {
            if (revision == _metadataRevision)
                Publish(ReadControls(session, MediaState.Empty));
        }
    }

    private static async Task<BitmapSource?> ReadCoverAsync(IRandomAccessStreamReference? reference)
    {
        if (reference is null)
            return null;

        try
        {
            using var thumbnail = await reference.OpenReadAsync();
            using var stream = thumbnail.AsStreamForRead();
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 144;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (IsSessionError(error) ||
                                     error is IOException or FormatException or NotSupportedException)
        {
            return null;
        }
    }

    private static MediaState ReadControls(GlobalSystemMediaTransportControlsSession session, MediaState state)
    {
        try
        {
            var playback = session.GetPlaybackInfo();
            var controls = playback?.Controls;
            bool playing = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return state with
            {
                SourceAppId = session.SourceAppUserModelId,
                IsPlaying = playing,
                CanToggle = controls?.IsPlayPauseToggleEnabled == true ||
                            (playing ? controls?.IsPauseEnabled : controls?.IsPlayEnabled) == true,
                CanPrevious = controls?.IsPreviousEnabled == true,
                CanNext = controls?.IsNextEnabled == true
            };
        }
        catch (Exception error) when (IsSessionError(error))
        {
            return state with { IsPlaying = false, CanToggle = false, CanPrevious = false, CanNext = false };
        }
    }

    public async Task<bool> SendAsync(MediaCommand command)
    {
        var session = _session;
        if (session is null)
            return false;

        try
        {
            if (command == MediaCommand.Previous)
                return await session.TrySkipPreviousAsync();
            if (command == MediaCommand.Next)
                return await session.TrySkipNextAsync();

            var playback = session.GetPlaybackInfo();
            if (playback?.Controls?.IsPlayPauseToggleEnabled == true)
                return await session.TryTogglePlayPauseAsync();

            return playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                ? await session.TryPauseAsync()
                : await session.TryPlayAsync();
        }
        catch (Exception error) when (IsSessionError(error))
        {
            return false;
        }
    }

    private static bool IsSessionError(Exception error) =>
        error is COMException or UnauthorizedAccessException or InvalidOperationException or ObjectDisposedException;

    private void Publish(MediaState state)
    {
        State = state;
        Changed?.Invoke();
    }

    private void Unsubscribe()
    {
        if (_session is null)
            return;

        _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
        _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
    }

    public void Dispose()
    {
        _disposed = true;
        _metadataRevision++;
        if (_manager is not null)
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;

        Unsubscribe();
        _session = null;
        _manager = null;
    }
}

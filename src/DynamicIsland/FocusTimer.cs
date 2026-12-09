using System;

namespace DynamicIsland;

internal enum FocusPhase
{
    Ready,
    Running,
    Paused,
    Finished
}

internal sealed class FocusTimer(TimeProvider timeProvider)
{
    public const int DefaultMinutes = 25;
    private TimeSpan _remaining = TimeSpan.FromMinutes(DefaultMinutes);
    private long _startedAt;

    public FocusPhase Phase { get; private set; }
    public int DurationMinutes { get; private set; } = DefaultMinutes;

    public TimeSpan Remaining
    {
        get
        {
            if (Phase != FocusPhase.Running)
                return _remaining;

            var remaining = _remaining - timeProvider.GetElapsedTime(_startedAt);
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    public void Update()
    {
        if (Phase == FocusPhase.Running && Remaining == TimeSpan.Zero)
        {
            _remaining = TimeSpan.Zero;
            Phase = FocusPhase.Finished;
        }
    }

    public void Toggle()
    {
        Update();
        switch (Phase)
        {
            case FocusPhase.Running:
                _remaining = Remaining;
                Phase = FocusPhase.Paused;
                break;
            case FocusPhase.Finished:
                _remaining = TimeSpan.FromMinutes(DurationMinutes);
                goto case FocusPhase.Ready;
            case FocusPhase.Ready:
            case FocusPhase.Paused:
                _startedAt = timeProvider.GetTimestamp();
                Phase = FocusPhase.Running;
                break;
        }
    }

    public void SetDuration(int minutes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minutes);
        DurationMinutes = minutes;
        Reset();
    }

    public void Reset()
    {
        _remaining = TimeSpan.FromMinutes(DurationMinutes);
        Phase = FocusPhase.Ready;
    }
}

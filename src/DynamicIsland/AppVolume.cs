using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace DynamicIsland;

internal sealed class AppVolume : IDisposable
{
    private readonly List<(AudioSessionControl Session, SimpleAudioVolume Volume)> _sessions = [];

    public static AppVolume Open(string sourceAppId)
    {
        var result = new AppVolume();
        if (string.IsNullOrWhiteSpace(sourceAppId))
            return result;

        try
        {
            using var devices = new MMDeviceEnumerator();
            using var outputs = devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            var matchingProcess = new Dictionary<uint, bool>();
            foreach (var output in outputs)
            {
                using (output)
                    result.AddSessions(output, sourceAppId, matchingProcess);
            }
        }
        catch (Exception error) when (IsAudioUnavailable(error))
        {
            // An output device or the Windows audio service can disappear during enumeration.
        }

        return result;
    }

    private void AddSessions(MMDevice output, string sourceAppId, Dictionary<uint, bool> matchingProcess)
    {
        try
        {
            using var sessions = output.AudioSessionManager.Sessions;
            for (int index = 0; index < sessions.Count; index++)
            {
                AudioSessionControl? session = null;
                try
                {
                    session = sessions[index];
                    if (session.State == AudioSessionState.AudioSessionStateExpired || session.IsSystemSoundsSession)
                        continue;

                    uint processId = session.GetProcessID;
                    if (!matchingProcess.TryGetValue(processId, out bool matches))
                        matchingProcess[processId] = matches = MatchesSource(processId, sourceAppId);
                    if (matches)
                    {
                        _sessions.Add((session, session.SimpleAudioVolume));
                        session = null;
                    }
                }
                catch (Exception error) when (IsAudioUnavailable(error))
                {
                    // A stream can end before its volume control is opened.
                }
                finally
                {
                    session?.Dispose();
                }
            }
        }
        catch (Exception error) when (IsAudioUnavailable(error))
        {
            // Continue with other outputs when this output is disconnected.
        }
    }

    public int? Read()
    {
        int? inactiveLevel = null;
        foreach (var (session, control) in _sessions)
        {
            try
            {
                var state = session.State;
                if (state == AudioSessionState.AudioSessionStateExpired)
                    continue;

                int level = control.Mute ? 0 : (int)Math.Round(control.Volume * 100);
                if (state == AudioSessionState.AudioSessionStateActive)
                    return level;
                inactiveLevel ??= level;
            }
            catch (Exception error) when (IsAudioUnavailable(error))
            {
            }
        }

        return inactiveLevel;
    }

    public bool Set(int level)
    {
        bool applied = false;
        float volume = Math.Clamp(level, 0, 100) / 100f;
        foreach (var (session, control) in _sessions)
        {
            try
            {
                if (session.State == AudioSessionState.AudioSessionStateExpired)
                    continue;

                control.Volume = volume;
                if (volume > 0 && control.Mute)
                    control.Mute = false;
                applied = true;
            }
            catch (Exception error) when (IsAudioUnavailable(error))
            {
            }
        }

        return applied;
    }

    private static bool MatchesSource(uint processId, string sourceAppId)
    {
        if (processId is 0 or > int.MaxValue)
            return false;

        try
        {
            if (sourceAppId.Contains('!'))
            {
                using var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
                if (process.IsInvalid)
                    return false;

                const int MaxAppIdLength = 512;
                var appId = new StringBuilder(MaxAppIdLength);
                uint length = MaxAppIdLength;
                return GetApplicationUserModelId(process, ref length, appId) == 0 &&
                       string.Equals(sourceAppId, appId.ToString(), StringComparison.OrdinalIgnoreCase);
            }

            using var desktopProcess = Process.GetProcessById((int)processId);
            if (Path.IsPathFullyQualified(sourceAppId))
                return string.Equals(sourceAppId, desktopProcess.MainModule?.FileName, StringComparison.OrdinalIgnoreCase);

            string processName = desktopProcess.ProcessName;
            if (sourceAppId.Equals(processName, StringComparison.OrdinalIgnoreCase) ||
                sourceAppId.Equals(processName + ".exe", StringComparison.OrdinalIgnoreCase))
                return true;

            // Chromium web apps share their browser's Windows mixer entry.
            return processName.ToLowerInvariant() is "chrome" or "msedge" &&
                   sourceAppId.StartsWith(processName + "._crx_", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is ArgumentException or Win32Exception || IsAudioUnavailable(error))
        {
            return false;
        }
    }

    private static bool IsAudioUnavailable(Exception error) =>
        error is COMException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException;

    public void Dispose()
    {
        foreach (var (session, control) in _sessions)
        {
            control.Dispose();
            session.Dispose();
        }
        _sessions.Clear();
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint processId);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(SafeProcessHandle process, ref uint length, StringBuilder appId);
}

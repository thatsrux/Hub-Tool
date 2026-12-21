using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace HubTool;

public sealed record MixerEndpoint(string Id, string Name, string PhysicalId, DataFlow Flow)
{
    public override string ToString() => Name;
}

public sealed record MixerSource(string Key, string Name, string OutputName, float Volume, bool Muted, float Peak, int SessionCount);

/// <summary>
/// A deliberately passive Windows mixer: it controls existing Core Audio sessions but never
/// captures or renders microphone samples. This separation is what keeps the microphone out of
/// Discord's full-screen system-audio capture.
/// </summary>
public sealed class AudioMixerService : IDisposable
{
    private readonly MMDeviceEnumerator enumerator = new();
    private readonly HashSet<string> restoredSessions = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<MixerEndpoint> EnumerateEndpoints(DataFlow flow)
    {
        var result = new List<MixerEndpoint>();
        foreach (var endpoint in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
        using (endpoint)
        {
            var physical = "";
            try { physical = endpoint.Properties[PropertyKeys.PKEY_Device_ControllerDeviceId].Value?.ToString() ?? ""; }
            catch { }
            result.Add(new(endpoint.ID, endpoint.FriendlyName, physical, flow));
        }
        return result.OrderBy(e => e.Name).ToList();
    }

    public MixerEndpoint? GetWindowsDefault(DataFlow flow)
    {
        try
        {
            using var endpoint = enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            var physical = "";
            try { physical = endpoint.Properties[PropertyKeys.PKEY_Device_ControllerDeviceId].Value?.ToString() ?? ""; } catch { }
            return new(endpoint.ID, endpoint.FriendlyName, physical, flow);
        }
        catch { return null; }
    }

    public static MixerEndpoint? ResolveEndpoint(IEnumerable<MixerEndpoint> endpoints, MixerEndpointPreference preference)
    {
        var list = endpoints.ToList();
        return list.FirstOrDefault(e => e.Id.Equals(preference.Id, StringComparison.OrdinalIgnoreCase))
            ?? (preference.PhysicalId.Length == 0 ? null : list.FirstOrDefault(e => e.PhysicalId.Equals(preference.PhysicalId, StringComparison.OrdinalIgnoreCase)))
            ?? list.FirstOrDefault(e => e.Name.Equals(preference.Name, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsLikelyVirtual(MixerEndpoint endpoint)
    {
        var value = endpoint.Name.ToLowerInvariant();
        return value.Contains("virtual") || value.Contains("wave link") || value.Contains("wavelink")
            || value.Contains("chat mix") || value.Contains("stream mix") || value.Contains("voicemeeter")
            || value.Contains("vb-audio") || value.Contains("cable input") || value.Contains("cable output");
    }

    public static void Remember(MixerEndpointPreference preference, MixerEndpoint endpoint)
    {
        var sameDevice = preference.Id.Length == 0
            || preference.PhysicalId.Length > 0 && endpoint.PhysicalId.Length > 0
                && preference.PhysicalId.Equals(endpoint.PhysicalId, StringComparison.OrdinalIgnoreCase)
            || preference.Name.Equals(endpoint.Name, StringComparison.OrdinalIgnoreCase);
        if (!sameDevice) preference.HasLevel = false;
        preference.Id = endpoint.Id; preference.PhysicalId = endpoint.PhysicalId; preference.Name = endpoint.Name;
    }

    public (float Volume, bool Muted, float Peak) ReadEndpoint(MixerEndpoint endpoint)
    {
        using var device = enumerator.GetDevice(endpoint.Id);
        return (device.AudioEndpointVolume.MasterVolumeLevelScalar, device.AudioEndpointVolume.Mute,
            device.AudioMeterInformation.MasterPeakValue);
    }

    public void SetEndpoint(MixerEndpoint endpoint, float volume, bool muted)
    {
        if (!float.IsFinite(volume) || volume is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(volume));
        using var device = enumerator.GetDevice(endpoint.Id);
        device.AudioEndpointVolume.MasterVolumeLevelScalar = volume;
        device.AudioEndpointVolume.Mute = muted;
    }

    public float ReadMicrophonePeak(MixerEndpoint? microphone)
    {
        if (microphone == null) return 0;
        try { using var device = enumerator.GetDevice(microphone.Id); return device.AudioMeterInformation.MasterPeakValue; }
        catch { return 0; }
    }

    public IReadOnlyList<MixerSource> ReadSources(MixerEndpoint? selectedOutput, AudioMixerSettings settings, bool restoreSaved)
    {
        if (selectedOutput == null) return [];
        using var device = enumerator.GetDevice(selectedOutput.Id);
        var sessions = device.AudioSessionManager.Sessions;
        var snapshots = new List<(string Key, string Name, float Volume, bool Muted, float Peak)>();
        for (var i = 0; i < sessions.Count; i++)
        {
            using var session = sessions[i];
            if (session.State == AudioSessionState.AudioSessionStateExpired) continue;
            var key = SessionKey(session);
            var name = SessionName(session);
            var restoreKey = selectedOutput.Id + "|" + session.GetSessionInstanceIdentifier;
            if (restoreSaved && restoredSessions.Add(restoreKey) && settings.Sources.TryGetValue(key, out var saved))
            {
                session.SimpleAudioVolume.Volume = saved.Volume;
                session.SimpleAudioVolume.Mute = saved.Muted;
            }
            snapshots.Add((key, name, session.SimpleAudioVolume.Volume, session.SimpleAudioVolume.Mute,
                SafePeak(session)));
        }
        return snapshots.GroupBy(s => s.Key, StringComparer.OrdinalIgnoreCase).Select(group =>
        {
            var first = group.First();
            return new MixerSource(group.Key, first.Name, selectedOutput.Name, first.Volume,
                group.All(s => s.Muted), group.Max(s => s.Peak), group.Count());
        }).OrderByDescending(s => s.Peak).ThenBy(s => s.Name).ToList();
    }

    public void SetSource(MixerEndpoint output, string key, float volume, bool muted)
    {
        if (!float.IsFinite(volume) || volume is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(volume));
        using var device = enumerator.GetDevice(output.Id);
        var sessions = device.AudioSessionManager.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        using (var session = sessions[i])
        {
            if (!SessionKey(session).Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            session.SimpleAudioVolume.Volume = volume;
            session.SimpleAudioVolume.Mute = muted;
        }
    }

    internal static string NormalizeSourceKey(string? processName, string sessionIdentifier, bool systemSounds) =>
        systemSounds ? "system-sounds" : !string.IsNullOrWhiteSpace(processName) ? "process:" + processName.ToLowerInvariant()
        : "session:" + sessionIdentifier.ToLowerInvariant();

    private static string SessionKey(AudioSessionControl session)
    {
        string? processName = null;
        try { if (session.GetProcessID != 0) using (var process = Process.GetProcessById((int)session.GetProcessID)) processName = process.ProcessName; }
        catch { }
        return NormalizeSourceKey(processName, session.GetSessionIdentifier ?? "unknown", session.IsSystemSoundsSession);
    }

    private static string SessionName(AudioSessionControl session)
    {
        if (session.IsSystemSoundsSession) return "Suoni di sistema";
        if (!string.IsNullOrWhiteSpace(session.DisplayName)) return session.DisplayName;
        try { if (session.GetProcessID != 0) using (var process = Process.GetProcessById((int)session.GetProcessID)) return process.ProcessName; }
        catch { }
        return "Sorgente audio";
    }

    private static float SafePeak(AudioSessionControl session)
    {
        try { return session.AudioMeterInformation.MasterPeakValue; } catch { return 0; }
    }

    public void ForgetRestoredSessions() => restoredSessions.Clear();
    public void Dispose() => enumerator.Dispose();
}

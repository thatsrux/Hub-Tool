using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.ComponentModel;

namespace HubTool;

public sealed class Device : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private float? volume;
    private bool muted;
    public void NotifyValues() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Values)));
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string ProductName { get; set; } = "";
    public string ContainerId { get; set; } = "";
    public string PhysicalId { get; set; } = "";
    public int AudioFormFactor { get; set; } = -1;
    [JsonIgnore] public string Category => PeripheralCatalog.Category(this);
    [JsonIgnore] public string TypeLabel => PeripheralCatalog.Icon(this) switch
    {
        "headphones" => "Cuffie", "speaker" => "Altoparlanti", "microphone" => "Microfono", "keyboard" => "Tastiera", "mouse" => "Mouse",
        "monitor" => "Monitor", "camera" => "Videocamera", "light" => "Illuminazione", "printer" => "Stampante", "scanner" => "Scanner", "drive" => "Memoria USB", "gamepad" => "Gamepad", _ => "Hub USB"
    };
    [JsonIgnore] public System.Windows.Media.Geometry IconGeometry => DeviceIcons.For(PeripheralCatalog.Icon(this));
    [JsonIgnore] public System.Windows.Media.Brush IconBrush => DeviceIcons.Accent(PeripheralCatalog.Icon(this));
    public bool Connected { get; set; }
    public bool Overlay { get; set; }
    public bool Restore { get; set; }
    public float? Volume { get => volume; set { if (volume == value) return; volume = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Volume))); } }
    public bool Muted { get => muted; set { if (muted == value) return; muted = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Muted))); } }
    public Dictionary<string, double> Values { get; set; } = new();
    public Dictionary<string, double> ControlMemory { get; set; } = new();
    public DeviceRequest? Pending { get; set; }
    public List<DeviceControl> Controls { get; set; } = new();
    public List<CameraImageProfile> CameraProfiles { get; set; } = new();
    public string Manufacturer { get; set; } = "";
    public string Driver { get; set; } = "";
    public string Error { get; set; } = "";
    [JsonIgnore] public string Status => (Connected ? "Collegato" : "Scollegato · in memoria") + (Pending != null ? " · impostazioni in attesa" : "");
}

public sealed class DeviceRequest
{
    public AudioSetting? Audio { get; set; }
    public Dictionary<string, double> Controls { get; set; } = new();
    public static DeviceRequest Snapshot(Device device) => new()
    {
        Audio = device.Volume.HasValue ? new AudioSetting { Volume = device.Volume.Value, Muted = device.Muted } : null,
        Controls = device.Values.Where(kv => kv.Key != "decibels").ToDictionary(kv => kv.Key, kv => kv.Value)
    };
}

public sealed record DeviceControl(string Id, string Label, double Min, double Max, double Step, string Unit = "", bool Toggle = false);
public sealed class CameraImageProfile
{
    public string Name { get; set; } = "";
    public Dictionary<string, double> Values { get; set; } = new();
    public DateTime SavedAt { get; set; } = DateTime.Now;
    public override string ToString() => Name;
}
public sealed class AudioSetting { public float Volume { get; set; } public bool Muted { get; set; } }
public sealed class MixerEndpointPreference
{
    public string Id { get; set; } = "";
    public string PhysicalId { get; set; } = "";
    public string Name { get; set; } = "";
    public bool HasLevel { get; set; }
    public float Volume { get; set; } = 1;
    public bool Muted { get; set; }
}
public sealed class MixerSourceSetting
{
    public float Volume { get; set; } = 1;
    public bool Muted { get; set; }
}
public sealed class AudioMixerSettings
{
    public MixerEndpointPreference Microphone { get; set; } = new();
    public MixerEndpointPreference Output { get; set; } = new();
    public Dictionary<string, MixerSourceSetting> Sources { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool LocalMicrophoneMonitoring { get; set; }
}
public sealed class Shortcut
{
    public string Gesture { get; set; } = "Ctrl+Alt+H";
    public string Action { get; set; } = "toggle-overlay";
    public string DeviceId { get; set; } = "";
    public string Control { get; set; } = "";
    public double Value { get; set; }
    public string Target { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string Label { get; set; } = "Mostra/nascondi overlay";
    public override string ToString() => Gesture + "   →   " + Label;
}

public sealed class Settings
{
    public List<Device> Devices { get; set; } = new();
    public List<Shortcut> Shortcuts { get; set; } = new() { new() };
    public bool OverlayEnabled { get; set; }
    public double? OverlayLeft { get; set; }
    public double? OverlayTop { get; set; }
    public string OverlayOrientation { get; set; } = "Horizontal";
    public double OverlayIconSize { get; set; } = 50;
    public double OverlayOpacity { get; set; } = .96;
    public bool OverlayAutoCollapse { get; set; } = true;
    public bool OverlayAlwaysOnTop { get; set; } = true;
    public List<string> HiddenDeviceIds { get; set; } = new();
    public List<string> RemovedDeviceIds { get; set; } = new();
    public AudioMixerSettings Mixer { get; set; } = new();
    [JsonIgnore] public string RecoveryNotice { get; set; } = "";
    public static string? DataDirectoryOverride { get; set; }
    public static string Folder => DataDirectoryOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HubTool");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private string? lastSavedJson;

    public static Settings Load()
    {
        var path = Path.Combine(Folder, "settings.json");
        if (!File.Exists(path)) return new();
        try
        {
            var state = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? throw new JsonException("Dati vuoti");
            foreach (var shortcut in state.Shortcuts.Where(s => s.Action == "overlay"))
            {
                shortcut.Action = "toggle-overlay";
                if (shortcut.Label == "Overlay" || shortcut.Label.StartsWith("Mostra e focalizza", StringComparison.OrdinalIgnoreCase)) shortcut.Label = "Mostra/nascondi overlay";
            }
            state.Shortcuts.RemoveAll(s => s.Action.StartsWith("profile:", StringComparison.Ordinal));
            state.Validate();
            return state;
        }
        catch (JsonException)
        {
            var backup = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N")[..6];
            File.Copy(path, backup);
            return new() { RecoveryNotice = "Preferenze non leggibili. Copia conservata in " + backup };
        }
    }

    public void Validate()
    {
        if (Devices == null || Shortcuts == null || HiddenDeviceIds == null || RemovedDeviceIds == null || Mixer == null
            || Mixer.Microphone == null || Mixer.Output == null || Mixer.Sources == null) throw new JsonException("Collezioni mancanti");
        if (Devices.Any(d => d == null || string.IsNullOrEmpty(d.Id) || d.Name == null || d.Kind == null || d.Values == null || d.ControlMemory == null || d.Controls == null || d.CameraProfiles == null
            || d.Values.Any(v => !double.IsFinite(v.Value)) || d.ControlMemory.Any(v => !double.IsFinite(v.Value))
            || d.CameraProfiles.Any(p => p == null || string.IsNullOrWhiteSpace(p.Name) || p.Values == null || p.Values.Values.Any(v => !double.IsFinite(v)))
            || d.Volume is float volume && (!float.IsFinite(volume) || volume < 0 || volume > 1)))
            throw new JsonException("Dispositivo non valido");
        if (Devices.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Devices.Count)
            throw new JsonException("ID duplicati");
        if (HiddenDeviceIds.Any(string.IsNullOrWhiteSpace) || HiddenDeviceIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() != HiddenDeviceIds.Count)
            throw new JsonException("Elenco dispositivi dimenticati non valido");
        if (RemovedDeviceIds.Any(string.IsNullOrWhiteSpace) || RemovedDeviceIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() != RemovedDeviceIds.Count)
            throw new JsonException("Elenco dispositivi rimossi non valido");
        if (Devices.Any(d => d.Controls.Any(c => c == null || string.IsNullOrEmpty(c.Id) || c.Label == null || !double.IsFinite(c.Min)
            || !double.IsFinite(c.Max) || !double.IsFinite(c.Step) || c.Max < c.Min || c.Step <= 0)
            || d.Controls.Select(c => c.Id).Distinct().Count() != d.Controls.Count))
            throw new JsonException("Descrittori dei controlli non validi");
        if (Devices.Any(d => d.Pending != null && (d.Pending.Controls == null || d.Pending.Controls.Values.Any(v => !double.IsFinite(v))
            || d.Pending.Audio is { } a && (!float.IsFinite(a.Volume) || a.Volume < 0 || a.Volume > 1))))
            throw new JsonException("Impostazioni in attesa non valide");
        if (Shortcuts.Any(s => s == null || s.Gesture == null || s.Action == null || !double.IsFinite(s.Value))) throw new JsonException("Shortcut non valida");
        if (Mixer.Sources.Any(s => string.IsNullOrWhiteSpace(s.Key) || s.Value == null || !float.IsFinite(s.Value.Volume)
            || s.Value.Volume is < 0 or > 1)) throw new JsonException("Mixer audio non valido");
        if (!float.IsFinite(Mixer.Microphone.Volume) || Mixer.Microphone.Volume is < 0 or > 1
            || !float.IsFinite(Mixer.Output.Volume) || Mixer.Output.Volume is < 0 or > 1) throw new JsonException("Endpoint mixer non valido");
        if (OverlayLeft.HasValue && !double.IsFinite(OverlayLeft.Value) || OverlayTop.HasValue && !double.IsFinite(OverlayTop.Value)) throw new JsonException("Posizione overlay non valida");
        if (OverlayOrientation is not ("Horizontal" or "Vertical") || !double.IsFinite(OverlayIconSize) || OverlayIconSize is < 42 or > 68
            || !double.IsFinite(OverlayOpacity) || OverlayOpacity is < .6 or > 1) throw new JsonException("Preferenze overlay non valide");
    }

    public void Save()
    {
        Validate();
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, "settings.json");
        var json = JsonSerializer.Serialize(this, JsonOptions);
        if (json == lastSavedJson && File.Exists(path)) return;
        File.WriteAllText(path + ".tmp", json);
        File.Move(path + ".tmp", path, true);
        lastSavedJson = json;
    }
}

using System.Text.Json;
namespace WindowsSoundNotifier.Core;
public sealed class Rule
{
    public string AppId { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
    public bool RequireAcknowledgement { get; set; }
    public string Sound { get; set; } = "";
    public int Volume { get; set; } = 40;
}
public sealed class Settings
{
    public int Version { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    // Used when the standard speaker is missing, e.g. the laptop's own speakers when undocked. Empty: silent instead.
    public string FallbackDeviceId { get; set; } = "";
    public string FallbackDeviceName { get; set; } = "";
    public string Sound { get; set; } = "";
    public int Volume { get; set; } = 40;
    public bool UnknownEnabled { get; set; }
    public string AcknowledgementCorner { get; set; } = "BottomLeft";
    public string AcknowledgementScreen { get; set; } = "";
    public List<Rule> Rules { get; set; } = [];
    public List<PendingNotice> Pending { get; set; } = [];
    public List<WatchedApp> WatchedApps { get; set; } = [];
    public int WatchIntervalMinutes { get; set; } = AppWatch.DefaultIntervalMinutes;
    // Meeting recording. Empty folder: Videos\Skärminspelningar. Microphone: see RecordingMicrophone.
    public string RecordingFolder { get; set; } = "";
    public string RecordingMicrophoneId { get; set; } = "";
    public string RecordingMicrophoneName { get; set; } = "";
    // Where the recording indicator was dragged to; null: top centre of the primary screen.
    public int? RecordingIndicatorX { get; set; }
    public int? RecordingIndicatorY { get; set; }
    // The file being recorded, saved when a recording starts and cleared when it is finished. Still set at startup:
    // Notifier was closed or crashed while recording, and the file is repaired and named then.
    public string ActiveRecording { get; set; } = "";
    public void Validate()
    {
        if (Version != 1 || Rules == null || Rules.Any(r => r == null || string.IsNullOrWhiteSpace(r.AppId))) throw new InvalidDataException("Ogiltig inställningsversion eller regler.");
        if (Rules.Select(r => r.AppId).Distinct().Count() != Rules.Count) throw new InvalidDataException("Dubbla app-ID:n.");
        DeviceId ??= ""; DeviceName ??= ""; FallbackDeviceId ??= ""; FallbackDeviceName ??= ""; Sound = SoundPaths.Normalize(Sound); Volume = Math.Clamp(Volume, 0, 100);
        if (AcknowledgementCorner is not ("BottomLeft" or "BottomRight" or "TopLeft" or "TopRight")) AcknowledgementCorner="BottomLeft";
        AcknowledgementScreen ??= "";
        RecordingFolder ??= ""; RecordingMicrophoneId ??= ""; RecordingMicrophoneName ??= ""; ActiveRecording ??= "";
        Pending ??= [];
        foreach (var p in Pending) if (p != null) { p.Title ??= ""; p.Body ??= ""; p.Attribution ??= ""; p.Site ??= ""; p.Image ??= ""; }
        if (Pending.Any(p => p == null || string.IsNullOrWhiteSpace(p.Key) || string.IsNullOrWhiteSpace(p.AppId)) || Pending.Select(p => p.Key).Distinct().Count() != Pending.Count) throw new InvalidDataException("Ogiltiga kvittensposter.");
        foreach (var r in Rules) { r.Volume = Math.Clamp(r.Volume, 0, 100); r.Sound = SoundPaths.Normalize(r.Sound); }
        AppWatch.Validate(this);
    }
    public Rule Discover(Notice n)
    {
        var rule = Rules.FirstOrDefault(r => r.AppId == n.AppId);
        if (rule != null) { rule.Name = n.Name; return rule; }
        rule = new() { AppId = n.AppId, Name = n.Name, Enabled = UnknownEnabled, Volume = Volume };
        Rules.Add(rule); return rule;
    }
}
// Bundled sounds live in the package's install folder, whose name contains the version
// (C:\Program Files\WindowsApps\WindowsSoundNotifier.Local_0.5.7.1_x64__...\sounds\x.wav). Windows removes that folder on
// update, so such paths are stored relative to the app (sounds\x.wav) and resolved against the current install folder.
public static class SoundPaths
{
    const string PackagePrefix = "WindowsSoundNotifier.Local_";
    public static string Normalize(string? path)
    {
        path = (path ?? "").Trim();
        if (!Path.IsPathRooted(path)) return path;
        var folder = Path.GetDirectoryName(path);
        var package = folder == null ? null : Path.GetDirectoryName(folder);
        var apps = package == null ? null : Path.GetDirectoryName(package);
        var bundled = folder != null && package != null && apps != null
            && Path.GetFileName(folder).Equals("sounds", StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(package).StartsWith(PackagePrefix, StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(apps).Equals("WindowsApps", StringComparison.OrdinalIgnoreCase);
        return bundled ? Path.Combine("sounds", Path.GetFileName(path)) : path;
    }
}
public sealed class SettingsStore(string path)
{
    public string? Warning { get; private set; }
    public Settings Load()
    {
        if (!File.Exists(path)) return new();
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? throw new InvalidDataException("Tom inställningsfil.");
            s.Validate(); return s;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Warning = "Inställningar återställda: " + ex.Message;
            File.Copy(path, path + ".recovered-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff"));
            return new();
        }
    }
    public void Save(Settings s)
    {
        s.Validate(); Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(path + ".tmp", path, true);
    }
}
public readonly record struct Notice(string AppId, string Name, uint Id, DateTimeOffset Created, string Title = "", string Body = "")
{
    public string Key => $"{AppId}|{Id}|{Created.UtcTicks}";
}
// Some senders post the same toast twice within a second (e.g. a web app open in two Chrome tabs).
// Same app and identical visible text created within the window counts as one notice.
// Notices without readable text are never treated as duplicates. Feed notices in creation order.
public sealed class DuplicateFilter(TimeSpan window)
{
    readonly Dictionary<string, DateTimeOffset> first = [];
    public void Reset() => first.Clear();
    public bool IsDuplicate(Notice n)
    {
        if (n.Title.Length == 0 && n.Body.Length == 0) return false;
        foreach (var stale in first.Where(p => p.Value < n.Created - window).Select(p => p.Key).ToList()) first.Remove(stale);
        var key = n.AppId + "\0" + n.Title + "\0" + n.Body;
        if (first.TryGetValue(key, out var created) && (n.Created - created).Duration() <= window) return true;
        first[key] = n.Created;
        return false;
    }
}
public sealed class NoticeTracker
{
    readonly HashSet<string> seen = [];
    readonly Queue<string> order = [];
    bool initialized;
    public void Reset() { seen.Clear(); order.Clear(); initialized = false; }
    public List<Notice> Observe(IEnumerable<Notice> notices)
    {
        var fresh = new List<Notice>();
        foreach (var n in notices) if (seen.Add(n.Key)) { order.Enqueue(n.Key); if (initialized) fresh.Add(n); }
        initialized = true;
        while (order.Count > 50000) seen.Remove(order.Dequeue());
        return fresh;
    }
}

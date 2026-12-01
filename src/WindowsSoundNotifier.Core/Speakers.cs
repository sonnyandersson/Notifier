using System.Text.RegularExpressions;
namespace WindowsSoundNotifier.Core;
public sealed record AudioEndpoint(string Id, string Name);
public sealed record SpeakerChoice(AudioEndpoint? Standard, AudioEndpoint? Fallback)
{
    // The standard speaker when connected (docked), otherwise the reserve (undocked), otherwise none: silent.
    public AudioEndpoint? Use => Standard ?? Fallback;
    public bool UsingFallback => Standard == null && Fallback != null;
}
// A monitor's speaker behind a dock ("HP M24 (4- HD Audio Driver for Display Audio)") is a Windows endpoint per dock/GPU
// port, not per monitor. After undocking, the monitor can come back on another port: the saved endpoint ID then names a
// different monitor (or none), and the monitor itself has a new ID and sometimes a new instance number ("4-"). The chosen
// speaker is therefore remembered by name as well, and found again by name.
public static partial class Speakers
{
    [GeneratedRegex(@"(^|\()\s*\d+\s*-\s*")] private static partial Regex InstanceNumber();
    public static string Key(string? name) => InstanceNumber().Replace((name ?? "").Trim(), "$1").Trim();
    public static bool Same(string? a, string? b) => Key(a).Equals(Key(b), StringComparison.OrdinalIgnoreCase);
    // The saved speaker among the active endpoints, or null: never another speaker, even one that now has the saved ID.
    public static AudioEndpoint? Resolve(string? id, string? name, IEnumerable<AudioEndpoint> active)
    {
        var list = active.ToList();
        if (string.IsNullOrWhiteSpace(name)) return string.IsNullOrWhiteSpace(id) ? null : list.FirstOrDefault(e => e.Id == id);
        var matches = list.Where(e => Same(e.Name, name)).ToList();
        return matches.FirstOrDefault(e => e.Id == id) ?? matches.FirstOrDefault();
    }
    // Finds both speakers among the active endpoints and stores any new ID they came back with.
    public static SpeakerChoice Choose(Settings settings, IEnumerable<AudioEndpoint> active)
    {
        var list = active.ToList();
        var standard = Resolve(settings.DeviceId, settings.DeviceName, list);
        if (standard != null) { settings.DeviceId = standard.Id; settings.DeviceName = standard.Name; }
        var fallback = settings.FallbackDeviceId.Length + settings.FallbackDeviceName.Length == 0 ? null : Resolve(settings.FallbackDeviceId, settings.FallbackDeviceName, list);
        if (fallback != null) { settings.FallbackDeviceId = fallback.Id; settings.FallbackDeviceName = fallback.Name; }
        return new(standard, fallback);
    }
}

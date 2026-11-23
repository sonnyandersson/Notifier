using System.Text.Json.Serialization;
namespace WindowsSoundNotifier.Core;

// A program that should always be running, e.g. Slack. Checked periodically and started when missing.
public sealed class WatchedApp
{
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = "";
    // Process name without ".exe", as shown in Task Manager's details tab.
    public string ProcessName { get; set; } = "";
    // Either an app ID from the Start menu (packaged apps, e.g. "91750D7E.Slack_8she8kybcnzg4!Slack") or a full .exe path.
    public string Launch { get; set; } = "";
    // Result of the latest check this session; never saved.
    [JsonIgnore] public string Status { get; set; } = "";
}

public static class AppWatch
{
    public const int DefaultIntervalMinutes = 50, MinIntervalMinutes = 5, MaxIntervalMinutes = 1440;
    // First check shortly after Notifier starts, so Windows autostart programs get a chance to start on their own.
    public static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(2);

    public static string NormalizeProcessName(string? name)
    {
        name = (name ?? "").Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    // Packaged apps are started by app ID; everything else is a path to an executable.
    public static bool IsAppId(string launch) => launch.Contains('!') && !launch.Contains('\\') && !launch.Contains('/') && !launch.Contains(':');

    public static List<WatchedApp> Missing(IEnumerable<WatchedApp> apps, IEnumerable<string> runningProcessNames)
    {
        var running = runningProcessNames.Select(NormalizeProcessName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return apps.Where(a => a.Enabled && !running.Contains(a.ProcessName)).ToList();
    }

    public static bool Contains(IEnumerable<WatchedApp> apps, string processName) =>
        apps.Any(a => string.Equals(a.ProcessName, NormalizeProcessName(processName), StringComparison.OrdinalIgnoreCase));

    // Unusable entries are dropped rather than resetting all settings.
    public static void Validate(Settings s)
    {
        s.WatchedApps ??= [];
        s.WatchedApps.RemoveAll(a => a == null || string.IsNullOrWhiteSpace(a.ProcessName) || string.IsNullOrWhiteSpace(a.Launch));
        foreach (var a in s.WatchedApps) { a.Name ??= ""; a.ProcessName = NormalizeProcessName(a.ProcessName); a.Launch = a.Launch.Trim(); if (a.Name.Length == 0) a.Name = a.ProcessName; }
        s.WatchIntervalMinutes = Math.Clamp(s.WatchIntervalMinutes, MinIntervalMinutes, MaxIntervalMinutes);
    }
}

// Wall-clock schedule: after sleep or a long pause the check runs once, never as a catch-up burst.
public sealed class WatchSchedule(DateTimeOffset next)
{
    public DateTimeOffset Next { get; private set; } = next;
    public DateTimeOffset? Last { get; private set; }
    public bool Due(DateTimeOffset now) => now >= Next;
    public void Checked(DateTimeOffset now, int minutes) { Last = now; Next = now + TimeSpan.FromMinutes(minutes); }
    // A changed interval applies from the latest check, but never schedules a check in the past.
    public void Reschedule(DateTimeOffset now, int minutes)
    {
        if (Last is not { } last) return;
        var next = last + TimeSpan.FromMinutes(minutes);
        Next = next < now ? now : next;
    }
}

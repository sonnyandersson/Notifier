namespace WindowsSoundNotifier.Core;

public sealed class PendingNotice
{
    public string Key { get; set; } = "";
    public string AppId { get; set; } = "";
    public string Name { get; set; } = "";
    // Visible text from the original Windows notification, kept only until acknowledged.
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    // From the toast XML: attribution line (e.g. the website), originating site and a private copy of its icon.
    public string Attribution { get; set; } = "";
    public string Site { get; set; } = "";
    public string Image { get; set; } = "";
    public uint NotificationId { get; set; }
    public DateTimeOffset Created { get; set; }
    public DateTimeOffset Received { get; set; }
    public int LastReminderSlot { get; set; }
    public bool SoundExpired(DateTimeOffset now) => now - Received >= TimeSpan.FromMinutes(30);
    // Next reminder time, or null when reminders have ended (mirrors Reminders.TakeDue).
    public DateTimeOffset? NextReminder(DateTimeOffset now)
    {
        var age = now - Received; if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        var next = Received + TimeSpan.FromMinutes(3 * (Math.Max((int)(age.TotalMinutes / 3), LastReminderSlot) + 1));
        return next - Received >= TimeSpan.FromMinutes(30) ? null : next;
    }
}

public static class Reminders
{
    public static bool Add(Settings settings, Notice notice, DateTimeOffset now)
    {
        if (settings.Pending.Any(p => p.Key == notice.Key)) return false;
        settings.Pending.Add(new() { Key=notice.Key,AppId=notice.AppId,Name=notice.Name,Title=notice.Title,Body=notice.Body,NotificationId=notice.Id,Created=notice.Created,Received=now });
        return true;
    }

    // Each notification has its own schedule. Missed intervals coalesce to one reminder,
    // never a catch-up burst after sleep or restart. At 30 minutes there is no sound.
    public static List<PendingNotice> TakeDue(Settings settings, DateTimeOffset now)
    {
        var due = new List<PendingNotice>();
        foreach (var p in settings.Pending)
        {
            var age = now-p.Received;
            if (age < TimeSpan.FromMinutes(3) || p.SoundExpired(now)) continue;
            var slot = (int)(age.TotalMinutes/3);
            if (slot <= p.LastReminderSlot) continue;
            p.LastReminderSlot=slot;
            due.Add(p);
        }
        return due;
    }

    public static bool Acknowledge(Settings settings,string key) => settings.Pending.RemoveAll(p => p.Key == key)>0;
}

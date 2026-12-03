using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using Windows.ApplicationModel;

namespace WindowsSoundNotifier.ListenerTest;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var mutex = new Mutex(true, @"Local\WindowsSoundNotifier.Local", out var first);
        if (!first) { MessageBox.Show("Windows Sound Notifier körs redan i systemfältet."); return; }
        var background = Environment.GetCommandLineArgs().Contains("--background");
        try { background |= Windows.ApplicationModel.AppInstance.GetActivatedEventArgs()?.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask; } catch { }
        // A crash while recording: close the file properly if possible and sound the alarm. The file is named at the next start.
        AppDomain.CurrentDomain.UnhandledException += (_, _) => RecordingCrashed();
        try { Application.Run(new MainForm(background)); }
        catch (Exception ex) { RecordingCrashed(); MessageBox.Show(ex.Message, "Windows Sound Notifier – startfel"); }
    }

    static void RecordingCrashed()
    {
        if (Recorder.Current is not { } recorder) return;
        try { recorder.Abort(); } catch { }
        RecordingCues.PlayBlocking(Cue.Alarm);
    }
}

internal sealed class ListenerForm : Form
{
    readonly TextBox log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, WordWrap = false };
    readonly Button request = new() { Text = "Begär Windows-behörighet och starta lyssnare", Dock = DockStyle.Top, Height = 40 };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    readonly HashSet<string> seen = [];
    Dictionary<string, string> current = [];
    UserNotificationListener? listener;
    bool busy, baseline, subscribed;

    public ListenerForm()
    {
        Text = "Windows Sound Notifier – Fas B: notifieringstest";
        ClientSize = new Size(1000, 550);
        Controls.Add(log);
        var sendTest = new Button { Text = "Skicka lokal Windows-testavisering", Dock = DockStyle.Top, Height = 36 };
        Controls.Add(sendTest);
        Controls.Add(request);
        sendTest.Click += (_, _) =>
        {
            try
            {
                var xml = new Windows.Data.Xml.Dom.XmlDocument();
                xml.LoadXml("<toast><visual><binding template=\"ToastGeneric\"><text>Windows Sound Notifier</text><text>Lokal testavisering för att verifiera lyssnaren.</text></binding></visual><audio silent=\"true\"/></toast>");
                ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(xml));
                Write("Lokal Windows-testavisering skickad (utan ursprungsljud).");
            }
            catch (Exception ex) { Write($"Testavsändarfel: 0x{ex.HResult:X8} {ex.Message}"); }
        };
        request.Click += async (_, _) => await StartAsync();
        timer.Tick += async (_, _) => await SyncAsync();
        Shown += async (_, _) =>
        {
            try { Write($"Paketidentitet: {Package.Current.Id.FullName}"); }
            catch (Exception ex) { Write($"Ingen paketidentitet: 0x{ex.HResult:X8}. Starta den installerade paketversionen."); }
            Write("Endast avsändare, app-ID, tid och teknisk status läses. Ingen meddelandetext.");
            try
            {
                listener = UserNotificationListener.Current;
                if (listener.GetAccessStatus() == UserNotificationListenerAccessStatus.Allowed) await StartAsync();
            }
            catch (Exception ex) { Write($"Statusfel: 0x{ex.HResult:X8} {ex.Message}"); }
        };
        FormClosed += (_, _) => { timer.Stop(); timer.Dispose(); if (subscribed && listener != null) listener.NotificationChanged -= Changed; };
    }

    void Write(string text)
    {
        if (IsDisposed) return;
        if (log.Lines.Length > 500) log.Clear();
        log.AppendText($"{DateTimeOffset.Now:O} {text}{Environment.NewLine}");
    }

    async Task StartAsync()
    {
        request.Enabled = false;
        try
        {
            listener ??= UserNotificationListener.Current;
            // Called directly from the WinForms UI event, never Task.Run.
            var access = listener.GetAccessStatus();
            if (access != UserNotificationListenerAccessStatus.Allowed) access = await listener.RequestAccessAsync();
            Write($"RequestAccessAsync: {access}; GetAccessStatus: {listener.GetAccessStatus()}");
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                Write("Åtkomst saknas. Vid nekad åtkomst: Inställningar → Sekretess och säkerhet → Aviseringar. Godkänn själv i Windows.");
                return;
            }
            if (!subscribed)
            {
                try { listener.NotificationChanged += Changed; subscribed = true; Write("NotificationChanged registrerad."); }
                catch (Exception ex) { Write($"NotificationChanged stöds inte här: 0x{ex.HResult:X8} {ex.Message}. Dokumenterad GetNotificationsAsync används varannan sekund."); }
            }
            await SyncAsync();
            timer.Start();
        }
        catch (Exception ex) { Write($"Startfel: 0x{ex.HResult:X8} {ex.Message}"); }
        finally { request.Enabled = true; }
    }

    void Changed(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(async () => { Write($"NotificationChanged: {args.ChangeKind}; ID={args.UserNotificationId}"); await SyncAsync(); }); }
        catch (InvalidOperationException) { }
    }

    async Task SyncAsync()
    {
        if (busy || listener == null) return;
        busy = true;
        try
        {
            var access = listener.GetAccessStatus();
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                timer.Stop(); baseline = false; current.Clear(); seen.Clear();
                Write($"Behörighet: {access}. Lyssnaren pausad."); return;
            }
            var notifications = await listener.GetNotificationsAsync(NotificationKinds.Toast);
            var next = new Dictionary<string, string>();
            foreach (var n in notifications)
            {
                try
                {
                    var id = n.AppInfo.AppUserModelId;
                    var name = n.AppInfo.DisplayInfo.DisplayName;
                    var key = $"{id}|{n.Id}|{n.CreationTime.UtcTicks}";
                    var metadata = $"{name}; app-ID={id}; ID={n.Id}; skapad={n.CreationTime:O}";
                    next[key] = metadata;
                    if (seen.Add(key)) Write($"{(baseline ? "NY" : "UTGÅNGSLÄGE")}: {metadata}");
                }
                catch (Exception ex) { Write($"Metadatafel ID={n.Id}: 0x{ex.HResult:X8}"); }
            }
            foreach (var removed in current.Keys.Except(next.Keys)) Write($"BORTTAGEN: {current[removed]}");
            current = next;
            if (!baseline) { Write($"Utgångsläge etablerat: {next.Count} aviseringar. Inga ljud spelas i fas B."); baseline = true; }
            // Diagnostic probe bounds memory; final engine will use a timed deduplication cache.
            if (seen.Count > 10000) { seen.Clear(); seen.UnionWith(current.Keys); }
        }
        catch (Exception ex) { Write($"Läsfel: 0x{ex.HResult:X8} {ex.Message}"); }
        finally { busy = false; }
    }
}

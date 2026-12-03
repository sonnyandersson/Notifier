using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using WindowsSoundNotifier.Core;

namespace WindowsSoundNotifier.ListenerTest;

// "Inspelning" tab: records a meeting's sound, what you hear plus your microphone, to a WAV file that mp42txt
// transcribes. While recording, a bar stays on top of all windows (also with Notifier minimised) and the tray icon has a
// red dot. Sound cues mark start and end in the headset and in the notification speaker. A recording that stops by
// itself, or that was cut off when Notifier closed or crashed, sounds an alarm and shows a red bar until OK is clicked.
internal sealed partial class MainForm
{
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;
    static readonly TimeSpan WarnAfter = TimeSpan.FromSeconds(10), HungAfter = TimeSpan.FromSeconds(5);
    const int LiveAlarms = 30, RecoveredAlarms = 2; // repeats every 20 s: ten minutes for a live failure

    readonly RecordingIndicator indicator = new();
    readonly System.Windows.Forms.Timer recordingTimer = new() { Interval = 250 };
    readonly System.Windows.Forms.Timer alarmTimer = new() { Interval = 20000 };
    readonly Button recordButton = new() { AutoSize = false, Size = new(300, 50), Font = new Font("Segoe UI", 12, FontStyle.Bold) };
    readonly Label recordStatus = new() { AutoSize = true };
    readonly LevelMeter systemMeter = new("Datorns ljud – de andra i mötet") { Size = new(460, 30) };
    readonly LevelMeter micMeter = new("Mikrofon – din röst") { Size = new(460, 30) };
    readonly Label systemSource = new() { AutoSize = true }, micSource = new() { AutoSize = true };
    readonly Label lastRecording = new() { AutoSize = true, Text = "Ingen inspelning ännu i den här sessionen." };
    readonly ComboBox micChoice = new() { Width = 460, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Label folderLabel = new() { AutoSize = true };
    Recorder? recorder;
    TabPage? recordingPage;
    ToolStripMenuItem? recordMenu;
    Icon? recordingIcon;
    string lastRecordingPath = "";
    bool recordingBusy, problemWarned, hungAlarm;
    int recordingTicks, alarmsLeft;
    DateTime? problemSince;

    TabPage BuildRecordingTab()
    {
        recordingPage = new TabPage("Inspelning");
        recordButton.Click += async (_, _) => await ToggleRecording();
        var record = Appearance.Card("Spela in ett möte",
            "Spelar in datorns ljud (det du hör i headset eller högtalare) och din mikrofon till en fil för transkribering. Minimera gärna Notifier: en ruta överst på skärmen visar hela tiden att inspelningen pågår och att ljud kommer in.",
            [recordButton, recordStatus, systemMeter, systemSource, micMeter, micSource, lastRecording, Row(Button("Visa i mappen", ShowLastRecording))]);
        var options = Appearance.Card("Inställningar", "Gäller nästa inspelning. Mikrofonen kan bytas under inspelningen.",
        [
            new Label { Text = "Mikrofon", AutoSize = true }, micChoice,
            new Label { Text = "Sparas i mappen", AutoSize = true }, folderLabel,
            Row(Button("Välj mapp…", ChooseRecordingFolder), Button("Öppna mappen", () => OpenFolder(RecordingNames.Folder(settings)))),
            new Label { Text = "Ljudsignaler – spelas i Windows standardutgång och i aviseringshögtalaren", AutoSize = true },
            Row(Button("▶  Start", () => _ = PlayCue(Cue.Start)), Button("▶  Slut", () => _ = PlayCue(Cue.Stop)), Button("▶  Varning", () => _ = PlayCue(Cue.Warning)), Button("▶  Larm", () => _ = PlayCue(Cue.Alarm))),
            new Label { AutoSize = true, Text =
                "Varning: en ljudkälla har saknats i 10 sekunder, inspelningen fortsätter. Larm: inspelningen har stoppat av sig själv eller avbröts när Notifier stängdes; upprepas var 20:e sekund tills du klickar OK.\n\n" +
                "WAV, 16 kHz mono (transkriberingens format), skrivs löpande och klarar en krasch. Färdig fil: \"Ljudinspelning <sluttid>.wav\". Datorn går inte i viloläge under inspelningen." },
            Row(Button("Mikrofonbehörighet i Windows", () => _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-microphone"))))
        ]);
        foreach (var card in new[] { record, options }) { card.Dock = DockStyle.None; card.Margin = new(0, 0, 18, 18); }
        var cards = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true };
        cards.Controls.Add(record); cards.Controls.Add(options);
        recordingPage.Controls.Add(cards);

        indicator.SetSavedPosition(settings.RecordingIndicatorX, settings.RecordingIndicatorY);
        indicator.StopClicked += async () => await StopRecording(true, indicator);
        indicator.OpenClicked += ShowRecordingTab;
        indicator.Acknowledged += ClearAlarm;
        indicator.Moved += p => { settings.RecordingIndicatorX = p.X; settings.RecordingIndicatorY = p.Y; Save(); };
        recordingTimer.Tick += (_, _) => RecordingTick();
        alarmTimer.Tick += (_, _) => { if (alarmsLeft-- > 0) _ = PlayCue(Cue.Alarm); else alarmTimer.Stop(); };
        micChoice.DropDown += (_, _) => FillMicrophones();
        micChoice.SelectedIndexChanged += (_, _) =>
        {
            if (initializing || micChoice.SelectedItem is not Endpoint { Missing: false } m) return;
            settings.RecordingMicrophoneId = m.Id;
            settings.RecordingMicrophoneName = m.Id.Length == 0 || m.Id == RecordingMicrophone.None ? "" : m.Name;
            Save(); recorder?.SetMicrophone(settings.RecordingMicrophoneId, settings.RecordingMicrophoneName);
            Write($"Inspelning: mikrofon {m.Name}");
            if (recorder == null) micSource.Text = MicDescription();
        };
        return recordingPage;

        static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            row.Controls.AddRange(controls);
            return row;
        }
    }

    // Called once the form is shown: settings in place, and any recording cut off last time repaired and named.
    void StartRecordingFeature()
    {
        FillMicrophones();
        folderLabel.Text = RecordingNames.Folder(settings);
        UpdateRecordingUi();
        RecoverRecordings();
    }

    void ShowRecordingTab()
    {
        ShowSettings();
        if (recordingPage?.Parent is TabControl tabs) tabs.SelectedTab = recordingPage;
    }

    async Task ToggleRecording()
    {
        if (recorder == null) await StartRecording();
        else await StopRecording(true, Visible ? this : indicator);
    }

    async Task StartRecording()
    {
        if (recorder != null || recordingBusy) return;
        recordingBusy = true; UpdateRecordingUi();
        try
        {
            ClearAlarm();
            var folder = RecordingNames.Folder(settings);
            var (micId, micName) = (settings.RecordingMicrophoneId, settings.RecordingMicrophoneName);
            Recorder started;
            try { started = await Task.Run(() => Recorder.Start(folder, micId, micName)); }
            catch (Exception ex)
            {
                Write($"Inspelningen kunde inte starta: 0x{ex.HResult:X8} {ex.Message}");
                MessageBox.Show(Visible ? this : null, $"Inspelningen kunde inte starta:\n{ex.Message}\n\nMapp: {folder}", "Inspelning", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            recorder = started; recordingTicks = 0; problemSince = null; problemWarned = false; hungAlarm = false;
            settings.ActiveRecording = started.FilePath; Save();
            SetThreadExecutionState(EsContinuous | EsSystemRequired); // no sleep while recording
            Write($"Inspelning startad: {started.FilePath}");
            indicator.ShowRecording();
            recordingTimer.Start();
            RecordingTick();
            _ = PlayCue(Cue.Start);
        }
        finally { recordingBusy = false; UpdateRecordingUi(); }
    }

    async Task StopRecording(bool ask, IWin32Window? owner)
    {
        var r = recorder;
        if (r == null || recordingBusy) return;
        if (ask && MessageBox.Show(owner, "Stoppa inspelningen och spara filen?", "Inspelning", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        if (recorder != r || recordingBusy) return; // it ended while the question was open
        recordingBusy = true; UpdateRecordingUi();
        try { Finished(r, await Task.Run(r.Stop), null); }
        finally { recordingBusy = false; UpdateRecordingUi(); }
    }

    // The recording ended by itself: alarm first, then close and name the file.
    async Task Fail(Recorder r, string why)
    {
        if (recorder != r || recordingBusy) return;
        recordingBusy = true;
        Write("INSPELNINGEN STOPPADE AV SIG SJÄLV: " + why);
        indicator.ShowFailure($"Inspelningen stoppade av sig själv kl. {DateTime.Now:HH:mm}: {why}");
        StartAlarm(LiveAlarms);
        try { Finished(r, await Task.Run(r.Stop), why); }
        finally { recordingBusy = false; UpdateRecordingUi(); }
    }

    void Finished(Recorder r, Recorder.Result result, string? failure)
    {
        recordingTimer.Stop();
        if (recorder == r) recorder = null;
        SetThreadExecutionState(EsContinuous);
        DrainRecorderMessages(r);
        // A file that could not be finished keeps its "pågår" name and is named at the next start.
        if (result.Problem == null) { settings.ActiveRecording = ""; Save(); }
        lastRecordingPath = result.Path;
        var saved = $"{Path.GetFileName(result.Path)}, {RecordingNames.Clock(result.Length)}";
        lastRecording.Text = $"Senaste: {saved}" + (result.Problem != null ? "\n" + result.Problem : "");
        Write($"Inspelning {(failure == null ? "sparad" : "avbruten, sparad fram till avbrottet")}: {result.Path}; längd {RecordingNames.Clock(result.Length)}" + (result.Problem != null ? "; " + result.Problem : ""));
        if (failure != null) indicator.ShowFailure($"Inspelningen stoppade av sig själv: {failure}. Sparad fram till dess: {saved}.");
        else { indicator.ShowSaved(saved + (result.Problem != null ? ". " + result.Problem : "")); _ = PlayCue(Cue.Stop); }
        UpdateRecordingUi();
    }

    // Windows is shutting down or Notifier exits: finish the file at once, without sounds.
    void StopRecordingNow()
    {
        var r = recorder;
        if (r == null) return;
        recordingTimer.Stop(); recorder = null;
        var result = r.Stop();
        if (result.Problem == null) { settings.ActiveRecording = ""; Save(); }
        SetThreadExecutionState(EsContinuous);
        Write($"Inspelning sparad när Notifier avslutades: {result.Path}");
    }

    async Task<bool> ConfirmExit()
    {
        if (recorder == null) return true;
        if (MessageBox.Show(Visible ? this : indicator, "En inspelning pågår. Vill du stoppa och spara den och avsluta Notifier?", "Avsluta", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
        await StopRecording(false, null);
        return recorder == null;
    }

    void RecordingTick()
    {
        var r = recorder;
        if (r == null) return;
        DrainRecorderMessages(r);
        var s = r.Snapshot;
        if (s.Ended) { _ = Fail(r, s.Fatal ?? "okänt fel"); return; }
        var now = DateTime.UtcNow;
        var hung = now - s.Heartbeat > HungAfter;
        var micOff = settings.RecordingMicrophoneId == RecordingMicrophone.None;
        var outputLevel = s.Outputs.Count == 0 ? 0 : s.Outputs.Max(l => l.Level);
        var outputState = s.Outputs.Count == 0 ? MeterState.Missing : s.Outputs.Any(l => l.Sound) ? MeterState.Sound : MeterState.Quiet;
        var micState = micOff ? MeterState.Off : s.Mic == null ? MeterState.Missing : s.Mic.Sound ? MeterState.Sound : MeterState.Quiet;
        var warnings = new List<string>();
        if (hung) warnings.Add("Inspelningen svarar inte – ljudet sparas kanske inte. Stoppa och starta en ny.");
        if (s.Outputs.Count == 0) warnings.Add("Ingen ljudutgång: datorns ljud spelas inte in.");
        if (!micOff && s.Mic == null) warnings.Add("Mikrofonen spelas inte in." + (MicrophoneConsent() switch
        {
            "Prompt" => " Windows frågar om Notifier får använda mikrofonen: svara Ja.",
            "Deny" => " Den är avstängd för Notifier i Inställningar → Sekretess och säkerhet → Mikrofon.",
            _ => s.MicNote.Length > 0 ? " " + s.MicNote : " Försöker igen.",
        }));
        else if (s.MicNote.Length > 0 && !micOff) warnings.Add(s.MicNote);

        // One warning sound per problem that lasts; a hung recording sounds the alarm until it responds again.
        var problem = hung || s.Outputs.Count == 0 || micState == MeterState.Missing;
        if (!problem) { problemSince = null; problemWarned = false; }
        else
        {
            problemSince ??= now;
            if (!problemWarned && !hung && now - problemSince >= WarnAfter) { problemWarned = true; Write("Inspelning: varning – " + string.Join(" ", warnings)); _ = PlayCue(Cue.Warning); }
        }
        if (hung && !hungAlarm) { hungAlarm = true; Write("Inspelning: svarar inte."); StartAlarm(LiveAlarms); }
        else if (!hung && hungAlarm) { hungAlarm = false; ClearAlarm(); Write("Inspelning: svarar igen."); }

        recordingTicks++;
        systemMeter.Set(outputLevel, outputState);
        micMeter.Set(s.Mic?.Level ?? 0, micState);
        systemSource.Text = s.Outputs.Count == 0 ? "Ingen ljudutgång hittades." : "Från " + string.Join(" och ", s.Outputs.Select(l => l.Name));
        micSource.Text = micOff ? "Ingen mikrofon vald." : (s.Mic != null ? "Från " + s.Mic.Name : "Ingen mikrofon spelas in just nu.") + (s.MicNote.Length > 0 ? "  " + s.MicNote : "");
        recordStatus.Text = $"Spelar in sedan kl. {r.Started:HH:mm}  •  {RecordingNames.Clock(s.Length)}  •  {s.Bytes / 1048576.0:0} MB\n{Path.GetFileName(r.FilePath)}";
        indicator.ShowStatus(s.Length, recordingTicks % 4 < 2, outputLevel, outputState, s.Mic?.Level ?? 0, micState, string.Join("  ", warnings));
        tray.Text = $"Spelar in {RecordingNames.Clock(s.Length)} – Windows Sound Notifier";
    }

    // Windows' answer for Notifier's microphone access: "Allow", "Deny", "Prompt" (not asked yet), or "" outside the package.
    static string MicrophoneConsent()
    {
        try
        {
            using var all = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone");
            if (all?.GetValue("Value") as string == "Deny") return "Deny";
            using var own = all?.OpenSubKey(Windows.ApplicationModel.Package.Current.Id.FamilyName);
            return own?.GetValue("Value") as string ?? "Prompt";
        }
        catch { return ""; }
    }

    void DrainRecorderMessages(Recorder r)
    {
        while (r.TryTakeMessage(out var message)) Write("Inspelning: " + message);
    }

    void UpdateRecordingUi()
    {
        var active = recorder != null;
        recordButton.Text = recordingBusy ? "…" : active ? "■  Stoppa inspelningen" : "●  Starta inspelning";
        recordButton.Enabled = !recordingBusy;
        var color = active ? Appearance.Ink : Color.FromArgb(220, 38, 38);
        recordButton.BackColor = color; recordButton.ForeColor = Color.White; recordButton.FlatAppearance.BorderColor = color;
        recordButton.FlatAppearance.MouseOverBackColor = active ? Color.FromArgb(51, 65, 85) : Color.FromArgb(185, 28, 28);
        if (recordMenu != null) { recordMenu.Text = active ? "■  Stoppa inspelningen" : "●  Starta inspelning"; recordMenu.Enabled = !recordingBusy; }
        tray.Icon = active ? recordingIcon ??= AppIcon.Create(true) : appIcon;
        if (active) return;
        recordStatus.Text = "Ingen inspelning pågår.";
        systemMeter.Set(0, MeterState.Off); micMeter.Set(0, MeterState.Off);
        systemSource.Text = "Från Windows standardutgång. Följer med när du byter headset eller dockar.";
        micSource.Text = MicDescription();
        UpdateTray();
    }

    string MicDescription() => settings.RecordingMicrophoneId == RecordingMicrophone.None ? "Ingen mikrofon vald: bara datorns ljud spelas in."
        : settings.RecordingMicrophoneId.Length == 0 ? "Från Windows standardmikrofon. Följer med när den byts."
        : $"Från {settings.RecordingMicrophoneName}; Windows standardmikrofon om den inte är ansluten.";

    void FillMicrophones()
    {
        var previous = initializing; initializing = true;
        try
        {
            var standard = new Endpoint("", "Windows standardmikrofon (följer Windows val)");
            var none = new Endpoint(RecordingMicrophone.None, "Ingen mikrofon – bara datorns ljud");
            List<Endpoint> active = [];
            try { active = AudioService.Devices(DataFlow.Capture); } catch (Exception ex) { Write("Mikrofonerna kunde inte läsas: " + ex.Message); }
            micChoice.Items.Clear();
            micChoice.Items.Add(standard);
            foreach (var d in active) micChoice.Items.Add(d);
            micChoice.Items.Add(none);
            var (id, name) = (settings.RecordingMicrophoneId, settings.RecordingMicrophoneName);
            Endpoint? selected = id == RecordingMicrophone.None ? none : id.Length + name.Length == 0 ? standard : null;
            if (selected == null && Speakers.Resolve(id, name, active.Select(d => new AudioEndpoint(d.Id, d.Name))) is { } found) selected = active.First(d => d.Id == found.Id);
            if (selected == null) { selected = new Endpoint(id, name, true); micChoice.Items.Add(selected); }
            micChoice.SelectedItem = selected;
        }
        finally { initializing = previous; }
    }

    void ChooseRecordingFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Mapp för ljudinspelningar", UseDescriptionForTitle = true, SelectedPath = RecordingNames.Folder(settings) };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        settings.RecordingFolder = string.Equals(Path.GetFullPath(dialog.SelectedPath).TrimEnd('\\'), Path.GetFullPath(RecordingNames.DefaultFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "" : dialog.SelectedPath;
        folderLabel.Text = RecordingNames.Folder(settings);
        Save(); Write("Inspelning: mapp " + folderLabel.Text);
    }

    void OpenFolder(string folder)
    {
        try { Directory.CreateDirectory(folder); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"")); }
        catch (Exception ex) { Write($"Mappen kunde inte öppnas: {ex.Message}"); }
    }

    void ShowLastRecording()
    {
        if (lastRecordingPath.Length == 0 || !File.Exists(lastRecordingPath)) { OpenFolder(RecordingNames.Folder(settings)); return; }
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{lastRecordingPath}\"")); }
        catch (Exception ex) { Write($"Mappen kunde inte öppnas: {ex.Message}"); }
    }

    // A recording that was still going when Notifier closed, crashed or was updated: repaired, named by its end time, alarm.
    void RecoverRecordings()
    {
        var paths = new List<string>();
        if (settings.ActiveRecording.Length > 0) paths.Add(settings.ActiveRecording);
        try
        {
            var folder = RecordingNames.Folder(settings);
            if (Directory.Exists(folder)) paths.AddRange(Directory.EnumerateFiles(folder, "Ljudinspelning pågår *.wav").Where(RecordingNames.IsInProgress));
        }
        catch (Exception ex) { Write("Inspelningsmappen kunde inte läsas: " + ex.Message); }
        var recovered = new List<Recorder.Result>();
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists))
        {
            try
            {
                var result = Recorder.Recover(path);
                recovered.Add(result);
                Write($"Avbruten inspelning reparerad: {path} → {Path.GetFileName(result.Path)}; längd {RecordingNames.Clock(result.Length)}" + (result.Problem != null ? "; " + result.Problem : ""));
            }
            catch (Exception ex) { Write($"Avbruten inspelning kunde inte repareras: {path}: {ex.Message}"); }
        }
        if (settings.ActiveRecording.Length > 0) { settings.ActiveRecording = ""; Save(); }
        if (recovered.Count == 0) return;
        var last = recovered[^1];
        lastRecordingPath = last.Path;
        lastRecording.Text = $"Senaste: {Path.GetFileName(last.Path)}, {RecordingNames.Clock(last.Length)} (avbruten)";
        indicator.ShowFailure($"En inspelning avbröts när Notifier stängdes eller kraschade. Den är sparad fram till avbrottet: {Path.GetFileName(last.Path)} ({RecordingNames.Clock(last.Length)}).");
        StartAlarm(RecoveredAlarms);
    }

    void StartAlarm(int repeats)
    {
        alarmsLeft = repeats;
        alarmTimer.Stop(); alarmTimer.Start();
        _ = PlayCue(Cue.Alarm);
    }

    void ClearAlarm() { alarmsLeft = 0; alarmTimer.Stop(); }

    // In Windows' default output (the headset you listen in) and in the notification speaker when that is another one.
    async Task PlayCue(Cue cue)
    {
        var targets = new List<Endpoint>();
        if (AudioService.DefaultOutput() is { } output) targets.Add(output);
        if (CheckDevice()?.Use is { } speaker && targets.All(t => t.Id != speaker.Id)) targets.Add(new(speaker.Id, speaker.Name));
        if (targets.Count == 0) { Write($"Ljudsignal ({cue}): ingen ljudutgång ansluten."); return; }
        await Task.WhenAll(targets.Select(async t =>
        {
            try { await AudioService.PlaySource(t.Id, RecordingCues.Provider(cue)); }
            catch (Exception ex) { Write($"Ljudsignal ({cue}) kunde inte spelas på {t.Name}: {ex.Message}"); }
        }));
    }
}

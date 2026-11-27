using WindowsSoundNotifier.Core;

namespace WindowsSoundNotifier.ListenerTest;

// "Kamera" tab: finds what keeps the camera from starting in a meeting and offers one-click fixes.
// Tab titles are shown on screen but never written to the log.
internal sealed partial class MainForm
{
    readonly Label cameraVerdict = new() { AutoSize = true, Font = new Font("Segoe UI", 11, FontStyle.Bold), Margin = new(0, 10, 0, 0) };
    readonly FlowLayoutPanel cameraList = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Color.White, Padding = new(14) };
    TabPage? cameraPage;
    Button? cameraRun;
    bool cameraBusy;

    TabPage BuildCameraTab()
    {
        cameraPage = new TabPage("Kamera");
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new(0, 0, 0, 12) };
        var intro = new Label { Text = "Startar inte kameran i ett möte? Felsökningen visar vilken app eller webbläsarflik som håller kameran, provöppnar kamerorna (lampan tänds kort) och föreslår en åtgärd. Inget stängs utan att du klickar.", AutoSize = true };
        top.Controls.Add(intro);
        // The shared style caps labels at 480 px; here the intro and the verdict follow the tab's width.
        cameraPage.SizeChanged += (_, _) => { var width = new Size(Math.Max(400, cameraPage.ClientSize.Width - 60), 0); intro.MaximumSize = width; cameraVerdict.MaximumSize = width; };
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(0, 6, 0, 0) };
        cameraRun = Button("Felsök kameran", () => _ = CheckCamera());
        buttons.Controls.Add(cameraRun);
        buttons.Controls.Add(Button("Starta om kameraprocesserna", () => _ = RestartCameraServices(null)));
        buttons.Controls.Add(Button("Kamerainställningar i Windows", () => _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:camera"))));
        top.Controls.Add(buttons); top.Controls.Add(cameraVerdict);
        cameraList.Controls.Add(new Label { Text = "Klicka Felsök kameran.", AutoSize = true });
        cameraPage.Controls.Add(cameraList); cameraPage.Controls.Add(top);
        return cameraPage;
    }

    void ShowCameraCheck()
    {
        ShowSettings();
        if (cameraPage?.Parent is TabControl tabs) tabs.SelectedTab = cameraPage;
        _ = CheckCamera();
    }

    async Task CheckCamera()
    {
        if (cameraBusy) return;
        cameraBusy = true;
        if (cameraRun != null) cameraRun.Enabled = false;
        cameraVerdict.ForeColor = Appearance.Muted;
        cameraVerdict.Text = CameraDoctor.OwnConsent() == "Prompt" ? "Felsöker… Windows frågar om Notifier får använda kameran. Svara Ja så kan kamerorna provöppnas." : "Felsöker…";
        try
        {
            var report = await Task.Run(CameraDoctor.Run);
            if (IsDisposed) return;
            Render(report);
            Write($"Kamera: appar enligt Windows={(report.Apps.Count == 0 ? "inga" : string.Join(", ", report.Apps.Select(a => a.Name)))}; " +
                  $"flikar lästa={report.TabsRead}, med kamera={report.Tabs.Count(t => t.Media == TabMedia.Camera)}, med mikrofon={report.Tabs.Count(t => t.Media == TabMedia.Microphone)}; " +
                  $"kameraprocesser={report.Services.Count}; provöppning: {string.Join(", ", report.Probes.Select(p => $"{p.Camera}={p.Result}"))}; möjliga appar={report.Suspects.Count}");
        }
        catch (Exception ex)
        {
            cameraVerdict.ForeColor = Color.FromArgb(185, 28, 28); cameraVerdict.Text = "Felsökningen misslyckades: " + ex.Message;
            Write($"Kamera: felsökningen misslyckades: 0x{ex.HResult:X8} {ex.Message}");
        }
        finally
        {
            cameraBusy = false;
            if (cameraRun != null) cameraRun.Enabled = true;
        }
    }

    void Render(CameraDoctor.Report report)
    {
        cameraVerdict.Text = report.Verdict.Text;
        cameraVerdict.ForeColor = report.Verdict.Problem ? Color.FromArgb(180, 83, 9) : Color.FromArgb(21, 128, 61);
        cameraList.SuspendLayout();
        foreach (var c in cameraList.Controls.Cast<Control>().ToList()) c.Dispose();
        cameraList.Controls.Clear();

        Heading("Appar som använder kameran enligt Windows");
        var logged = report.LogLatest is { } latest ? $"Windows senaste registrering av kameraanvändning: {latest.ToLocalTime():d MMM 'kl.' HH:mm}." : "Windows har inte registrerat någon kameraanvändning.";
        if (report.Apps.Count == 0) Line("Ingen.   " + logged);
        if (report.Tabs.Any(t => t.Media == TabMedia.Camera) && !report.Apps.Any(a => a.User.IsBrowser))
            Line("Windows kameralogg verkar inte uppdateras: en flik använder kameran men loggen saknar webbläsaren. Flikarna nedan visar det verkliga läget.");
        foreach (var app in report.Apps)
        {
            var text = $"{app.Name}   sedan kl. {app.User.Since.ToLocalTime():HH:mm}";
            if (app.User.IsBrowser) Line(text + "   (se flikar och kameraprocess nedan)");
            else if (app.Pids.Length == 0) Line(text + "   (körs inte längre)");
            else Line(text, ("Avsluta", () => EndApp(app.Name, app.Pids)));
        }

        Heading("Flikar i webbläsare");
        if (report.Tabs.Count == 0) Line(report.TabsRead == 0 ? "Inga flikar i Chrome, Edge eller Brave hittades." : $"Ingen av {report.TabsRead} flikar visar kamera eller mikrofon.");
        foreach (var tab in report.Tabs)
            Line($"{tab.Browser}: {tab.Title}   – {(tab.Media == TabMedia.Camera ? "använder kameran" : "använder mikrofonen")}",
                ("Visa flik", () => _ = Task.Run(() => CameraDoctor.ShowTab(tab))),
                ("Stäng flik", () => _ = CloseTab(tab)));

        Heading("Kameraprocesser i webbläsare och appar");
        if (report.Services.Count == 0) Line("Ingen körs. En startar när en flik eller app som Slack använder kameran.");
        foreach (var s in report.Services)
            Line(s.App ? $"{s.Name}   (process {s.Pid})   – hjälper inte omstart: avsluta {s.Name} helt och starta igen" : $"{s.Name}   (process {s.Pid})", ("Starta om", () => _ = RestartCameraServices([s])));

        Heading("Kameror (provöppning)");
        if (report.Probes.Count == 0) Line("Ingen kamera hittades.");
        foreach (var p in report.Probes)
            Line($"{p.Camera}:   {p.Result switch { ProbeResult.Free => "ledig, ger bild", ProbeResult.Busy => "UPPTAGEN, " + p.Detail, ProbeResult.Denied => "Notifier saknar kameraåtkomst", ProbeResult.Skipped => p.Detail, _ => "fel: " + p.Detail }}");

        if (report.Verdict.ShowSuspects)
        {
            Heading("Möjliga appar (har öppnat en kamera sedan de startade)");
            foreach (var s in report.Suspects)
                Line($"{s.Name}   (process {s.Pid})", ("Avsluta", () => EndApp(s.Name, [s.Pid])));
        }
        Appearance.Style(cameraList);
        var width = Math.Max(400, cameraList.ClientSize.Width - 60);
        foreach (var label in cameraList.Controls.Cast<Control>().SelectMany(c => c is Label ? new[] { c } : c.Controls.Cast<Control>()).OfType<Label>())
        {
            label.MaximumSize = new(width - (label.Tag is "heading" ? 0 : 300), 0);
            if (label.Tag is "heading") label.ForeColor = Appearance.Ink;
        }
        cameraList.ResumeLayout();
    }

    void Heading(string text) =>
        cameraList.Controls.Add(new Label { Text = text, AutoSize = true, Font = new Font("Segoe UI", 10, FontStyle.Bold), Margin = new(0, cameraList.Controls.Count == 0 ? 0 : 16, 0, 4), Tag = "heading" });

    void Line(string text, params (string Text, Action Click)[] actions)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(12, 0, 0, 2) };
        row.Controls.Add(new Label { Text = text, AutoSize = true, Margin = new(0, 8, 12, 0) });
        foreach (var (label, click) in actions) row.Controls.Add(Button(label, click));
        cameraList.Controls.Add(row);
    }

    void EndApp(string name, int[] pids)
    {
        if (MessageBox.Show(this, $"Avsluta {name}? Osparat arbete i {name} kan gå förlorat.", "Kamera", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try { CameraDoctor.End(pids); Write($"Kamera: {name} avslutades ({pids.Length} processer)."); }
        catch (Exception ex) { Write($"Kamera: {name} kunde inte avslutas: {ex.Message}"); MessageBox.Show(this, ex.Message, "Kamera"); }
        _ = RecheckSoon();
    }

    async Task CloseTab(CameraDoctor.TabUse tab)
    {
        if (MessageBox.Show(this, $"Stäng fliken \"{tab.Title}\" i {tab.Browser}?", "Kamera", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        var closed = await Task.Run(() => CameraDoctor.CloseTab(tab));
        Write(closed ? $"Kamera: en flik i {tab.Browser} stängdes." : $"Kamera: fliken i {tab.Browser} kunde inte väljas och stängdes inte.");
        if (!closed) MessageBox.Show(this, "Fliken kunde inte väljas, så den stängdes inte. Använd Visa flik och stäng den själv.", "Kamera");
        await RecheckSoon();
    }

    // Ending a camera process frees the camera; the browser or app starts a new one when a tab or meeting asks for the camera.
    async Task RestartCameraServices(List<CameraDoctor.CaptureService>? only)
    {
        var services = only ?? await Task.Run(CameraDoctor.CurrentServices);
        if (services.Count == 0) { MessageBox.Show(this, "Ingen webbläsare eller app kör någon kameraprocess just nu.", "Kamera"); return; }
        try
        {
            CameraDoctor.End(services.Select(s => s.Pid));
            Write($"Kamera: kameraprocess omstartad i {string.Join(", ", services.Select(s => $"{s.Name} ({s.Pid})"))}.");
            cameraVerdict.ForeColor = Color.FromArgb(21, 128, 61);
            var apps = services.Where(s => s.App).Select(s => s.Name).Distinct().ToList();
            cameraVerdict.Text = "Kameraprocessen startades om. Försök igen i mötet." + (apps.Count > 0 ? $" Startar kameran ändå inte i {string.Join(", ", apps)}: avsluta appen helt (även i systemfältet) och starta den igen." : "");
        }
        catch (Exception ex) { Write("Kamera: kameraprocessen kunde inte startas om: " + ex.Message); MessageBox.Show(this, ex.Message, "Kamera"); }
    }

    async Task RecheckSoon()
    {
        await Task.Delay(1500);
        if (!IsDisposed) await CheckCamera();
    }
}

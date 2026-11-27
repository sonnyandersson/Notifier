namespace WindowsSoundNotifier.Core;

// An app that Windows records as using the camera right now (Settings → Privacy → Camera, "Currently in use").
// Id is a package family name for Store apps, or the program path with '#' instead of '\' for ordinary programs.
public sealed record CameraUser(string Id, bool Packaged, DateTimeOffset Since)
{
    public string ExePath => Packaged ? "" : Id.Replace('#', '\\');
    public string ProcessName => Packaged ? "" : AppWatch.NormalizeProcessName(Path.GetFileName(ExePath));
    public bool IsBrowser => CameraCheck.IsBrowser(ProcessName);
}

public enum TabMedia { None, Microphone, Camera }
public enum ProbeResult { Free, Busy, Denied, Failed, Skipped }
public sealed record CameraVerdict(string Text, bool Problem, bool ShowSuspects);

public static class CameraCheck
{
    // Chromium browsers: tabs are readable via UI Automation and the camera runs in a separate VideoCaptureService process.
    static readonly string[] Browsers = ["chrome", "msedge", "brave", "vivaldi", "opera"];
    // Windows' own processes load camera components without holding a camera for a meeting.
    static readonly string[] SystemProcesses = ["explorer", "runtimebroker", "svchost", "crossdeviceservice", "frameserver", "dllhost", "systemsettings", "searchhost", "shellexperiencehost", "startmenuexperiencehost"];
    static readonly string[] Recording = ["spelar in", "recording", "används", "in use", "inspelning"];
    static readonly string[] CameraWords = ["kamera", "camera", "webcam"];
    static readonly string[] MicrophoneWords = ["mikrofon", "microphone"];
    static readonly string[] Separators = [" - ", " – ", " — "];

    public static bool IsBrowser(string processName) => Browsers.Contains(AppWatch.NormalizeProcessName(processName), StringComparer.OrdinalIgnoreCase);
    // Every Chromium-based program runs the camera in this process: browsers, WebView2 (new Teams, Outlook) and Electron apps (Slack, Claude, Discord, Zoom's web client).
    public static bool IsCaptureService(string? commandLine) => (commandLine ?? "").Contains("--utility-sub-type=video_capture.mojom.VideoCaptureService", StringComparison.OrdinalIgnoreCase);
    public static bool IsSystemProcess(string processName) => SystemProcesses.Contains(AppWatch.NormalizeProcessName(processName), StringComparer.OrdinalIgnoreCase);

    public static string BrowserLabel(string processName) => AppWatch.NormalizeProcessName(processName).ToLowerInvariant() switch
    {
        "chrome" => "Chrome", "msedge" => "Edge", "brave" => "Brave", "vivaldi" => "Vivaldi", "opera" => "Opera",
        "msedgewebview2" => "WebView2 (Teams, Outlook m.fl.)", var other => other
    };

    // A camera process in an app of its own (Slack, Claude, Discord), not in a browser or the shared WebView2 runtime.
    // Restarting only the camera process did not help in Slack; quitting and starting Slack did.
    public static bool IsAppService(string processName) =>
        !IsBrowser(processName) && !AppWatch.NormalizeProcessName(processName).Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase);

    // Name shown for a camera process: the browser's name, else the program's own description ("Slack"), else its process name.
    public static string ServiceLabel(string processName, string? description) =>
        !IsAppService(processName) ? BrowserLabel(processName)
        : string.IsNullOrWhiteSpace(description) ? AppWatch.NormalizeProcessName(processName) : description.Trim();

    // Registry entry under ConsentStore\webcam. LastUsedTimeStop is 0 while the app holds the camera.
    public static CameraUser? InUse(string keyName, bool nonPackaged, long start, long stop) =>
        stop != 0 || start <= 0 || string.IsNullOrWhiteSpace(keyName) ? null : new(keyName, !nonPackaged, DateTimeOffset.FromFileTime(start));

    // "91750D7E.Slack_8she8kybcnzg4" → "Slack", "MSTeams_8wekyb3d8bbwe" → "MSTeams".
    public static string PackageName(string familyName)
    {
        var name = familyName.Split('_')[0];
        var dot = name.LastIndexOf('.');
        return dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..] : name;
    }

    // A process that has loaded Windows' camera driver proxy has opened a camera since it started.
    public static bool HasOpenedCamera(IEnumerable<string> moduleNames) =>
        moduleNames.Any(m => m.Equals("mfksproxy.dll", StringComparison.OrdinalIgnoreCase) || m.Equals("ksproxy.ax", StringComparison.OrdinalIgnoreCase));

    // Phone cameras via Phone Link etc. are not opened by the test.
    public static bool IsVirtualCamera(string name) => name.Contains("virtuell", StringComparison.OrdinalIgnoreCase) || name.Contains("virtual", StringComparison.OrdinalIgnoreCase);

    // Chromium appends the tab's media state to its accessible name, e.g. "Meet – Standup – Mikrofonen spelar in".
    public static TabMedia ClassifyTab(string? name)
    {
        var i = StateStart(name);
        if (i < 0) return TabMedia.None;
        var state = name![i..].ToLowerInvariant();
        if (!Recording.Any(state.Contains)) return TabMedia.None;
        if (CameraWords.Any(state.Contains)) return TabMedia.Camera;
        return MicrophoneWords.Any(state.Contains) ? TabMedia.Microphone : TabMedia.None;
    }

    public static string TabTitle(string? name)
    {
        var i = StateStart(name);
        return i < 0 ? name ?? "" : name![..(i - 3)];
    }

    static int StateStart(string? name)
    {
        if (string.IsNullOrEmpty(name)) return -1;
        var i = Separators.Max(s => name.LastIndexOf(s, StringComparison.Ordinal));
        return i < 0 ? -1 : i + 3;
    }

    public static ProbeResult ClassifyError(int hresult) => unchecked((uint)hresult) switch
    {
        0xA00F4243 or 0xC00D3704 or 0x80070020 or 0x800700AA => ProbeResult.Busy, // reserved by another app, failed to start streaming, sharing violation, busy
        0x80070005 => ProbeResult.Denied,
        _ => ProbeResult.Failed
    };

    // The probe opens each camera exclusively and waits for a picture; a camera used by another app may open but deliver none.
    // Only physical cameras are probed, so a tab or app may use a camera the probe never opened.
    // Windows' camera log is not always updated, so browser tabs count on their own.
    public static CameraVerdict Diagnose(IReadOnlyList<CameraUser> users, IReadOnlyList<string> userNames, IReadOnlyList<ProbeResult> probes, IReadOnlyList<string> cameraTabBrowsers, int suspects)
    {
        if (probes.Count == 0) return new("Ingen kamera hittades. Kontrollera att kameran är ansluten och inte avstängd med knapp eller lucka.", true, false);
        var tested = probes.Where(p => p != ProbeResult.Skipped).ToList();
        var busy = tested.Contains(ProbeResult.Busy);
        var opens = tested.Count > 0 && tested.All(p => p == ProbeResult.Free);
        var apps = users.Select((u, i) => (User: u, Name: i < userNames.Count ? userNames[i] : u.Id)).ToList();
        var others = apps.Where(a => !a.User.IsBrowser).Select(a => a.Name).Distinct().ToList();
        var tabs = cameraTabBrowsers.Distinct().ToList();
        var registeredBrowsers = apps.Where(a => a.User.IsBrowser).Select(a => a.Name).Distinct().ToList();
        string Join(List<string> names) => string.Join(", ", names);

        if (busy)
        {
            if (others.Count > 0) return new($"Kameran är upptagen. {Join(others)} använder den: avsluta appen om du inte använder kameran där.", true, false);
            if (tabs.Count > 0) return new($"Kameran är upptagen. En flik i {Join(tabs)} använder den: visa eller stäng fliken nedan.", true, false);
            if (registeredBrowsers.Count > 0) return new($"Kameran är upptagen. {Join(registeredBrowsers)} håller den men ingen flik visar det: starta om webbläsarnas kameraprocess.", true, false);
            return suspects > 0
                ? new("Kameran är upptagen men ingen app anger att den använder den. Möjliga appar listas nedan: de har öppnat en kamera sedan de startade.", true, true)
                : new("Kameran är upptagen men ingen app hittades. Starta om kameraprocesserna nedan, eller dra ur och sätt i kameran.", true, false);
        }
        if (opens)
        {
            var using_ = others.Concat(tabs.Select(b => $"en flik i {b}")).ToList();
            var action = others.Count > 0 && tabs.Count > 0 ? "avsluta appen eller stäng fliken nedan" : others.Count > 0 ? "avsluta appen nedan" : "visa eller stäng fliken nedan";
            return using_.Count > 0
                ? new($"Kameran används av {Join(using_)}. Ska kameran användas någon annanstans: {action}.", true, false)
                : new("Kamerorna är lediga och ger bild, och ingen app eller flik använder dem. Startar kameran ändå inte i mötet: i en app som Slack, avsluta appen helt (även i systemfältet) och starta den igen; i webbläsaren, starta om dess kameraprocess nedan och försök igen. Kontrollera också att mötet har valt en ansluten kamera.", false, false);
        }
        if (others.Count > 0) return new($"{Join(others)} använder kameran. Avsluta appen om du inte använder kameran där.", true, false);
        if (tabs.Count > 0) return new($"En flik i {Join(tabs)} använder kameran.", false, false);
        if (tested.Contains(ProbeResult.Denied))
            return new("Notifier fick inte provöppna kameran. Tillåt Windows Sound Notifier under Kamerainställningar → Sekretess.", false, false);
        if (tested.Count == 0)
            return new("Endast virtuella kameror finns, och de provöppnas inte.", false, false);
        return new("Provöppningen misslyckades. Se kamerornas status nedan.", true, false);
    }
}

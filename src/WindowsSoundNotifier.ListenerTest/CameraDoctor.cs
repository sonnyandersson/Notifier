using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Microsoft.Win32;
using Windows.Devices.Enumeration;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using WindowsSoundNotifier.Core;

namespace WindowsSoundNotifier.ListenerTest;

// Finds what keeps the camera from starting. Reads only; closing anything is a separate, explicit action.
// 1. Windows' camera log (the same source as Settings → Privacy → Camera, "Currently in use").
// 2. Browser tabs whose accessible name carries Chromium's camera/microphone state.
// 3. Camera processes (VideoCaptureService) of browsers and Chromium/Electron apps such as Slack. Ending one frees the camera without closing tabs or the app.
//    In Slack that was not enough; the tab then advises quitting and starting the app.
// 4. A short exclusive open of each camera shows whether it is actually busy.
// 5. If it is busy and Windows names no app, processes that have loaded the camera driver proxy are listed as possible holders.
internal static class CameraDoctor
{
    public sealed record AppUse(CameraUser User, string Name, int[] Pids);
    public sealed record Suspect(string Name, int Pid);
    public sealed record CaptureService(string Name, int Pid, bool App);
    public sealed record TabUse(string Browser, string Title, TabMedia Media, AutomationElement Tab, IntPtr Window);
    public sealed record CameraProbe(string Camera, ProbeResult Result, string Detail);
    public sealed record Report(List<AppUse> Apps, DateTimeOffset? LogLatest, List<TabUse> Tabs, int TabsRead, List<CaptureService> Services, List<Suspect> Suspects, List<CameraProbe> Probes, CameraVerdict Verdict);
    sealed record Proc(int Id, string Name, string Path, string Family);

    static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(15);
    // A camera used by another app can still accept the open and start, but deliver no picture (Settings' preview stays grey).
    static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(5);
    // The first probe triggers Windows' question "Vill du ge Windows Sound Notifier tillgång till din kamera?"; give the user time to answer.
    static readonly TimeSpan ConsentTimeout = TimeSpan.FromMinutes(2);
    const string ConsentKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";

    public static async Task<Report> Run()
    {
        var own = OwnFamily();
        var procs = Snapshot();
        var (apps, logLatest) = Users(procs, own);
        var (tabs, tabsRead) = Tabs(procs);
        var services = Services(procs);
        var probes = await Probe(OwnConsent(own));
        var busyWithoutApp = apps.Count == 0 && !tabs.Any(t => t.Media == TabMedia.Camera) && probes.Any(p => p.Result == ProbeResult.Busy);
        var suspects = busyWithoutApp ? Suspects(procs, services) : [];
        var verdict = CameraCheck.Diagnose(apps.Select(a => a.User).ToList(), apps.Select(a => a.Name).ToList(), probes.Select(p => p.Result).ToList(), tabs.Where(t => t.Media == TabMedia.Camera).Select(t => t.Browser).ToList(), suspects.Count);
        return new(apps, logLatest, tabs, tabsRead, services, suspects, probes, verdict);
    }

    public static List<CaptureService> CurrentServices() => Services(Snapshot());

    // Windows' answer for Notifier itself: "Allow", "Deny" or "Prompt" (not asked yet).
    public static string OwnConsent() => OwnConsent(OwnFamily());
    static string OwnConsent(string family)
    {
        if (family.Length == 0) return "";
        using var key = Registry.CurrentUser.OpenSubKey($@"{ConsentKey}\{family}");
        return key?.GetValue("Value") as string ?? "Prompt";
    }

    static string OwnFamily() { try { return Windows.ApplicationModel.Package.Current.Id.FamilyName; } catch { return ""; } }

    static List<Proc> Snapshot()
    {
        var list = new List<Proc>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                var handle = AppLauncher.OpenProcess(AppLauncher.ProcessQueryLimitedInformation, false, p.Id);
                if (handle == IntPtr.Zero) continue;
                try { list.Add(new(p.Id, p.ProcessName, AppLauncher.ImagePath(handle), Family(handle))); }
                catch { }
                finally { AppLauncher.CloseHandle(handle); }
            }
        }
        return list;
    }

    // Also returns the newest camera use Windows has logged for any app, to show whether the log is being updated.
    static (List<AppUse>, DateTimeOffset?) Users(List<Proc> procs, string ownFamily)
    {
        var users = new List<CameraUser>();
        DateTimeOffset? latest = null;
        using (var root = Registry.CurrentUser.OpenSubKey(ConsentKey))
        {
            if (root == null) return ([], null);
            void Read(RegistryKey parent, bool nonPackaged)
            {
                foreach (var name in parent.GetSubKeyNames())
                {
                    if (!nonPackaged && name == "NonPackaged") continue;
                    using var key = parent.OpenSubKey(name);
                    if (key?.GetValue("LastUsedTimeStart") is not long start || key.GetValue("LastUsedTimeStop") is not long stop) continue;
                    if (start > 0 && (latest == null || DateTimeOffset.FromFileTime(start) > latest)) latest = DateTimeOffset.FromFileTime(start);
                    if (CameraCheck.InUse(name, nonPackaged, start, stop) is { } user) users.Add(user);
                }
            }
            Read(root, false);
            using (var nonPackaged = root.OpenSubKey("NonPackaged")) if (nonPackaged != null) Read(nonPackaged, true);
        }
        var result = new List<AppUse>();
        foreach (var u in users.Where(u => !(u.Packaged && u.Id.Equals(ownFamily, StringComparison.OrdinalIgnoreCase))))
        {
            var matches = procs.Where(p => u.Packaged ? p.Family.Equals(u.Id, StringComparison.OrdinalIgnoreCase) : p.Path.Equals(u.ExePath, StringComparison.OrdinalIgnoreCase)).ToList();
            var path = u.Packaged ? matches.FirstOrDefault(p => p.Path.Length > 0)?.Path ?? "" : u.ExePath;
            var fallback = u.Packaged ? CameraCheck.PackageName(u.Id) : u.ProcessName;
            var name = path.Length > 0 && File.Exists(path) ? AppLauncher.DisplayName(path, fallback) : fallback;
            result.Add(new(u, name, matches.Select(p => p.Id).ToArray()));
        }
        return (result, latest);
    }

    // Any program may be Chromium-based, so every process's command line is read; the process name alone does not tell.
    static List<CaptureService> Services(List<Proc> procs) =>
        procs.Where(p => p.Id != Environment.ProcessId && !CameraCheck.IsSystemProcess(p.Name) && CameraCheck.IsCaptureService(CommandLine(p.Id)))
             .Select(p => new CaptureService(CameraCheck.ServiceLabel(p.Name, Description(p.Path)), p.Id, CameraCheck.IsAppService(p.Name))).ToList();

    static string? Description(string path)
    {
        try { return path.Length > 0 && File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).FileDescription : null; } catch { return null; }
    }

    static List<Suspect> Suspects(List<Proc> procs, List<CaptureService> services)
    {
        var skip = services.Select(s => s.Pid).Append(Environment.ProcessId).ToHashSet();
        var list = new List<Suspect>();
        foreach (var p in procs.Where(p => !skip.Contains(p.Id) && !CameraCheck.IsSystemProcess(p.Name)))
        {
            try
            {
                using var process = Process.GetProcessById(p.Id);
                if (CameraCheck.HasOpenedCamera(process.Modules.Cast<ProcessModule>().Select(m => m.ModuleName)))
                    list.Add(new(p.Path.Length > 0 && File.Exists(p.Path) ? AppLauncher.DisplayName(p.Path, p.Name) : p.Name, p.Id));
            }
            catch { } // elevated, protected or already ended
        }
        return list;
    }

    static (List<TabUse>, int) Tabs(List<Proc> procs)
    {
        var browsers = procs.Where(p => CameraCheck.IsBrowser(p.Name)).ToDictionary(p => p.Id, p => CameraCheck.BrowserLabel(p.Name));
        var tabs = new List<TabUse>(); var read = 0;
        if (browsers.Count == 0) return (tabs, 0);
        var tabCondition = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem);
        var windows = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "Chrome_WidgetWin_1"));
        foreach (AutomationElement window in windows)
        {
            try
            {
                if (!browsers.TryGetValue(window.Current.ProcessId, out var browser)) continue;
                var handle = new IntPtr(window.Current.NativeWindowHandle);
                foreach (AutomationElement tab in window.FindAll(TreeScope.Descendants, tabCondition))
                {
                    read++;
                    var name = tab.Current.Name;
                    var media = CameraCheck.ClassifyTab(name);
                    if (media != TabMedia.None) tabs.Add(new(browser, CameraCheck.TabTitle(name), media, tab, handle));
                }
            }
            catch (ElementNotAvailableException) { } // window closed meanwhile
        }
        return (tabs.OrderByDescending(t => t.Media).ToList(), read);
    }

    static async Task<List<CameraProbe>> Probe(string consent)
    {
        var result = new List<CameraProbe>();
        foreach (var device in await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture))
        {
            if (CameraCheck.IsVirtualCamera(device.Name)) result.Add(new(device.Name, ProbeResult.Skipped, "virtuell kamera, provöppnas inte"));
            else if (consent == "Deny") result.Add(new(device.Name, ProbeResult.Denied, "Notifier saknar kameraåtkomst"));
            else { var probe = await ProbeOne(device, consent == "Prompt" ? ConsentTimeout : ProbeTimeout); result.Add(probe); consent = probe.Result == ProbeResult.Denied ? "Deny" : "Allow"; }
        }
        return result;
    }

    static async Task<CameraProbe> ProbeOne(DeviceInformation device, TimeSpan timeout)
    {
        var capture = new MediaCapture();
        var work = Open(capture, device.Id);
        if (await Task.WhenAny(work, Task.Delay(timeout)) != work)
        {
            _ = work.ContinueWith(_ => capture.Dispose(), TaskScheduler.Default);
            return new(device.Name, ProbeResult.Failed, $"svarade inte inom {timeout.TotalSeconds:0} sekunder");
        }
        try
        {
            var (status, picture) = await work;
            return status switch
            {
                MediaFrameReaderStartStatus.Success when picture => new(device.Name, ProbeResult.Free, "ger bild"),
                MediaFrameReaderStartStatus.Success => new(device.Name, ProbeResult.Busy, $"startar men ger ingen bild inom {FrameTimeout.TotalSeconds:0} sekunder"),
                MediaFrameReaderStartStatus.ExclusiveControlNotAvailable or MediaFrameReaderStartStatus.DeviceNotAvailable => new(device.Name, ProbeResult.Busy, "går inte att öppna"),
                _ => new(device.Name, ProbeResult.Failed, status.ToString())
            };
        }
        catch (UnauthorizedAccessException) { return new(device.Name, ProbeResult.Denied, "Notifier saknar kameraåtkomst"); }
        catch (Exception ex)
        {
            var result = CameraCheck.ClassifyError(ex.HResult);
            return new(device.Name, result, result == ProbeResult.Busy ? $"går inte att öppna (0x{ex.HResult:X8})" : $"0x{ex.HResult:X8} {ex.Message.Trim()}");
        }
        finally { capture.Dispose(); }
    }

    // Started, and whether a picture arrived.
    static async Task<(MediaFrameReaderStartStatus, bool)> Open(MediaCapture capture, string id)
    {
        await capture.InitializeAsync(new MediaCaptureInitializationSettings
        {
            VideoDeviceId = id, StreamingCaptureMode = StreamingCaptureMode.Video,
            SharingMode = MediaCaptureSharingMode.ExclusiveControl, MemoryPreference = MediaCaptureMemoryPreference.Cpu
        });
        var sources = capture.FrameSources.Values.ToList();
        var source = sources.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color) ?? sources.FirstOrDefault()
            ?? throw new InvalidOperationException("Kameran saknar bildkälla.");
        using var reader = await capture.CreateFrameReaderAsync(source);
        var picture = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.FrameArrived += (r, _) => { using var frame = r.TryAcquireLatestFrame(); if (frame?.VideoMediaFrame != null) picture.TrySetResult(); };
        var status = await reader.StartAsync();
        if (status != MediaFrameReaderStartStatus.Success) return (status, false);
        var received = await Task.WhenAny(picture.Task, Task.Delay(FrameTimeout)) == picture.Task;
        await reader.StopAsync();
        return (status, received);
    }

    // ---------- Actions (only after the user clicks) ----------

    public static void End(IEnumerable<int> pids)
    {
        foreach (var pid in pids)
        {
            try { using var p = Process.GetProcessById(pid); p.Kill(); }
            catch (ArgumentException) { } // already ended
        }
    }

    public static void ShowTab(TabUse tab)
    {
        if (IsIconic(tab.Window)) ShowWindow(tab.Window, 9 /* SW_RESTORE */);
        SetForegroundWindow(tab.Window);
        if (tab.Tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern)) ((SelectionItemPattern)pattern).Select();
    }

    // Chrome does not expose the tab's close button to UI Automation, so the tab is selected and closed with Ctrl+W,
    // but only once both the browser window is in front and the right tab is selected.
    public static bool CloseTab(TabUse tab)
    {
        ShowTab(tab);
        for (var i = 0; i < 10; i++)
        {
            Thread.Sleep(100);
            if (GetForegroundWindow() == tab.Window && tab.Tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var p) && ((SelectionItemPattern)p).Current.IsSelected)
            {
                const byte control = 0x11, w = 0x57; const uint up = 0x2;
                keybd_event(control, 0, 0, 0); keybd_event(w, 0, 0, 0); keybd_event(w, 0, up, 0); keybd_event(control, 0, up, 0);
                return true;
            }
        }
        return false;
    }

    // ---------- Native helpers ----------

    static string Family(IntPtr handle)
    {
        var length = 0u;
        if (GetPackageFamilyName(handle, ref length, null) != 122 /* ERROR_INSUFFICIENT_BUFFER */ || length == 0) return "";
        var text = new StringBuilder((int)length);
        return GetPackageFamilyName(handle, ref length, text) == 0 ? text.ToString() : "";
    }

    // ProcessCommandLineInformation (60) needs only limited query access.
    static string CommandLine(int pid)
    {
        var handle = AppLauncher.OpenProcess(AppLauncher.ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return "";
        try
        {
            NtQueryInformationProcess(handle, 60, IntPtr.Zero, 0, out var needed);
            if (needed <= 0) return "";
            var buffer = Marshal.AllocHGlobal(needed);
            try
            {
                if (NtQueryInformationProcess(handle, 60, buffer, needed, out _) != 0) return "";
                var length = (ushort)Marshal.ReadInt16(buffer);
                var text = Marshal.ReadIntPtr(buffer, IntPtr.Size); // UNICODE_STRING: Length, MaximumLength, padding, Buffer
                return text == IntPtr.Zero ? "" : Marshal.PtrToStringUni(text, length / 2);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { AppLauncher.CloseHandle(handle); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackageFamilyName(IntPtr process, ref uint length, StringBuilder? name);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int infoClass, IntPtr info, int length, out int returnLength);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
}

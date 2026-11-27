using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using WindowsSoundNotifier.Core;

namespace WindowsSoundNotifier.ListenerTest;

// Starts watched programs outside Notifier's own MSIX package.
// A process created directly by a packaged app inherits the package's container: file writes to AppData
// are redirected and Windows ends it when Notifier is updated. Packaged apps are therefore activated
// through Windows' activation manager, and ordinary programs are handed to the desktop shell (explorer).
internal static class AppLauncher
{
    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationActivationManager
    {
        void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string? arguments, int options, out uint processId);
    }
    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] class ApplicationActivationManager { }

    public static void Start(WatchedApp app)
    {
        if (AppWatch.IsAppId(app.Launch))
        {
            var manager = (IApplicationActivationManager)new ApplicationActivationManager();
            try { manager.ActivateApplication(app.Launch, null, 0, out _); }
            finally { Marshal.ReleaseComObject(manager); }
            return;
        }
        if (!File.Exists(app.Launch)) throw new FileNotFoundException("Programfilen finns inte längre: " + app.Launch);
        using var shell = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + app.Launch + "\"") { UseShellExecute = false });
    }

    public static HashSet<string> RunningProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses()) using (p) { try { names.Add(p.ProcessName); } catch { } }
        return names;
    }

    public sealed record Candidate(string Name, string ProcessName, string Launch)
    {
        public override string ToString() => $"{Name}   ({ProcessName}.exe)";
    }

    // Programs with a visible window right now, one entry per process name.
    public static List<Candidate> Candidates()
    {
        var own = Environment.ProcessId;
        var found = new Dictionary<string, Candidate>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == own || p.MainWindowHandle == IntPtr.Zero || found.ContainsKey(p.ProcessName)) continue;
                    var c = Describe(p.Id, p.ProcessName, p.MainWindowTitle);
                    if (c != null) found[p.ProcessName] = c;
                }
                catch { }
            }
        }
        return found.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static Candidate FromFile(string path) => new(DisplayName(path, Path.GetFileNameWithoutExtension(path)), AppWatch.NormalizeProcessName(Path.GetFileName(path)), path);

    static Candidate? Describe(int pid, string processName, string title)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var path = ImagePath(handle);
            if (path.Length == 0) return null;
            var name = DisplayName(path, title.Length > 0 && title.Length < 40 ? title : processName);
            var appId = AppId(handle);
            return new(name, processName, appId.Length > 0 ? appId : path);
        }
        finally { CloseHandle(handle); }
    }

    internal static string DisplayName(string path, string fallback)
    {
        try { var d = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); if (!string.IsNullOrEmpty(d)) return d; } catch { }
        return fallback;
    }

    internal const uint ProcessQueryLimitedInformation = 0x1000;
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder? id);

    internal static string ImagePath(IntPtr handle)
    {
        var size = 1024; var text = new StringBuilder(size);
        return QueryFullProcessImageName(handle, 0, text, ref size) ? text.ToString() : "";
    }

    // Empty for ordinary (unpackaged) programs.
    static string AppId(IntPtr handle)
    {
        var length = 0;
        if (GetApplicationUserModelId(handle, ref length, null) != 122 /* ERROR_INSUFFICIENT_BUFFER */ || length <= 0) return "";
        var text = new StringBuilder(length);
        return GetApplicationUserModelId(handle, ref length, text) == 0 ? text.ToString() : "";
    }
}

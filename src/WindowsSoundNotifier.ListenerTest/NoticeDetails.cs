using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using WindowsSoundNotifier.Core;

namespace WindowsSoundNotifier.ListenerTest;

// Reads what UserNotificationListener leaves out (attribution, logo image, site) from the
// toast XML in Windows' own notification database, and keeps private icon copies for the
// acknowledgement cards. Everything is read locally; nothing is downloaded.
internal static class NoticeDetails
{
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string WindowsDatabase = Path.Combine(Local, "Microsoft", "Windows", "Notifications", "wpndatabase.db");
    public static readonly string ImageFolder = Path.Combine(Local, "WindowsSoundNotifier", "images");
    const int MaxImageBytes = 4 * 1024 * 1024;

    // Chromium browsers whose favicon database can stand in when the toast icon file is already gone.
    static readonly Dictionary<string, string> BrowserData = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Chrome"] = Path.Combine(Local, "Google", "Chrome", "User Data"),
        ["MSEdge"] = Path.Combine(Local, "Microsoft", "Edge", "User Data"),
    };

    public sealed record Result(bool Found, ToastDetails Details, string Image, string Source);

    // Runs off the UI thread. Copies the database first: Windows holds it open in WAL mode.
    public static Result Lookup(PendingNotice notice)
    {
        ToastDetails? details;
        var snapshot = Snapshot(WindowsDatabase, true);
        try
        {
            var created = notice.Created.UtcDateTime.ToFileTimeUtc();
            var window = TimeSpan.FromMinutes(1).Ticks;
            using var db = new Sqlite(Path.Combine(snapshot, "wpndatabase.db"));
            var rows = db.Query("select n.Id,h.PrimaryId,n.ArrivalTime,n.Payload from Notification n join NotificationHandler h on h.RecordId=n.HandlerId where n.Type='toast' and (n.Id=?1 or n.ArrivalTime between ?2 and ?3)",
                    notice.NotificationId, created - window, created + window)
                .Select(r => new StoredToast((uint)(long)r[0]!, r[1] as string ?? "", DateTimeOffset.FromFileTime((long)r[2]!), r[3] is byte[] b ? Encoding.UTF8.GetString(b) : r[3] as string ?? ""));
            details = ToastDetails.Pick(rows.ToList(), notice.AppId, notice.NotificationId, notice.Created, notice.Title);
        }
        finally { TryDelete(snapshot); }
        if (details == null) return new(false, ToastDetails.Empty, "", "");
        var target = Path.Combine(ImageFolder, "notice-" + Hash(notice.Key) + ".png");
        if (details.Image.Length > 0 && SavePng(() => ReadShared(details.Image), target)) return new(true, details, target, "toast");
        if (details.Site.Length > 0 && SavePng(() => Favicon(notice.AppId, details), target)) return new(true, details, target, "favicon");
        return new(true, details, "", "");
    }

    // Small app logo as shown in Windows' notification panel; cached per app.
    public static string AppLogoPath(string appId) => Path.Combine(ImageFolder, "app-" + Hash(appId) + ".png");

    // The shell resolves icons for packaged and desktop apps (e.g. Chrome) alike, as the Start menu does.
    // AppDisplayInfo.GetLogo is the fallback for apps the shell does not list.
    public static async Task SaveAppLogo(string appId, Windows.UI.Notifications.UserNotification? n)
    {
        var target = AppLogoPath(appId);
        if (File.Exists(target)) return;
        try { using var icon = ShellIcon.Get(appId, 32); if (icon != null && Save(icon, target)) return; }
        catch (Exception ex) when (ex is COMException or FileNotFoundException or ArgumentException or ExternalException) { }
        if (n == null) return;
        var reference = n.AppInfo.DisplayInfo.GetLogo(new Windows.Foundation.Size(32, 32));
        using var stream = await reference.OpenReadAsync();
        using var input = stream.AsStreamForRead();
        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer);
        SavePng(() => buffer.ToArray(), target);
    }

    public static void Forget(PendingNotice notice)
    {
        if (notice.Image.Length == 0) return;
        var full = Path.GetFullPath(notice.Image);
        if (string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(ImageFolder), StringComparison.OrdinalIgnoreCase)) TryDelete(full);
    }

    // Removes notice icons that no pending card refers to (e.g. after a crash).
    public static void Prune(IEnumerable<PendingNotice> pending)
    {
        try
        {
            if (!Directory.Exists(ImageFolder)) return;
            var keep = pending.Select(p => p.Image).Where(p => p.Length > 0).Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(ImageFolder, "notice-*.png")) if (!keep.Contains(Path.GetFullPath(file))) TryDelete(file);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static byte[]? Favicon(string appId, ToastDetails details)
    {
        if (!BrowserData.TryGetValue(appId, out var root) || details.Profile.Length == 0) return null;
        var source = Path.Combine(root, details.Profile, "Favicons");
        if (!File.Exists(source)) return null;
        var snapshot = Snapshot(source, false);
        try
        {
            using var db = new Sqlite(Path.Combine(snapshot, "Favicons"));
            var row = db.Query("select fb.image_data from icon_mapping im join favicon_bitmaps fb on fb.icon_id=im.icon_id where im.page_url>=?1 and im.page_url<?2 order by fb.width desc limit 1",
                details.Site, details.Site + "￿").FirstOrDefault();
            return row?[0] as byte[];
        }
        finally { TryDelete(snapshot); }
    }

    static string Snapshot(string database, bool wal)
    {
        var folder = Path.Combine(Path.GetTempPath(), "WindowsSoundNotifier-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var name = Path.GetFileName(database);
        File.WriteAllBytes(Path.Combine(folder, name), ReadShared(database) ?? throw new IOException("Databasen kunde inte läsas."));
        if (wal && File.Exists(database + "-wal") && ReadShared(database + "-wal") is { } log) File.WriteAllBytes(Path.Combine(folder, name + "-wal"), log);
        return folder;
    }

    static byte[]? ReadShared(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > 64L * 1024 * 1024) return null;
            using var buffer = new MemoryStream();
            file.CopyTo(buffer);
            return buffer.ToArray();
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    // Decodes and re-encodes so only a real image ends up on disk and in the card.
    static bool SavePng(Func<byte[]?> read, string target)
    {
        try
        {
            var bytes = read();
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxImageBytes) return false;
            using var input = new MemoryStream(bytes);
            using var image = Image.FromStream(input);
            if (image.Width < 1 || image.Height < 1 || image.Width > 1024 || image.Height > 1024) return false;
            return Save(image, target);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or ExternalException or OutOfMemoryException) { TryDelete(target + ".tmp"); return false; }
    }

    static bool Save(Image image, string target)
    {
        try
        {
            Directory.CreateDirectory(ImageFolder);
            using var copy = new Bitmap(image);
            copy.Save(target + ".tmp", ImageFormat.Png);
            File.Move(target + ".tmp", target, true);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or ExternalException) { TryDelete(target + ".tmp"); return false; }
    }

    static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..24].ToLowerInvariant();

    static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); else if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal static class ShellIcon
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(Size size, int flags, out IntPtr bitmap); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
    const int IconOnly = 0x4;

    public static Bitmap? Get(string appId, int size)
    {
        SHCreateItemFromParsingName(@"shell:AppsFolder\" + appId, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
        try
        {
            if (factory.GetImage(new Size(size, size), IconOnly, out var handle) != 0 || handle == IntPtr.Zero) return null;
            try
            {
                // FromHbitmap drops alpha; re-read the same 32-bit pixels as ARGB to keep transparency.
                using var opaque = Image.FromHbitmap(handle);
                if (Image.GetPixelFormatSize(opaque.PixelFormat) != 32) return new Bitmap(opaque);
                var data = opaque.LockBits(new Rectangle(Point.Empty, opaque.Size), ImageLockMode.ReadOnly, opaque.PixelFormat);
                try { using var view = new Bitmap(data.Width, data.Height, data.Stride, PixelFormat.Format32bppArgb, data.Scan0); return new Bitmap(view); }
                finally { opaque.UnlockBits(data); }
            }
            finally { DeleteObject(handle); }
        }
        finally { Marshal.ReleaseComObject(factory); }
    }
}

// Minimal access through the SQLite library that ships with Windows. Only ever opens private
// snapshot copies (read-write so SQLite can rebuild the WAL index next to the copy).
internal sealed class Sqlite : IDisposable
{
    const string Lib = "winsqlite3.dll";
    const int ReadWrite = 2, Row = 100, Done = 101, Integer = 1, Float = 2, Text = 3, Blob = 4;
    [DllImport(Lib)] static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Lib)] static extern int sqlite3_close_v2(IntPtr db);
    [DllImport(Lib)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr statement, IntPtr tail);
    [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr statement);
    [DllImport(Lib)] static extern int sqlite3_step(IntPtr statement);
    [DllImport(Lib)] static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
    [DllImport(Lib)] static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] value, int bytes, IntPtr destructor);
    [DllImport(Lib)] static extern int sqlite3_column_count(IntPtr statement);
    [DllImport(Lib)] static extern int sqlite3_column_type(IntPtr statement, int column);
    [DllImport(Lib)] static extern long sqlite3_column_int64(IntPtr statement, int column);
    [DllImport(Lib)] static extern IntPtr sqlite3_column_blob(IntPtr statement, int column);
    [DllImport(Lib)] static extern int sqlite3_column_bytes(IntPtr statement, int column);
    [DllImport(Lib)] static extern IntPtr sqlite3_errmsg(IntPtr db);
    IntPtr db;

    public Sqlite(string path)
    {
        if (sqlite3_open_v2(Utf8(path), out db, ReadWrite, IntPtr.Zero) != 0) { var message = Error(); Dispose(); throw new IOException("SQLite: " + message); }
    }

    public List<object?[]> Query(string sql, params object[] args)
    {
        if (sqlite3_prepare_v2(db, Utf8(sql), -1, out var statement, IntPtr.Zero) != 0) throw new IOException("SQLite: " + Error());
        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                var result = args[i] switch
                {
                    string s => sqlite3_bind_text(statement, i + 1, Encoding.UTF8.GetBytes(s), Encoding.UTF8.GetByteCount(s), new IntPtr(-1)),
                    IConvertible c => sqlite3_bind_int64(statement, i + 1, c.ToInt64(null)),
                    _ => throw new ArgumentException("Typ stöds inte.", nameof(args)),
                };
                if (result != 0) throw new IOException("SQLite: " + Error());
            }
            var rows = new List<object?[]>();
            int step;
            while ((step = sqlite3_step(statement)) == Row)
            {
                var row = new object?[sqlite3_column_count(statement)];
                for (var c = 0; c < row.Length; c++)
                {
                    var type = sqlite3_column_type(statement, c);
                    row[c] = type switch
                    {
                        Integer or Float => sqlite3_column_int64(statement, c),
                        Text => Encoding.UTF8.GetString(Bytes(statement, c)),
                        Blob => Bytes(statement, c),
                        _ => null,
                    };
                }
                rows.Add(row);
            }
            if (step != Done) throw new IOException("SQLite: " + Error());
            return rows;
        }
        finally { sqlite3_finalize(statement); }
    }

    static byte[] Bytes(IntPtr statement, int column)
    {
        var pointer = sqlite3_column_blob(statement, column);
        var length = sqlite3_column_bytes(statement, column);
        var bytes = new byte[length];
        if (length > 0 && pointer != IntPtr.Zero) Marshal.Copy(pointer, bytes, 0, length);
        return bytes;
    }

    string Error() => db == IntPtr.Zero ? "okänt fel" : Marshal.PtrToStringUTF8(sqlite3_errmsg(db)) ?? "okänt fel";
    static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value + "\0");
    public void Dispose() { if (db != IntPtr.Zero) { sqlite3_close_v2(db); db = IntPtr.Zero; } }
}

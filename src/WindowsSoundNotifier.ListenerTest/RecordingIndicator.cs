using System.ComponentModel;
using System.Runtime.InteropServices;
namespace WindowsSoundNotifier.ListenerTest;

internal enum MeterState { Off, Quiet, Sound, Missing }

// A level bar with a caption: green while sound is registered, grey while silent, amber when the source is missing.
internal sealed class LevelMeter : Control
{
    float level;
    MeterState state = MeterState.Off;
    string detail = "";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string Caption { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public Color Track { get; set; } = Color.FromArgb(226, 232, 240);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public Color TextColor { get; set; } = Appearance.Ink;

    public LevelMeter(string caption)
    {
        Caption = caption;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = new Font("Segoe UI", 9, FontStyle.Bold);
    }

    public void Set(float level, MeterState state)
    {
        var text = state switch { MeterState.Sound => "ljud", MeterState.Quiet => "tyst", MeterState.Missing => "saknas", _ => "av" };
        if (Math.Abs(level - this.level) < 0.005f && state == this.state && text == detail) return;
        this.level = level; this.state = state; detail = text;
        Invalidate();
    }

    // Peak to bar length on a -60..0 dBFS scale, so quiet speech still shows.
    static float Fraction(float peak) => Math.Clamp((20f * MathF.Log10(Math.Max(peak, 1e-5f)) + 60f) / 60f, 0f, 1f);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = ClientRectangle;
        using (var track = new SolidBrush(Track)) g.FillRectangle(track, r);
        var fill = state switch
        {
            MeterState.Sound => Color.FromArgb(34, 197, 94),
            MeterState.Missing => Color.FromArgb(245, 158, 11),
            _ => Color.FromArgb(148, 163, 184),
        };
        var width = state == MeterState.Missing ? r.Width : (int)(r.Width * (state == MeterState.Off ? 0 : Fraction(level)));
        using (var brush = new SolidBrush(fill)) g.FillRectangle(brush, r.X, r.Y, width, r.Height);
        var text = state is MeterState.Sound or MeterState.Missing && width > r.Width / 2 ? Color.White : TextColor;
        TextRenderer.DrawText(g, Caption, Font, new Rectangle(r.X + 6, r.Y, r.Width - 12, r.Height), text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, detail, Font, new Rectangle(r.X + 6, r.Y, r.Width - 12, r.Height), text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }
}

// Always on top while recording, also when Notifier is minimised: blinking red dot, length, a meter for what you hear
// and one for the microphone, Stop and Open. Drag it anywhere; the place is remembered. Turns red and stays when a
// recording stopped by itself, until OK is clicked.
internal sealed class RecordingIndicator : Form
{
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    const int WmNcLeftButtonDown = 0xA1, HtCaption = 2, WsExToolWindow = 0x80;
    const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;
    static readonly Color Dark = Color.FromArgb(15, 23, 42), Failure = Color.FromArgb(185, 28, 28), Saved = Color.FromArgb(21, 128, 61), Warning = Color.FromArgb(251, 191, 36);
    // Layout in pixels at 100 % display scaling, scaled to the screen's DPI (fonts in points grow with it by themselves).
    const int Width96 = 584, Row = 46, NoteRow = 24, OpenLeft = 512, OpenLeftBesideOk = 444;
    readonly float scale;

    readonly Label dot = new() { Text = "●", AutoSize = false, Font = new Font("Segoe UI", 15), TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.FromArgb(239, 68, 68) };
    readonly Label title = new() { AutoSize = false, Font = new Font("Segoe UI", 11, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.White };
    readonly LevelMeter system = new("Datorn") { Track = Color.FromArgb(51, 65, 85), TextColor = Color.White };
    readonly LevelMeter mic = new("Mikrofon") { Track = Color.FromArgb(51, 65, 85), TextColor = Color.White };
    readonly Button stop = new() { Text = "■ Stoppa" };
    readonly Button open = new() { Text = "Öppna" };
    readonly Button ok = new() { Text = "OK", Visible = false };
    readonly Label note = new() { AutoSize = false, Font = new Font("Segoe UI", 9), ForeColor = Warning, TextAlign = ContentAlignment.TopLeft, AutoEllipsis = true };
    readonly System.Windows.Forms.Timer hideTimer = new() { Interval = 6000 };
    readonly ToolTip tips = new();
    Point? saved;
    bool failed, shutdown;
    int updates;

    public event Action? StopClicked, OpenClicked, Acknowledged;
    public event Action<Point>? Moved;
    public bool Failed => failed;

    public RecordingIndicator()
    {
        Text = "Inspelning"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual; BackColor = Dark; Font = new Font("Segoe UI", 9);
        scale = DeviceDpi / 96f;
        ClientSize = new(S(Width96), S(Row));
        dot.Bounds = Scaled(8, 6, 26, 34); title.Bounds = Scaled(34, 6, 112, 34);
        system.Bounds = Scaled(148, 11, 130, 24); mic.Bounds = Scaled(284, 11, 130, 24);
        stop.Bounds = Scaled(420, 9, 88, 28); open.Bounds = Scaled(OpenLeft, 9, 64, 28); ok.Bounds = Scaled(OpenLeft, 9, 64, 28);
        note.Bounds = Scaled(12, Row - 4, Width96 - 20, NoteRow);
        foreach (var b in new[] { stop, open, ok })
        {
            b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Color.FromArgb(100, 116, 139); b.ForeColor = Color.White;
            b.BackColor = Color.FromArgb(30, 41, 59); b.Cursor = Cursors.Hand; b.TabStop = false;
        }
        Controls.AddRange([dot, title, system, mic, stop, open, ok, note]);
        tips.SetToolTip(system, "Datorns ljud: det du hör i headset eller högtalare, t.ex. de andra i mötet");
        tips.SetToolTip(mic, "Din mikrofon");
        tips.SetToolTip(stop, "Stoppa och spara inspelningen");
        tips.SetToolTip(open, "Öppna fliken Inspelning");
        stop.Click += (_, _) => StopClicked?.Invoke();
        open.Click += (_, _) => OpenClicked?.Invoke();
        ok.Click += (_, _) => { failed = false; Hide(); Acknowledged?.Invoke(); };
        foreach (Control c in new Control[] { this, dot, title, note, system, mic }) c.MouseDown += Drag;
        hideTimer.Tick += (_, _) => { hideTimer.Stop(); if (!failed) Hide(); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
        FormClosing += (_, e) => { if (!shutdown) { e.Cancel = true; } };
    }

    int S(int pixels) => (int)Math.Round(pixels * scale);
    Rectangle Scaled(int x, int y, int width, int height) => new(S(x), S(y), S(width), S(height));

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= WsExToolWindow; return p; } } // not in Alt+Tab

    public void SetSavedPosition(int? x, int? y) => saved = x is { } px && y is { } py ? new(px, py) : null;

    public void ShowRecording()
    {
        hideTimer.Stop(); failed = false;
        BackColor = Dark; stop.Visible = true; open.Visible = true; ok.Visible = false; system.Visible = true; mic.Visible = true; dot.Visible = true;
        dot.ForeColor = Color.FromArgb(239, 68, 68);
        title.Text = "0:00:00"; SetNote("");
        Place(); Show(); KeepOnTop();
    }

    // Back on top of other always-on-top windows, without taking the focus (Form.TopMost would activate the window).
    void KeepOnTop() { if (IsHandleCreated) SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate); }

    public void ShowStatus(TimeSpan length, bool blink, float systemLevel, MeterState systemState, float micLevel, MeterState micState, string warning)
    {
        if (failed) return;
        title.Text = WindowsSoundNotifier.Core.RecordingNames.Clock(length);
        dot.ForeColor = blink ? Color.FromArgb(239, 68, 68) : Color.FromArgb(127, 29, 29);
        system.Set(systemLevel, systemState);
        mic.Set(micLevel, micState);
        SetNote(warning);
        if (!Visible) Show();
        if (++updates % 20 == 0) KeepOnTop();
    }

    public void ShowFailure(string message)
    {
        hideTimer.Stop(); failed = true;
        BackColor = Failure; dot.Visible = true; dot.ForeColor = Color.White;
        title.Text = "STOPPADE"; system.Visible = false; mic.Visible = false; stop.Visible = false; open.Visible = true; open.Left = S(OpenLeftBesideOk); ok.Visible = true;
        note.ForeColor = Color.White; SetNote(message, force: true);
        Place(); Show(); KeepOnTop();
    }

    public void ShowSaved(string message)
    {
        failed = false;
        BackColor = Saved; dot.Visible = false; title.Text = "✓ Sparad"; system.Visible = false; mic.Visible = false; stop.Visible = false; ok.Visible = false; open.Visible = true;
        note.ForeColor = Color.White; SetNote(message, force: true);
        Show(); hideTimer.Stop(); hideTimer.Start();
    }

    void SetNote(string text, bool force = false)
    {
        if (!force) note.ForeColor = Warning;
        // Warnings take one line; a failure or saved message wraps onto a second one when needed, so the file name shows.
        var lines = text.Length == 0 ? 0 : force && TextRenderer.MeasureText(text, note.Font).Width > note.Width ? 2 : 1;
        var height = S(Row + lines * NoteRow);
        if (text == note.Text && ClientSize.Height == height) return;
        note.Text = text;
        note.Height = S(Math.Max(1, lines) * NoteRow - 2);
        open.Left = S(ok.Visible ? OpenLeftBesideOk : OpenLeft);
        ClientSize = new(ClientSize.Width, height);
    }

    // The remembered place when it is still on a screen, otherwise top centre of the primary screen.
    void Place()
    {
        var area = (Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
        var location = new Point(area.Left + (area.Width - Width) / 2, area.Top + 8);
        if (saved is { } p && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(p.X, p.Y, Width, Height)) && s.WorkingArea.Contains(p.X + Width / 2, p.Y + 10))) location = p;
        Location = location;
    }

    void Drag(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, WmNcLeftButtonDown, HtCaption, IntPtr.Zero);
        saved = Location;
        Moved?.Invoke(Location);
    }

    void DisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(() => { if (Visible) Place(); }); } catch (InvalidOperationException) { }
    }

    public void Shutdown()
    {
        shutdown = true;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
        hideTimer.Dispose(); tips.Dispose();
        Close(); Dispose();
    }
}

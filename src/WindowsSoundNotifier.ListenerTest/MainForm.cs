using System.ComponentModel;
using Windows.ApplicationModel;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using WindowsSoundNotifier.Core;

namespace WindowsSoundNotifier.ListenerTest;

internal sealed partial class MainForm : Form
{
    readonly SettingsStore store;
    readonly Settings settings;
    readonly NoticeTracker tracker = new();
    readonly DuplicateFilter duplicates = new(TimeSpan.FromSeconds(10));
    readonly TextBox log = new() { Multiline=true, ReadOnly=true, Dock=DockStyle.Fill, ScrollBars=ScrollBars.Both, WordWrap=false };
    readonly Label status = new() { AutoSize=true, Text="Startar…" };
    readonly Label deviceStatus = new() { AutoSize=true };
    readonly ComboBox devices = new() { Width=600, DropDownStyle=ComboBoxStyle.DropDownList };
    readonly ComboBox fallbackDevices = new() { Width=600, DropDownStyle=ComboBoxStyle.DropDownList };
    static readonly Endpoint NoFallback = new("","Ingen – tyst när standardhögtalaren saknas");
    readonly ComboBox sound = new() { Width=500, DropDownStyle=ComboBoxStyle.DropDownList,DisplayMember="Label",ValueMember="Value" };
    readonly DataGridViewComboBoxColumn ruleSounds = new() { DataPropertyName="Sound",HeaderText="Ljudsignal",FillWeight=110,DisplayMember="Label",ValueMember="Value",DisplayStyle=DataGridViewComboBoxDisplayStyle.DropDownButton };
    readonly NumericUpDown volume = new() { Minimum=0, Maximum=100, Width=80 };
    readonly CheckBox enabled = new() { Text="Notifieraren aktiv", AutoSize=true };
    readonly CheckBox unknown = new() { Text="Aktivera nya avsändare automatiskt", AutoSize=true };
    readonly CheckBox startup = new() { Text="Starta med Windows", AutoSize=true };
    readonly DataGridView grid = new() { Dock=DockStyle.Fill, AutoGenerateColumns=false, AllowUserToAddRows=false, AllowUserToDeleteRows=false, AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill };
    readonly BindingList<Rule> rows;
    readonly NotifyIcon tray;
    readonly ToolStripMenuItem pause;
    readonly ToolStripMenuItem pendingMenu;
    readonly AcknowledgementForm acknowledgements;
    readonly System.Windows.Forms.Timer reminderTimer = new() { Interval=1000 };
    readonly System.Windows.Forms.Timer cardTimer = new() { Interval=1000 };
    readonly System.Windows.Forms.Timer timer = new() { Interval=2000 };
    readonly System.Windows.Forms.Timer deviceTimer = new() { Interval=10000 };
    // Watched programs: wall-clock checks every WatchIntervalMinutes, ticking every 30 s so sleep cannot stretch the interval.
    readonly System.Windows.Forms.Timer watchTimer = new() { Interval=30000 };
    readonly WatchSchedule watchSchedule = new(DateTimeOffset.Now+AppWatch.FirstCheckDelay);
    readonly DataGridView watchGrid = new() { Dock=DockStyle.Fill, AutoGenerateColumns=false, AllowUserToAddRows=false, AllowUserToDeleteRows=false, AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill, SelectionMode=DataGridViewSelectionMode.FullRowSelect, MultiSelect=false };
    readonly BindingList<WatchedApp> watched;
    readonly Label watchStatus = new() { AutoSize=true };
    UserNotificationListener? listener;
    HashSet<string> current = [];
    bool initializing=true, busy, subscribed, exiting, playing, startupBusy;
    string lastAccess="", lastDevice="", deviceList="";
    DateTimeOffset lastSound = DateTimeOffset.MinValue;
    CancellationTokenSource? soundCancellation;
    string? soundingNotice;
    readonly Label activityBadge=new(){AutoSize=true,Padding=new(14,7,14,7),Font=new Font("Segoe UI",10,FontStyle.Bold)};
    readonly Icon appIcon=AppIcon.Create();
    // Detail lookups per pending card (toast XML, icon); retried briefly in case Windows has not stored it yet.
    readonly Dictionary<string,int> detailAttempts=[];
    readonly HashSet<string> logoAttempts=new(StringComparer.OrdinalIgnoreCase);
    const int DetailTries=4;

    public MainForm(bool background)
    {
        store = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WindowsSoundNotifier","settings.json"));
        settings = store.Load();
        acknowledgements=new AcknowledgementForm(Acknowledge,OpenSender);
        acknowledgements.SetPlacement(settings.AcknowledgementCorner,settings.AcknowledgementScreen);
        rows = new(settings.Rules);
        watched = new(settings.WatchedApps);
        Text="Windows Sound Notifier"; Font=new Font("Segoe UI",10);BackColor=Appearance.Canvas;
        ClientSize=new(1180,820); MinimumSize=new(960,620);
        Icon=appIcon;
        var tabs = new TabControl { Dock=DockStyle.Fill };
        var general = new TabPage("Allmänt"); var rules = new TabPage("Program och regler"); var diagnostic = new TabPage("Diagnostik");
        tabs.TabPages.AddRange([general,BuildRecordingTab(),rules,BuildWatchTab(),BuildCameraTab(),diagnostic]); Controls.Add(tabs);
        var flow = new FlowLayoutPanel { Dock=DockStyle.Fill, FlowDirection=FlowDirection.TopDown, WrapContents=false, AutoScroll=true, Padding=new(15) };
        general.Controls.Add(flow);
        flow.Controls.Add(enabled); flow.Controls.Add(startup); flow.Controls.Add(new Label { Text="Ljudutgång (ingen reservutgång används)", AutoSize=true }); flow.Controls.Add(devices); flow.Controls.Add(deviceStatus);
        flow.Controls.Add(Button("Uppdatera enheter",RefreshDevices));
        flow.Controls.Add(new Label { Text="Standardvolym (%)",AutoSize=true }); flow.Controls.Add(volume);
        flow.Controls.Add(new Label { Text="Standardljud (WAV begränsas till 10 sekunder)",AutoSize=true }); flow.Controls.Add(sound);
        flow.Controls.Add(Button("Välj annan WAV…",ChooseSound));
        flow.Controls.Add(Button("Använd inbyggt pling",()=>sound.SelectedValue=""));
        flow.Controls.Add(Button("Testa standardljudet",async ()=>await Play(settings.Sound,settings.Volume,true)));
        flow.Controls.Add(unknown);
        flow.Controls.Add(new Label { Text="Placering av kvittensaviseringar (alltid överst)",AutoSize=true });
        var corners=new ComboBox { Width=300,DropDownStyle=ComboBoxStyle.DropDownList,DisplayMember="Label",ValueMember="Value" };
        corners.DataSource=new[]{new SoundChoice("BottomLeft","Nedre vänstra hörnet"),new SoundChoice("BottomRight","Nedre högra hörnet"),new SoundChoice("TopLeft","Övre vänstra hörnet"),new SoundChoice("TopRight","Övre högra hörnet")};
        corners.SelectedValue=settings.AcknowledgementCorner;flow.Controls.Add(corners);
        var screens=new ComboBox { Width=400,DropDownStyle=ComboBoxStyle.DropDownList,DisplayMember="Label",ValueMember="Value" };
        var screenChoices=new List<SoundChoice>{new("","Primärskärm (automatiskt)")};
        screenChoices.AddRange(Screen.AllScreens.Select((s,i)=>new SoundChoice(s.DeviceName,$"Skärm {i+1}: {s.DeviceName}")));
        if(settings.AcknowledgementScreen.Length>0 && !screenChoices.Any(s=>s.Value==settings.AcknowledgementScreen))screenChoices.Add(new(settings.AcknowledgementScreen,"Tidigare skärm (frånkopplad; primärskärm används)"));
        screens.DataSource=screenChoices;screens.SelectedValue=settings.AcknowledgementScreen;flow.Controls.Add(screens);
        corners.SelectedIndexChanged+=(_,_)=>{if(corners.SelectedValue is string value){settings.AcknowledgementCorner=value;acknowledgements.SetPlacement(value,settings.AcknowledgementScreen);Save();}};
        screens.SelectedIndexChanged+=(_,_)=>{if(screens.SelectedValue is string value){settings.AcknowledgementScreen=value;acknowledgements.SetPlacement(settings.AcknowledgementCorner,value);Save();}};
        flow.Controls.Add(new Label { Text="Stör ej avläses inte i denna version. Pausa egna ljud med ett klick i systemfältet.",AutoSize=true });
        var diagFlow = new FlowLayoutPanel { Dock=DockStyle.Top, Height=95, AutoSize=false };
        diagnostic.Controls.Add(log); diagnostic.Controls.Add(diagFlow); diagFlow.Controls.Add(status);
        diagFlow.Controls.Add(Button("Begär Windows-behörighet",async ()=>await StartListener(true)));
        diagFlow.Controls.Add(Button("Skicka lokal testavisering",SendTest));
        var explanation = new Label { Text="Loggen visar endast avsändare, ID och teknisk status. Aviseringstext sparas bara för kort som väntar på kvittens och raderas vid kvittens.",AutoSize=true }; diagFlow.Controls.Add(explanation);
        grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName="Enabled",HeaderText="Aktiv",FillWeight=25 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName="Name",HeaderText="Program",ReadOnly=true,FillWeight=70 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName="AppId",HeaderText="App-ID",ReadOnly=true,FillWeight=130 });
        RefreshSoundChoices();
        grid.Columns.Add(ruleSounds);
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName="Volume",HeaderText="Volym %",FillWeight=30 });
        grid.Columns.Add(new DataGridViewButtonColumn { Text="Välj WAV",UseColumnTextForButtonValue=true,FillWeight=30 });
        grid.Columns.Add(new DataGridViewButtonColumn { Text="Testa",UseColumnTextForButtonValue=true,FillWeight=25 });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName="RequireAcknowledgement",HeaderText="Kvittens + påminnelse",FillWeight=55,ToolTipText="Behåller varje ny avisering tills du kvitterar den. Ljud var tredje minut i högst 30 minuter. Kräver även Aktiv." });
        grid.DataSource=rows; rules.Controls.Add(grid);
        grid.CellMouseClick += (_,e)=>
        {
            if(e.Button!=MouseButtons.Left || e.RowIndex<0 || e.ColumnIndex<0 || grid.Columns[e.ColumnIndex]!=ruleSounds)return;
            var cell=grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
            grid.CurrentCell=cell;
            if(!grid.BeginEdit(true))return;
            // Open after the grid has finished handling this click, otherwise its
            // native mouse handling can close the editor's freshly opened list.
            BeginInvoke(()=>
            {
                if(!IsDisposed && grid.CurrentCell==cell && grid.EditingControl is DataGridViewComboBoxEditingControl combo && !combo.DroppedDown)
                    combo.DroppedDown=true;
            });
        };
        grid.CurrentCellDirtyStateChanged += (_,_)=> { if(grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        grid.CellValueChanged += (_,_)=>Save();
        grid.CellEndEdit += (_,_)=> { settings.Validate(); Save(); grid.Refresh(); };
        grid.DataError += (_,e)=> { e.ThrowException=false; Write("Ogiltigt regelvärde. Volym ska vara ett heltal 0–100."); };
        grid.CellContentClick += async (_,e)=>
        {
            if(e.RowIndex<0) return;
            var r=rows[e.RowIndex];
            if(e.ColumnIndex==5)
            {
                using var dialog = new OpenFileDialog { Filter="WAV|*.wav",CheckFileExists=true,InitialDirectory=SoundCatalog.Folder };
                if(dialog.ShowDialog(this)==DialogResult.OK) { r.Sound=SoundPaths.Normalize(dialog.FileName); RefreshSoundChoices(); grid.Refresh(); Save(); }
            }
            if(e.ColumnIndex==6) await Play(r.Sound.Length==0?settings.Sound:r.Sound,r.Volume,true);
        };
        var menu=new ContextMenuStrip();
        recordMenu=new ToolStripMenuItem("●  Starta inspelning",null,async (_,_)=>await ToggleRecording());menu.Items.Add(recordMenu);
        menu.Items.Add("Inställningar",null,(_,_)=>ShowSettings());
        pendingMenu=new ToolStripMenuItem("Aviseringar att kvittera",null,(_,_)=>acknowledgements.Render(settings.Pending,true));menu.Items.Add(pendingMenu);
        menu.Items.Add("Felsök kameran",null,(_,_)=>ShowCameraCheck());
        pause=new ToolStripMenuItem("Pausa ljud",null,(_,_)=>Toggle()); menu.Items.Add(pause);
        menu.Items.Add("Avsluta",null,async (_,_)=>{if(!await ConfirmExit())return;exiting=true; Close();});
        tray=new NotifyIcon { Icon=appIcon,Text="Windows Sound Notifier",Visible=true,ContextMenuStrip=menu };
        tray.MouseClick += (_,e)=> { if(e.Button==MouseButtons.Left) ShowSettings(); };
        enabled.Checked=settings.Enabled; unknown.Checked=settings.UnknownEnabled; volume.Value=settings.Volume; sound.SelectedValue=settings.Sound;
        enabled.CheckedChanged += (_,_)=> {settings.Enabled=enabled.Checked; if(!settings.Enabled)soundCancellation?.Cancel(); UpdateTray(); Save();};
        unknown.CheckedChanged += (_,_)=> {settings.UnknownEnabled=unknown.Checked; Save();};
        volume.ValueChanged += (_,_)=> {settings.Volume=(int)volume.Value; Save();};
        sound.SelectedIndexChanged += (_,_)=> {if(!initializing && sound.SelectedItem is SoundChoice choice){settings.Sound=choice.Value;Save();}};
        devices.SelectedIndexChanged += (_,_)=> { if(!initializing && devices.SelectedItem is Endpoint { Missing:false } d) { settings.DeviceId=d.Id; settings.DeviceName=d.Name; Save(); Write($"Standardhögtalare: {d.Name} [{d.Id}]"); BeginInvoke(()=>CheckDevice()); } };
        fallbackDevices.SelectedIndexChanged += (_,_)=> { if(!initializing && fallbackDevices.SelectedItem is Endpoint { Missing:false } d) { settings.FallbackDeviceId=d.Id; settings.FallbackDeviceName=d.Id.Length==0?"":d.Name; Save(); Write(d.Id.Length==0?"Ingen reservhögtalare.":$"Reservhögtalare: {d.Name} [{d.Id}]"); BeginInvoke(()=>CheckDevice()); } };
        startup.CheckedChanged += async (_,_)=>await ChangeStartup();
        timer.Tick += async (_,_)=>await Sync(); deviceTimer.Tick += (_,_)=>CheckDevice();
        reminderTimer.Tick+=async (_,_)=>await Remind();
        cardTimer.Tick+=(_,_)=>acknowledgements.RefreshStatus();
        watchTimer.Tick+=(_,_)=>{if(watchSchedule.Due(DateTimeOffset.Now))CheckWatched(false);};
        Shown += async (_,_)=>
        {
            initializing=false; RefreshDevices(); UpdateTray();
            if(store.Warning!=null) Write(store.Warning);
            try { Write("Paket: "+Package.Current.Id.FullName); } catch(Exception ex) {Write(ex.Message);}
            await RefreshStartup(); await StartListener(false); deviceTimer.Start();
            NoticeDetails.Prune(settings.Pending);
            UpdatePending(true);reminderTimer.Start();cardTimer.Start();
            UpdateWatchStatus();watchTimer.Start();
            StartRecordingFeature();
            if(background) HideToTray();
        };
        Resize+=(_,_)=>{if(WindowState==FormWindowState.Minimized)HideToTray();};
        // Windows shutting down or signing out: save a recording in progress and let Notifier close.
        FormClosing += (_,e)=> {if(e.CloseReason==CloseReason.WindowsShutDown){exiting=true;StopRecordingNow();return;} if(!exiting) {e.Cancel=true;HideToTray();}};
        FormClosed += (_,_)=> {StopRecordingNow();recordingTimer.Dispose();alarmTimer.Dispose();indicator.Shutdown();watchTimer.Stop();watchTimer.Dispose();reminderTimer.Stop();cardTimer.Stop();reminderTimer.Dispose();cardTimer.Dispose();acknowledgements.Shutdown();timer.Stop();deviceTimer.Stop();timer.Dispose();deviceTimer.Dispose();tray.Visible=false;tray.Dispose();if(subscribed && listener!=null)listener.NotificationChanged-=Changed;};
        ApplyAppearance(tabs,general,flow,rules,diagnostic);
    }
    void ApplyAppearance(TabControl tabs,TabPage general,FlowLayoutPanel flow,TabPage rules,TabPage diagnostic)
    {
        var original=flow.Controls.Cast<Control>().ToArray();
        flow.Controls.Clear();general.Controls.Remove(flow);flow.Dispose();
        var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Padding=new(22),BackColor=Appearance.Canvas};general.Controls.Add(scroll);
        var layout=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=1,BackColor=Appearance.Canvas};
        layout.ColumnStyles.Add(new(SizeType.Percent,58));layout.ColumnStyles.Add(new(SizeType.Percent,42));scroll.Controls.Add(layout);
        original[2].Text="Standardhögtalare";original[6].Text="Volym (%)";original[8].Text="Ljudsignal";
        deviceStatus.ForeColor=Appearance.Muted;
        original[11].Dispose();
        var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};
        original[10].Text="Egen WAV…";original[12].Text="▶  Testa ljud";actions.Controls.Add(original[10]);actions.Controls.Add(original[12]);
        var audio=Appearance.Card("Ljud && högtalare","Aviseringar i högtalaren. Övrigt ljud i headsetet.",new Control[]{original[2],original[3],new Label{Text="Reservhögtalare – när standardhögtalaren saknas, t.ex. utan docka",AutoSize=true},fallbackDevices,original[4],original[5],original[6],original[7],original[8],original[9],actions});
        var behavior=Appearance.Card("Din notifierare","Inställningarna sparas automatiskt.",new[]{original[0],original[1],original[13]});
        var placement=Appearance.Card("Kvittensaviseringar","Visas överst, tills du kvitterar.",original.Skip(15).Take(2));
        original[14].Dispose();
        var right=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1};
        right.ColumnStyles.Add(new(SizeType.Percent,100));right.Controls.Add(behavior,0,0);right.Controls.Add(placement,0,1);
        var note=original[17];note.Margin=new(4,5,16,15);right.Controls.Add(note,0,2);
        layout.Controls.Add(audio,0,0);layout.Controls.Add(right,1,0);
        void ResizeCards()
        {
            var leftWidth=Math.Max(350,(int)(scroll.ClientSize.Width*.58)-65);
            var rightWidth=Math.Max(280,(int)(scroll.ClientSize.Width*.42)-65);
            foreach(var c in audio.Controls.Cast<Control>()){c.MaximumSize=new(leftWidth,0);if(c is ComboBox)c.Width=leftWidth;}
            deviceStatus.MaximumSize=new(leftWidth,0);
            foreach(var card in new[]{behavior,placement})foreach(var c in card.Controls.Cast<Control>()){c.MaximumSize=new(rightWidth,0);if(c is ComboBox)c.Width=rightWidth;}
            note.MaximumSize=new(rightWidth,0);
            foreach(var card in new[]{audio,behavior,placement})
            {
                var width=card==audio?leftWidth:rightWidth;
                card.RowCount=card.Controls.Count;
                for(var i=0;i<card.Controls.Count;i++)
                {
                    var c=card.Controls[i];
                    c.MinimumSize=Size.Empty;c.MaximumSize=Size.Empty;
                    var height=c is Label?TextRenderer.MeasureText(c.Text,c.Font,new Size(width,10000),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height:c is FlowLayoutPanel?42:c is CheckBox?34:c is System.Windows.Forms.Button?38:30;
                    var minWidth=c is NumericUpDown?110:0;
                    c.MinimumSize=new(minWidth,height);c.MaximumSize=new(width,height);c.Height=height;
                    if(c is NumericUpDown){c.AutoSize=false;c.Width=110;c.Anchor=AnchorStyles.Left;}
                    if(c is System.Windows.Forms.Button button){button.AutoSize=false;button.Padding=new(8,0,8,0);button.Width=Math.Min(width,Math.Max(150,TextRenderer.MeasureText(button.Text,button.Font).Width+32));}
                    if(i>=card.RowStyles.Count)card.RowStyles.Add(new());
                    card.RowStyles[i].SizeType=SizeType.Absolute;card.RowStyles[i].Height=height+c.Margin.Vertical;
                }
            }
        }
        scroll.SizeChanged+=(_,_)=>ResizeCards();
        tabs.Padding=new(24,12);tabs.Font=new Font("Segoe UI",10);tabs.DrawMode=TabDrawMode.OwnerDrawFixed;
        tabs.DrawItem+=(_,e)=>{var selected=e.Index==tabs.SelectedIndex;using var brush=new SolidBrush(selected?Color.White:Appearance.Canvas);e.Graphics.FillRectangle(brush,e.Bounds);TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,tabs.Font,e.Bounds,selected?Appearance.Accent:Appearance.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);if(selected){using var pen=new Pen(Appearance.Accent,3);e.Graphics.DrawLine(pen,e.Bounds.Left+12,e.Bounds.Bottom-2,e.Bounds.Right-12,e.Bounds.Bottom-2);}};
        foreach(TabPage page in tabs.TabPages){page.BackColor=Appearance.Canvas;page.Padding=new(10);}
        foreach(TabPage page in tabs.TabPages)if(page!=general)page.Padding=new(22);
        Appearance.Style(this);
        Appearance.Primary((System.Windows.Forms.Button)original[12]);
        var heading=new Panel{Dock=DockStyle.Top,Height=88,BackColor=Color.White,Padding=new(28,16,28,12)};
        heading.Controls.Add(new Label{Text="Sound Notifier",Font=new Font("Segoe UI",22,FontStyle.Bold),ForeColor=Appearance.Ink,AutoSize=true,Location=new(28,15)});
        activityBadge.Anchor=AnchorStyles.Right|AnchorStyles.Top;heading.Controls.Add(activityBadge);
        heading.Resize+=(_,_)=>activityBadge.Location=new(heading.ClientSize.Width-activityBadge.Width-28,33);
        activityBadge.SizeChanged+=(_,_)=>activityBadge.Location=new(heading.ClientSize.Width-activityBadge.Width-28,33);
        Controls.Add(heading);
        var footer=new Label{Text="LOKALT PÅ DIN DATOR     •     Inställningarna sparas automatiskt",Dock=DockStyle.Bottom,Height=36,TextAlign=ContentAlignment.MiddleLeft,Padding=new(28,0,0,0),ForeColor=Appearance.Muted,Font=new Font("Segoe UI",9)};Controls.Add(footer);
        foreach(var g in new[]{grid,watchGrid})
        {
            g.BackgroundColor=Color.White;g.BorderStyle=BorderStyle.None;g.RowHeadersVisible=false;g.EnableHeadersVisualStyles=false;
            g.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=Color.FromArgb(226,232,240),ForeColor=Appearance.Ink,Font=new Font("Segoe UI",9,FontStyle.Bold),Padding=new(8)};
            g.ColumnHeadersHeight=54;g.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.DefaultCellStyle=new DataGridViewCellStyle{BackColor=Color.White,ForeColor=Appearance.Ink,SelectionBackColor=Color.FromArgb(219,234,254),SelectionForeColor=Appearance.Ink,Padding=new(6),Font=new Font("Segoe UI",10)};
            g.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(248,250,252);g.RowTemplate.Height=48;g.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;g.GridColor=Color.FromArgb(226,232,240);
        }
        grid.Columns[2].Visible=false;grid.Columns[1].FillWeight=95;grid.Columns[3].FillWeight=140;
        log.BackColor=Color.FromArgb(15,23,42);log.ForeColor=Color.FromArgb(203,213,225);log.Font=new Font("Consolas",9);log.BorderStyle=BorderStyle.None;
        ResizeCards();
    }
    TabPage BuildWatchTab()
    {
        var page=new TabPage("Håll igång");
        var top=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new(0,0,0,12)};
        top.Controls.Add(new Label{Text="Programmen i listan kontrolleras regelbundet. Körs ett program inte, till exempel Slack efter en krasch eller stängning, startar Notifier det igen.",AutoSize=true});
        var interval=new NumericUpDown{Minimum=AppWatch.MinIntervalMinutes,Maximum=AppWatch.MaxIntervalMinutes,Value=settings.WatchIntervalMinutes,Width=90};
        interval.ValueChanged+=(_,_)=>{settings.WatchIntervalMinutes=(int)interval.Value;watchSchedule.Reschedule(DateTimeOffset.Now,settings.WatchIntervalMinutes);Save();UpdateWatchStatus();};
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=new(0,6,0,0)};
        row.Controls.Add(new Label{Text="Kontrollera var",AutoSize=true,Margin=new(0,5,8,0)});row.Controls.Add(interval);row.Controls.Add(new Label{Text="minut",AutoSize=true,Margin=new(8,5,0,0)});
        var buttons=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=new(0,6,0,0)};
        buttons.Controls.Add(Button("Lägg till öppet program…",AddRunning));
        buttons.Controls.Add(Button("Lägg till programfil…",AddFile));
        buttons.Controls.Add(Button("Kontrollera nu",()=>CheckWatched(true)));
        top.Controls.Add(row);top.Controls.Add(buttons);top.Controls.Add(watchStatus);
        watchGrid.Columns.Add(new DataGridViewCheckBoxColumn{DataPropertyName="Enabled",HeaderText="Aktiv",FillWeight=38});
        watchGrid.Columns.Add(new DataGridViewTextBoxColumn{DataPropertyName="Name",HeaderText="Program",ReadOnly=true,FillWeight=70});
        watchGrid.Columns.Add(new DataGridViewTextBoxColumn{DataPropertyName="ProcessName",HeaderText="Process",ReadOnly=true,FillWeight=50});
        watchGrid.Columns.Add(new DataGridViewTextBoxColumn{DataPropertyName="Launch",HeaderText="Startas via",ReadOnly=true,FillWeight=130});
        watchGrid.Columns.Add(new DataGridViewTextBoxColumn{DataPropertyName="Status",HeaderText="Senaste kontroll",ReadOnly=true,FillWeight=90});
        var remove=new DataGridViewButtonColumn{Text="Ta bort",UseColumnTextForButtonValue=true,FillWeight=30};watchGrid.Columns.Add(remove);
        watchGrid.DataSource=watched;
        watchGrid.CurrentCellDirtyStateChanged+=(_,_)=>{if(watchGrid.IsCurrentCellDirty)watchGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
        watchGrid.CellValueChanged+=(_,_)=>{Save();UpdateWatchStatus();};
        watchGrid.CellContentClick+=(_,e)=>
        {
            if(e.RowIndex<0 || watchGrid.Columns[e.ColumnIndex]!=remove)return;
            var app=watched[e.RowIndex];watched.RemoveAt(e.RowIndex);Save();UpdateWatchStatus();
            Write($"Håll igång: {app.Name} borttaget ur listan.");
        };
        page.Controls.Add(watchGrid);page.Controls.Add(top);
        return page;
    }
    void AddRunning()
    {
        List<AppLauncher.Candidate> candidates;
        try{candidates=AppLauncher.Candidates().Where(c=>!AppWatch.Contains(settings.WatchedApps,c.ProcessName)).ToList();}
        catch(Exception ex){Write("Håll igång: kunde inte läsa öppna program: "+ex.Message);return;}
        if(candidates.Count==0){MessageBox.Show(this,"Inga nya program med öppet fönster hittades. Öppna programmet först eller välj dess programfil.","Håll igång");return;}
        using var dialog=new Form{Text="Lägg till öppet program",StartPosition=FormStartPosition.CenterParent,ClientSize=new(620,440),FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,Font=Font,BackColor=Color.White,Padding=new(14)};
        var list=new ListBox{Dock=DockStyle.Fill,IntegralHeight=false,BorderStyle=BorderStyle.FixedSingle};
        list.Items.AddRange([..candidates]);
        list.SelectedIndex=Math.Max(0,candidates.FindIndex(c=>c.ProcessName.Equals("slack",StringComparison.OrdinalIgnoreCase)));
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new(0,12,0,0)};
        var ok=new Button{Text="Lägg till",DialogResult=DialogResult.OK,AutoSize=true};var cancel=new Button{Text="Avbryt",DialogResult=DialogResult.Cancel,AutoSize=true};
        footer.Controls.Add(ok);footer.Controls.Add(cancel);
        dialog.Controls.Add(list);dialog.Controls.Add(footer);
        dialog.Controls.Add(new Label{Text="Välj programmet som alltid ska vara igång:",Dock=DockStyle.Top,AutoSize=true,Padding=new(0,0,0,8)});
        dialog.AcceptButton=ok;dialog.CancelButton=cancel;
        list.DoubleClick+=(_,_)=>{if(list.SelectedItem!=null)dialog.DialogResult=DialogResult.OK;};
        Appearance.Style(dialog);Appearance.Primary(ok);
        if(dialog.ShowDialog(this)==DialogResult.OK && list.SelectedItem is AppLauncher.Candidate chosen)AddWatched(chosen);
    }
    void AddFile()
    {
        using var d=new OpenFileDialog{Filter="Program|*.exe",CheckFileExists=true,InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)};
        if(d.ShowDialog(this)==DialogResult.OK)AddWatched(AppLauncher.FromFile(d.FileName));
    }
    void AddWatched(AppLauncher.Candidate c)
    {
        if(AppWatch.Contains(settings.WatchedApps,c.ProcessName)){MessageBox.Show(this,$"{c.ProcessName}.exe finns redan i listan.","Håll igång");return;}
        watched.Add(new WatchedApp{Name=c.Name,ProcessName=c.ProcessName,Launch=c.Launch});
        Save();UpdateWatchStatus();
        Write($"Håll igång: {c.Name} tillagt; process={c.ProcessName}.exe; startas via {c.Launch}");
    }
    void CheckWatched(bool manual)
    {
        var now=DateTimeOffset.Now;
        watchSchedule.Checked(now,settings.WatchIntervalMinutes);
        var active=settings.WatchedApps.Where(a=>a.Enabled).ToList();
        foreach(var a in settings.WatchedApps.Where(a=>!a.Enabled))a.Status="Av";
        if(active.Count>0)
        {
            try
            {
                var missing=AppWatch.Missing(active,AppLauncher.RunningProcessNames());
                foreach(var a in active.Except(missing))a.Status=$"Kördes {now:HH:mm}";
                foreach(var a in missing)
                {
                    try{AppLauncher.Start(a);a.Status=$"Startades {now:HH:mm}";Write($"Håll igång: {a.Name} kördes inte och startades.");}
                    catch(Exception ex){a.Status=$"Startfel {now:HH:mm}: {ex.Message}";Write($"Håll igång: {a.Name} kunde inte startas: 0x{ex.HResult:X8} {ex.Message}");}
                }
                if(manual && missing.Count==0)Write($"Håll igång: alla {active.Count} aktiva program körs.");
            }
            catch(Exception ex){Write("Håll igång: kunde inte läsa processlistan: "+ex.Message);}
        }
        watchGrid.Refresh();UpdateWatchStatus();
    }
    void UpdateWatchStatus()
    {
        if(!settings.WatchedApps.Any(a=>a.Enabled)){watchStatus.Text="Inga aktiva program i listan.";return;}
        var next=watchSchedule.Next;
        watchStatus.Text=$"Nästa kontroll {(next.Date==DateTimeOffset.Now.Date?"":next.ToString("d MMM "))}kl. {next:HH:mm}"+(watchSchedule.Last is {} last?$"  •  senaste kl. {last:HH:mm}":"");
    }
    static Button Button(string text,Action action) { var b=new Button { Text=text,AutoSize=true }; b.Click+=(_,_)=>action(); return b; }
    void HideToTray(){Hide();ShowInTaskbar=false;}
    void ShowSettings() { ShowInTaskbar=true;WindowState=FormWindowState.Normal;Show();Activate(); }
    void Toggle() { enabled.Checked=!enabled.Checked; }
    void UpdateTray() {pause.Text=settings.Enabled?"Pausa ljud":"Aktivera ljud";tray.Text=settings.Enabled?"Windows Sound Notifier – aktiv":"Windows Sound Notifier – pausad";activityBadge.Text=settings.Enabled?"●  AKTIV":"●  PAUSAD";activityBadge.ForeColor=settings.Enabled?Color.FromArgb(21,128,61):Color.FromArgb(180,83,9);activityBadge.BackColor=settings.Enabled?Color.FromArgb(220,252,231):Color.FromArgb(254,243,199);}
    void Write(string message)
    {
        if(IsDisposed) return;
        if(log.Lines.Length>500)log.Clear();
        log.AppendText($"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
    }
    void Save() { if(initializing)return;try {store.Save(settings);}catch(Exception ex){Write("Kunde inte spara: "+ex.Message);} }
    void RefreshSoundChoices()
    {
        var previous=initializing;initializing=true;
        try
        {
            var configured=settings.Rules.Select(r=>r.Sound).Append(settings.Sound).ToArray();
            sound.DataSource=SoundCatalog.Choices("Inbyggt pling",configured);sound.SelectedValue=settings.Sound;
            ruleSounds.DataSource=SoundCatalog.Choices("Använd standardljud",configured);
        }
        finally{initializing=previous;}
    }
    void ChooseSound()
    {
        using var d=new OpenFileDialog{Filter="WAV|*.wav",CheckFileExists=true,InitialDirectory=SoundCatalog.Folder};
        if(d.ShowDialog(this)==DialogResult.OK){settings.Sound=SoundPaths.Normalize(d.FileName);RefreshSoundChoices();Save();}
    }
    void RefreshDevices() { deviceList=""; CheckDevice(); }
    // Runs every 10 s and before each sound: finds the standard and reserve speakers again by name when the dock gave
    // them new IDs, and never plays on another speaker that now has a saved ID. Standard when connected, else reserve.
    SpeakerChoice? CheckDevice()
    {
        try
        {
            var active=AudioService.Devices();
            var before=(settings.DeviceId,settings.DeviceName,settings.FallbackDeviceId,settings.FallbackDeviceName);
            var choice=Speakers.Choose(settings,active.Select(d=>new AudioEndpoint(d.Id,d.Name)));
            if(choice.Standard!=null && choice.Standard.Id!=before.DeviceId && before.DeviceId.Length>0)Write($"Standardhögtalaren {choice.Standard.Name} hittades igen med nytt ID [{choice.Standard.Id}] (tidigare [{before.DeviceId}]).");
            if(choice.Fallback!=null && choice.Fallback.Id!=before.FallbackDeviceId && before.FallbackDeviceId.Length>0)Write($"Reservhögtalaren {choice.Fallback.Name} hittades igen med nytt ID [{choice.Fallback.Id}] (tidigare [{before.FallbackDeviceId}]).");
            if(before!=(settings.DeviceId,settings.DeviceName,settings.FallbackDeviceId,settings.FallbackDeviceName))Save();
            var list=string.Join("\n",active.Select(d=>d.Id+"|"+d.Name))+"\n"+(choice.Standard?.Id??"saknas:"+settings.DeviceName)+"\n"+(choice.Fallback?.Id??"saknas:"+settings.FallbackDeviceName);
            if(list!=deviceList)
            {
                deviceList=list;
                var previous=initializing;initializing=true;
                try{Fill(devices,active,null,choice.Standard,settings.DeviceId,settings.DeviceName);Fill(fallbackDevices,active,NoFallback,choice.Fallback,settings.FallbackDeviceId,settings.FallbackDeviceName);}
                finally{initializing=previous;}
            }
            var standardMissing=settings.DeviceName.Length>0?"Standardhögtalaren är inte ansluten":"Ingen standardhögtalare vald";
            deviceStatus.Text=choice.Standard!=null?"Standardhögtalaren är ansluten. Båda högtalarna väljs automatiskt igen när de ansluts."
                :choice.UsingFallback?standardMissing+" – aviseringar spelas i reservhögtalaren."
                :settings.FallbackDeviceName.Length>0?"Varken standard- eller reservhögtalaren är ansluten – inget aviseringsljud spelas."
                :standardMissing+" – inget aviseringsljud spelas. Välj en reservhögtalare för att höra aviseringar ändå.";
            var log=choice.Use is {} use?$"{(choice.UsingFallback?"Reservhögtalare används":"Vald")}: {use.Name} [{use.Id}]":"Ingen standard- eller reservhögtalare ansluten. Inget ljud.";
            if(log!=lastDevice){Write(log);lastDevice=log;}
            return choice;
        }
        catch(Exception ex){deviceStatus.Text="Kunde inte läsa ljudutgång: "+ex.Message;return null;}
        void Fill(ComboBox box,List<Endpoint> active,Endpoint? none,AudioEndpoint? found,string id,string name)
        {
            box.Items.Clear();
            if(none!=null)box.Items.Add(none);
            foreach(var d in active)box.Items.Add(d);
            if(found==null && name.Length>0)box.Items.Add(new Endpoint(id,name,true));
            box.SelectedItem=box.Items.Cast<Endpoint>().FirstOrDefault(d=>found!=null?!d.Missing && d.Id==found.Id:name.Length>0?d.Missing:d==none);
        }
    }
    async Task Play(string file,int level,bool test=false,string? noticeKey=null,DateTimeOffset? deadline=null)
    {
        if(playing){Write("Ljud sammanslaget: uppspelning pågår redan.");return;}
        if(!test && DateTimeOffset.UtcNow-lastSound<TimeSpan.FromMilliseconds(700)){Write("Ljud sammanslaget: tät notifieringssekvens.");return;}
        playing=true;
        using var cancellation=new CancellationTokenSource();
        soundCancellation=cancellation;soundingNotice=noticeKey;
        if(deadline.HasValue)cancellation.CancelAfter(deadline.Value>DateTimeOffset.UtcNow?deadline.Value-DateTimeOffset.UtcNow:TimeSpan.Zero);
        try{var choice=CheckDevice();var speaker=choice?.Use ?? throw new InvalidOperationException(settings.DeviceName.Length+settings.FallbackDeviceName.Length>0?"Varken standard- eller reservhögtalaren är ansluten.":"Välj högtalare först.");await AudioService.Play(speaker.Id,file,level,cancellation.Token,active=>acknowledgements.SetPlaying(noticeKey,active));lastSound=DateTimeOffset.UtcNow;Write($"Ljud {(cancellation.IsCancellationRequested?"stoppat":"spelat")} på {speaker.Name}{(choice!.UsingFallback?" (reserv)":"")}; volym={level}%.");}
        catch(Exception ex){Write("Ljudfel (ingen reservutgång): "+ex.Message);}
        finally{acknowledgements.SetPlaying(noticeKey,false);soundCancellation=null;soundingNotice=null;playing=false;}
    }
    async Task StartListener(bool request)
    {
        try
        {
            listener??=UserNotificationListener.Current;
            var access=listener.GetAccessStatus();
            if(request && access!=UserNotificationListenerAccessStatus.Allowed)access=await listener.RequestAccessAsync();
            status.Text="Notifieringsbehörighet: "+access;
            Write(status.Text);
            if(access==UserNotificationListenerAccessStatus.Allowed && !subscribed)
            {
                try{listener.NotificationChanged+=Changed;subscribed=true;Write("NotificationChanged registrerad.");}
                catch(Exception ex){Write("Händelselyssnare misslyckades: "+ex.Message+". Avläsning varannan sekund används.");}
            }
            await Sync();timer.Start();
        }
        catch(Exception ex){Write($"Lyssnarstartfel: 0x{ex.HResult:X8} {ex.Message}");}
    }
    void Changed(UserNotificationListener sender,UserNotificationChangedEventArgs args)
    {
        if(exiting || IsDisposed || !IsHandleCreated)return;
        try{BeginInvoke(async()=>{if(exiting)return;Write($"Händelse: {args.ChangeKind}; ID={args.UserNotificationId}");await Sync();});}catch(InvalidOperationException){}
    }
    async Task Sync()
    {
        if(busy || listener==null || exiting)return;busy=true;
        try
        {
            var access=listener.GetAccessStatus();status.Text="Notifieringsbehörighet: "+access;
            if(access!=UserNotificationListenerAccessStatus.Allowed)
            {
                tracker.Reset();duplicates.Reset();current.Clear();
                if(lastAccess!=access.ToString())Write(status.Text+". Tillåt appen i Windows → Sekretess och säkerhet → Aviseringar.");
                lastAccess=access.ToString();return;
            }
            lastAccess=access.ToString();var all=new List<Notice>();var sources=new Dictionary<string,UserNotification>();
            foreach(var n in await listener.GetNotificationsAsync(NotificationKinds.Toast))
            {
                try{var (title,body)=ReadText(n);var notice=new Notice(n.AppInfo.AppUserModelId,n.AppInfo.DisplayInfo.DisplayName,n.Id,n.CreationTime,title,body);all.Add(notice);sources[notice.Key]=n;}
                catch(Exception ex){Write($"Metadatafel ID={n.Id}: {ex.Message}");}
            }
            if(exiting)return;
            var count=settings.Rules.Count;
            foreach(var n in all)settings.Discover(n);
            if(count!=settings.Rules.Count){rows.ResetBindings();Save();}
            var next=all.Select(n=>n.Key).ToHashSet();var removed=current.Except(next).Count();
            if(removed>0)Write($"Borttagna: {removed}");current=next;
            foreach(var n in tracker.Observe(all).OrderBy(n=>n.Created))
            {
                var r=settings.Discover(n);
                if(duplicates.IsDuplicate(n)){Write($"DUBBLETT ignorerad: {n.Name}; app-ID={n.AppId}; ID={n.Id}; skapad={n.Created:O} (samma text inom 10 s)");continue;}
                Write($"NY: {n.Name}; app-ID={n.AppId}; ID={n.Id}; skapad={n.Created:O}; regel={(r.Enabled?"aktiv":"av")}");
                if(r.Enabled && r.RequireAcknowledgement && Reminders.Add(settings,n,DateTimeOffset.UtcNow)){Save();UpdatePending(true);}
                if(settings.Enabled && r.Enabled) _=Play(r.Sound.Length==0?settings.Sound:r.Sound,r.Volume,false,r.RequireAcknowledgement?n.Key:null);
                else Write(settings.Enabled?"Inget ljud: regeln är av.":"Inget ljud: notifieraren är pausad.");
            }
            await LoadDetails();
            foreach(var appId in settings.Pending.Select(p=>p.AppId).Distinct().ToList())
                if(logoAttempts.Add(appId))await SaveLogo(appId,all.Where(n=>n.AppId==appId).Select(n=>sources.GetValueOrDefault(n.Key)).FirstOrDefault(n=>n!=null));
        }
        catch(Exception ex){Write($"Notifieringsfel: 0x{ex.HResult:X8} {ex.Message}");}
        finally{busy=false;}
    }
    // First text element is the toast headline, the rest is the message body. Never logged.
    static (string Title,string Body) ReadText(UserNotification n)
    {
        try
        {
            var binding=n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            if(binding==null)return ("","");
            var lines=binding.GetTextElements().Select(t=>(t.Text??"").Trim()).Where(t=>t.Length>0).ToList();
            if(lines.Count==0)return ("","");
            static string Cap(string text,int max)=>text.Length<=max?text:text[..max].TrimEnd()+"…";
            return (Cap(lines[0],200),Cap(string.Join(Environment.NewLine,lines.Skip(1)),2000));
        }
        catch{return ("","");}
    }
    // Reads attribution, site and icon for new cards from Windows' notification database.
    // The first attempt runs right away: Chrome deletes its icon file shortly after showing the toast.
    // Cards without details (e.g. from before 0.5.6) are looked up a few times per session.
    async Task LoadDetails()
    {
        foreach(var key in detailAttempts.Keys.Where(k=>!settings.Pending.Any(p=>p.Key==k)).ToList())detailAttempts.Remove(key);
        var now=DateTimeOffset.UtcNow;var changed=false;
        foreach(var p in settings.Pending.Where(p=>(now-p.Received<TimeSpan.FromSeconds(30) || p.Attribution.Length+p.Site.Length+p.Image.Length==0) && detailAttempts.GetValueOrDefault(p.Key)<DetailTries).ToList())
        {
            var attempt=detailAttempts.GetValueOrDefault(p.Key)+1;detailAttempts[p.Key]=attempt;
            try
            {
                var result=await Task.Run(()=>NoticeDetails.Lookup(p));
                if(!result.Found){Write($"Aviseringsdetaljer ej hittade: ID={p.NotificationId}; försök {attempt}/{DetailTries}");continue;}
                detailAttempts[p.Key]=int.MaxValue;
                if(!settings.Pending.Contains(p)){NoticeDetails.Forget(new(){Image=result.Image});continue;}
                p.Attribution=result.Details.Attribution;p.Site=result.Details.Site;p.Image=result.Image;changed=true;
                Write($"Aviseringsdetaljer: ID={p.NotificationId}; ikon={(result.Source.Length>0?result.Source:"ingen")}");
            }
            catch(Exception ex){Write($"Aviseringsdetaljer misslyckades: ID={p.NotificationId}; {ex.Message}");}
        }
        if(changed){Save();UpdatePending(false);}
    }
    async Task SaveLogo(string appId,UserNotification? n)
    {
        try
        {
            var path=NoticeDetails.AppLogoPath(appId);
            if(File.Exists(path))return;
            await NoticeDetails.SaveAppLogo(appId,n);
            if(File.Exists(path))UpdatePending(false);else Write($"Programikon saknas: app-ID={appId}");
        }
        catch(Exception ex){Write($"Programikon saknas: app-ID={appId}; {ex.Message}");}
    }
    void SendTest()
    {
        try
        {
            var xml=new Windows.Data.Xml.Dom.XmlDocument();
            xml.LoadXml("<toast><visual><binding template=\"ToastGeneric\"><text>Windows Sound Notifier</text><text>Lokal testavisering.</text></binding></visual><audio silent=\"true\"/></toast>");
            ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(xml));Write("Lokal testavisering skickad utan ursprungsljud.");
        }
        catch(Exception ex){Write("Testavsändarfel: "+ex.Message);}
    }
    void UpdatePending(bool show)
    {
        pendingMenu.Text=$"Aviseringar att kvittera ({settings.Pending.Count})";
        acknowledgements.Render(settings.Pending,show);
    }
    void OpenSender(PendingNotice notice)
    {
        try{Write($"Öppna {notice.Name}: {AppLauncher.Focus(notice.AppId,notice.Site)}.");}
        catch(Exception ex){Write($"Kunde inte öppna {notice.Name}: {ex.Message}");MessageBox.Show(acknowledgements,$"Kunde inte öppna {notice.Name}: {ex.Message}","Windows Sound Notifier");}
    }
    void Acknowledge(string key)
    {
        var notice=settings.Pending.FirstOrDefault(p=>p.Key==key);
        if(notice==null || !Reminders.Acknowledge(settings,key))return;
        NoticeDetails.Forget(notice);
        if(soundingNotice==key)soundCancellation?.Cancel();
        Save();UpdatePending(false);Write("En avisering kvitterad.");
    }
    async Task Remind()
    {
        var due=Reminders.TakeDue(settings,DateTimeOffset.UtcNow);
        if(due.Count==0)return;
        Save();
        foreach(var pending in due)
        {
            var rule=settings.Rules.FirstOrDefault(r=>r.AppId==pending.AppId);
            if(!settings.Enabled || rule is not { Enabled:true,RequireAcknowledgement:true })continue;
            Write($"Påminnelse: {pending.Name}; ID={pending.NotificationId}; intervall={pending.LastReminderSlot}");
            // Play already coalesces simultaneous alerts; each pending item remains independently acknowledgeable.
            _=Play(rule.Sound.Length==0?settings.Sound:rule.Sound,rule.Volume,false,pending.Key,pending.Received.AddMinutes(30));
        }
        await Task.CompletedTask;
    }
    async Task RefreshStartup()
    {
        startupBusy=true;
        try{var task=await StartupTask.GetAsync("NotifierStartup");startup.Checked=task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;Write("Autostart: "+task.State);}
        catch(Exception ex){Write("Autostartstatus: "+ex.Message);}
        finally{startupBusy=false;}
    }
    async Task ChangeStartup()
    {
        if(initializing || startupBusy)return;startupBusy=true;
        try
        {
            var task=await StartupTask.GetAsync("NotifierStartup");
            if(startup.Checked){var result=await task.RequestEnableAsync();Write("Autostart: "+result);startup.Checked=result is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;}
            else{task.Disable();Write("Autostart avstängd.");}
        }
        catch(Exception ex){Write("Autostartfel: "+ex.Message);}
        finally{startupBusy=false;}
    }
}


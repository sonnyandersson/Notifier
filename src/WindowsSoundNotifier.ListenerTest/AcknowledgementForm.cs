using WindowsSoundNotifier.Core;
namespace WindowsSoundNotifier.ListenerTest;

internal sealed class AcknowledgementForm : Form
{
    readonly FlowLayoutPanel cards = new() { Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new(10) };
    readonly Action<string> acknowledge;
    readonly Action<PendingNotice> open;
    string corner="BottomLeft", screenName="";
    bool shutdown;
    string? playingKey;
    readonly Dictionary<string,(PendingNotice Notice,Control Card,TextBox Title,Label Badge,Label Elapsed,Label State)> views=[];
    readonly ToolTip tips=new(){AutoPopDelay=30000};
    const int CardWidth=420,TextWidth=CardWidth-30,BodyPreview=700,ImageSize=48;
    // Decoded once and shared by the cards' PictureBoxes; disposing a PictureBox does not dispose its image.
    readonly Dictionary<string,Image> images=new(StringComparer.OrdinalIgnoreCase);
    public AcknowledgementForm(Action<string> acknowledge,Action<PendingNotice> open)
    {
        this.acknowledge=acknowledge;this.open=open;
        Text="Att kvittera"; Font=new Font("Segoe UI",10);BackColor=Appearance.Canvas;cards.BackColor=Appearance.Canvas;cards.Padding=new(10);
        ClientSize=new(CardWidth+40,220); MinimumSize=new(360,100);
        FormBorderStyle=FormBorderStyle.FixedToolWindow;MinimizeBox=false;MaximizeBox=false;
        TopMost=true; ShowInTaskbar=false; StartPosition=FormStartPosition.Manual;
        ResizeEnd+=(_,_)=>ApplyPlacement();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplaySettingsChanged;
        Controls.Add(cards);
        FormClosing+=(_,e)=>{if(!shutdown){e.Cancel=true;Hide();}};
    }
    protected override bool ShowWithoutActivation => true;
    public void SetPlaying(string? key,bool active)
    {
        if(active)playingKey=key;
        else if(playingKey==key)playingKey=null;
        RefreshStatus();
    }
    public void RefreshStatus()
    {
        if(IsDisposed)return;
        var now=DateTimeOffset.UtcNow;
        foreach(var (key,view) in views)
        {
            var active=key==playingKey;
            view.Card.BackColor=active?Color.FromArgb(254,226,226):Color.White;
            foreach(var field in Descendants(view.Card).OfType<TextBox>().Where(field=>field.ReadOnly))field.BackColor=view.Card.BackColor;
            view.Title.ForeColor=active?Color.FromArgb(153,27,27):Appearance.Ink;
            view.Badge.ForeColor=active?Color.FromArgb(185,28,28):Appearance.Muted;
            view.Badge.Text=active?"●  LJUD SPELAS NU":"EJ KVITTERAD";
            var age=now-view.Notice.Created;if(age<TimeSpan.Zero)age=TimeSpan.Zero;
            view.Elapsed.Text=$"{(int)age.TotalHours:00}:{age.Minutes:00}:{age.Seconds:00} sedan";
            var next=view.Notice.NextReminder(now);
            if(next is { } at){var wait=at-now;if(wait<TimeSpan.Zero)wait=TimeSpan.Zero;view.State.Text=$"Påminner med ljud igen om {(int)wait.TotalMinutes}:{wait.Seconds:00}";}
            else view.State.Text="Påminnelserna har slutat. Kortet ligger kvar tills du kvitterar.";
        }
    }
    public void SetPlacement(string corner,string screenName)
    {
        this.corner=corner;this.screenName=screenName;ApplyPlacement();
    }
    void ApplyPlacement()
    {
        var screen=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==screenName) ?? Screen.PrimaryScreen ?? Screen.AllScreens[0];
        var area=screen.WorkingArea;
        if(Width>area.Width-32 || Height>area.Height-32)
            Size=new(Math.Min(Width,Math.Max(1,area.Width-32)),Math.Min(Height,Math.Max(1,area.Height-32)));
        Location=new(corner.EndsWith("Right")?area.Right-Width-16:area.Left+16,corner.StartsWith("Top")?area.Top+16:area.Bottom-Height-16);
        TopMost=true;
    }
    void DisplaySettingsChanged(object? sender,EventArgs e)
    {
        if(IsDisposed || !IsHandleCreated)return;
        try{BeginInvoke(ApplyPlacement);}catch(InvalidOperationException){}
    }
    public void Render(IReadOnlyList<PendingNotice> pending,bool show)
    {
        SuspendLayout();
        foreach(Control c in cards.Controls.Cast<Control>().ToArray())c.Dispose();
        cards.Controls.Clear();
        views.Clear();
        tips.RemoveAll();
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Text=pending.Count==1?"1 avisering att kvittera":$"{pending.Count} aviseringar att kvittera";
        foreach(var p in pending.OrderBy(p=>p.Received))
        {
            var card=new FlowLayoutPanel { FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,MinimumSize=new(CardWidth,0),MaximumSize=new(CardWidth,0),BackColor=Color.White,Padding=new(14),Margin=new(0,0,0,8) };
            var badge=new Label{AutoSize=true,Font=new Font("Segoe UI",8,FontStyle.Bold),Margin=new(0,0,0,4)};
            var created=p.Created.ToLocalTime();
            var when=created.Date==DateTime.Today?created.ToString("HH:mm"):created.ToString("d MMM HH:mm",new System.Globalization.CultureInfo("sv-SE"));
            // Header like Windows' notification panel: small app logo, app name, time.
            var header=new FlowLayoutPanel{FlowDirection=FlowDirection.LeftToRight,WrapContents=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=new(0,0,0,6),Padding=Padding.Empty};
            if(LoadImage(NoticeDetails.AppLogoPath(p.AppId),used) is { } logo)
                header.Controls.Add(new PictureBox{Image=logo,SizeMode=PictureBoxSizeMode.Zoom,Size=new(18,18),Margin=new(0,1,6,0)});
            var source=SelectableText($"{p.Name}  ·  kl. {when}",new Font("Segoe UI",9),Appearance.Muted,TextWidth-24,new(0,1,0,0));
            header.Controls.Add(source);
            card.Controls.Add(badge);card.Controls.Add(header);
            // Sender/site image to the left of the text, as Windows shows it.
            var picture=LoadImage(p.Image,used);
            var textWidth=picture==null?TextWidth:TextWidth-ImageSize-12;
            var text=new FlowLayoutPanel{FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty,Padding=Padding.Empty};
            if(picture!=null)
            {
                var content=new FlowLayoutPanel{FlowDirection=FlowDirection.LeftToRight,WrapContents=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=new(0,0,0,6),Padding=Padding.Empty};
                content.Controls.Add(new PictureBox{Image=picture,SizeMode=PictureBoxSizeMode.Zoom,Size=new(ImageSize,ImageSize),Margin=new(0,2,12,0)});
                content.Controls.Add(text);card.Controls.Add(content);
            }
            else card.Controls.Add(text);
            var hasTitle=p.Title.Length>0;
            var title=SelectableText(hasTitle?p.Title:p.Name,new Font("Segoe UI",12,FontStyle.Bold),Appearance.Ink,textWidth,new(0,0,0,4));
            text.Controls.Add(title);
            var bodyText=p.Body.Length>0?p.Body:hasTitle?"":"Ingen meddelandetext tillgänglig.";
            var attribution=Attribution(p);
            if(bodyText.Length>0)
            {
                var preview=bodyText.Length>BodyPreview?bodyText[..BodyPreview].TrimEnd()+"…":bodyText;
                var body=SelectableText(preview,new Font("Segoe UI",10,p.Body.Length>0?FontStyle.Regular:FontStyle.Italic),p.Body.Length>0?Appearance.Ink:Appearance.Muted,textWidth,new(0,2,0,attribution.Length>0?4:10));
                if(preview.Length<bodyText.Length)tips.SetToolTip(body,bodyText);
                text.Controls.Add(body);
            }
            if(attribution.Length>0)
            {
                var site=SelectableText(attribution,new Font("Segoe UI",9),Appearance.Muted,textWidth,new(0,0,0,10));
                if(p.Site.Length>0)tips.SetToolTip(site,p.Site);
                text.Controls.Add(site);
            }
            var elapsed=new Label{AutoSize=false,Width=TextWidth,Height=22,Font=new Font("Consolas",9.5f),ForeColor=Appearance.Muted,Margin=new(0,0,0,2)};
            var state=new Label{AutoSize=true,ForeColor=Appearance.Muted,Font=new Font("Segoe UI",9),MaximumSize=new(TextWidth,0),Margin=new(0,0,0,10)};
            card.Controls.Add(elapsed);card.Controls.Add(state);
            views[p.Key]=(p,card,title,badge,elapsed,state);
            var button=new Button {Text="✓  Kvittera",AutoSize=true,Tag=p.Key};Appearance.Primary(button);
            button.Click+=(_,_)=>acknowledge((string)button.Tag!);
            var copy=new Button{Text="⧉  Kopiera text",AutoSize=true,Margin=new(8,3,0,3)};Appearance.Style(copy);
            copy.Click+=(_,_)=>CopyToClipboard(CardText(p,when,attribution));
            // Opens the app the notification came from, so the message can be read there. Does not acknowledge.
            var openApp=new Button{Text="↗  Öppna "+p.Name,AutoSize=true,AutoEllipsis=true,MaximumSize=new(140,0),UseMnemonic=false,Margin=new(8,3,0,3)};Appearance.Style(openApp);
            var notice=p;openApp.Click+=(_,_)=>open(notice);
            var actions=new FlowLayoutPanel{FlowDirection=FlowDirection.LeftToRight,WrapContents=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty,Padding=Padding.Empty};
            actions.Controls.Add(button);actions.Controls.Add(copy);actions.Controls.Add(openApp);
            card.Controls.Add(actions); cards.Controls.Add(card);
        }
        foreach(var stale in images.Keys.Where(k=>!used.Contains(k)).ToList()){images[stale].Dispose();images.Remove(stale);}
        RefreshStatus();
        ResumeLayout(true);
        cards.PerformLayout();
        var screen=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==screenName) ?? Screen.PrimaryScreen ?? Screen.AllScreens[0];
        var contentHeight=cards.Padding.Vertical+cards.Controls.Cast<Control>().Sum(c=>c.GetPreferredSize(new Size(CardWidth,0)).Height+c.Margin.Vertical);
        ClientSize=new(CardWidth+40,Math.Min(Math.Max(80,contentHeight),Math.Max(100,(int)(screen.WorkingArea.Height*.7))));
        ApplyPlacement();
        if(pending.Count==0)Hide();
        else if(show && !Visible)
        {
            ApplyPlacement();
            Show();
        }
    }
    static TextBox SelectableText(string text,Font font,Color color,int width,Padding margin)
    {
        var height=TextRenderer.MeasureText(text.Length>0?text:" ",font,new Size(width,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl).Height+4;
        return new TextBox
        {
            Text=text,ReadOnly=true,BorderStyle=BorderStyle.None,Multiline=true,WordWrap=true,
            Width=width,Height=height,Font=font,ForeColor=color,BackColor=Color.White,
            Margin=margin,TabStop=false,Cursor=Cursors.IBeam,ShortcutsEnabled=true
        };
    }
    static IEnumerable<Control> Descendants(Control root)
    {
        foreach(Control child in root.Controls)
        {
            yield return child;
            foreach(var descendant in Descendants(child))yield return descendant;
        }
    }
    static string CardText(PendingNotice notice,string when,string attribution)
    {
        var lines=new List<string>{$"{notice.Name} · kl. {when}",notice.Title.Length>0?notice.Title:notice.Name};
        if(notice.Body.Length>0)lines.Add(notice.Body);
        if(attribution.Length>0)lines.Add(attribution);
        return string.Join(Environment.NewLine,lines);
    }
    static void CopyToClipboard(string text)
    {
        try{Clipboard.SetText(text);}
        catch(System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show("Texten kunde inte kopieras eftersom Urklipp används av ett annat program. Försök igen.","Kunde inte kopiera",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
    Image? LoadImage(string path,HashSet<string> used)
    {
        if(path.Length==0)return null;
        if(images.TryGetValue(path,out var cached)){used.Add(path);return cached;}
        try
        {
            if(!File.Exists(path))return null;
            using var stream=new MemoryStream(File.ReadAllBytes(path));
            using var image=Image.FromStream(stream);
            var copy=new Bitmap(image);
            images[path]=copy;used.Add(path);return copy;
        }
        catch(Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException){return null;}
    }
    // The website (Chrome's attribution line), or the site from the launch arguments.
    static string Attribution(PendingNotice p)
    {
        var text=p.Attribution.Length>0?p.Attribution:Uri.TryCreate(p.Site,UriKind.Absolute,out var site)?site.Host:"";
        return text.Length>0 && !p.Body.TrimEnd().EndsWith(text,StringComparison.OrdinalIgnoreCase)?text:"";
    }
    public void Shutdown(){shutdown=true;Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplaySettingsChanged;Close();Dispose();foreach(var image in images.Values)image.Dispose();images.Clear();}
}

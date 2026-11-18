namespace WindowsSoundNotifier.ListenerTest;

internal static class Appearance
{
    public static readonly Color Ink=Color.FromArgb(30,41,59);
    public static readonly Color Muted=Color.FromArgb(100,116,139);
    public static readonly Color Accent=Color.FromArgb(37,99,235);
    public static readonly Color Canvas=Color.FromArgb(241,245,249);
    public static void Style(Control control)
    {
        control.ForeColor=Ink;
        if(control is Button b)
        {
            b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(203,213,225);
            b.FlatAppearance.MouseOverBackColor=Color.FromArgb(219,234,254);
            b.BackColor=Color.White;b.Padding=new(9,3,9,3);b.MinimumSize=new(0,32);b.Cursor=Cursors.Hand;
        }
        if(control is CheckBox check){check.Padding=new(0,2,0,2);check.Cursor=Cursors.Hand;}
        if(control is ComboBox combo){combo.FlatStyle=FlatStyle.Flat;combo.BackColor=Color.FromArgb(248,250,252);}
        if(control is Label label){label.MaximumSize=new(480,0);label.ForeColor=Muted;}
        foreach(Control child in control.Controls)Style(child);
    }
    public static TableLayoutPanel Card(string title,string subtitle,IEnumerable<Control> controls)
    {
        var card=new TableLayoutPanel {ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,BackColor=Color.White,Padding=new(18),Margin=new(0,0,14,14),Dock=DockStyle.Top};
        card.ColumnStyles.Add(new(SizeType.Percent,100));
        card.Controls.Add(new Label{Text=title,AutoSize=true,Font=new Font("Segoe UI",13,FontStyle.Bold),ForeColor=Ink,Margin=new(0,0,0,5)});
        card.Controls.Add(new Label{Text=subtitle,AutoSize=true,ForeColor=Muted,MaximumSize=new(460,0),Margin=new(0,0,0,10)});
        foreach(var c in controls){c.Margin=new(0,0,0,6);card.Controls.Add(c);}
        foreach(Control c in card.Controls){card.RowStyles.Add(new(SizeType.AutoSize));if(c is ComboBox)c.Dock=DockStyle.Top;}
        return card;
    }
    public static void Primary(Button button)
    {
        Style(button);button.BackColor=Accent;button.ForeColor=Color.White;
        button.FlatAppearance.BorderColor=Accent;button.FlatAppearance.MouseOverBackColor=Color.FromArgb(29,78,216);
    }
}

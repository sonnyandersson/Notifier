using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
namespace WindowsSoundNotifier.ListenerTest;
internal static class AppIcon
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
    // recording: with a red dot in the corner, as the tray icon while a meeting is being recorded.
    public static Icon Create(bool recording=false)
    {
        using var bitmap=new Bitmap(64,64);
        using var g=Graphics.FromImage(bitmap);g.SmoothingMode=SmoothingMode.AntiAlias;
        using var blue=new SolidBrush(Appearance.Accent);g.FillEllipse(blue,2,2,60,60);
        using var white=new SolidBrush(Color.White);
        g.FillPolygon(white,[new Point(14,25),new Point(23,25),new Point(33,16),new Point(33,48),new Point(23,39),new Point(14,39)]);
        using var pen=new Pen(Color.White,4){StartCap=LineCap.Round,EndCap=LineCap.Round};
        g.DrawArc(pen,29,20,17,24,-60,120);g.DrawArc(pen,29,13,27,38,-60,120);
        if(recording){using var red=new SolidBrush(Color.FromArgb(220,38,38));using var ring=new Pen(Color.White,4);g.FillEllipse(red,34,34,28,28);g.DrawEllipse(ring,34,34,28,28);}
        var handle=bitmap.GetHicon();
        try{return (Icon)Icon.FromHandle(handle).Clone();}finally{DestroyIcon(handle);}
    }
}

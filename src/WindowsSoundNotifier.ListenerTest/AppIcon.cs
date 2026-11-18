using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
namespace WindowsSoundNotifier.ListenerTest;
internal static class AppIcon
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
    public static Icon Create()
    {
        using var bitmap=new Bitmap(64,64);
        using var g=Graphics.FromImage(bitmap);g.SmoothingMode=SmoothingMode.AntiAlias;
        using var blue=new SolidBrush(Appearance.Accent);g.FillEllipse(blue,2,2,60,60);
        using var white=new SolidBrush(Color.White);
        g.FillPolygon(white,[new Point(14,25),new Point(23,25),new Point(33,16),new Point(33,48),new Point(23,39),new Point(14,39)]);
        using var pen=new Pen(Color.White,4){StartCap=LineCap.Round,EndCap=LineCap.Round};
        g.DrawArc(pen,29,20,17,24,-60,120);g.DrawArc(pen,29,13,27,38,-60,120);
        var handle=bitmap.GetHicon();
        try{return (Icon)Icon.FromHandle(handle).Clone();}finally{DestroyIcon(handle);}
    }
}

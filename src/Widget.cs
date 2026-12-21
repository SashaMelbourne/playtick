using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Playtick {
    sealed class Widget : Form {
        [StructLayout(LayoutKind.Sequential)]
        struct Blend {public byte operation, flags, opacity, alpha;}
        [DllImport("user32.dll")]
        static extern bool UpdateLayeredWindow(IntPtr window,IntPtr dest,ref Point location,ref Size size,
            IntPtr source,ref Point origin,int colorKey,ref Blend blend,int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int cx,int cy,int flags);
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get {
                var cp=base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x80000; // no activation, no task switcher, click through
                return cp;
            }
        }
        const float FontSize=13, Advance=FontSize*.6f; // JetBrains Mono
        readonly float scale,digitCenter;
        readonly PrivateFontCollection faces=new PrivateFontCollection();
        readonly FontFamily family;
        readonly IntPtr fontData;
        public Widget() {
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;
            TopMost=true;
            var bytes=Program.Bytes("ui/fonts/jb-bold.ttf");
            fontData=Marshal.AllocCoTaskMem(bytes.Length);
            Marshal.Copy(bytes,0,fontData,bytes.Length);
            faces.AddMemoryFont(fontData,bytes.Length);
            family=faces.Families[0];
            // A fixed baseline and advance keep the digits still as the clock ticks.
            using (var zero=new GraphicsPath())
            using (var format=StringFormat.GenericTypographic) {
                zero.AddString("0",family,(int)FontStyle.Bold,FontSize,PointF.Empty,format);
                var box=zero.GetBounds();
                digitCenter=box.Top+box.Height/2;
            }
            using (var g=CreateGraphics()) scale=g.DpiX/96f;
        }
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            WindowGlass.RemoveFrame(Handle);
        }
        public void UpdateTime(long elapsed,IntPtr gameWindow) {
            var screen=gameWindow==IntPtr.Zero?Screen.PrimaryScreen:Screen.FromHandle(gameWindow);
            int pad=(int)Math.Round(14*scale);
            using (var frame=Render(elapsed,scale)) {
                var location=new Point(screen.Bounds.Right-frame.Width-pad,screen.Bounds.Top+pad);
                if (!Present(frame,location)) {Hide();return;}
                if (!Visible) Show();
                // Stay above a newly focused game without taking focus or resizing the layer.
                SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x0013);
            }
        }
        public static string Format(long seconds) {
            return String.Format("{0:00}:{1:00}:{2:00}",seconds/3600,seconds/60%60,seconds%60);
        }
        internal static string DisplayTime(long seconds) {
            return seconds<3600?String.Format("{0:00}:{1:00}",seconds/60,seconds%60):
                String.Format("{0}:{1:00}:{2:00}",seconds/3600,seconds/60%60,seconds%60);
        }
        internal Bitmap Render(long elapsed,float dpiScale) {
            string text=DisplayTime(elapsed);
            int h=(int)Math.Round(24*dpiScale),w=(int)Math.Round((29+text.Length*Advance)*dpiScale);
            var frame=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
            using (var g=Graphics.FromImage(frame))
            using (var path=new GraphicsPath())
            using (var background=new SolidBrush(Color.FromArgb(141,6,10,16)))
            using (var dot=new SolidBrush(Color.FromArgb(113,241,208)))
            using (var format=StringFormat.GenericTypographic) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                path.AddArc(0,0,h,h,90,180);
                path.AddArc(w-h,0,h,h,270,180);
                path.CloseFigure();
                g.FillPath(background,path);
                float d=5*dpiScale;
                g.FillEllipse(dot,9*dpiScale,(h-d)/2,d,d);
                path.Reset();
                var start=new PointF(20*dpiScale,h/2f-digitCenter*dpiScale);
                path.AddString(text,family,(int)FontStyle.Bold,FontSize*dpiScale,start,format);
                g.FillPath(Brushes.White,path);
            }
            return frame;
        }
        // A layered window takes premultiplied BGRA. Only the backdrop and
        // antialiased edge are translucent, independent of the text opacity.
        bool Present(Bitmap frame,Point location) {
            var size=frame.Size;
            var origin=Point.Empty;
            var blend=new Blend {opacity=255,alpha=1}; // AC_SRC_ALPHA
            IntPtr dc=CreateCompatibleDC(IntPtr.Zero);
            if (dc==IntPtr.Zero) return false;
            IntPtr bitmap=IntPtr.Zero,old=IntPtr.Zero;
            try {
                bitmap=frame.GetHbitmap(Color.FromArgb(0));
                old=SelectObject(dc,bitmap);
                return old!=IntPtr.Zero && UpdateLayeredWindow(Handle,IntPtr.Zero,ref location,
                    ref size,dc,ref origin,0,ref blend,2); // ULW_ALPHA
            } finally {
                if (old!=IntPtr.Zero) SelectObject(dc,old);
                if (bitmap!=IntPtr.Zero) DeleteObject(bitmap);
                DeleteDC(dc);
            }
        }
        bool released;
        protected override void Dispose(bool disposing) {
            if (!released && disposing) {
                family.Dispose();
                faces.Dispose();
                Marshal.FreeCoTaskMem(fontData);
                released=true;
            }
            base.Dispose(disposing);
        }
    }
}

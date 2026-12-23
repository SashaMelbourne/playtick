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
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out Rectangle bounds);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window,ref Point point);
        delegate void ForegroundChanged(IntPtr hook,uint type,IntPtr window,int obj,int child,uint thread,uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,
            ForegroundChanged callback,uint process,uint thread,uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        readonly ForegroundChanged foregroundChanged;
        IntPtr foregroundHook,target;
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get {
                var cp=base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x80000; // no activation, no task switcher, click through
                return cp;
            }
        }
        const float FontSize=13, Advance=FontSize*.6f; // JetBrains Mono
        readonly float digitCenter;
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
            foregroundChanged=OnForegroundChanged;
            // Tray uses this handle to marshal second-launch requests even when hidden.
            if (!IsHandleCreated) CreateHandle();
        }
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            WindowGlass.RemoveFrame(Handle);
        }
        void OnForegroundChanged(IntPtr hook,uint type,IntPtr window,int obj,int child,uint thread,uint time) {
            // Alt+Tab must not leave the clock on top of the desktop until the next scan.
            if (Visible && Detector.GetForegroundWindow()!=target) Hide();
        }
        protected override void OnVisibleChanged(EventArgs e) {
            base.OnVisibleChanged(e);
            if (Visible && target!=IntPtr.Zero && foregroundHook==IntPtr.Zero)
                foregroundHook=SetWinEventHook(3,3,IntPtr.Zero,foregroundChanged,0,0,0); // EVENT_SYSTEM_FOREGROUND, out of context
            if (!Visible) Detach();
        }
        void Detach() {
            if (foregroundHook!=IntPtr.Zero) {
                UnhookWinEvent(foregroundHook);
                foregroundHook=IntPtr.Zero;
            }
            target=IntPtr.Zero;
        }
        public void UpdateTime(long elapsed,IntPtr gameWindow,string corner) {
            Rectangle client;
            Point origin=Point.Empty;
            if (gameWindow==IntPtr.Zero || gameWindow!=Detector.GetForegroundWindow() ||
                !GetClientRect(gameWindow,out client) || !ClientToScreen(gameWindow,ref origin)) {
                Hide();return;
            }
            client.Location=origin;
            var area=Rectangle.Intersect(client,Screen.FromHandle(gameWindow).Bounds);
            float scale=GetDpiForWindow(gameWindow)/96f;
            if (scale<=0 || area.Width<120*scale || area.Height<50*scale) {Hide();return;}
            target=gameWindow;
            ShowAt(elapsed,area,scale,corner);
        }
        internal void ShowAt(long elapsed,Rectangle area,float scale,string corner) {
            int pad=(int)Math.Round(14*scale);
            using (var frame=Render(elapsed,scale)) {
                var location=new Point(corner=="tl"||corner=="bl"?area.Left+pad:area.Right-frame.Width-pad,
                    corner=="bl"||corner=="br"?area.Bottom-frame.Height-pad:area.Top+pad);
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
            int h=(int)Math.Round(22*dpiScale),w=(int)Math.Round((16+text.Length*Advance)*dpiScale);
            var frame=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
            using (var g=Graphics.FromImage(frame))
            using (var path=new GraphicsPath())
            using (var background=new SolidBrush(Color.FromArgb(153,6,10,16)))
            using (var mint=new SolidBrush(Color.FromArgb(212,255,247)))
            using (var format=StringFormat.GenericTypographic) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                float d=14*dpiScale;
                path.AddArc(0,0,d,d,180,90);
                path.AddArc(w-d,0,d,d,270,90);
                path.AddArc(w-d,h-d,d,d,0,90);
                path.AddArc(0,h-d,d,d,90,90);
                path.CloseFigure();
                g.FillPath(background,path);
                var start=new PointF((w-text.Length*Advance*dpiScale)/2,h/2f-digitCenter*dpiScale);
                for(int i=0;i<text.Length;i++) {
                    path.Reset();
                    path.AddString(text[i].ToString(),family,(int)FontStyle.Bold,FontSize*dpiScale,start,format);
                    g.FillPath(text[i]==':'?mint:Brushes.White,path);
                    start.X+=Advance*dpiScale;
                }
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
                Detach();
                family.Dispose();
                faces.Dispose();
                Marshal.FreeCoTaskMem(fontData);
                released=true;
            }
            base.Dispose(disposing);
        }
    }
}

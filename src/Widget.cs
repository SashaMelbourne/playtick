using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Playtick {
    sealed class Widget : Form {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int cx,int cy,int flags);
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get {
                var cp=base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x80000; // no activation, no task switcher, click through
                return cp;
            }
        }
        string clock;
        float scale;
        readonly System.Drawing.Text.PrivateFontCollection faces=new System.Drawing.Text.PrivateFontCollection();
        readonly IntPtr fontData;
        public Widget() {
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;
            TopMost=true;
            BackColor=Color.FromArgb(17,17,23);
            Opacity=0.93;
            DoubleBuffered=true;
            var bytes=Program.Bytes("ui/fonts/jb-bold.ttf");
            fontData=Marshal.AllocCoTaskMem(bytes.Length);
            Marshal.Copy(bytes,0,fontData,bytes.Length);
            faces.AddMemoryFont(fontData,bytes.Length);
            using (var g=CreateGraphics()) scale=g.DpiX/96f;
            Size=new Size((int)(125*scale),(int)(38*scale));
            int h=Height;
            using (var outline=new GraphicsPath()) {
                outline.AddArc(0,0,h,h,90,180);
                outline.AddArc(Width-h,0,h,h,270,180);
                outline.CloseFigure();
                Region=new Region(outline);
            }
        }
        public void UpdateTime(long elapsed,IntPtr gameWindow) {
            var screen=gameWindow==IntPtr.Zero?Screen.PrimaryScreen:Screen.FromHandle(gameWindow);
            int pad=(int)(18*scale);
            clock=Format(elapsed);
            int x=screen.Bounds.Right-Width-pad, y=screen.Bounds.Top+pad;
            if (!Visible) {Location=new Point(x,y);Show();}
            SetWindowPos(Handle,new IntPtr(-1),x,y,0,0,0x0011);
            Invalidate();
        }
        public static string Format(long seconds) {
            return String.Format("{0:00}:{1:00}:{2:00}",seconds/3600,seconds/60%60,seconds%60);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.ScaleTransform(scale,scale);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using (var dot=new SolidBrush(Color.FromArgb(104,244,183)))
            using (var aura=new SolidBrush(Color.FromArgb(26,dot.Color)))
            using (var font=new Font(faces.Families[0],17f,FontStyle.Bold,GraphicsUnit.Pixel)) {
                g.FillEllipse(aura,11,11,16,16);
                g.FillEllipse(dot,15,15,8,8);
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(clock,font,Brushes.White,28,8);
            }
        }
        bool released;
        protected override void Dispose(bool disposing) {
            if (!released && disposing) {
                faces.Dispose();
                Marshal.FreeCoTaskMem(fontData);
                released=true;
            }
            base.Dispose(disposing);
        }
    }
}

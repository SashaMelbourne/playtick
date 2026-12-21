using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Playtick {
    // Keep the native menu's positioning, keyboard navigation and dismissal.
    sealed class TrayMenu : ContextMenuStrip {
        readonly ToolStripMenuItem pause, timer, sync;
        readonly PrivateFontCollection fonts=new PrivateFontCollection();
        readonly IntPtr fontData;
        readonly Font label;
        readonly float scale;
        Color tint;
        bool glass, disposed;

        int Px(float n) {return (int)Math.Round(scale*n);}
        public TrayMenu(Tray app) {
            ShowImageMargin=false;
            ShowCheckMargin=false;
            ShowItemToolTips=false;
            Renderer=new MenuRenderer(this);
            using (var g=Graphics.FromHwnd(IntPtr.Zero)) scale=g.DpiX/96f;
            var bytes=Program.Bytes("ui/fonts/jb-medium.ttf");
            fontData=Marshal.AllocCoTaskMem(bytes.Length);
            Marshal.Copy(bytes,0,fontData,bytes.Length);
            fonts.AddMemoryFont(fontData,bytes.Length);
            label=new Font(fonts.Families[0],13f*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            AutoSize=false;
            Size=new Size(Px(252),5*Px(36)+Px(9)+2*Px(6));
            Add("open",app.ShowWindow).Margin=new Padding(0,Px(6)-2,0,0);
            pause=Add("pause",()=>app.Toggle("paused"));
            timer=Add("timer",()=>app.Toggle("widget"));
            sync=Add("sync",()=>app.Sync(true));
            Items.Add(new ToolStripSeparator {AutoSize=false,Size=new Size(Width,Px(9))});
            Add("exit",app.Stop);
            Opening+=(s,e)=>{
                UpdateState(app.data);
                glass=WindowGlass.Apply(Handle,out tint,0xcd);
            };
        }
        ToolStripMenuItem Add(string key,Action action) {
            var item=new ToolStripMenuItem("",null,(s,e)=>action()) {
                Name=key,AutoSize=false,Size=new Size(Width,Px(36)),Margin=Padding.Empty
            };
            Items.Add(item);
            return item;
        }
        public void UpdateState(Data data) {
            Items["open"].Text=Lang.T("Открыть Playtick","Open Playtick");
            pause.Text=data.paused?Lang.T("Возобновить запись","Resume tracking"):Lang.T("Приостановить запись","Pause tracking");
            timer.Text=Lang.T("Таймер поверх игры","In-game timer");
            sync.Text=Lang.T("Обновить статистику","Refresh stats");
            Items["exit"].Text=Lang.T("Выйти","Quit");
            pause.Tag=data.paused;
            timer.Checked=data.widget;
            sync.Enabled=data.steam || data.epic || data.galaxy || data.xbox;
        }
        protected override void Dispose(bool disposing) {
            if (disposing && !disposed) {
                disposed=true;
                if (label!=null) label.Dispose();
                fonts.Dispose();
                Marshal.FreeCoTaskMem(fontData);
            }
            base.Dispose(disposing);
        }

        sealed class MenuRenderer : ToolStripRenderer {
            readonly TrayMenu menu;
            static readonly Color mint=Color.FromArgb(153,238,222);
            public MenuRenderer(TrayMenu owner) {menu=owner;}
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
                e.Graphics.Clear(menu.glass?Color.FromArgb(96,menu.tint):menu.tint);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
                int gap=menu.Px(16),y=e.Item.Height/2;
                using(var pen=new Pen(Color.FromArgb(38,Color.White)))
                    e.Graphics.DrawLine(pen,gap,y,e.Item.Width-gap,y);
            }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
                var item=(ToolStripMenuItem)e.Item;
                var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                bool selected=item.Selected && item.Enabled;
                if (selected) {
                    int d=menu.Px(14),x=menu.Px(6),w=item.Width-1-x,h=item.Height-1;
                    using(var path=new GraphicsPath())
                    using(var fill=new SolidBrush(Color.FromArgb(30,Color.White))) {
                        path.AddArc(x,0,d,d,180,90);path.AddArc(w-d,0,d,d,270,90);
                        path.AddArc(w-d,h-d,d,d,0,90);path.AddArc(x,h-d,d,d,90,90);
                        path.CloseFigure();g.FillPath(fill,path);
                    }
                }
                var muted=Color.FromArgb(123,130,142);
                var ink=!item.Enabled?muted:selected?Color.White:Color.FromArgb(233,237,243);
                var icon=item.Name=="open"?mint:selected?Color.White:item.Enabled?Color.FromArgb(183,194,209):muted;
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                using(var format=new StringFormat(StringFormat.GenericTypographic){LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
                using(var text=new SolidBrush(ink))
                    g.DrawString(item.Text,menu.label,text,new RectangleF(menu.Px(44),0,item.Width-menu.Px(54),item.Height),format);
                var saved=g.Save();
                g.TranslateTransform(menu.Px(25),item.Height/2f);
                g.ScaleTransform(menu.scale,menu.scale);
                using(var pen=new Pen(icon,1.45f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}) {
                    switch(item.Name) {
                    case "open":
                        g.ScaleTransform(.29f,.29f);
                        g.TranslateTransform(-51.5f,-50.5f);
                        using(var p=new GraphicsPath()) {
                            p.AddLine(27,80,27,21);p.AddLine(27,21,56,21);
                            p.AddBezier(56,21,68,21,76,29,76,41);p.AddBezier(76,41,76,53,68,62,56,62);
                            p.AddLines(new[]{new Point(45,62),new Point(61,46),new Point(61,34),new Point(42,34),new Point(42,65)});
                            p.CloseFigure();
                            using(var fill=new SolidBrush(mint))g.FillPath(fill,p);
                        }
                        break;
                    case "pause":
                        if(true.Equals(item.Tag))g.DrawPolygon(pen,new[]{new Point(-4,-6),new Point(6,0),new Point(-4,6)});
                        else {pen.Width=2;g.DrawLine(pen,-3,-5,-3,5);g.DrawLine(pen,3,-5,3,5);}
                        break;
                    case "timer":
                        g.DrawEllipse(pen,-7,-7,14,14);
                        g.DrawLines(pen,new[]{new Point(0,-4),new Point(0,0),new Point(3,2)});
                        if(item.Checked) {
                            pen.Color=mint;pen.Width=1.7f;
                            g.TranslateTransform(item.Width/menu.scale-50,0);
                            g.DrawLines(pen,new[]{new Point(-5,0),new Point(-2,3),new Point(5,-4)});
                        }
                        break;
                    case "sync":
                        for(int i=0;i<2;i++) {
                            g.DrawArc(pen,-6.5f,-6.5f,13,13,197,135);
                            g.DrawLines(pen,new[]{new Point(2,-2),new Point(6,-2),new Point(6,-6)});
                            g.RotateTransform(180);
                        }
                        break;
                    case "exit":
                        g.DrawArc(pen,-6.4f,-5.8f,12.8f,12.8f,-48,276);
                        g.DrawLine(pen,0,-7,0,0);
                        break;
                    }
                }
                g.Restore(saved);
            }
            // Text and the timer check are painted with the item, with no system gutter.
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {}
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {}
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace Playtick {
    sealed class Dashboard : Form {
#if TEST
        protected override bool ShowWithoutActivation {get{return Check.StaticPreview;}}
#endif
        // A .local origin can stall WebView2 navigation during mDNS lookup,
        // even with all requests served from embedded resources.
        const string Origin="https://playtick.localhost/";
        readonly Tray app;
        public CoreWebView2Controller view;
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect {public int left,top,right,bottom;}
        bool displayChangedWhileHidden;
        static bool loaderSet;
        const int HTLEFT=10, HTRIGHT=11, HTTOP=12, HTTOPLEFT=13, HTTOPRIGHT=14,
                  HTBOTTOM=15, HTBOTTOMLEFT=16, HTBOTTOMRIGHT=17;
        public bool glass;
        Color tint;
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            ApplyTheme();
        }
        void ApplyTheme() {
            glass=WindowGlass.Apply(Handle,out tint);
            BackColor=glass?Color.Black:tint;
            if (view!=null) view.DefaultBackgroundColor=glass?Color.Transparent:tint;
            SendTheme();
        }
        void SendTheme() {
            Send(new {type="theme",glass,tint=ColorTranslator.ToHtml(tint)});
        }
        protected override void WndProc(ref Message m) {
            const int WM_DWMCOLORIZATIONCOLORCHANGED=0x320, WM_SETTINGCHANGE=0x1a, WM_DWMCOMPOSITIONCHANGED=0x31e;
            const int WM_DPICHANGED=0x02e0, WM_DISPLAYCHANGE=0x007e;
            if (m.Msg==WM_DPICHANGED && m.LParam!=IntPtr.Zero && !Disposing) {
                var r=(NativeRect)Marshal.PtrToStructure(m.LParam,typeof(NativeRect));
                var suggested=Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom);
                var area=Screen.FromRectangle(suggested).WorkingArea;
                SetLimits(area,(m.WParam.ToInt32()&0xffff)/96f);
                if (WindowState==FormWindowState.Normal) Bounds=suggested;
                RefreshDisplay();
                m.Result=IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
            if (m.Msg==WM_DISPLAYCHANGE && IsHandleCreated && !IsDisposed) RefreshDisplay(true);
            if ((m.Msg==WM_DWMCOLORIZATIONCOLORCHANGED || m.Msg==WM_SETTINGCHANGE ||
                 m.Msg==WM_DWMCOMPOSITIONCHANGED) && IsHandleCreated && !IsDisposed) ApplyTheme();
        }
        void SetLimits(Rectangle area,float scale) {
            MaximizedBounds=area;
            MinimumSize=new Size(Math.Min(area.Width,(int)(770*scale)),Math.Min(area.Height,(int)(540*scale)));
        }
        void RefreshDisplay(bool resolutionChanged=false) {
            if (!Visible) {displayChangedWhileHidden=true;return;}
            if (view==null) return;
            BeginInvoke(new Action(delegate {
                if (IsDisposed || !Visible) return;
                if (resolutionChanged) {
                    var area=Screen.FromHandle(Handle).WorkingArea;
                    SetLimits(area,GetDpiForWindow(Handle)/96f);
                    if (WindowState==FormWindowState.Normal && !area.Contains(Bounds)) {
                        int w=Math.Min(Width,area.Width),h=Math.Min(Height,area.Height);
                        Bounds=new Rectangle(Math.Max(area.Left,Math.Min(Left,area.Right-w)),
                            Math.Max(area.Top,Math.Min(Top,area.Bottom-h)),w,h);
                    }
                }
                FitView();
            }));
        }
        // WebView2 owns the monitor scale. Supply the entire client area in
        // physical pixels at (0,0), even if the cached window did not resize.
        void FitView() {
            if (view==null || WindowState==FormWindowState.Minimized || ClientSize.IsEmpty) return;
            view.BoundsMode=CoreWebView2BoundsMode.UseRawPixels;
            view.SetBoundsAndZoomFactor(ClientRectangle,1.0);
            view.NotifyParentWindowPositionChanged();
        }
        protected override void OnMove(EventArgs e) {
            base.OnMove(e);
            if (view!=null && Visible) view.NotifyParentWindowPositionChanged();
        }
        protected override void OnGotFocus(EventArgs e) {
            base.OnGotFocus(e);
            if (view!=null && view.IsVisible) view.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }
        protected override void Dispose(bool disposing) {
            if (disposing && view!=null) {
                ready=false;
                var controller=view;
                view=null;
                controller.Close();
            }
            base.Dispose(disposing);
        }
        bool ready;
        internal bool NeedsRefresh;
        string selectedFile;
        int revision;
        Data activeProfile;
        public Dashboard(Tray tray) {
            app=tray;
            Icon=tray.icon;
            Text="Playtick";
            AutoScaleMode=AutoScaleMode.None;
            BackColor=Color.FromArgb(13,13,16);
            StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.None;
            var bounds=Screen.FromPoint(Cursor.Position).WorkingArea;
            // Create the HWND on the target monitor before asking for its DPI.
            Location=bounds.Location;
            float scale=GetDpiForWindow(Handle)/96f;
            SetLimits(bounds,scale);
            int width=Math.Min(bounds.Width,(int)(1160*scale)),height=Math.Min(bounds.Height,(int)(876*scale));
            Bounds=new Rectangle(bounds.Left+(bounds.Width-width)/2,bounds.Top+(bounds.Height-height)/2,width,height);
            Shown+=(s,e)=>StartView();
        }
        protected override void OnFormClosing(FormClosingEventArgs e) {
            base.OnFormClosing(e);
            if (e.Cancel || !ready || e.CloseReason!=CloseReason.UserClosing || !app.Park(this)) return;
            e.Cancel=true;
            selectedFile=null;
            displayChangedWhileHidden=false;
            view.IsVisible=false;
            Hide();
            Suspend();
        }
        async void Suspend() {
            // Best effort: older runtimes may not support sleeping tabs.
            try {await view.CoreWebView2.TrySuspendAsync();}
            catch (Exception) { /* Can race a fast reopen or disposal. */ }
        }
        internal bool Wake() {
            if (IsDisposed || view==null || displayChangedWhileHidden || activeProfile!=app.data) return false;
            try {
                var web=view.CoreWebView2;
                if (web==null) return false;
                if (web.IsSuspended) web.Resume();
                FitView();
                ApplyTheme();
                if (NeedsRefresh || app.track.active.Count!=0) Push(true);
                else Send(new {type="reopen",update=app.updater.Snapshot});
                NeedsRefresh=false;
                return true;
            } catch (Exception) {return false;} // A lost renderer can be recreated.
        }
        protected override void OnVisibleChanged(EventArgs e) {
            base.OnVisibleChanged(e);
            if (view==null) return;
            if (Visible) FitView();
            view.IsVisible=Visible && WindowState!=FormWindowState.Minimized;
        }
        protected override CreateParams CreateParams {
            get {
                var cp=base.CreateParams;
                // WS_THICKFRAME paints a light system band under the acrylic.
                const int WS_THICKFRAME=0x40000, WS_MINIMIZEBOX=0x20000, WS_MAXIMIZEBOX=0x10000, WS_SYSMENU=0x80000;
                cp.Style=(cp.Style & ~WS_THICKFRAME) | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU;
                return cp;
            }
        }
        bool maximized;
        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (view!=null) {
                bool show=Visible && WindowState!=FormWindowState.Minimized;
                if (show && !view.IsVisible) FitView();
                else if (show) view.Bounds=ClientRectangle;
                if (show!=view.IsVisible) view.IsVisible=show;
            }
            if (maximized==(WindowState==FormWindowState.Maximized)) return;
            maximized=WindowState==FormWindowState.Maximized;
            Send(new {type="frame",maximized});
        }
        int resizeEdge;
        Rectangle resizeBounds;
        Point resizeOrigin;
        void BeginResize(Dictionary<string,string> msg) {
            // WebView2 covers every pixel. Capture the drag on the form so it
            // continues even if the pointer leaves the window or the WebView.
            int hit,x,y;
            if (WindowState!=FormWindowState.Normal || (MouseButtons & MouseButtons.Left)==0 ||
                !int.TryParse(msg["edge"],out hit) || hit<HTLEFT || hit>HTBOTTOMRIGHT ||
                !int.TryParse(msg["x"],out x) || !int.TryParse(msg["y"],out y)) return;
            resizeEdge=hit;
            resizeBounds=Bounds;
            resizeOrigin=PointToScreen(new Point(x,y));
            Cursor=hit==HTLEFT||hit==HTRIGHT?Cursors.SizeWE:
                   hit==HTTOP||hit==HTBOTTOM?Cursors.SizeNS:
                   hit==HTTOPLEFT||hit==HTBOTTOMRIGHT?Cursors.SizeNWSE:Cursors.SizeNESW;
            Capture=true;
            ResizeToPointer();
        }
        void ResizeToPointer() {
            var p=Cursor.Position;
            int dx=p.X-resizeOrigin.X,dy=p.Y-resizeOrigin.Y,h=resizeEdge;
            int l=resizeBounds.Left,t=resizeBounds.Top,r=resizeBounds.Right,b=resizeBounds.Bottom;
            if (h==HTLEFT||h==HTTOPLEFT||h==HTBOTTOMLEFT) l=Math.Min(l+dx,r-MinimumSize.Width);
            if (h==HTRIGHT||h==HTTOPRIGHT||h==HTBOTTOMRIGHT) r=Math.Max(r+dx,l+MinimumSize.Width);
            if (h==HTTOP||h==HTTOPLEFT||h==HTTOPRIGHT) t=Math.Min(t+dy,b-MinimumSize.Height);
            if (h==HTBOTTOM||h==HTBOTTOMLEFT||h==HTBOTTOMRIGHT) b=Math.Max(b+dy,t+MinimumSize.Height);
            Bounds=Rectangle.FromLTRB(l,t,r,b);
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if (resizeEdge==0) return;
            if ((e.Button & MouseButtons.Left)!=0) ResizeToPointer();
            else Capture=false;
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if (resizeEdge!=0 && e.Button==MouseButtons.Left) {ResizeToPointer();Capture=false;}
            base.OnMouseUp(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            if (!Capture && resizeEdge!=0) {resizeEdge=0;Cursor=Cursors.Default;}
            base.OnMouseCaptureChanged(e);
        }
        async void StartView() {
            try {
                string lib=Path.Combine(Program.Home,"runtime","1.0.2903.40");
                Directory.CreateDirectory(lib);
                string loader=Path.Combine(lib,"WebView2Loader.dll");
                var binary=Program.Bytes("loader");
                if (!File.Exists(loader) || !File.ReadAllBytes(loader).SequenceEqual(binary)) File.WriteAllBytes(loader,binary);
                if (!loaderSet) {
                    CoreWebView2Environment.SetLoaderDllFolderPath(lib);
                    loaderSet=true;
                }
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.Home,"webview"));
                if (IsDisposed) return;
                var controller=await env.CreateCoreWebView2ControllerAsync(Handle);
                if (IsDisposed) {controller.Close();return;}
                view=controller;
                view.AllowExternalDrop=false;
                view.DefaultBackgroundColor=glass?Color.Transparent:BackColor;
                FitView();
                view.IsVisible=Visible && WindowState!=FormWindowState.Minimized;
                if (Focused && view.IsVisible) view.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
                var web=view.CoreWebView2;
                web.Settings.AreDefaultContextMenusEnabled=false;
                web.Settings.AreDevToolsEnabled=false;
                web.Settings.IsStatusBarEnabled=false;
                web.Settings.IsZoomControlEnabled=false;
                web.Settings.AreBrowserAcceleratorKeysEnabled=false;
                web.Settings.IsNonClientRegionSupportEnabled=true;
                web.Settings.AreHostObjectsAllowed=false;
                web.NewWindowRequested+=(s,e)=>e.Handled=true;
                web.NavigationStarting+=(s,e)=>e.Cancel=e.Uri!=Origin;
                web.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
                web.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                web.WebResourceRequested+=(s,e)=> {
                    string type="text/plain";
                    Stream stream=null;
                    try {
                        if (e.Request.Uri.StartsWith(Origin,StringComparison.Ordinal)) {
                            string path=new Uri(e.Request.Uri).AbsolutePath.TrimStart('/');
                            if(path=="") path="index.html";
                            if (path.StartsWith("art/")) {
                                string id=path.Substring(4);
                                string art=id==Detector.Id("ARC Raiders - Server Slam")?"s1808500":id;
                                if(id=="s205790") art="s570"; // Dota 2 Test
                                if (Catalog.All.ContainsKey(art)) {
                                    string asset=Catalog.Logo(art);
                                    stream=Program.Asset(asset);
                                    type=asset.EndsWith(".svg")?"image/svg+xml":"image/png";
                                } else if (app.data.games.ContainsKey(id) || app.data.rules.Any(r=>r.id==id)) {
                                    Game game;
                                    if (app.data.games.TryGetValue(id,out game)) art=game.steamId??id;
                                    string logo=app.steam.Logo(art) ?? Program.IconPath(id);
                                    if (File.Exists(logo)) stream=new MemoryStream(File.ReadAllBytes(logo));
                                    type="image/png";
                                }
                            } else {
                                stream=Program.Asset("ui/"+path);
                                type=path.EndsWith(".svg")?"image/svg+xml":path.EndsWith(".css")?"text/css":path.EndsWith(".js")?"application/javascript":
                                    path.EndsWith(".woff2")?"font/woff2":"text/html";
                            }
                        }
                    } catch (Exception) {}
                    e.Response=env.CreateWebResourceResponse(stream,stream==null?404:200,stream==null?"Missing":"OK",
                        "Content-Type: "+type+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
                };
                web.WebMessageReceived+=(s,e)=> {
                    if (e.Source!=Origin) return;
                    string json=e.WebMessageAsJson;
                    int sourceProfile=revision;
                    // Finish the WebView callback before opening a file dialog or disposing the view.
                    BeginInvoke(new Action(delegate {
                        if (IsDisposed || app.window!=this || sourceProfile!=revision) return;
                        try {HandleMessage(Store.Json.Deserialize<Dictionary<string,string>>(json));}
                        catch (Exception ex) {Notify(Lang.T("Не удалось выполнить действие. ","Could not complete the action. ")+ex.Message);}
                    }));
                };
                web.Navigate(Origin);
            } catch (Exception ex) {
                if (IsDisposed) return;
#if TEST
                Console.Error.WriteLine(ex);Environment.Exit(1);
#else
                MessageBox.Show(Lang.T("Не удалось открыть интерфейс WebView2.\n","Could not open WebView2.\n")+ex.Message,"Playtick");
                Close();
#endif
            }
        }
        void Send(object message) {
            if (!IsDisposed && ready) view.CoreWebView2.PostWebMessageAsJson(Store.Json.Serialize(message));
        }
        public void Notify(string message) {Send(new {type="notify",message});}
        public void UpdateStatus() {Send(new {type="update",update=app.updater.Snapshot});}
        public void Push(bool reopen=false) {
            if (!ready) return;
            var data=app.data;
            if (!ReferenceEquals(data,activeProfile)) {
                selectedFile=null;
                activeProfile=data;
                revision++;
            }
            Send(new {
                type="state",reopen,profile=revision, games=data.games.Values, sessions=data.sessions, active=app.track.active.Values,
                rules=data.rules.Select(r=>new {r.id,r.name,file=Path.GetFileName(r.path)}),
                language=Lang.Code,data.paused,data.widget,data.widgetCorner,data.motion,data.steam,data.sync,app.steam.connected,app.error,
                data.epic,data.galaxy,data.xbox,app.epicStatus,app.galaxyStatus,app.xboxStatus,installed=app.detector.Installed(data),
                autostart=app.Autostart,update=app.updater.Snapshot
            });
        }
        void HandleMessage(Dictionary<string,string> msg) {
            switch(msg["action"]) {
            case "ready":
                ready=true;
                SendTheme();
                Send(new {type="frame",maximized});
                Send(new {type="catalog",items=Catalog.All.Values});
                Push();
                break;
            case "close":Close();break;
            case "language":
                Lang.Set(msg["key"]);
                app.Push();
                break;
            case "resize":BeginResize(msg);break;
            case "minimize":WindowState=FormWindowState.Minimized;break;
            case "maximize":
                MaximizedBounds=Screen.FromHandle(Handle).WorkingArea;
                WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;
                break;
            case "sync":app.Sync(true);break;
            case "update":app.updater.Command(msg["key"]);break;
            case "hours":
                long seconds;
                if (!Int64.TryParse(msg["seconds"],out seconds) ||
                    !app.track.SetManual(msg["id"],msg["name"].Trim(),msg["source"],seconds)) {
                    Send(new {type="hoursResult",error=Lang.T("Проверьте время и убедитесь, что игра закрыта.","Check the time and make sure the game is closed.")});
                    break;
                }
                app.Commit();
                Send(new {type="hoursResult",error=app.error,message=seconds==0?Lang.T("Ручная запись удалена","Manual entry removed"):Lang.T("Время сохранено","Playtime saved")});
                break;
            case "toggle":app.Toggle(msg["key"]);break;
            case "widgetCorner":
                string corner=msg["key"];
                if (corner=="tl" || corner=="tr" || corner=="bl" || corner=="br") {
                    app.data.widgetCorner=corner;
                    app.Commit();
                }
                break;
            case "pick":
                using (var dialog=new OpenFileDialog {Title=Lang.T("Выберите исполняемый файл игры","Choose the game executable"),Filter=Lang.T("Программа игры (*.exe)|*.exe","Game executable (*.exe)|*.exe"),CheckFileExists=true}) {
                    int before=revision;
                    if (dialog.ShowDialog(this)!=DialogResult.OK || before!=revision) return;
                    selectedFile=dialog.FileName;
                    string name=Path.GetFileNameWithoutExtension(selectedFile);
                    Entry match;
                    if (Catalog.ByProcess.TryGetValue(name,out match)) name=match.name;
                    Send(new {type="picked",name,file=Path.GetFileName(selectedFile)});
                }
                break;
            case "add":
                if (selectedFile==null || !File.Exists(selectedFile)) return;
                string label=msg["name"].Trim();
                if (label.Length<1 || label.Length>90) return;
                string id=new GameKeys(app.data).Resolve(label);
                app.ChangeRule(id,selectedFile,label);
                selectedFile=null;
                Notify(Lang.T("Игра добавлена в отслеживание","Game added to tracking"));
                break;
            case "remove":app.ChangeRule(msg["id"],null,null);break;
            case "rename":
                Game unnamed;
                string customName=msg["name"].Trim();
                if (customName.Length<1 || customName.Length>90 || !app.data.games.TryGetValue(msg["id"],out unnamed)) break;
                unnamed.alias=customName;
                app.Commit();
                Notify(Lang.T("Название сохранено","Name saved"));
                break;
            case "save":
            case "copy":
                byte[] png=Convert.FromBase64String(msg["png"]);
                using (var stream=new MemoryStream(png))
                using (var image=Image.FromStream(stream,true,true)) {
                    if (msg["action"]=="copy") {
                        using(var bmp=new Bitmap(image.Width,image.Height,System.Drawing.Imaging.PixelFormat.Format24bppRgb)) {
                            using(var g=Graphics.FromImage(bmp))g.DrawImageUnscaled(image,0,0);
#if TEST
                            Check.CopiedSize=bmp.Size;
#else
                            Clipboard.SetImage(bmp);
#endif
                        }
                        Notify(Lang.T("Скопировано. Вставьте картинку в Telegram через Ctrl + V","Copied. Press Ctrl + V to paste into Telegram"));
                    } else using (var dialog=new SaveFileDialog {Filter=Lang.T("Изображение PNG|*.png","PNG image|*.png"),FileName="Playtick-"+DateTime.Now.ToString("yyyy-MM-dd")+".png"}) {
                        if (dialog.ShowDialog(this)==DialogResult.OK) {
                            File.WriteAllBytes(dialog.FileName,png);Notify(Lang.T("Картинка сохранена","Image saved"));
                        }
                    }
                }
                break;
            }
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Playtick {
    sealed class Dashboard : Form {
        const string Origin="https://playtick.local/";
        readonly Tray app;
        public WebView2 view;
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
            if (view!=null && !view.IsDisposed) view.DefaultBackgroundColor=glass?Color.Transparent:tint;
            SendTheme();
        }
        void SendTheme() {
            Send(new {type="theme",glass,tint=ColorTranslator.ToHtml(tint)});
        }
        protected override void WndProc(ref Message m) {
            const int WM_DWMCOLORIZATIONCOLORCHANGED=0x320, WM_SETTINGCHANGE=0x1a, WM_DWMCOMPOSITIONCHANGED=0x31e;
            base.WndProc(ref m);
            if ((m.Msg==WM_DWMCOLORIZATIONCOLORCHANGED || m.Msg==WM_SETTINGCHANGE ||
                 m.Msg==WM_DWMCOMPOSITIONCHANGED) && IsHandleCreated && !IsDisposed) ApplyTheme();
        }
        bool ready;
        string selectedFile;
        int revision;
        Data activeProfile;
        public Dashboard(Tray tray) {
            app=tray;
            Icon=tray.icon;
            Text="Playtick";
            BackColor=Color.FromArgb(13,13,16);
            StartPosition=FormStartPosition.CenterScreen;
            FormBorderStyle=FormBorderStyle.None;
            var bounds=Screen.FromPoint(Cursor.Position).WorkingArea;
            MaximizedBounds=bounds;
            float scale;
            using (var g=CreateGraphics()) scale=g.DpiX/96f;
            MinimumSize=new Size(Math.Min(bounds.Width,(int)(770*scale)),Math.Min(bounds.Height,(int)(540*scale)));
            Size=new Size(Math.Min(bounds.Width,(int)(1160*scale)),Math.Min(bounds.Height,(int)(876*scale)));
            Shown+=(s,e)=>StartView();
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
                view=new WebView2 {Dock=DockStyle.Fill,DefaultBackgroundColor=glass?Color.Transparent:BackColor,AllowExternalDrop=false};
                Controls.Add(view);
                await view.EnsureCoreWebView2Async(env);
                if (IsDisposed) return;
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
                        if (IsDisposed || sourceProfile!=revision) return;
                        try {HandleMessage(Store.Json.Deserialize<Dictionary<string,string>>(json));}
                        catch (Exception ex) {Notify("Не удалось выполнить действие. "+ex.Message);}
                    }));
                };
                web.Navigate(Origin);
            } catch (Exception ex) {
                if (IsDisposed) return;
#if TEST
                Console.Error.WriteLine(ex);Environment.Exit(1);
#else
                MessageBox.Show("Не удалось открыть интерфейс WebView2.\n"+ex.Message,"Playtick");
                Close();
#endif
            }
        }
        void Send(object message) {
            if (!IsDisposed && ready) view.CoreWebView2.PostWebMessageAsJson(Store.Json.Serialize(message));
        }
        public void Notify(string message) {Send(new {type="notify",message});}
        public void Push() {
            if (!ready) return;
            var data=app.data;
            if (!ReferenceEquals(data,activeProfile)) {
                selectedFile=null;
                activeProfile=data;
                revision++;
            }
            Send(new {
                type="state", profile=revision, games=data.games.Values, sessions=data.sessions, active=app.track.active.Values,
                rules=data.rules.Select(r=>new {r.id,r.name,file=Path.GetFileName(r.path)}),
                data.paused,data.widget,data.motion,data.steam,data.sync,app.steam.connected,app.error,
                data.epic,data.galaxy,app.epicStatus,app.galaxyStatus,installed=app.detector.Installed(data),
                autostart=app.Autostart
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
            case "resize":BeginResize(msg);break;
            case "minimize":WindowState=FormWindowState.Minimized;break;
            case "maximize":
                MaximizedBounds=Screen.FromHandle(Handle).WorkingArea;
                WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;
                break;
            case "sync":app.Sync(true);break;
            case "hours":
                long seconds;
                if (!Int64.TryParse(msg["seconds"],out seconds) ||
                    !app.track.SetManual(msg["id"],msg["name"].Trim(),msg["source"],seconds)) {
                    Send(new {type="hoursResult",error="Проверьте время и убедитесь, что игра закрыта."});
                    break;
                }
                app.Commit();
                Send(new {type="hoursResult",error=app.error,message=seconds==0?"Ручная запись удалена":"Время сохранено"});
                break;
            case "toggle":app.Toggle(msg["key"]);break;
            case "pick":
                using (var dialog=new OpenFileDialog {Title="Выберите исполняемый файл игры",Filter="Программа игры (*.exe)|*.exe",CheckFileExists=true}) {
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
                Notify("Игра добавлена в отслеживание");
                break;
            case "remove":app.ChangeRule(msg["id"],null,null);break;
            case "rename":
                Game unnamed;
                string customName=msg["name"].Trim();
                if (customName.Length<1 || customName.Length>90 || !app.data.games.TryGetValue(msg["id"],out unnamed)) break;
                unnamed.alias=customName;
                app.Commit();
                Notify("Название сохранено");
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
                        Notify("Скопировано. Вставьте картинку в Telegram через Ctrl + V");
                    } else using (var dialog=new SaveFileDialog {Filter="Изображение PNG|*.png",FileName="Playtick-"+DateTime.Now.ToString("yyyy-MM-dd")+".png"}) {
                        if (dialog.ShowDialog(this)==DialogResult.OK) {
                            File.WriteAllBytes(dialog.FileName,png);Notify("Картинка сохранена");
                        }
                    }
                }
                break;
            }
        }
    }
}

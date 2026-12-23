using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Drawing;
using System.Threading.Tasks;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace Playtick {
    static class Check {
        public static Size CopiedSize;
        public static bool StaticPreview;
        static void Assert(bool condition,string context) {
            if (!condition) throw new Exception(context);
            Console.WriteLine("OK "+context);
        }
        static readonly string dir=AppDomain.CurrentDomain.BaseDirectory;
        static Tray tray;
        static async Task<string> Eval(string js) {return await tray.window.view.CoreWebView2.ExecuteScriptAsync(js);}
        static async Task Snap(string name) {
            await Task.Delay(420);
            using (var file=File.Create(Path.Combine(dir,name+".png")))
                await tray.window.view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
        }
        static async Task CheckLogos(bool saveSheet) {
            await Eval(@"window.failedImages=[];window.loadedImages=0;
              window.sheet=surface(8*150,Math.ceil(catalog.size/8)*90);
              const paint=sheet.getContext('2d');
              paint.fillStyle='#10131b';paint.fillRect(0,0,sheet.width,sheet.height);
              window.auditCatalog=async()=>{
              for(const [index,id] of [...catalog.keys()].entries()){
                const img=await loadLogo(id);
                loadedImages++;
                if(!img){failedImages.push(id);continue}
                const x=index%8*150,y=Math.floor(index/8)*90;
                const thumb=fitLogo(img,120,55);
                paint.drawImage(thumb,x+75-Math.round(thumb.width/2),y+32-Math.round(thumb.height/2));
                paint.fillStyle='#ccc';paint.textAlign='center';paint.font='12px monospace';
                paint.fillText(id,x+75,y+80);
                // A successfully decoded image can still be a featureless white tile.
                const px=img.getContext('2d').getImageData(0,0,img.width,img.height).data;
                let white=0;
                for(let i=0;i<px.length;i+=4)
                  if(Math.min(px[i],px[i+1],px[i+2],px[i+3])>=248)white++;
                if(white>img.width*img.height*.9 || (img.width<400 && img.height<280))failedImages.push(id);
              }};
              auditCatalog()");
            for(int i=0;i<80&&await Eval("loadedImages===catalog.size")!="true";i++)await Task.Delay(150);
            Console.WriteLine("Logo check: "+await Eval("[loadedImages,failedImages]"));
            if(saveSheet) {
                var png=await Eval("sheet.toDataURL().split(',')[1]");
                File.WriteAllBytes(Path.Combine(dir,"logo-sheet.png"),Convert.FromBase64String(png.Trim('"')));
                await Eval("document.querySelector('main').scrollTop=document.querySelector('main').scrollHeight");
                await Snap("catalog-end");
            }
            Assert(await Eval("loadedImages===catalog.size && !failedImages.length")=="true","all logos decoded with sufficient detail and no blank white tiles");
            Assert(await Eval("logoPixels<=9e6 && logos.size<=54")=="true","bounded artwork cache");
        }
        static async Task CheckLibrary() {
            await Eval(@"window.auditDone=false;window.noArt=[];window.librarySheets=[];
                (async()=>{let grid;
                for(const [i,g] of state.games.entries()){
                    if(i%90===0){
                        grid=surface(1500,Math.ceil(Math.min(90,state.games.length-i)/10)*94).getContext('2d');
                        grid.fillStyle='#10131b';grid.fillRect(0,0,grid.canvas.width,grid.canvas.height);
                        grid.font='11px monospace';grid.fillStyle='#aab4bb';grid.textAlign='center';
                        librarySheets.push(grid.canvas)
                    }
                    const mark=await loadLogo(g.id);
                    if(!mark)noArt.push(g.id);
                    const x=(i%10)*150+75,y=Math.floor(i%90/10)*94;
                    placeLogo(grid,mark,g.name,x,y+34,129,56);
                    grid.fillText(g.id,x,y+82,140)
                }
                auditDone=true})()");
            for(int i=0;i<240&&await Eval("auditDone")!="true";i++)await Task.Delay(150);
            Console.WriteLine("Library [games, missing]: "+await Eval("[state.games.length,noArt]"));
            Assert(await Eval("auditDone && logoPixels<=9e6 && logos.size<=54")=="true","full library scanned with bounded cache");
            int sheets=Int32.Parse(await Eval("librarySheets.length"));
            for(int i=0;i<sheets;i++) {
                string png=await Eval("librarySheets["+i+"].toDataURL().split(',')[1]");
                File.WriteAllBytes(Path.Combine(dir,"library-"+i+".png"),Convert.FromBase64String(png.Trim('"')));
            }
            await Eval(@"window.wake=[...catalog.values()].find(g=>g.name==='Alan Wake 2');
                state={...state,active:[],sessions:[],games:[{...wake,extra:960,last:1}]};period=0;go('home')");
            await Snap("logo-hero");
            var size=await Eval(@"(()=>{const canvas=document.querySelector('.card .logo canvas');
                return [canvas.width,canvas.height,canvas.clientHeight,devicePixelRatio]})()");
            Console.WriteLine("Alan Wake 2 [pixels, CSS height, scale]: "+size);
            Assert(await Eval(@"(()=>{const c=document.querySelector('.card .logo canvas');
                return c.height>180 && Math.abs(c.height-c.clientHeight*devicePixelRatio)<2 && Math.abs(c.width/c.height-.71)<.01})()")=="true",
                "Alan Wake 2 is rendered at device resolution, with the original proportions");
            await Eval(@"state={...state,games:['s1938090','s730',wake.id,'s2807960','s1644960','s1665460'].map((id,i)=>
                ({...(catalog.get(id)||{id,name:'NBA 2K22'}),extra:[5998,2890,960,900,740,512][i],last:1}))};go('home')");
            await Snap("logo-grid");
            await Eval("window.logoPoster=null;poster(current.games,current.total,'Playtick').then(p=>window.logoPoster=p.toDataURL().split(',')[1])");
            for(int i=0;i<30&&await Eval("!!window.logoPoster")!="true";i++)await Task.Delay(150);
            File.WriteAllBytes(Path.Combine(dir,"logo-poster.png"),Convert.FromBase64String((await Eval("window.logoPoster")).Trim('"')));
        }
        public static void Run(string[] args) {
            if (args.Contains("widget")) {CheckWidget();return;}
            if (args.Contains("scan") && Process.GetProcessesByName("Playtick").Length>0)
                throw new InvalidOperationException("Exit Playtick from the tray before starting the dummy game.");
            StaticPreview=!args.Contains("scan") && (args.Contains("preview") || args.Contains("today") || args.Contains("timers") ||
                args.Contains("glass") || args.Contains("language") || args.Contains("overview"));
            if (StaticPreview) Program.Home=Path.Combine(dir,"preview-static");
            if (args.Contains("opening") && args.Contains("overview")) Program.Home=Path.Combine(dir,"opening-overview");
            if (args.Contains("language")) Program.Home=Path.Combine(dir,"language-test");
            if (args.Contains("today")) Program.Home=Path.Combine(dir,"today-test");
            Directory.CreateDirectory(Program.Home);
            Assert(Catalog.All.Count>=90 && Catalog.All.Values.All(x=>Program.Asset(Catalog.Logo(x.id))!=null),"bundled logos");
            var test=Steam.ParseTimes("\"UserLocalConfigStore\"{\"Software\"{\"Valve\"{\"Steam\"{\"apps\"{\"730\"{\"LastPlayed\"\"1700000000\"\"Playtime\"\"120\"\"x\"{\"Playtime\"\"21\"}}}}}}}");
            Assert(test["s730"].minutes==120,"Steam VDF");
            test["s730"].name="Counter-Strike 2";
            var t=new Tracker(new Data());
            var active=new Dictionary<string,string>{{"s730","Counter-Strike 2"}};
            var empty=new Dictionary<string,string>();
            t.Merge(test);t.Tick(500,active);
            for(int i=501;i<=568;i++)t.Tick(i,active);
            test["s730"].minutes++;t.Merge(test);t.Tick(569,empty);t.Merge(test);t.Merge(test);
            Assert(t.data.games["s730"].extra==7200 && t.data.sessions.Single().end==569,"no duplicate after sync");
            t.Tick(600,active);t.Tick(605,active);t.Tick(2000,active);t.Tick(2003,empty);
            Assert(t.data.sessions.Sum(s=>s.end-s.start)==77,"sleep gap");
            var store=new Store(Path.Combine(Program.Home,"unit"));
            store.Write(t.data);store.Write(t.data);
            Assert(store.Read().sessions.Count==3,"atomic roundtrip");
            Program.CacheIcon("testicon",Application.ExecutablePath);
            Assert(File.Exists(Program.IconPath("testicon")),"icon extraction");
            var signal=args.Contains("opening")?new System.Threading.AutoResetEvent(false):null;
            tray=new Tray(true,signal);
            Console.WriteLine("Steam: "+tray.steam.connected+"; count: "+tray.data.games.Count+"; unresolved: "+tray.data.games.Values.Count(x=>x.name.StartsWith("Steam #")));
            Console.WriteLine("Found: "+tray.track.active.Count);
            if(args.Contains("unit")){tray.Stop();return;}
            if(args.Contains("opening")){
                var begin=new Timer {Interval=1};
                begin.Tick+=(s,e)=>{begin.Stop();begin.Dispose();MeasureOpening(signal,args.Contains("geometry"));};
                begin.Start();
                Application.Run(tray);
                signal.Dispose();
                return;
            }
            if(args.Contains("menu")) {
                tray.ShowWindow();
                tray.window.Text="Playtick · Menu test";
                CheckMenu(args.Contains("inspect"));
                Application.Run(tray);
                return;
            }
            tray.ShowWindow();
            tray.window.ShowInTaskbar=false;
            tray.window.Opacity=0;
            var timeout=new Timer{Interval=85000};
            timeout.Tick+=(s,e)=>{Console.Error.WriteLine("Timed out");Environment.Exit(1);};
            timeout.Start();
            RunUI(args);
            Application.Run(tray);
        }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct WindowRect {public int left,top,right,bottom;}
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr window,out WindowRect bounds);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        static extern int GetBitmapBits(IntPtr bitmap,int count,byte[] bits);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr bitmap);
        static void CheckWidgetPixels(Bitmap frame) {
            // Test the actual premultiplied bytes handed to the Windows compositor.
            IntPtr bitmap=frame.GetHbitmap(Color.FromArgb(0));
            int width=frame.Width,height=frame.Height;
            var data=new byte[width*height*4];
            try {
                if(GetBitmapBits(bitmap,data.Length,data)!=data.Length)throw new Exception("Missing timer pixels");
            } finally {DeleteObject(bitmap);}
            bool soft=false,solid=false;
            for(int i=0;i<data.Length;i+=4) {
                int alpha=data[i+3],x=i/4%width,y=i/4/width;
                int max=Math.Max(data[i],Math.Max(data[i+1],data[i+2]));
                if(max>alpha)throw new Exception("Unassociated alpha on timer");
                if(alpha>245 && max>245)solid=true;
                if((x==0||x==width-1) && (y==0||y==height-1) && alpha!=0)throw new Exception("Opaque timer corner");
                if(x<height/4||x>=width-height/4||y<height/6||y>=height-height/6){
                    if(max>12)throw new Exception("Bright pixel on timer edge");
                    if(alpha>0 && alpha<120)soft=true;
                }
            }
            int fill=data[4*(width+width/2)+3];
            if(!solid||!soft||fill<110||fill>155)throw new Exception("Timer text, edge or background opacity: "+fill);
        }
        static void CheckWidget() {
            using (var widget=new Widget())
            using (var sheet=new Bitmap(960,480))
            using (var g=Graphics.FromImage(sheet)) {
                var scales=new[]{1f,1.25f,1.5f,2f};
                var times=new long[]{0,1387,3661,88582,360000};
                for(int row=0;row<8;row++) {
                    float scale=scales[row%4];
                    using (var back=new System.Drawing.Drawing2D.LinearGradientBrush(new Point(0,0),new Point(sheet.Width,0),
                        row<4?Color.FromArgb(8,10,14):Color.White,row<4?Color.FromArgb(32,43,59):Color.FromArgb(247,220,194)))
                        g.FillRectangle(back,0,row*60,sheet.Width,60);
                    for(int i=0;i<times.Length;i++) {
                        int x=new[]{85,254,440,641,850}[i],y=row*60+30;
                        using(var frame=widget.Render(times[i],scale)) {
                            CheckWidgetPixels(frame);
                            int width=times[i]<3600?55:times[i]<36000?71:times[i]<360000?78:86;
                            if(Math.Abs(frame.Width-width*scale)>1 || Math.Abs(frame.Height-22*scale)>.51)
                                throw new Exception("Unexpected compact timer size: "+frame.Size);
                            if(i==1)g.FillRectangle(row<4?Brushes.CornflowerBlue:Brushes.Coral,x,row*60,48,60);
                            g.DrawImageUnscaled(frame,x-frame.Width/2,y-frame.Height/2);
                            if(i==1)frame.Save(Path.Combine(dir,"widget-"+row+".png"));
                        }
                    }
                }
                sheet.Save(Path.Combine(dir,"widget-sheet.png"));
                Console.WriteLine("OK transparent background, clean edges and solid digits at 100–200% DPI");
                var area=Screen.PrimaryScreen.WorkingArea;
                area.Inflate(-64,-64);
                foreach(string corner in new[]{"tr","br","bl","tl"})foreach(long seconds in times) {
                    widget.ShowAt(seconds,area,1f,corner);
                    Application.DoEvents();
                    WindowRect bounds;
                    if (!GetWindowRect(widget.Handle,out bounds))throw new Exception("No overlay window");
                    using(var frame=widget.Render(seconds,1f)) {
                        var actual=Rectangle.FromLTRB(bounds.left,bounds.top,bounds.right,bounds.bottom);
                        Assert((corner[0]=='t'?actual.Top-area.Top:area.Bottom-actual.Bottom)==14 &&
                               (corner[1]=='l'?actual.Left-area.Left:area.Right-actual.Right)==14,"corner "+corner);
                        Assert(widget.Visible && widget.TopMost && widget.Region==null && actual.Size==frame.Size,
                            "layered timer "+Widget.DisplayTime(seconds)+" "+actual+" expected "+frame.Size);
                    }
                }
                widget.UpdateTime(59,IntPtr.Zero,"tr");
                Assert(!widget.Visible,"background session has no overlay");
                widget.ShowAt(59,area,1f,"tr");
                Assert(widget.Visible,"show after hiding timer");
            }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr GetWindow(IntPtr parent,int command);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool AreDpiAwarenessContextsEqual(IntPtr a,IntPtr b);
        static async Task CheckPlacement(Dashboard form,int pass) {
            await Task.Delay(200);
            var controller=form.view;
            var child=GetWindow(form.Handle,5); // GW_CHILD, the controller's actual surface
            WindowRect r;
            if(child==IntPtr.Zero || !GetWindowRect(child,out r))throw new Exception("Missing WebView window");
            var physical=Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom);
            var expected=form.RectangleToScreen(form.ClientRectangle);
            Console.WriteLine("placement {0}: window={1} child={2} scale={3} DOM={4}",pass,expected,physical,
                controller.RasterizationScale,await Eval("[innerWidth,innerHeight,devicePixelRatio]"));
            Assert(AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(form.Handle),new IntPtr(-4)),"per-monitor V2 host");
            Assert(controller.BoundsMode==CoreWebView2BoundsMode.UseRawPixels && controller.Bounds==form.ClientRectangle &&
                controller.ZoomFactor==1 && physical==expected,"WebView fills client area from the top left");
            Assert(await Eval(@"(()=>{
                const close=document.querySelector('[data-a=close]').getBoundingClientRect();
                return close.right<=innerWidth && close.top>=0 && close.left>innerWidth-75 &&
                  Math.abs(innerWidth*devicePixelRatio-"+expected.Width+@")<2 &&
                  Math.abs(innerHeight*devicePixelRatio-"+expected.Height+@")<2
            })()")=="true","viewport scale matches Windows and close button is visible");
        }
        static void SimulateDisplayMode(Dashboard form,int width,int height) {
            // Exercise the real form's message handler without switching the desktop mode.
            var change=Message.Create(form.Handle,0x007e,new IntPtr(32),new IntPtr((height<<16)|width));
            typeof(Dashboard).GetMethod("WndProc",System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(form,new object[]{change});
        }
        static async void MeasureOpening(System.Threading.AutoResetEvent signal,bool geometry) {
            try {
                Dashboard prior=null;
                for(int pass=0;pass<(geometry?5:4);pass++) {
                    if(pass!=0)await Task.Delay(pass==1?550:1600);
                    if(pass==1)Console.WriteLine("WebView suspended in tray: "+prior.view.CoreWebView2.IsSuspended);
                    if(geometry && pass==1) {
                        var shifted=prior.ClientRectangle;
                        shifted.Offset(434,217);
                        prior.view.SetBoundsAndZoomFactor(shifted,1.25);
                        Assert(prior.view.Bounds==shifted && prior.view.ZoomFactor>1,"simulated shifted and magnified cached surface");
                    }
                    if(geometry && pass==2) {
                        prior.Size=prior.MinimumSize;
                        prior.Location=new Point(prior.Left+38,prior.Top+24);
                    }
                    if(pass==4) {
                        SimulateDisplayMode(prior,2560,1440);
                        SimulateDisplayMode(prior,3840,2160);
                    }
                    if(pass==3)tray.Push();
                    var watch=Stopwatch.StartNew();
                    if(pass==3) {
                        signal.Set();
                        while(tray.window==null && watch.ElapsedMilliseconds<2500)await Task.Delay(5);
                        Assert(tray.window!=null,"launch signal opens the dashboard");
                    } else tray.ShowWindow();
                    var form=tray.window;
                    form.Opacity=0;
                    if(pass==4)Assert(form!=prior && prior.IsDisposed,"discard cached surface after 1440p to 2160p mode change");
                    else if(prior!=null)Assert(form==prior && form.view.IsVisible,"reuses and shows the cached window");
                    long native=watch.ElapsedMilliseconds,web=-1,first=-1,drawn=-1,complete=-1;
                    while(watch.ElapsedMilliseconds<25000){
                        if(form.view!=null && form.view.CoreWebView2!=null) {
                            if(web<0)web=watch.ElapsedMilliseconds;
                            string n=await Eval(@"(()=>{
                              if (document.hidden||typeof state==='undefined'||window.awaitingWake||tab!=='home'||period!==initialPeriod(state))return 0;
                              if (document.querySelector('.empty'))return 3;
                              if (!document.querySelector('.card .duration'))return 0;
                              if (!document.querySelector('.card .painting'))return 1;
                              return document.querySelector('.card[data-drawn] .logo:empty')||waitingForPaint.size||document.fonts.status!=='loaded'||!document.fonts.check('500 30px Doto')?2:3;
                            })()");
                            if(n=="1"||n=="2"||n=="3") {
                                if(first<0)first=watch.ElapsedMilliseconds;
                                if(n!="1" && drawn<0)drawn=watch.ElapsedMilliseconds;
                                if(n=="3"){complete=watch.ElapsedMilliseconds;break;}
                            }
                        }
                        await Task.Delay(8);
                    }
                    Console.WriteLine("open {0}: form={1} web={2} text={3} surface={4} complete={5} ms",pass,native,web,first,drawn,complete);
                    Assert(complete>=0,"opening produces visible cards");
                    if(geometry)await CheckPlacement(form,pass);
                    if(pass!=0)Assert(!form.view.CoreWebView2.IsSuspended,"renderer resumed");
                    if(tray.data.games.Count>0)await CheckViewport("pass "+pass);
                    if(pass==0)await Eval(@"chrome.webview.addEventListener('message',({data})=>{
                        if(data.type==='reopen'||data.reopen)window.awaitingWake=false;
                    })");
                    if(pass==1)await Eval("go('catalog')");
                    if(pass==2)await Eval("state.games=[];state.sessions=[];state.active=[];render()");
                    prior=form;
                    await Eval("window.awaitingWake=true");
                    await Eval("document.querySelector('[data-a=close]').click()");
                    for(int i=0;i<60 && tray.window!=null;i++)await Task.Delay(30);
                    Assert(tray.window==null,"close to tray");
                }
                tray.ExpireParked(Tracker.Now+301);
                Assert(prior.IsDisposed,"releases hidden dashboard after five minutes");
            } catch(Exception e) {Console.Error.WriteLine(e);Environment.ExitCode=1;}
            finally {tray.Stop();}
        }
        static async void CheckMenu(bool inspect) {
            try {
                await Task.Delay(1300);
                var menu=tray.menu;
                menu.Show(tray.window,new Point(tray.window.Width/2,120));
                menu.Items["pause"].Select();
                await Task.Delay(300);
                Console.WriteLine("Menu: "+menu.Size+"; padding: "+menu.Padding);
                foreach (ToolStripItem item in menu.Items) Console.WriteLine(item.Name+" "+item.Bounds);
                using(var bmp=new Bitmap(menu.Width,menu.Height)) {
                    menu.DrawToBitmap(bmp,new Rectangle(Point.Empty,menu.Size));
                    bmp.Save(Path.Combine(dir,"menu.png"));
                }
                Assert(menu.Items.Cast<ToolStripItem>().All(item=>menu.ClientRectangle.Contains(item.Bounds)),"menu items fit");
                Assert(((ToolStripMenuItem)menu.Items["timer"]).Checked==tray.data.widget,"widget check");
                menu.UpdateState(new Data{paused=true,widget=false,steam=false,epic=false,galaxy=false,xbox=false});
                Assert(!menu.Items["sync"].Enabled && !((ToolStripMenuItem)menu.Items["timer"]).Checked &&
                       menu.Items["pause"].Text=="Возобновить запись","menu reflects paused, widget off and all imports disabled");
                menu.UpdateState(tray.data);
                if(inspect)await Task.Delay(16000);
                menu.Close();
            } catch (Exception e) {Console.Error.WriteLine(e); Environment.ExitCode=1;}
            finally {tray.Stop();}
        }
        static async Task CheckViewport(string where) {
            string metrics=await Eval(@"(()=>{
              const rect=document.querySelector('main').getBoundingClientRect();
              const cards=[...document.querySelectorAll('.grid .card[data-id]')];
              const shown=cards.filter(el=>{const b=el.getBoundingClientRect();return b.bottom>rect.top && b.top<rect.bottom});
              const loaded=cards.filter(el=>el.childElementCount>0);
              const ok=shown.length>0 && shown.length===loaded.length && shown.every(el=>el.querySelector('.painting')&&el.querySelector('.logo:not(:empty)'));
              return [ok,cards.length,shown.length,loaded.length,document.querySelectorAll('.card .logo canvas').length]
            })()");
            Console.WriteLine(where+" [ok,total,visible,mounted,logos]: "+metrics);
            Assert(metrics.StartsWith("[true,"),"only visible cards rendered ("+where+")");
        }
        static async Task InspectSmallWindow() {
            var size=tray.window.Size;
            tray.window.Size=tray.window.MinimumSize;
            await Task.Delay(170);
            await Eval(@"window.auditSource=state;
              window.auditGame={id:'s1938090',name:'Call of Duty',extra:5015460,last:now()-5800,imports:{'manual:bnet':{extra:90275}}};
              window.auditSessions=Array.from({length:7},(_,i)=>({id:auditGame.id,start:now()-25200+i*3600,end:now()-22923+i*3600,source:i%2?'bnet':'steam'}));
              state={...state,games:[auditGame],active:[],sessions:auditSessions,installed:[]};period=0;launcher='';go('history')");
            await Snap("compact-history");
            await Eval("go('home');details('s1938090')");
            await Snap("compact-details");
            Assert(await Eval("$('.detailhero .duration').title===clock(current.total) && $('[data-part=steam]').title===clock(current.totals.steam) && $('.breakdown button').title.startsWith(clock(current.totals.bnet))")=="true","tooltips expose exact seconds including manual readings");
            Assert(await Eval(@"(()=>{
                const share=$('.details>.modalbuttons [data-a=shareGame]');
                window.shareTop=share.getBoundingClientRect().top;
                return shareTop>=$('.modalbody').getBoundingClientRect().bottom && share.getBoundingClientRect().bottom<$('#modal').getBoundingClientRect().bottom &&
                    document.elementFromPoint(share.getBoundingClientRect().left+12,shareTop+15).closest('button')===share
            })()")=="true","Share is fully visible above the bottom inset before scrolling");
            await Eval("document.querySelector('.modalbody').scrollTop=1e6");
            await Snap("compact-sessions");
            Assert(await Eval("$('.modalbody').scrollTop>0 && $('.modalhead').getBoundingClientRect().top>0 && $('[data-a=shareGame]').getBoundingClientRect().top===shareTop")=="true","Share stays in place at the end of the session list");
            await Eval("$('[data-a=shareGame]').click()");
            for(int i=0;i<30 && await Eval("!!$('#preview canvas')")!="true";i++)await Task.Delay(100);
            Assert(await Eval("modalKind==='share' && $('#preview canvas').width===1200")=="true","fixed Share action opens the game poster");
            await Eval("closeModal();settings()");
            await Snap("compact-settings");
            Assert(await Eval("(()=>{const b=$('[data-key=motion]');b.focus();settings();return document.activeElement?.dataset.key==='motion' && document.activeElement.getAttribute('role')==='switch'})()")=="true","setting switch keeps keyboard focus");
            await Eval("document.querySelector('[data-a=addHours]').click();document.querySelector('[data-a=saveHours]').click()");
            await Snap("compact-error");
            Assert(await Eval("document.activeElement.id==='hoursGame' && !$('#hoursError').hidden && $('#hoursHint').hidden && $('#hoursError').getBoundingClientRect().bottom<$('.modalbuttons').getBoundingClientRect().top")=="true","invalid time focuses name and separates feedback");
            await Eval("closeModal();document.querySelector('#toast').classList.remove('show');state=auditSource;go('home');document.querySelector('[data-a=period]').click()");
            await Snap("compact-filters");
            Assert(await Eval("!$('.popup').hidden && $('.popup').getBoundingClientRect().left>0 && $('.popup').getBoundingClientRect().bottom<innerHeight")=="true","filters stay in compact window");
            await Eval(@"state={...auditSource,games:[{...auditGame,extra:0,imports:{'manual:ubi':{extra:359999940}}}],sessions:[],active:[]};
              launcher='ubi';go('home');document.dispatchEvent(new KeyboardEvent('keydown',{key:'а',code:'KeyF',ctrlKey:true}))");
            await Snap("compact-search");
            Assert(await Eval("document.activeElement?.id==='searchBox'")=="true","Ctrl+F works in Russian layout");
            Console.WriteLine("Small window widths: "+await Eval("[innerWidth,innerHeight,$('main').scrollWidth,$('main').clientWidth,$('.actions').getBoundingClientRect().right]"));
            Assert(await Eval("$('main').scrollWidth===$('main').clientWidth && $('.filterStore').offsetHeight<25")=="true","long launcher names stay together");
            await Eval(@"launcher='';state={...auditSource,active:[],sessions:[],games:Array.from(catalog.values()).slice(0,10).map((g,i)=>({...g,extra:359999940-i}))};go('home')");
            await Snap("compact-long");
            Console.WriteLine("Overflows in cards: "+await Eval("Array.from(document.querySelectorAll('.card .duration')).filter(el=>el.getBoundingClientRect().right>el.parentElement.getBoundingClientRect().right-8).length"));
            await Eval("state=auditSource;go('catalog');document.querySelector('[data-a=addGame]').click()");
            await Snap("compact-add");
            await Eval("closeModal();go('home')");
            tray.window.Size=size;
        }
        static async Task CheckEnglish() {
            await Eval("settings();$('button[data-a=language][data-key=en]').click()");
            for(int i=0;i<30 && await Eval("document.documentElement.lang==='en'")!="true";i++)await Task.Delay(100);
            Assert(Lang.English && tray.menu.Items["timer"].Text=="In-game timer","English set on Windows host and tray");
            Assert(await Eval("$('#modalTitle').textContent==='Settings' && $('.controls [data-a=close]').title==='Hide in tray'")=="true","English in settings and title bar");
            await Eval(@"closeModal();
                state={...state,active:[],sessions:[],rules:[],installed:[],steam:true,connected:true,epic:true,epicStatus:'ok',galaxy:true,galaxyStatus:'ok',xbox:true,xboxStatus:'ok',
                games:[{id:'fortnite',name:'Fortnite',extra:3600360,imports:{'manual:xbox':{extra:3661}}},
                       {id:'s730',name:'Counter-Strike 2',extra:712340},{id:'s1938090',name:'Call of Duty',extra:454311}]};
                period=0;go('home')");
            await Snap("english-overview");
            Assert(await Eval("$('#heading').textContent.includes('3 games') && $('.card .duration').textContent.includes('min')")=="true","English overview and times");
            await Eval("go('history')");
            Assert(await Eval(@"(()=>{const link=document.querySelector('.empty [data-a=home]');
                if (!link) return false;
                const css=getComputedStyle(link);
                return css.backgroundColor==='rgba(0, 0, 0, 0)'&&css.borderTopWidth==='0px'})()")=="true",
                "History empty state has a transparent action");
            await Snap("english-empty-history");
            await Eval("go('home')");
            await Eval("settings()");
            Assert(await Eval("$('.modalbody').scrollWidth<=$('.modalbody').clientWidth+1")=="true","settings fit the dialog");
            await Snap("english-settings");
            await Eval("closeModal(); state.update={version:'1.1.0',latest:'1.2.0',status:'available'};updateBadge()");
            Assert(await Eval("$('.controls [data-a=settings]').classList.contains('has-update')")=="true","gear indicates a new release");
            await Snap("update-gear");
            await Eval("settings()");
            Assert(await Eval("$('.updateBanner').innerText.includes('1.2.0')&&$('.updateBanner button').textContent.includes('Update')")=="true","English update banner");
            await Snap("update-en");
            await Eval("state.language='ru';applyLanguage();render();settings()");
            await Snap("update-ru");
            await Eval("state.update={version:'1.1.0',status:'current'};state.language='en';applyLanguage();render();updateBadge();settings()");
            Assert(await Eval("!$('.updateBanner')&&!$('.controls .has-update')")=="true","no badge or banner for a current version");
            await Eval("closeModal();details('fortnite')");
            await Snap("english-details");
            await Eval("share(false)");
            for(int i=0;i<40 && await Eval("!!$('#preview canvas')")!="true";i++)await Task.Delay(100);
            Assert(await Eval("$('#modalTitle').textContent==='Share stats' && $('#preview canvas').width===1200")=="true","English sharing panel and PNG");
            await Snap("english-share");
            await Eval("closeModal();settings();$('button[data-a=language][data-key=ru]').click()");
            for(int i=0;i<30 && await Eval("document.documentElement.lang==='ru'")!="true";i++)await Task.Delay(100);
            Assert(!Lang.English && await Eval("$('#modalTitle').textContent==='Настройки'")=="true","Russian restored without reload");
        }
        static int PeakContrast(string capture,int[] box) {
            int peak=0;
            using(var pixels=new Bitmap(Path.Combine(dir,capture+".png"))) {
                for(int y=box[1];y<box[3];y++)
                    for(int x=box[0];x<box[2];x++)
                        peak=Math.Max(peak,Math.Abs(pixels.GetPixel(x,y).G-pixels.GetPixel(x+1,y).G));
            }
            return peak;
        }
        static async Task CheckGlass() {
            string area=await Eval(@"(()=>{
              document.documentElement.classList.add('glass');
              const sampleGame={id:'s1938090',name:'Call of Duty',extra:5015460};
              const sampleHistory=[1493,42,182].map((n,i)=>{
                const start=startOfPeriod(1)+3600*(i+1);
                return {id:sampleGame.id,start,end:start+n,source:'steam'}
              });
              state={...state,language:'ru',games:[sampleGame],sessions:sampleHistory,active:[],installed:[]};
              applyLanguage();period=1;launcher='';go('history');$('[data-a=period]').click();
              const b=$('.popup').getBoundingClientRect(),r=$('.row .tail').getBoundingClientRect();
              return [r.left,r.top,b.right-8,r.bottom].map(v=>Math.round(v*devicePixelRatio))
            })()");
            await Snap("glass-history");
            // A computed blur alone is insufficient on a transparent WebView. Check
            // the actual contour contrast where the first timestamp sits behind the menu.
            var box=Store.Json.Deserialize<int[]>(area);
            int peak=PeakContrast("glass-history",box);
            Assert(box[2]>box[0]+15 && box[3]>box[1] && peak<15,"no sharp timestamp under glass (peak contrast "+peak+")");
            string regions=await Eval(@"(()=>{
              period=0;go('home');details('s1938090');
              return ['.brand','#total','#tracking'].map(s=>{
                const r=$(s).getBoundingClientRect(),edge=$('#modal').getBoundingClientRect().left;
                return [r.left,r.top,Math.min(edge-8,r.right),r.bottom].map(v=>Math.round(v*devicePixelRatio))
              })
            })()");
            await Snap("glass-details");
            foreach(var region in Store.Json.Deserialize<int[][]>(regions)){
                int contrast=PeakContrast("glass-details",region);
                Assert(region[2]>region[0]+15 && contrast<18,"blurred dashboard behind details (peak contrast "+contrast+")");
            }
            Assert(await Eval(@"closeModal();$('[data-a=period]').click();
              ['header','main','footer'].every(s=>getComputedStyle($(s)).filter==='none')")=="true","closing the dialog restores sharp text");
            Assert(await Eval(@"(()=>{const popup=$('.popup'),root=document.documentElement;
              const blur=getComputedStyle(popup).backdropFilter.includes('blur(');
              root.classList.remove('glass');
              return blur && getComputedStyle(popup).backdropFilter==='none'
            })()")=="true","period menu respects disabled Windows transparency");
        }
        static async Task CheckToday() {
            var core=tray.window.view.CoreWebView2;
            var games=Catalog.All.Values.Take(10).Select((e,i)=>new Game{id=e.id,name=e.name,extra=5000000/(i+1)}).ToArray();
            var sessions=new List<Session>();
            var noon=new DateTimeOffset(DateTime.Today.AddHours(13)).ToUnixTimeSeconds();
            await Eval("window.Date=class extends Date {constructor(...a){super(...(a.length?a:["+noon+"000]))}static now(){return "+noon+"000}}");
            Func<Task> push=async delegate {
                core.PostWebMessageAsJson(Store.Json.Serialize(new {type="state",profile=123,games,sessions,active=new Session[0],
                    rules=new Rule[0],installed=new object[0],steam=true,motion=true,language="ru"}));
                await Task.Delay(150);
            };
            await push();
            Assert(await Eval("period===0&&current.games.length===10")=="true","starts with lifetime totals");
            for(int i=0;i<games.Length;i++){
                if(i==1){
                    long endYesterday=new DateTimeOffset(DateTime.Today.AddDays(-1).AddHours(13)).ToUnixTimeSeconds();
                    sessions.Add(new Session{id=games[i].id,start=endYesterday-5239,end=endYesterday-400,source="bnet"});
                    sessions.Add(new Session{id=games[i].id,start=endYesterday-332,end=endYesterday,source="bnet"});
                    continue;
                }
                long end=noon;
                sessions.Add(new Session{id=games[i].id,start=end-(i==0?9000:40500),end=end,source=i%2==0?"steam":"xbox"});
            }
            await push();
            Assert(await Eval("period===1&&!$('.card .recent')")=="true","first activity switches an open window to Today");
            await Eval("$('[data-a=setPeriod][data-p=\"0\"]').click()");
            await push();
            Assert(await Eval("period===0&&$('.card .recent').textContent==='Сегодня 2 часа 30 минут'&&$('.card .digits').textContent.includes('ч')")=="true","today caption above unchanged lifetime digits");
            Assert(await Eval("$('.card[data-index=\"1\"] .recent').textContent==='Вчера 1 ч 26 мин'")=="true","yesterday totals both sessions above lifetime digits");
            await Snap("recent-all");
            await Eval("$('[data-a=period]').click()");
            foreach(var selector in new[]{".popup [data-p='1']",".stores [data-key=steam]",".popup .chosen"}){
                string point=await Eval("(()=>{const b=document.querySelector("+Store.Json.Serialize(selector)+").getBoundingClientRect();return {type:'mouseMoved',x:b.x+10,y:b.y+b.height/2}})()");
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",point);
                await Task.Delay(200);
                Assert(await Eval("(()=>{const el=document.querySelector("+Store.Json.Serialize(selector)+");return el.matches(':hover')&&getComputedStyle(el).backgroundColor!=='rgba(0, 0, 0, 0)'&&$$('.popup button:hover').length===1})()")=="true","filter row highlight "+selector);
                if(selector.StartsWith(".stores"))await Snap("hover-launcher");
            }
            await Eval("$('.popup').hidden=true");
            using(var g=tray.window.CreateGraphics()) {
                foreach(int width in new[]{770,860,911,1024,1160,1470}) {
                    tray.window.Width=(int)Math.Ceiling(width*g.DpiX/96f);
                    await Task.Delay(150);
                    if(width==911)await Snap("recent-small");
                    string errors=await Eval(@"$$('.card[data-drawn]').filter(c=>{
                        const logo=c.querySelector('.logo').getBoundingClientRect(),r=c.querySelector('.recent').getBoundingClientRect(),
                              d=c.querySelector('.digits').getBoundingClientRect(),b=c.getBoundingClientRect();
                        return r.right>b.right-8||r.top<logo.bottom||r.bottom>d.top||d.bottom>b.bottom
                    }).map(c=>c.dataset.index)");
                    Assert(errors=="[]","recent play fits "+width+" "+errors);
                }
            }
        }
        static async Task Hover(string selector) {
            string point=await Eval("(()=>{const b=document.querySelector("+Store.Json.Serialize(selector)+").getBoundingClientRect();return {type:'mouseMoved',x:b.x+b.width/2,y:b.y+b.height/2}})()");
            await tray.window.view.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",point);
            await Task.Delay(250);
        }
        static async Task CheckTimers() {
            long noon=new DateTimeOffset(DateTime.Today.AddHours(12)).ToUnixTimeSeconds();
            await Eval("window.qaNow="+noon+"000;window.Date=class extends Date {constructor(...a){super(...(a.length?a:[qaNow]))}static now(){return qaNow}}");
            var games=new[]{new Game{id="s730",name="Counter-Strike 2"},new Game{id="fortnite",name="Fortnite"}};
            var session=new Session{id="fortnite",start=noon-5048,end=noon,source="epic"};
            var sessions=new[]{new Session{id="s730",start=noon-22000,end=noon-10600,source="steam"},
                new Session{id="fortnite",start=noon-9600,end=noon-6000,source="epic"},session};
            Action<bool> push=playing=>tray.window.view.CoreWebView2.PostWebMessageAsJson(Store.Json.Serialize(new {
                type="state",profile=123,games,sessions,active=playing?new[]{session}:new Session[0],
                rules=new Rule[0],installed=new object[0],steam=true,motion=true,language="ru",widget=true,widgetCorner="tr"}));
            push(false);
            await Task.Delay(450);
            Assert(await Eval("$('.big').dataset.id==='s730'")=="true","initial leader");
            push(true);
            await Snap("session-card");
            Assert(await Eval(@"$('.big').dataset.id==='fortnite'&&$('.big .live').textContent==='1:24:08'&&
                !$('.big .percent')&&$('.big .digits').textContent==='2ч 24мин'&&$$('.live').length===1")=="true",
                "pin and separate session time from today's total");
            await Eval("window.qaNow+=1000");
            await Task.Delay(1130);
            Assert(await Eval("$('.live').textContent==='1:24:09'")=="true","card clock advances");
            await Hover(".big .live");
            await Eval("window.lastLight=getComputedStyle($('.big .glow')).transform");
            await Hover("#total");
            Assert(await Eval(@"lastLight!=='none' && !$('.big:hover') &&
                getComputedStyle($('.big .glow')).transform===lastLight &&
                Number(getComputedStyle($('.big .glow')).opacity)<0.1")=="true","hover fades at the last pointer position");
            await Eval("settings()");
            await Snap("session-settings");
            await Eval("closeModal()");
            push(false);
            await Task.Delay(490);
            Assert(await Eval("$('.big').dataset.id==='s730'&&!$('.live')&&!!$('.card[data-id=fortnite] .percent')")=="true",
                "restore ranking and percentage after the game exits");
        }
        static async Task CheckDayViews() {
            await Eval(@"window.timelineGames=[...catalog.values()].slice(0,4).map((g,i)=>({...g,extra:604000/(i+1),last:0}));
              window.timelineSessions=[];
              for(const [offset,i,h,m,t] of [[-5,0,9,0,240],[-5,2,11,45,1458],[-3,1,18,0,1802],[-2,2,23,48,1800],
                [-1,0,12,10,1614],[-1,0,16,5,17],[-1,1,18,35,3270],[-1,0,20,45,3540]]){
                  const start=localDay(now(),offset)+h*3600+m*60;
                  timelineSessions.push({id:timelineGames[i].id,start,end:start+t,source:i===0?'bnet':'steam'})
              }
              state={...state,games:timelineGames,active:[],sessions:timelineSessions,installed:[],language:'ru'};
              applyLanguage();period=0;launcher='';go('history')");
            await Snap("days-history");
            Assert(await Eval(@"$$('.dayHeader').length===4&&$$('.historyDay:first-child .activity i').length===24&&
              current.sessions.length===8&&$$('.row').length===9&&$('.dayTime').title===clock(9521)&&
              $('#content').textContent.includes('16:05:00 — 16:05:17')")=="true","overnight segments, hourly graph and exact short sessions");
            await Hover(".activity i[data-hour='20']");
            await Snap("days-hour");
            Assert(await Eval(@"$$('.row.hourMatch').length===1&&$('.row.hourMatch').textContent.includes('20:45')&&
              $('.activity i:hover').dataset.tip==='20:00–21:00 · 15 мин'")=="true","scrub an hour to highlight only its matching sessions");
            await Hover(".historyDay .row");
            Assert(await Eval(@"!$('.row.hourMatch')&&$$('.activity i.hourMatch').map(i=>i.dataset.hour).join(',')==='20,21'")=="true","hover a session to highlight both hours");
            await Hover("#total");
            Assert(await Eval("!$('.hourMatch')")=="true","clears the trace when the pointer leaves");
            await Eval("$('.dayHeader').click()");
            await Snap("days-overview");
            Assert(await Eval("tab==='home'&&period===5&&current.total===9521&&current.games.length===3")=="true","day header opens the matching bento");
            await Hover(".big .cap");
            await Snap("days-rim");
            Assert(await Eval(@"getComputedStyle($('.big .logo')).transform==='none'&&getComputedStyle($('.big .percent')).opacity==='1'&&
               getComputedStyle($('.big .up')).opacity==='1'&&$('#tabs .active').getAttribute('aria-current')==='page'")=="true","hover keeps the percentage and source logo sharp");
            await Eval("$('.card').click()");
            await Snap("days-details");
            Assert(await Eval("$('.details').textContent.includes('16:05:00 — 16:05:17')")=="true","details retain seconds for short sessions");
            Assert(await Eval("$('.details').textContent.split('Battle.net').length===2")=="true","show a shared launcher only once");
            await Eval("$('[data-a=gameHistory]').click()");
            await Snap("days-game");
            Assert(await Eval("tab==='history'&&current.total===5171&&current.sessions.length===3&&!!$('.dayHeader .activity')&&!$('.dayTime')")=="true","exact game history shows the graph without duplicating the daily total");
            Assert(await Eval("!$('.back')&&!$('[data-a=back]')")=="true","no extra navigation button beside the total");
            await Eval("document.dispatchEvent(new MouseEvent('mouseup',{button:3}));document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}));$('main').scrollTop=9999;window.savedTop=$('main').scrollTop;$$('.dayHeader').at(-1).click()");
            Assert(await Eval("period===6&&current.total===1698&&scope()===date(localDay(now(),-5))")=="true","an older date has both bounds and a dated share label");
            await Eval("document.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowLeft',altKey:true}))");
            Assert(await Eval("tab==='history'&&Math.abs($('main').scrollTop-savedTop)<2")=="true","return to original history scroll position");
            tray.window.Size=tray.window.MinimumSize;
            await Task.Delay(200);
            await Eval("state.language='en';applyLanguage();go('history');$('[data-a=period]').click()");
            await Snap("days-compact");
            Assert(await Eval(@"$('.popup').getBoundingClientRect().left>0 && $$('.dayHeader').every(b=>b.scrollWidth<=b.clientWidth+1)")=="true","compact English history and menu fit");
            await Eval("$('[data-a=setLauncher][data-key=steam]').click();$$('.dayHeader').at(-1).click();$('.card[data-drawn]').click();$('[data-a=gameHistory]').click()");
            await Snap("days-compact-filter");
            Console.WriteLine("Compact filter "+await Eval("[launcher,exactGame,timelineGames[2].id,tab,period,current.total,$('#heading').scrollWidth,$('#heading').clientWidth]"));
            Assert(await Eval(@"launcher==='steam'&&exactGame===timelineGames[2].id&&tab==='history'&&period===calendarPeriod&&
              current.total===1458&&$('#heading').scrollWidth<=$('#heading').clientWidth+1")=="true","exact game, date and source fit at minimum width");
            await Hover(".activity i[data-hour='11']");
            await Snap("days-compact-hour");
            Assert(await Eval("$('.activity i:hover').dataset.tip==='11:00–12:00 · 15 min'&&!!$('.row.hourMatch')")=="true","compact English chart reads the partial hour");
            await Eval("$('.dayHeader').click()");
            Assert(await Eval("$$('.card').length===1&&!$('.percent')")=="true","no redundant 100 percent on a lone card");
        }
        static async void RunUI(string[] args) {
            try {
                for(int i=0;i<60;i++) {
                    if(tray.window.view!=null && tray.window.view.CoreWebView2!=null && await Eval("!!document.querySelector('.card[data-id],.empty')")=="true")break;
                    await Task.Delay(150);
                }
                Console.WriteLine(await Eval("[window.innerWidth,window.innerHeight,typeof state,typeof catalog]"));
                if(args.Contains("timers")){await CheckTimers();return;}
                if(args.Contains("library")){await CheckLibrary();return;}
                if(args.Contains("days")){await CheckDayViews();return;}
                if(args.Contains("glass")){await CheckGlass();return;}
                if(args.Contains("today")){await CheckToday();return;}
                if (args.Contains("language")) {
                    await CheckEnglish();
                    return;
                }
                if (args.Contains("compact")) {
                    await InspectSmallWindow();
                    return;
                }
                if(args.Contains("perf")) {
                    await Task.Delay(500);
                    Console.WriteLine("Eight uncached card backgrounds in ms: "+await Eval(@"(()=>{
                        const t=performance.now();
                        const sample=[...catalog.values()];
                        for(let i=0;i<8;i++)lightField(sample[i],i<2?650:315,i===0?550:265,i===0);
                        return Math.round(performance.now()-t)
                    })()"));
                    return;
                }
                for(int i=0;i<30&&await Eval("document.querySelector('.empty')!==null || (document.querySelector('.card .painting') && !document.querySelector('.card[data-drawn] .logo:empty') && !waitingForPaint.size)")!="true";i++)
                    await Task.Delay(60);
                await Snap("overview");
                Console.WriteLine("DWM acrylic: "+tray.window.glass);
                Assert(await Eval("!!document.querySelector('.card[data-id],.empty')")=="true","dashboard");
                Assert(tray.window.view.Bounds==tray.window.ClientRectangle,"dashboard covers the frame");
                Assert(await Eval("document.querySelector('.brand img').naturalWidth===50")=="true","compact P loaded");
                Assert(await Eval("document.documentElement.style.getPropertyValue('--bg').startsWith('#') && document.documentElement.classList.contains('glass')==="+(tray.window.glass?"true":"false"))=="true","system tint and backdrop");
                Assert(await Eval("(()=>{const b=document.querySelector('[data-a=settings]'),s=b.querySelector('svg'),r=s.getBBox();return b.offsetWidth===b.offsetHeight && s.clientWidth===20 && s.clientHeight===20 && Math.abs(r.width-r.height)<0.01})()")=="true","square settings button and gear");
                Assert(await Eval("[[1,1],[innerWidth/2,1],[innerWidth-1,1],[1,200],[innerWidth-1,200],[1,innerHeight-1],[innerWidth/2,innerHeight-1],[innerWidth-1,innerHeight-1]].map(([x,y])=>document.elementFromPoint(x,y).dataset.edge).join()==='13,12,14,10,11,16,15,17'")=="true","eight resize handles");
                foreach (string face in new [] {"Doto","JetBrainsMono"}) {
                    string equal=await Eval("(()=>{const c=document.createElement('canvas').getContext('2d');c.font='700 36px "+face+"';return document.fonts.check(c.font,'0123456789')&&new Set([...'0123456789'].map(d=>c.measureText(d).width)).size===1})()");
                    Assert(equal=="true",face+" tabular digits");
                }
                if (tray.data.games.Count>0) {
                    if(args.Contains("loading")) {
                        await CheckViewport("opening");
                        await Eval("window.savedLoader=loadLogo;window.delayArt=new Promise(resolve=>window.resumeArt=resolve);loadLogo=async id=>{await delayArt;return savedLoader(id)};go('home')");
                        await Snap("loading");
                        Assert(await Eval("!!document.querySelector('.card[data-drawn] .logo:empty') && !!document.querySelector('.card .duration')")=="true","placeholder and time visible while artwork is pending");
                        await Eval("resumeArt();loadLogo=savedLoader");
                        for(int i=0;i<30&&await Eval("!!document.querySelector('.card[data-drawn] .logo:empty')")=="true";i++)await Task.Delay(100);
                        Assert(await Eval("!document.querySelector('.card[data-drawn] .logo:empty')")=="true","placeholder replaced");
                        bool limited=await Eval("current.games.length>10")=="true";
                        if(limited) {
                            Assert(await Eval("document.querySelectorAll('.card').length===10 && !document.querySelector('#moreGames').childElementCount")=="true","starts with just ten slots");
                            await Eval("document.querySelector('.moreGames').scrollIntoView({block:'end'})");
                            await Snap("top-ten");
                            await Eval("document.querySelector('.moreGames').click()");
                            await Task.Delay(660);
                            Assert(await Eval("document.querySelectorAll('.card').length===current.games.length && document.querySelector('#moreGames .card').dataset.id===current.games[10].id")=="true","expand from game eleven");
                            await CheckViewport("expanded");
                        }
                        await Eval("document.querySelector('main').scrollTop=1e6");
                        await Task.Delay(500);
                        await CheckViewport("bottom");
                        Assert(await Eval("!!document.querySelector('.card:last-child .painting') && !document.querySelector('.card:last-child .logo:empty')")=="true","last row after fast scrolling");
                        await Eval("document.querySelector('main').scrollTop=0");
                        await Task.Delay(350);
                        await CheckViewport("back at top");
                        Assert(await Eval("!!document.querySelector('.card:first-child .painting') && !document.querySelector('.card:first-child .logo:empty')")=="true","first row after scrolling back");
                        if(limited) {
                            await Eval("document.querySelector('.moreGames').click()");
                            Assert(await Eval("document.querySelectorAll('.card').length===10 && document.querySelector('.moreGames').getAttribute('aria-expanded')==='false'")=="true","collapse extra games");
                            await Eval("document.querySelector('main').scrollTop=0");
                        }
                    }
                    await Eval("document.querySelector('[data-a=share]').click()");
                    await Task.Delay(700);await Snap("share");
                    Assert(await Eval("!!document.querySelector('#preview canvas')")=="true","poster");
                    await Eval("document.querySelector('[data-a=copy]').click()");
                    for(int i=0;i<20&&CopiedSize.IsEmpty;i++)await Task.Delay(150);
                    Assert(CopiedSize.Width==1200&&CopiedSize.Height>0,"PNG delivery to native clipboard adapter");
                    var png=await Eval("document.querySelector('#preview canvas').toDataURL().split(',')[1]");
                    File.WriteAllBytes(Path.Combine(dir,"poster.png"),Convert.FromBase64String(png.Trim('"')));
                    await Eval("closeModal();document.querySelector('#toast').classList.remove('show');document.querySelector('.card').click()");
                    await Snap("details");
                    Assert(await Eval("(()=>{const root=document.documentElement,d=document.querySelector('dialog.details[open]');if(!d)return false;const wasGlass=root.classList.contains('glass');try{root.classList.add('glass');const blur=getComputedStyle(d).backdropFilter.includes('blur(');root.classList.remove('glass');return blur && getComputedStyle(d).backdropFilter==='none'}finally{root.classList.toggle('glass',wasGlass)}})()")=="true","game details honor the window transparency setting");
                    await Eval("closeModal()");
                    if(args.Contains("stores")) {
                        await Eval("period=0;go('home');document.querySelector('[data-a=period]').click()");
                        await Snap("launchers");
                        Console.WriteLine("Library totals: "+await Eval("[current.games.length,current.total,current.totals]"));
                        if(await Eval("!!current.totals.epic && !!current.totals.steam")=="true") {
                            await Eval("document.querySelector('[data-a=setLauncher][data-key=epic]').click()");
                            await Snap("epic");
                            Assert(await Eval("current.total===current.totals.epic && current.games.every(g=>g.parts.epic)")=="true","Epic filter");
                            await Eval("document.querySelector('[data-a=period]').click();document.querySelector('[data-a=setLauncher]').click()");
                            Assert(await Eval("current.total===Object.values(current.totals).reduce((a,b)=>a+b,0)")=="true","all platforms restored");
                        }
                        await Eval("window.beforeStores=state;state={...state,installed:[],active:[],sessions:[],steam:true,galaxy:true,games:[{id:'s1938090',name:'Call of Duty',extra:36000,imports:{'galaxy:steam':{extra:36000},'galaxy:bnet':{extra:18000}}}]};go('home');details('s1938090')");
                        await Snap("stores-qa");
                        Assert(await Eval("current.total===54000 && document.querySelectorAll('.breakdown .pair').length===2")=="true","mirrors deduplicated and independent clocks shown together");
                        await Eval("document.querySelector('.modalbuttons [data-a=addHours]').click()");
                        await Snap("hours-qa");
                        Assert(await Eval("document.querySelector('#hoursSource').value==='bnet' && document.querySelector('#hoursValue').value==='5'")=="true","manual entry opens with platform hours");
                        await Eval("closeModal();state=window.beforeStores;go('home')");
                    }
                }
                if (args.Contains("grid")) {
                    await Eval("period=0;go('home')");
                    if (tray.data.games.Count>0) {
                        var core=tray.window.view.CoreWebView2;
                        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","{\"type\":\"mouseMoved\",\"x\":178,\"y\":252}");
                        await Task.Delay(350);
                        await Snap("hover");
                        Assert(await Eval("document.querySelectorAll('.card:hover').length===1&&Array.from(document.querySelectorAll('.card .glow')).filter(g=>Number(getComputedStyle(g).opacity)>0.1).length===1")=="true","only hovered card lights up");
                        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","{\"type\":\"mouseMoved\",\"x\":10,\"y\":70}");
                    }
                    await Eval("window.snapshot=state;window.sample=Array.from(catalog.values()).slice(0,15).map((g,i)=>({...g,extra:Math.floor(6210345/(i+1)),last:100}));");
                    foreach (var size in new[]{1160,860,770,1470}) {
                        using (var context=tray.window.CreateGraphics())
                            tray.window.Width=(int)(size*context.DpiX/96f);
                        foreach(var count in new[]{1,2,3,4,5,6,9,13}) {
                            await Eval("state={...snapshot,steam:true,sessions:[],active:[],games:sample.slice(0,"+count+")};go('home')");
                            await Task.Delay(130);
                            var check=await Eval("document.querySelector('main').scrollWidth<=document.querySelector('main').clientWidth+1&&[...document.querySelectorAll('.card')].every(c=>{const t=c.querySelector('.duration'),l=c.querySelector('.logo');return !t || (t.getBoundingClientRect().right<=c.getBoundingClientRect().right && t.getBoundingClientRect().top+1>=l.getBoundingClientRect().bottom)})");
                            if (check!="true") throw new Exception("CHECK LAYOUT "+size+" "+count);
                            if ((size==1160&&count<=6)||(size==860&&count==9)||(size==770&&count==13)) await Snap("grid-"+size+"-"+count);
                        }
                    }
                    using(var context=tray.window.CreateGraphics())tray.window.Width=(int)(1160*context.DpiX/96f);
                    await Eval("state=window.snapshot;go('home')");
                }
                await Eval("go('catalog')");await Snap("catalog");
                await CheckLogos(args.Contains("logos"));
                await Eval("settings()");await Snap("settings");
                if (args.Contains("editor")) {
                    await Eval("document.querySelector('[data-a=addHours]').click();document.querySelector('#hoursGame').value='Playtick QA Test';document.querySelector('#hoursSource').value='xbox';document.querySelector('#hoursValue').value=2;document.querySelector('#minutesValue').value=7;document.querySelector('[data-a=saveHours]').click()");
                    await Task.Delay(350);
                    string qaId=Detector.Id("Playtick QA Test");
                    Assert(tray.data.games.ContainsKey(qaId) && tray.data.games[qaId].imports["manual:xbox"].extra==7620,"settings manual time saved");
                    await Eval("period=0;go('home');details('"+qaId+"');document.querySelector('.breakdown button').click();document.querySelector('#hoursValue').value=5;document.querySelector('[data-a=saveHours]').click()");
                    await Task.Delay(350);
                    Assert(await Eval("selected.seconds===18420 && selected.parts.xbox.seconds===18420")=="true","edit replaces, never adds");
                    await Eval("document.querySelector('.breakdown button').click();document.querySelector('[data-a=removeHours]').click()");
                    await Task.Delay(350);
                    Assert(await Eval("!current.games.some(g=>g.id==='"+qaId+"')")=="true","manual-only game removed from totals");
                    tray.data.games.Remove(qaId);
                    tray.Commit();
                    await Eval("document.querySelector('#toast').classList.remove('show')");
                }
                await Eval("closeModal();period=1;go('home')");await Snap("today");
                await Eval("period=0;go('home')");
                tray.window.Width=975;
                await Snap("small");
                if (args.Contains("scan")) {
                    string exe=Path.Combine(dir,"VALORANT-Win64-Shipping.exe");
                    using (var process=Process.Start(new ProcessStartInfo(exe) {UseShellExecute=false,CreateNoWindow=true})) {
                        await Task.Delay(3300);
                        Assert(tray.track.active.ContainsKey("valorant"),"automatic process detection");
                        Assert(tray.track.active["valorant"].source=="riot","platform recorded for detected game");
                        Func<bool> overlayVisible=()=>Application.OpenForms.OfType<Widget>().Any(w=>w.Visible);
                        Assert(!overlayVisible(),"headless game does not overlay Playtick");
                        tray.Toggle("widget");
                        Assert(!overlayVisible() && tray.track.active.ContainsKey("valorant"),"hiding widget keeps recording");
                        tray.Toggle("widget");
                        tray.Toggle("paused");
                        Assert(!overlayVisible() && !tray.track.active.ContainsKey("valorant"),"pause running game");
                        tray.Toggle("paused");
                        Assert(!overlayVisible() && tray.track.active.ContainsKey("valorant"),"resume headless game");
                        await Eval("go('history')");
                        await Snap("history");
                        await Task.Delay(3700);
                    }
                    await Task.Delay(2200);
                    Assert(!tray.track.active.ContainsKey("valorant"),"end of process");
                    Assert(tray.data.sessions.Any(s=>s.id=="valorant" && s.end>s.start),"finished session");
                }
                await Eval("document.querySelector('[data-a=close]').click()");
                for(int i=0;i<20&&tray.window!=null;i++)await Task.Delay(100);
                Assert(tray.window==null,"close dashboard to tray");
                tray.ShowWindow();
                tray.window.Opacity=0;
                for(int i=0;i<60;i++) {
                    if(tray.window.view!=null && tray.window.view.CoreWebView2!=null && await Eval("!!document.querySelector('.card[data-id],.empty')")=="true")break;
                    await Task.Delay(150);
                }
                Assert(await Eval("!!document.querySelector('.card[data-id],.empty')")=="true","reopen from tray");
                if (args.Contains("scan"))
                    Assert(await Eval("period===1 && current.games.some(g=>g.id==='valorant')")=="true","tray reopens on Today after playing");
            } catch (Exception e) {Console.Error.WriteLine(e); Environment.ExitCode=1;}
            finally {tray.Stop();}
        }
    }
}

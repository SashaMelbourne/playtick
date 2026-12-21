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
              [...catalog.keys()].forEach((id,index)=>loadLogo(id).then(img=>{
                if(!img){failedImages.push(id);return}
                const x=index%8*150,y=Math.floor(index/8)*90;
                const k=Math.min(120/img.width,55/img.height);
                paint.drawImage(img,x+75-img.width*k/2,y+32-img.height*k/2,img.width*k,img.height*k);
                paint.fillStyle='#ccc';paint.textAlign='center';paint.font='12px monospace';
                paint.fillText(id,x+75,y+80);
                // A successfully decoded image can still be a featureless white tile.
                const px=img.getContext('2d').getImageData(0,0,img.width,img.height).data;
                let white=0;
                for(let i=0;i<px.length;i+=4)
                  if(Math.min(px[i],px[i+1],px[i+2],px[i+3])>=248)white++;
                if(white>img.width*img.height*.9)failedImages.push(id);
              }).finally(()=>loadedImages++))");
            for(int i=0;i<80&&await Eval("loadedImages===catalog.size")!="true";i++)await Task.Delay(150);
            Console.WriteLine("Logo check: "+await Eval("[loadedImages,failedImages]"));
            if(saveSheet) {
                var png=await Eval("sheet.toDataURL().split(',')[1]");
                File.WriteAllBytes(Path.Combine(dir,"logo-sheet.png"),Convert.FromBase64String(png.Trim('"')));
                await Eval("document.querySelector('main').scrollTop=document.querySelector('main').scrollHeight");
                await Snap("catalog-end");
            }
            Assert(await Eval("loadedImages===catalog.size && !failedImages.length")=="true","all logos decoded and free of blank white tiles");
        }
        public static void Run(string[] args) {
            if (args.Contains("scan") && Process.GetProcessesByName("Playtick").Length>0)
                throw new InvalidOperationException("Exit Playtick from the tray before starting the dummy game.");
            if (args.Contains("preview")) Program.Home=Path.Combine(dir,"preview");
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
            tray=new Tray(true,null);
            Console.WriteLine("Steam: "+tray.steam.connected+"; count: "+tray.data.games.Count+"; unresolved: "+tray.data.games.Values.Count(x=>x.name.StartsWith("Steam #")));
            Console.WriteLine("Found: "+tray.track.active.Count);
            if(args.Contains("unit")){tray.Stop();return;}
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
                menu.UpdateState(new Data{paused=true,widget=false,steam=false,epic=false,galaxy=false});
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
            await Eval("document.querySelector('.modalbody').scrollTop=1e6");
            await Snap("compact-sessions");
            Assert(await Eval("$('.modalbody').scrollTop>0 && $('.modalhead').getBoundingClientRect().top>0 && $('.modalbuttons').getBoundingClientRect().bottom<innerHeight")=="true","header and last actions stay reachable");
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
        static async void RunUI(string[] args) {
            try {
                for(int i=0;i<60;i++) {
                    if(tray.window.view!=null && tray.window.view.CoreWebView2!=null && await Eval("!!document.querySelector('.card[data-id],.empty')")=="true")break;
                    await Task.Delay(150);
                }
                Console.WriteLine(await Eval("[window.innerWidth,window.innerHeight,typeof state,typeof catalog]"));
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
                        var widget=Application.OpenForms.OfType<Widget>().FirstOrDefault();
                        Assert(widget!=null&&widget.Visible,"overlay visible");
                        using(var bmp=new Bitmap(widget.Width,widget.Height)) {
                            widget.DrawToBitmap(bmp,new Rectangle(Point.Empty,widget.Size));
                            bmp.Save(Path.Combine(dir,"widget.png"));
                        }
                        tray.Toggle("widget");
                        Assert(!widget.Visible && tray.track.active.ContainsKey("valorant"),"hiding widget keeps recording");
                        tray.Toggle("widget");
                        tray.Toggle("paused");
                        Assert(!widget.Visible && !tray.track.active.ContainsKey("valorant"),"pause running game");
                        tray.Toggle("paused");
                        Assert(widget.Visible && tray.track.active.ContainsKey("valorant"),"resume running game");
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

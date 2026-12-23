using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Win32;

[assembly: AssemblyTitle("Playtick")]
[assembly: AssemblyProduct("Playtick")]
[assembly: AssemblyVersion("1.2.2.0")]
namespace Playtick {
    static class Program {
        public static string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Playtick");
        public static Stream Asset(string name) {return typeof(Program).Assembly.GetManifestResourceStream(name);}
        public static byte[] Bytes(string name) {
            using (var stream=Asset(name))
            using (var ms=new MemoryStream()) {stream.CopyTo(ms);return ms.ToArray();}
        }
        static Assembly Load(object sender,ResolveEventArgs e) {
            var name=new AssemblyName(e.Name).Name;
            if (name=="Microsoft.Web.WebView2.Core")
                return Assembly.Load(Bytes(name));
            return null;
        }
        [STAThread] static void Main(string[] args) {
            AppDomain.CurrentDomain.AssemblyResolve += Load;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try {
#if TEST
                Home=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"testing");
                Check.Run(args);
#else
                if (args.Length>0 && args[0]=="--apply-update") {
                    UpdateInstaller.Apply(args);
                    return;
                }
                bool first;
                using (var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Playtick.Open.1",out first)) {
                    if (!first) {signal.Set();return;}
                    using (var app=new Tray(args.Contains("--tray"),signal)) {
                        UpdateInstaller.CleanupAfterRestart(args);
                        if (args.Contains("--update-failed")) app.updater.FailedRestart();
                        Application.Run(app);
                    }
                }
#endif
            } catch (Exception ex) {
#if TEST
                Console.Error.WriteLine(ex);
                Environment.ExitCode=1;
#else
                Environment.ExitCode=1;
                if (args.Contains("--cleanup-update")) return; // Let the waiting helper restore the prior build.
                MessageBox.Show(ex.Message,"Playtick",MessageBoxButtons.OK,MessageBoxIcon.Error);
#endif
            }
        }
        public static string IconPath(string id) {
            return Path.Combine(Home,"icons",id.Substring(0,Math.Min(120,id.Length))+".png");
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        static extern int SHDefExtractIcon(string file,int index,uint flags,out IntPtr large,IntPtr small,uint size);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        public static void CacheIcon(string id,string exe) {
            try {
                string path=IconPath(id);
                if (File.Exists(path) || !File.Exists(exe)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                IntPtr handle;
                SHDefExtractIcon(exe,0,0,out handle,IntPtr.Zero,256);
                try {
                    using (var icon=handle==IntPtr.Zero?Icon.ExtractAssociatedIcon(exe):Icon.FromHandle(handle))
                    using (var bmp=icon.ToBitmap()) bmp.Save(path,ImageFormat.Png);
                } finally { if (handle!=IntPtr.Zero) DestroyIcon(handle); }
            } catch (Exception) { /* Some games have no icon resource. */ }
        }
    }

    sealed class Tray : ApplicationContext {
        readonly NotifyIcon tray;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer {Interval=1000};
        readonly RegisteredWaitHandle openWait;
        public Steam steam;
        public Detector detector;
        public Tracker track;
        public Data data {get{return track.data;}}
        Store store;
        Widget widget;
        public Dashboard window;
        const int KeepWindowSeconds=300;
        Dashboard parked;
        long parkedAt;
        internal readonly TrayMenu menu;
        internal readonly Updater updater;
        internal bool Quitting {get{return quitting;}}
        internal bool CanUpdate() {
            if (quitting || locked || asleep || track.active.Count!=0) return false;
            try {return detector.Scan(data).Count==0;}
            catch {return false;}
        }
        internal void SaveBeforeUpdate() {
            Save();
            if (saveFailed) throw new IOException();
        }
        long nextSync,nextSave,nextScan,nextLibrary;
        bool locked, asleep, quitting;
        string shownId;
        long idleDay=-1;
        Dictionary<string,SteamTime> merged;
        public string epicStatus="missing", galaxyStatus="missing", xboxStatus="missing";
        long galaxyStamp,xboxStamp;
        List<Played> galaxyRows,mergedEpic,mergedGalaxy,xboxRows,mergedXbox;
        bool saveFailed;
        public string error {get{return saveFailed?Lang.T("Не удалось сохранить статистику на диск","Could not save your stats to disk"):"";}}
        public readonly Icon icon;
        readonly Icon monoWhite,monoBlack;
        void SetTheme(object sender,UserPreferenceChangedEventArgs args) {
            if (quitting) return;
            object light=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",0);
            tray.Icon=Convert.ToInt32(light)==1?monoBlack:monoWhite;
        }
        const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
        public bool Autostart {
            get { return Registry.GetValue(@"HKEY_CURRENT_USER\"+Run,"Playtick",null)!=null; }
            set {
                using (var k=Registry.CurrentUser.CreateSubKey(Run)) {
                    if (value) k.SetValue("Playtick","\""+Application.ExecutablePath+"\" --tray");
                    else k.DeleteValue("Playtick",false);
                }
            }
        }
        public Tray(bool hidden,EventWaitHandle signal) {
            updater=new Updater(this);
            Lang.Load();
            steam=new Steam(Steam.GetRoot());
            detector=new Detector(steam);
            nextLibrary=Tracker.Now+120;
            Profile();
            icon=new Icon(Program.Asset("icon"),32,32);
            int pixels=SystemInformation.SmallIconSize.Width;
            monoWhite=new Icon(Program.Asset("tray"),pixels,pixels);
            monoBlack=new Icon(Program.Asset("tray-dark"),pixels,pixels);
            tray=new NotifyIcon {Text="Playtick"};
            SetTheme(null,null);
#if !TEST
            // Automated WebView checks must not add a second, identical tray icon.
            tray.Visible=true;
#endif
            SystemEvents.UserPreferenceChanged+=SetTheme;
            menu=new TrayMenu(this);
            tray.ContextMenuStrip=menu;
            tray.MouseClick+=(s,e)=>{if (e.Button==MouseButtons.Left) ShowWindow();};
            widget=new Widget();
            if (signal!=null) {
                // A second launch should open the window without waiting for the tracking timer.
                openWait=ThreadPool.RegisterWaitForSingleObject(signal,(state,timedOut)=>{
                    try {widget.BeginInvoke(new Action(delegate {if (!quitting) ShowWindow();}));}
                    catch (InvalidOperationException) { /* Already shutting down. */ }
                },null,Timeout.Infinite,false);
            }
            SystemEvents.SessionSwitch+=SessionSwitch;
            SystemEvents.PowerModeChanged+=Power;
            SystemEvents.SessionEnding+=Ending;
            timer.Tick+=(s,e)=>{Pulse();updater.Tick(Tracker.Now);};
            Sync(false);
#if TEST
            // Fixture-driven views must not start a second recorder over a real game.
            if (Check.StaticPreview) return;
#endif
            Pulse();
            Push();
            if (!hidden) ShowWindow();
            timer.Start();
        }
        void Profile() {
            store=new Store(Path.Combine(Program.Home,"profiles",steam.profile));
            track=new Tracker(store.ReadProfile());
        }
        void SessionSwitch(object s,SessionSwitchEventArgs e) {
            if (e.Reason==SessionSwitchReason.SessionLock || e.Reason==SessionSwitchReason.SessionUnlock) {
                locked=e.Reason==SessionSwitchReason.SessionLock;
                nextScan=0; Pulse();
            }
        }
        void Power(object s,PowerModeChangedEventArgs e) {
            if (e.Mode==PowerModes.Suspend || e.Mode==PowerModes.Resume) {
                asleep=e.Mode==PowerModes.Suspend;
                nextScan=0; Pulse();
            }
        }
        void Ending(object s,SessionEndingEventArgs e) {Finish();}
        void Save() {
            try {store.Write(data); saveFailed=false;} catch (Exception) {saveFailed=true;}
            nextSave=Tracker.Now+15;
        }
        void Finish() {track.Tick(Tracker.Now,new Dictionary<string,string>());Save();}
        public void Commit() {mergedEpic=mergedGalaxy=mergedXbox=null;Save();Push();}
        public void Stop() {
            if (quitting) return;
            quitting=true;
            if (openWait!=null) openWait.Unregister(null);
            timer.Stop();
            Finish();
            tray.Visible=false;
            SystemEvents.SessionSwitch-=SessionSwitch;
            SystemEvents.PowerModeChanged-=Power;
            SystemEvents.SessionEnding-=Ending;
            SystemEvents.UserPreferenceChanged-=SetTheme;
            if (window!=null) window.Close();
            ReleaseParked();
            tray.Dispose(); menu.Dispose(); widget.Dispose(); timer.Dispose(); icon.Dispose();
            monoWhite.Dispose(); monoBlack.Dispose();
            ExitThread();
        }
        internal bool Park(Dashboard source) {
            if (quitting || source!=window) return false;
            parked=source;
            window=null;
            parkedAt=Tracker.Now;
            return true;
        }
        internal void ExpireParked(long now) {
            if (parked!=null && (locked || asleep || now<parkedAt || now-parkedAt>=KeepWindowSeconds)) ReleaseParked();
        }
        void ReleaseParked() {
            var old=parked;
            parked=null;
            if (old!=null) old.Dispose();
        }
        public void ShowWindow() {
            ExpireParked(Tracker.Now);
            if (parked!=null) {
                var previous=parked;
                parked=null;
                window=previous;
                if (!previous.Wake()) {
                    window=null;
                    previous.Dispose();
                }
            }
            if (window==null || window.IsDisposed) {
                window=new Dashboard(this);
                window.FormClosed+=(s,e)=>{if (window==s) window=null;};
            }
            if (window.WindowState==FormWindowState.Minimized) window.WindowState=FormWindowState.Normal;
#if TEST
            if (Check.StaticPreview) {
                window.ShowInTaskbar=false;
                window.Opacity=0;
                window.Show();
                return;
            }
#endif
            window.Show(); window.Activate();
        }
        public void Push() {
            idleDay=-1;
            if (window!=null) window.Push();
            if (parked!=null) parked.NeedsRefresh=true;
            menu.UpdateState(data);
        }
        internal static string IdleTitle(Data profile,long midnight,long now) {
            if (profile.paused) return "Playtick · "+Lang.T("На паузе","Paused");
            long total=0;
            var games=new HashSet<string>();
            foreach(var s in profile.sessions) {
                long seconds=Math.Min(s.end,now)-Math.Max(s.start,midnight);
                if(seconds<=0) continue;
                total+=seconds;
                games.Add(s.id);
            }
            if(total==0)return "Playtick";
            var hours=total/3600;
            var minutes=total/60%60;
            var duration=hours>0?hours+Lang.T(" ч"," h"):"";
            if (minutes>0) duration+=(hours>0?" ":"")+minutes+Lang.T(" мин"," min");
            if(total<60)duration=total+Lang.T(" с"," s");
            int n=games.Count;
            string noun=n%100>=11 && n%100<=14?"игр":n%10==1?"игра":n%10>=2 && n%10<=4?"игры":"игр";
            return "Playtick · "+Lang.T("Сегодня ","Today ")+duration+" · "+n+" "+Lang.T(noun,n==1?"game":"games");
        }
        void Pulse() {
            if (quitting) return;
            long now=Tracker.Now;
            ExpireParked(now);
            bool scanDue=now>=nextScan || now+3<nextScan;
            string account=scanDue?steam.ActiveProfile():null;
            if (now>=nextSync || now+90<nextSync || (account!=null && account!=steam.profile)) Sync(false);
            bool enabled=!data.paused && !locked && !asleep;
            if (now>=nextScan || now+3<nextScan) {
                nextScan=now+2;
                if ((now>=nextLibrary || now+150<nextLibrary) && enabled) {detector.Refresh();nextLibrary=now+120;}
                Dictionary<string,string> found;
                try {found=enabled?detector.Scan(data):new Dictionary<string,string>();}
                catch (InvalidOperationException) {return;} // Transient process enumeration failure.
                catch (System.ComponentModel.Win32Exception) {return;}
                int old=track.active.Count;
                if (track.Tick(now,found,detector.sources)) {
                    if (old>0) {
                        // Active sessions were skipped on import. Reconcile all
                        // clocks on exit even if the launcher files are unchanged.
                        merged=null;
                        mergedEpic=mergedGalaxy=mergedXbox=null;
                        nextSync=Math.Min(nextSync,now+6);
                    }
                    foreach (var id in found.Keys) {
                        string exe;
                        if (!Catalog.All.ContainsKey(id) && detector.images.TryGetValue(id,out exe)) Program.CacheIcon(id,exe);
                    }
                    Save(); Push();
                }
            }
            if ((track.active.Count>0 || error!="") && now>=nextSave) {
                var previous=error;
                Save();
                if (previous!=error) Push();
            }
            if (track.active.Count==0) {
                if (widget.Visible) widget.Hide();
                // While idle, the daily summary changes only after a push or local midnight.
                long midnight=new DateTimeOffset(DateTime.Today).ToUnixTimeSeconds();
                if(midnight!=idleDay || shownId!=null) {
                    tray.Text=IdleTitle(data,midnight,now);
                    idleDay=midnight;
                }
                shownId=null;
            } else {
                if (detector.focused!=null && track.active.ContainsKey(detector.focused)) shownId=detector.focused;
                if (shownId==null || !track.active.ContainsKey(shownId)) shownId=track.active.Keys.First();
                long elapsed=Math.Max(0,now-track.active[shownId].start);
                if (data.widget && detector.focused==shownId) widget.UpdateTime(elapsed,detector.gameWindow,data.widgetCorner);
                else widget.Hide();
                string title=Widget.Format(elapsed)+" · "+data.games[shownId].name;
                tray.Text=title.Substring(0,Math.Min(63,title.Length));
            }
        }
        public void Sync(bool manual) {
            nextSync=Tracker.Now+60;
            bool wasConnected=steam.connected,changed=false;
            string oldEpic=epicStatus,oldGalaxy=galaxyStatus,oldXbox=xboxStatus;
            try {
                // Session files and manual EXE rules belong to the current account
                // even when that account has disabled the import of Steam totals.
                var current=steam.CurrentProfile();
                if (current!="local" && current!=steam.profile) {
                    var other=new Steam(steam.root,current);
                    var profile=new Store(Path.Combine(Program.Home,"profiles",current));
                    var newData=profile.ReadProfile(true);
                    var newDetector=new Detector(other);
                    Finish();
                    ReleaseParked();
                    steam=other;
                    detector=newDetector;
                    store=profile;
                    track=new Tracker(newData);
                    xboxRows=mergedXbox=null;
                    xboxStatus="missing";
                    nextScan=0;nextLibrary=Tracker.Now+120;merged=null;galaxyRows=mergedEpic=mergedGalaxy=null;changed=true;
                }
                var rows=data.steam?steam.Read(manual):null;
                if (rows!=null && (manual || rows!=merged)) {
                    track.Merge(rows);
                    merged=rows;changed=true;
                }
            } catch (Exception) {steam.connected=false;}
            if (data.epic) try {
                string before=data.epicAccount;
                var games=detector.epic.Read(data,manual);
                epicStatus=games==null?"missing":"ok";
                if (games!=null && (manual || changed || games!=mergedEpic || data.epicAccount!=before)) {
                    changed|=track.Merge(games) || data.epicAccount!=before;
                    mergedEpic=games;
                }
            } catch (Exception) {epicStatus="error";}
            if (data.galaxy) try {
                long stamp=LauncherDb.Stamp(Galaxy.FileName);
                if (manual || galaxyRows==null || stamp!=galaxyStamp) {
                    galaxyRows=Galaxy.Read(Galaxy.FileName);
                    galaxyStamp=stamp;
                }
                galaxyStatus=galaxyRows==null?"missing":"ok";
                if (galaxyRows!=null && (manual || changed || galaxyRows!=mergedGalaxy)) {
                    if (track.Merge(galaxyRows)) {
                        // A late Galaxy title can change cross-store matching.
                        mergedEpic=null;
                        changed=true;
                    }
                    mergedGalaxy=galaxyRows;
                }
            } catch (Exception) {galaxyStatus="error";}
            if (data.xbox) try {
                long stamp=LauncherDb.Stamp(Xbox.FileName);
                if (manual || xboxRows==null || stamp!=xboxStamp) {
                    string before=data.xboxAccount;
                    xboxRows=Xbox.Read(Xbox.FileName,data,out xboxStatus);
                    xboxStamp=stamp;
                    changed|=before!=data.xboxAccount;
                }
                if (xboxRows!=null && xboxRows.Count>0 && (manual || changed || xboxRows!=mergedXbox)) {
                    changed|=track.Merge(xboxRows);
                    mergedXbox=xboxRows;
                }
            } catch (Exception) {xboxRows=null;xboxStatus="error";}
            bool available=(data.steam && steam.connected) || (data.epic && epicStatus=="ok") || (data.galaxy && galaxyStatus=="ok")
                || (data.xbox && xboxStatus=="ok");
            if (changed || (manual && available)) {
                if (available) data.sync=Tracker.Now;
                Save();
            }
            if (manual || changed || wasConnected!=steam.connected || oldEpic!=epicStatus || oldGalaxy!=galaxyStatus || oldXbox!=xboxStatus) Push();
            if (manual && window!=null) window.Notify(available?Lang.T("Статистика обновлена","Stats updated"):Lang.T("Не найдена локальная статистика. Откройте лаунчер.","No local stats found. Open your launcher."));
        }
        public void Toggle(string key) {
            switch(key) {
                case "paused":data.paused=!data.paused;break;
                case "widget":data.widget=!data.widget;break;
                case "motion":data.motion=!data.motion;break;
                case "steam":data.steam=!data.steam; if(data.steam) Sync(true); break;
                case "epic":data.epic=!data.epic; if(data.epic) Sync(true); break;
                case "galaxy":data.galaxy=!data.galaxy; if(data.galaxy) Sync(true); break;
                case "xbox":data.xbox=!data.xbox; if(data.xbox) Sync(true); break;
                case "autostart":Autostart=!Autostart;break;
                default:return;
            }
            nextScan=0;Pulse();Save();Push();
        }
        public void ChangeRule(string id,string path,string name) {
            data.rules.RemoveAll(r=>r.id==id || String.Equals(r.path,path,StringComparison.OrdinalIgnoreCase));
            if (path!=null) {
                data.rules.Add(new Rule {id=id,path=path,name=name});
                Program.CacheIcon(id,path);
            }
            detector.Refresh();nextScan=0;
            Pulse();Save();Push();
        }
    }
}

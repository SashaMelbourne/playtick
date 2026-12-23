using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Playtick {
    class Detector {
        readonly Steam steam;
        public Detector(Steam steam) {this.steam=steam; Refresh();}
        internal Dictionary<string,string> paths;
        internal Dictionary<string,string> names = new Dictionary<string,string>();
        readonly Dictionary<string,string> folders=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string,string> sources=new Dictionary<string,string>();
        public readonly EpicLibrary epic=new EpicLibrary(EpicLibrary.Root);
        public IEnumerable<object> Installed(Data data) {
            var keys=new GameKeys(data);
            return paths.Where(p=>folders.ContainsKey(p.Key)).Select(p=>new {
                id=keys.Resolve(names[p.Value],folders[p.Key]=="steam"?p.Value:null),source=folders[p.Key]
            }).Distinct();
        }
        Dictionary<int,Proc> known = new Dictionary<int,Proc>();
        public string focused;
        public Dictionary<string,string> images=new Dictionary<string,string>();
        public IntPtr gameWindow;
        class Proc {
            public string exe, path, id, label, source;
        }

        static readonly Regex Helper = new Regex(@"launcher|unins|installer$|^CODSecureAttestationWizard$|crash[-_ ]?(report|handler|pad|client|dump|sender|upload)|helper|anti.?cheat|redist|overlay|bootstrap|service|updater|setup|webview|cefprocess|reporter|^start_protected_game|^unityhub|^steamwebhelper|battleye|^eac_|^vc_",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public void Refresh() {
            names.Clear();
            folders.Clear();
            try {paths=steam.Installations(names);}
            catch (Exception) {paths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);}
            foreach (var path in paths.Keys) folders[path]="steam";
            try {
                epic.Installations((path,name,exe)=>{
                    string id=AddFolder(path,name,"epic");
                    if (id!=null && !Catalog.All.ContainsKey(id)) Program.CacheIcon(id,exe);
                });
            } catch (Exception) {}
            try {
                string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    @"Epic\EpicGamesLauncher\Data\Manifests");
                if (Directory.Exists(dir)) foreach (var path in Directory.GetFiles(dir,"*.item")) {
                    try {
                        var obj=Store.Json.Deserialize<Dictionary<string,object>>(Steam.ReadShared(path));
                        if (!obj.ContainsKey("LaunchExecutable") || String.IsNullOrEmpty(Convert.ToString(obj["LaunchExecutable"]))) continue;
                        var name=Convert.ToString(obj["DisplayName"]);
                        if (name.StartsWith("Unreal Engine")) continue;
                        AddFolder(Convert.ToString(obj["InstallLocation"]),name,"epic");
                    } catch (Exception) {}
                }
                using (var gog=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games")) {
                    if (gog!=null) foreach (string key in gog.GetSubKeyNames()) {
                        using (var item=gog.OpenSubKey(key)) {
                            if (item!=null) AddFolder(item.GetValue("path") as string,item.GetValue("gameName") as string,"gog");
                        }
                    }
                }
            } catch (Exception) {}
            foreach (var root in new[]{Registry.LocalMachine,Registry.CurrentUser})
                foreach (string key in new[]{@"SOFTWARE\WOW6432Node\",@"SOFTWARE\"}) {
                    try {
                        using (var list=root.OpenSubKey(key+@"Microsoft\Windows\CurrentVersion\Uninstall")) {
                            if (list==null) continue;
                            foreach (string product in list.GetSubKeyNames()) using (var item=list.OpenSubKey(product)) {
                                if (item==null || !Convert.ToString(item.GetValue("Publisher")).StartsWith("Blizzard",StringComparison.OrdinalIgnoreCase)) continue;
                                string dir=item.GetValue("InstallLocation") as string;
                                string name=item.GetValue("DisplayName") as string;
                                if (!String.IsNullOrEmpty(name) && name!="Battle.net" && Directory.Exists(dir) &&
                                    File.Exists(Path.Combine(dir,".build.info"))) AddFolder(dir,name,"bnet");
                            }
                        }
                    } catch (Exception) {}
                }
            known.Clear();
        }
        string AddFolder(string path,string name,string source) {
            if (String.IsNullOrWhiteSpace(path) || String.IsNullOrWhiteSpace(name) || !Path.IsPathRooted(path)) return null;
            string dir=Path.GetFullPath(path).TrimEnd('\\')+"\\";
            if (dir==Path.GetPathRoot(dir) || folders.ContainsKey(dir)) return null;
            var id=new GameKeys(null).Resolve(name);
            paths[dir]=id;
            folders[dir]=source;
            if (!names.ContainsKey(id)) names[id]=name;
            return id;
        }
        public static string Id(string name) {
            return "g"+BitConverter.ToString(Encoding.UTF8.GetBytes(name.Trim().ToLowerInvariant())).Replace("-","");
        }

        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access,bool inherit,int id);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder name,ref int length);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr handle,out int processId);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int max);

        struct Running {
            public int pid;
            public string exe;
        }
        // Header of SYSTEM_PROCESS_INFORMATION from winternl.h. Skip thread
        // data, which Process.GetProcesses materializes on every two-second poll.
        [StructLayout(LayoutKind.Sequential)]
        struct ProcessHeader {
            public int next,threads;
            public long r1,r2,r3,r4,r5,r6;
            public ushort length,capacity;
            public IntPtr name;
            public int priority;
            public IntPtr pid,parent;
            public int handles,session;
        }
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int type,IntPtr buffer,int size,out int used);
        [DllImport("kernel32.dll")] static extern int GetCurrentProcessId();
        // Keep a reusable buffer, pinned only while enumerating.
        byte[] snapshot;
        bool ReadProcesses(List<Running> result) {
            const int SystemProcessInformation=5,LengthMismatch=unchecked((int)0xc0000004);
            int header=Marshal.SizeOf(typeof(ProcessHeader)),self=GetCurrentProcessId();
            bool seenSelf=false;
            for (int attempt=0;attempt<3;attempt++) {
                if (snapshot==null) snapshot=new byte[1024*1024];
                var pin=GCHandle.Alloc(snapshot,GCHandleType.Pinned);
                try {
                    IntPtr buffer=pin.AddrOfPinnedObject();
                    int used,status=NtQuerySystemInformation(SystemProcessInformation,buffer,snapshot.Length,out used);
                    if (status==LengthMismatch && used>snapshot.Length && used<8*1024*1024) {
                        snapshot=new byte[used+65536];
                        continue;
                    }
                    if (status!=0 || used<header || used>snapshot.Length) return false;
                    for (int i=0;i<=used-header;) {
                        var p=Marshal.PtrToStructure<ProcessHeader>(buffer+i);
                        if (p.session==sessionId && p.length>0) {
                            long start=p.name.ToInt64()-buffer.ToInt64();
                            if (start<0 || start>used-p.length || p.length%2!=0 || p.pid.ToInt64()>Int32.MaxValue) return false;
                            string name=Marshal.PtrToStringUni(p.name,p.length/2);
                            if (name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) name=name.Substring(0,name.Length-4);
                            result.Add(new Running {pid=(int)p.pid,exe=name});
                            if ((int)p.pid==self) seenSelf=true;
                        }
                        if (p.next==0) return seenSelf;
                        if (p.next<header || p.next>used-i) return false;
                        i+=p.next;
                    }
                    return false;
                } finally { pin.Free(); }
            }
            return false;
        }
        List<Running> Processes() {
            var result=new List<Running>(known.Count);
            try { if (ReadProcesses(result)) return result; }
            catch (EntryPointNotFoundException) {}
            result.Clear();
            foreach (var process in Process.GetProcesses()) using (process) {
                if (process.SessionId==sessionId) result.Add(new Running {pid=process.Id,exe=process.ProcessName});
            }
            return result;
        }

        static string ImagePath(int pid) {
            IntPtr h=OpenProcess(0x1000,false,pid);
            if (h==IntPtr.Zero) return "";
            try {
                int n=2048;
                var text=new StringBuilder(n);
                return QueryFullProcessImageName(h,0,text,ref n)?text.ToString():"";
            } finally {CloseHandle(h);}
        }
        static readonly Dictionary<string,string> SourceFolders=new Dictionary<string,string>{
            {@"\XboxGames\","xbox"}, {@"\Epic Games\","epic"}, {@"\GOG Games\","gog"},
            {@"\Riot Games\","riot"}, {@"\EA Games\","ea"}, {@"\Ubisoft Game Launcher\games\","ubi"},
            {@"\Rockstar Games\","rockstar"}, {@"\steamapps\common\","steam"}
        };
        static string Source(string path) {
            foreach (var item in SourceFolders)
                if (path.IndexOf(item.Key,StringComparison.OrdinalIgnoreCase)>=0) return item.Value;
            return null;
        }
        Proc Identify(string exe,string path,List<Rule> rules) {
            var p=new Proc {exe=exe,path=path};
            var rule=rules.FirstOrDefault(x=>String.Equals(x.path,path,StringComparison.OrdinalIgnoreCase));
            if (rule==null && Helper.IsMatch(exe)) return p;
            if (rule!=null) {p.id=rule.id;p.label=rule.name;}
            if (path.Length>0) {
                foreach (var item in paths) {
                    if (!path.StartsWith(item.Key,StringComparison.OrdinalIgnoreCase)) continue;
                    p.source=folders[item.Key];
                    if (rule!=null) return p;
                    p.id=item.Value; p.label=names[item.Value]; return p;
                }
                p.source=Source(path);
            }
            if (rule!=null) return p;
            string title=null;
            Entry entry;
            if (Catalog.ByProcess.TryGetValue(exe,out entry)) {
                p.id=entry.id; p.label=entry.name;
                return p;
            }
            if (path.Length>0) {
                // Engines used in unpackaged games and games installed outside launchers.
                var match=Regex.Match(path,@"\\(?:XboxGames|Epic Games|GOG Games|Games|Игры)\\([^\\]+)\\",RegexOptions.IgnoreCase);
                if (match.Success && (exe.EndsWith("-Shipping",StringComparison.OrdinalIgnoreCase)
                    || path.IndexOf(@"\XboxGames\",StringComparison.OrdinalIgnoreCase)>=0
                    || File.Exists(Path.Combine(Path.GetDirectoryName(path),"UnityPlayer.dll"))))
                    title=match.Groups[1].Value;
            }
            if (!String.IsNullOrEmpty(title)) {p.id=new GameKeys(null).Resolve(title);p.label=title;}
            return p;
        }

        public Dictionary<string,string> Scan(Data data) {
            var found=new Dictionary<string,string>();
            sources.Clear();
            GameKeys keys=null;
            var current=new Dictionary<int,Proc>(known.Count);
            int front; var window=GetForegroundWindow(); GetWindowThreadProcessId(window,out front);
            string steamId=null;
            if (data.steam) try {
                var app=Convert.ToString(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","RunningAppID",0));
                if (!String.IsNullOrEmpty(app) && app!="0" && !Steam.IsSoftware(app)) {
                    if (!names.ContainsKey("s"+app) && !data.games.ContainsKey("s"+app) && pending!=app) {
                        pending=app;
                        Refresh();
                    }
                    if (names.ContainsKey("s"+app) || data.games.ContainsKey("s"+app))
                        steamId="s"+app;
                } else pending=null;
            } catch (System.Security.SecurityException) {}
            catch (UnauthorizedAccessException) {}
            catch (IOException) {}
            focused=null;
            gameWindow=IntPtr.Zero;
            bool client=false, steamProcessMatched=false;
            foreach (var process in Processes()) {
                try {
                    string exe=process.exe;
                    if (exe.Equals("steam",StringComparison.OrdinalIgnoreCase)) client=true;
                    int pid=process.pid;
                    Proc p;
                    if (!known.TryGetValue(pid,out p) || p.exe!=exe) p=Identify(exe, ImagePath(pid),data.rules);
                    if (exe.Equals("javaw",StringComparison.OrdinalIgnoreCase) && pid==front && p.id==null) {
                        var caption=new StringBuilder(160);
                        GetWindowText(window,caption,caption.Capacity);
                        if (caption.ToString().IndexOf("Minecraft",StringComparison.OrdinalIgnoreCase)>=0) {
                            p.id="minecraft"; p.label="Minecraft";
                        }
                    }
                    current[pid]=p;
                    if (p.id==null) continue;
                    string id=p.id;
                    if (steamId!=null && id!=steamId) {
                        // A manual EXE rule may give the same Steam process a custom
                        // name. Do not start a second session from RunningAppID.
                        if (p.path!="" && paths.Any(x=>x.Value==steamId && p.path.StartsWith(x.Key,StringComparison.OrdinalIgnoreCase)))
                            steamProcessMatched=true;
                        else if (!id.StartsWith("s")) {
                            string steamName=names.ContainsKey(steamId)?names[steamId]:data.games[steamId].name;
                            if (steamName.Replace("®","").Replace("™","").Equals(p.label,StringComparison.OrdinalIgnoreCase)) id=steamId;
                        }
                    }
                    string source=p.source;
                    if (source==null) {
                        if (steamId==id) source="steam";
                        else {
                            var installs=paths.Where(x=>x.Value==id).Select(x=>folders[x.Key]).Distinct().ToList();
                            source=installs.Count==1?installs[0]:Played.DefaultPlatform(id)??"local";
                        }
                    }
                    if (id==steamId) steamProcessMatched=true;
                    if (!data.games.ContainsKey(id)) {
                        if (keys==null) keys=new GameKeys(data);
                        id=keys.Resolve(p.label,source=="steam"?id:null);
                    }
                    if (found.ContainsKey(id) && pid!=front) continue;
                    found[id]=p.label;
                    sources[id]=source;
                    if (p.path!="") images[id]=p.path;
                    if (pid==front) { focused=id; gameWindow=window; }
                } catch (InvalidOperationException) {}
                catch (System.ComponentModel.Win32Exception) {}
            }
            known=current;
            if (client && steamId!=null && !steamProcessMatched && !found.ContainsKey(steamId)) {
                string title=names.ContainsKey(steamId)?names[steamId]:data.games[steamId].name;
                string id=data.games.ContainsKey(steamId)?steamId:(keys??new GameKeys(data)).Resolve(title,steamId);
                found[id]=title;
                sources[id]="steam";
            }
            return found;
        }
        readonly int sessionId=Process.GetCurrentProcess().SessionId;
        string pending;
    }
}

using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Playtick {
    class SteamTime {
        public string name;
        public long minutes, last;
    }
    class Steam {
        const string Key = @"HKEY_CURRENT_USER\Software\Valve\Steam";
        public readonly string root;
        public string profile;
        public bool connected;
        static readonly HashSet<string> software = SoftwareIds();
        public static bool IsSoftware(string app) {return app=="228980" || software.Contains(app);}
        static HashSet<string> SoftwareIds() {
            var ids=new HashSet<string>();
            using (var file=new StreamReader(Program.Asset("software"))) {
                string item;
                while ((item=file.ReadLine())!=null) ids.Add(item);
            }
            return ids;
        }
        public static string GetRoot() {
            try {
                string path=Registry.GetValue(Key,"SteamPath",null) as string;
                if (!String.IsNullOrWhiteSpace(path)) return Path.GetFullPath(path);
            } catch (Exception) { /* Steam may not be installed or its key may be inaccessible. */ }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        }
        public string ActiveProfile() {
            try {
                object value=Registry.GetValue(Key+@"\ActiveProcess","ActiveUser",0);
                string id=value is int ? unchecked((uint)(int)value).ToString() : Convert.ToString(value);
                if (id!="0" && Regex.IsMatch(id,@"^\d+$")) return id;
            } catch (Exception) {}
            return null;
        }
        public string CurrentProfile() {
            string active=ActiveProfile();
            string users = Path.Combine(root, "userdata");
            if (!Directory.Exists(users)) return "local";
            if (active!=null && File.Exists(Config(active))) return active;
            try {
                return Directory.GetDirectories(users).Select(Path.GetFileName)
                    .Where(id => id != "0" && Regex.IsMatch(id,@"^\d+$") && File.Exists(Config(id)))
                    .OrderByDescending(id => File.GetLastWriteTimeUtc(Config(id))).FirstOrDefault() ?? "local";
            } catch (IOException) { return "local"; }
            catch (UnauthorizedAccessException) { return "local"; }
        }
        public Steam(string folder,string selected=null) { root = folder; profile = selected ?? CurrentProfile(); }
        string Config(string id) {return Path.Combine(root, "userdata", id,"config","localconfig.vdf");}
        public static string ReadShared(string path) {
            using (var f = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using (var reader = new StreamReader(f)) return reader.ReadToEnd();
        }
        public static string Field(string text,string key) {
            return Regex.Match(text, "\"" + key + "\"\\s*\"([^\"]*)\"",RegexOptions.IgnoreCase).Groups[1].Value;
        }
        public static Dictionary<string,SteamTime> ParseTimes(string text) {
            var result = new Dictionary<string,SteamTime>();
            // Only count Playtime directly inside Software/Valve/Steam/apps/<id>.
            var stack = new List<string>();
            string pending = null;
            SteamTime item = null;
            // Scan in place: Regex.Matches retains every token (including all
            // non-game settings) until the whole file has been traversed.
            for (int i=0;i<text.Length;i++) {
                if (text[i] == '{') {
                    stack.Add(pending ?? "");
                    pending = null;
                    if (stack.Count == 6 && stack[1].Equals("software",StringComparison.OrdinalIgnoreCase)
                        && stack[2].Equals("valve",StringComparison.OrdinalIgnoreCase)
                        && stack[4].Equals("apps",StringComparison.OrdinalIgnoreCase)
                        && stack[3].Equals("steam",StringComparison.OrdinalIgnoreCase)
                        && Regex.IsMatch(stack[5],@"^\d{1,10}$")) item = new SteamTime();
                } else if (text[i] == '}') {
                    if (stack.Count == 6 && item != null) {
                        if (item.minutes > 0 && !IsSoftware(stack[5])) result["s"+stack[5]] = item;
                        item = null;
                    }
                    if (stack.Count == 0) throw new InvalidDataException();
                    stack.RemoveAt(stack.Count-1);
                    pending = null;
                } else if (text[i] == '"') {
                    int start=++i;
                    while (i<text.Length && text[i]!='"') {
                        if (text[i]=='\\') i++;
                        i++;
                    }
                    if (i>=text.Length) throw new InvalidDataException();
                    if (pending==null) {
                        pending=text.Substring(start,i-start);
                        continue;
                    }
                    if (stack.Count == 6 && item != null &&
                        (pending.Equals("Playtime",StringComparison.OrdinalIgnoreCase) ||
                         pending.Equals("LastPlayed",StringComparison.OrdinalIgnoreCase))) {
                        long v;
                        if (Int64.TryParse(text.Substring(start,i-start),out v) && v >= 0 && v <= UInt32.MaxValue) {
                            if (pending.Equals("Playtime",StringComparison.OrdinalIgnoreCase)) item.minutes=v;
                            else item.last=v;
                        }
                    }
                    pending = null;
                }
            }
            if (stack.Count != 0) throw new InvalidDataException();
            return result;
        }

        // The sharded appinfo cache stores key indices inside binary VDF values.
        // Entries have variable-length metadata. Unknown formats fall back to the bundled catalog.
        static string Lookup(byte[] bytes,int start,int end,int key) {
            if (key < 0 || start < 0 || end > bytes.Length) return "";
            for (int j=start; j+5<end; j++) {
                if (bytes[j] != 1 || BitConverter.ToInt32(bytes,j+1)!=key) continue;
                int stop = Array.IndexOf(bytes,(byte)0,j+5,end-j-5);
                if (stop > j+5 && stop-j < 400) return Encoding.UTF8.GetString(bytes,j+5,stop-j-5);
            }
            return "";
        }
        static void ReadNames(string file,Dictionary<string,SteamTime> items) {
            var b=File.ReadAllBytes(file);
            if (b.Length < 44 || BitConverter.ToInt32(b,0)!=0x0756442a) return;
            int n=BitConverter.ToInt32(b,16), table=44+BitConverter.ToInt32(b,20), len=BitConverter.ToInt32(b,28);
            var keys=Encoding.UTF8.GetString(b,table,len).Split('\0');
            int nameKey=Array.IndexOf(keys,"name"), typeKey=Array.IndexOf(keys,"type");
            for (int pos=44; n-->0 && pos+16<=table;) {
                string id="s"+BitConverter.ToUInt32(b,pos);
                int start=table+len+BitConverter.ToInt32(b,pos+4);
                int end=start+BitConverter.ToInt32(b,pos+8);
                pos+=16+BitConverter.ToInt32(b,pos+12);
                SteamTime entry;
                if (!items.TryGetValue(id,out entry)) continue;
                string type=Lookup(b,start+20,end,typeKey).ToLowerInvariant();
                if (type=="tool" || type=="application" || type=="dlc" || type=="music" || type=="video")
                    items.Remove(id);
                else entry.name=Lookup(b,start+20,end,nameKey);
            }
        }
        static void FillNames(Dictionary<string,SteamTime> items) {
            var missing=new HashSet<string>(items.Where(x=>String.IsNullOrWhiteSpace(x.Value.name)).Select(x=>x.Key.Substring(1)));
            if (missing.Count==0) return;
            using (var stream = new GZipStream(Program.Asset("names"),CompressionMode.Decompress))
            using (var reader = new StreamReader(stream)) {
                string line;
                while (missing.Count>0 && (line=reader.ReadLine())!=null) {
                    int t=line.IndexOf('\t');
                    if (t<=0) continue;
                    string id=line.Substring(0,t);
                    if (missing.Remove(id)) items["s"+id].name=line.Substring(t+1);
                }
            }
            foreach (string id in missing) {
                Entry entry;
                items["s"+id].name=Catalog.All.TryGetValue("s"+id,out entry)?entry.name:"Steam #"+id;
            }
        }
        DateTime stamp;
        Dictionary<string,SteamTime> cache;
        public Dictionary<string,SteamTime> Read(bool force) {
            var path=Config(profile);
            connected=false;
            if (!File.Exists(path)) return null;
            var modified=File.GetLastWriteTimeUtc(path);
            if (force || cache==null || modified!=stamp) {
                var items=ParseTimes(ReadShared(path));
                var dir=Path.Combine(root,"appcache","appinfo");
                // A playtime flush usually changes no metadata. Reuse names to avoid
                // reading the entire appinfo directory and 200k+ names on every flush.
                if (!force && cache!=null) {
                    foreach (var item in items) {
                        SteamTime old;
                        if (cache.TryGetValue(item.Key,out old)) item.Value.name=old.name;
                    }
                }
                if (items.Values.Any(x=>String.IsNullOrWhiteSpace(x.name)) && Directory.Exists(dir)) {
                    foreach (var file in Directory.GetFiles(dir,"appinfo_*.vdf")) {
                        try { ReadNames(file,items); }
                        catch (Exception) { /* A Steam update may be replacing this shard. */ }
                    }
                }
                FillNames(items);
                stamp=modified;
                cache=items;
            }
            connected=true;
            return cache;
        }

        public Dictionary<string,string> Installations(Dictionary<string,string> titles) {
            var paths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var folders=new HashSet<string>(StringComparer.OrdinalIgnoreCase){root};
            string file=Path.Combine(root,"steamapps","libraryfolders.vdf");
            if (File.Exists(file)) {
                foreach (Match m in Regex.Matches(ReadShared(file),@"""path""\s*""([^""]+)"""))
                    folders.Add(m.Groups[1].Value.Replace(@"\\",@"\"));
            }
            foreach (var folder in folders) {
                try {
                    string dir=Path.Combine(folder,"steamapps");
                    if (!Directory.Exists(dir)) continue;
                    foreach (string path in Directory.GetFiles(dir,"appmanifest_*.acf")) {
                        try {
                            var text=ReadShared(path);
                            string app=Field(text,"appid"), sub=Field(text,"installdir"), name=Field(text,"name");
                            if (IsSoftware(app) || !Regex.IsMatch(app,@"^\d+$") || sub=="" || name=="") continue;
                            titles["s"+app]=name;
                            paths[Path.GetFullPath(Path.Combine(dir,"common",sub))+"\\"]="s"+app;
                        } catch (IOException) {}
                    }
                } catch (Exception) { /* Detached or unavailable library. */ }
            }
            return paths;
        }

        readonly Dictionary<string,string> assets = new Dictionary<string,string>();
        static readonly Regex LogoFile = new Regex(@"^logo(?:_[a-z]+)?(?:_2x)?\.png$",RegexOptions.IgnoreCase);
        public string Logo(string id) {
            string file;
            if (assets.TryGetValue(id,out file) && File.Exists(file)) return file;
            if (!Regex.IsMatch(id,@"^s\d+$")) return null;
            // Optional, offline, per-game replacements. Only Steam app IDs may name files here.
            file=Path.Combine(Program.Home,"logos",id+".png");
            if (File.Exists(file)) return file;
            string dir=Path.Combine(root,"appcache","librarycache",id.Substring(1));
            if (!Directory.Exists(dir)) return null;
            var sub=Directory.GetDirectories(dir).Where(x=>Regex.IsMatch(Path.GetFileName(x),"^[a-fA-F0-9]{40}$"));
            var logo=sub.Concat(new[]{dir}).SelectMany(x=>Directory.EnumerateFiles(x,"logo*.png"))
                .Where(x=>LogoFile.IsMatch(Path.GetFileName(x)))
                .OrderByDescending(x=>x.EndsWith("_2x.png",StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x=>Path.GetFileName(x)=="logo.png" || Path.GetFileName(x)=="logo_2x.png")
                .ThenByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            if (logo!=null) assets[id]=logo;
            return logo;
        }
    }
}

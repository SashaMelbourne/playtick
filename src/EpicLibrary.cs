using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Playtick {
    class EpicLibrary {
        public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"com.epicgames.eglv2");
        public class App { public string appName {get;set;} }
        public class Product {
            public string relationshipId {get;set;}
            public App appId {get;set;}
            public string recordType {get;set;}
            public string title {get;set;}
        }
        public class Clock {
            public string accountId {get;set;}
            public string artifactId {get;set;}
            public long totalTime {get;set;}
        }
        public class ListFile<T> { public T[] items {get;set;} }
        public class Install {
            public string artifactId {get;set;}
            public string dir {get;set;}
            public string launchExecutable {get;set;}
            public bool complete {get;set;}
        }
        readonly string root;
        public EpicLibrary(string folder) {root=folder;}
        string Account(string selected) {
            string dir=Path.Combine(root,@"cache\prod\account");
            if (!Directory.Exists(dir)) return null;
            return Directory.GetDirectories(dir)
                .Where(x=>Regex.IsMatch(Path.GetFileName(x),@"^[A-Fa-f0-9]{32}$") &&
                    (selected==null || Path.GetFileName(x).Equals(selected,StringComparison.OrdinalIgnoreCase)) &&
                    File.Exists(Path.Combine(x,"library-cache.json")))
                .OrderByDescending(x=>File.GetLastWriteTimeUtc(Path.Combine(x,"playtime-cache.json"))).FirstOrDefault();
        }
        string productStamp,playStamp;
        Dictionary<string,Product> cachedProducts;
        List<Played> cachedPlays;
        static string Stamp(string path) {
            var file=new FileInfo(path);
            return file.Exists?path+"|"+file.LastWriteTimeUtc.Ticks+"|"+file.Length:"";
        }
        Dictionary<string,Product> Products(string account,bool force=false) {
            string path=Path.Combine(account,"library-cache.json");
            string stamp=Stamp(path);
            if (!force && stamp==productStamp) return cachedProducts;
            var result=new Dictionary<string,Product>(StringComparer.OrdinalIgnoreCase);
            var products=Store.Json.Deserialize<ListFile<Product>>(Steam.ReadShared(path));
            foreach (var p in products.items) {
                if (p==null || p.recordType!="APPLICATION" || p.appId==null || String.IsNullOrEmpty(p.appId.appName)
                    || String.IsNullOrWhiteSpace(p.title) || p.appId.appName.StartsWith("UE_",StringComparison.OrdinalIgnoreCase)) continue;
                result[p.appId.appName]=p;
            }
            productStamp=stamp;
            return cachedProducts=result;
        }
        public List<Played> Read(Data data,bool force=false) {
            string dir=Account(data.epicAccount);
            if (dir==null) return null;
            string key=Path.GetFileName(dir);
            string file=Path.Combine(dir,"playtime-cache.json");
            if (!File.Exists(file)) return null;
            var products=Products(dir,force);
            string last=Path.Combine(root,"last-played.json");
            string signature=productStamp+"|"+Stamp(file)+"|"+Stamp(last);
            if (!force && signature==playStamp) {
                data.epicAccount=key;
                return cachedPlays;
            }
            var times=Store.Json.Deserialize<ListFile<Clock>>(Steam.ReadShared(file));
            Dictionary<string,string> dates=null;
            if (File.Exists(last)) try {
                var map=Store.Json.Deserialize<Dictionary<string,Dictionary<string,string>>>(Steam.ReadShared(last));
                map.TryGetValue(key,out dates);
            } catch (Exception) { signature=null; /* Optional dates may still be flushing. */ }
            var result=new List<Played>();
            foreach (var row in times.items) {
                Product p;
                if (row==null || row.totalTime<=0 || row.totalTime>UInt32.MaxValue || row.artifactId==null ||
                    !key.Equals(row.accountId,StringComparison.OrdinalIgnoreCase) || !products.TryGetValue(row.artifactId,out p)) continue;
                DateTimeOffset stamp;
                string text;
                var game=new Played {source="epic",name=p.title,seconds=row.totalTime};
                if (dates!=null && p.relationshipId!=null && dates.TryGetValue(p.relationshipId,out text) &&
                    DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp))
                    game.last=stamp.ToUnixTimeSeconds();
                result.Add(game);
            }
            data.epicAccount=key;
            playStamp=signature;
            return cachedPlays=result;
        }
        public void Installations(Action<string,string,string> add) {
            string file=Path.Combine(root,"installations.jsonl");
            if (!File.Exists(file)) return;
            string dir=Account(null);
            if (dir==null) return;
            var products=Products(dir);
            var entries=new Dictionary<string,Install>(StringComparer.OrdinalIgnoreCase);
            using (var lines=new StringReader(Steam.ReadShared(file))) {
                string line;
                while ((line=lines.ReadLine())!=null) {
                    try {
                        var i=Store.Json.Deserialize<Install>(line);
                        if (i!=null && i.artifactId!=null && products.ContainsKey(i.artifactId)) entries[i.artifactId]=i;
                    } catch (Exception) { /* JSONL can end mid-update. */ }
                }
            }
            foreach (var i in entries.Values) {
                if (!i.complete || String.IsNullOrEmpty(i.dir) || !Regex.IsMatch(i.dir,@"^[a-zA-Z]:[\\/]") ||
                    String.IsNullOrEmpty(i.launchExecutable) || !Directory.Exists(i.dir)) continue;
                var path=Path.GetFullPath(i.dir).TrimEnd('\\')+"\\";
                string exe=Path.GetFullPath(Path.Combine(path,i.launchExecutable));
                if (exe.StartsWith(path,StringComparison.OrdinalIgnoreCase) && exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                    add(path,products[i.artifactId].title,exe);
            }
        }
    }
}

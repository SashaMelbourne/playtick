using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Playtick {
    class Entry {
        public string id, name, color;
        public string[] processes;
        public bool vector { get { return Catalog.Logo(id).EndsWith(".svg"); } }
    }
    static class Catalog {
        public static readonly Dictionary<string,Entry> All = new Dictionary<string,Entry>();
        public static readonly Dictionary<string,Entry> ByProcess = new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        static Catalog() {
            using (var file = new StreamReader(Program.Asset("catalog"))) {
                string line;
                while ((line=file.ReadLine())!=null) {
                    var fields=line.Split('|');
                    var item=new Entry {id=fields[0],name=fields[1],color=fields[2],
                        processes=fields[3].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries)};
                    All.Add(item.id,item);
                    foreach(var process in item.processes) ByProcess.Add(process,item);
                }
            }
        }
        public static string Logo(string id) {
            if (!All.ContainsKey(id)) return null;
            var png="logos/"+id+".png";
            return typeof(Program).Assembly.GetManifestResourceInfo(png)!=null?png:"logos/"+id+".svg";
        }
    }
}

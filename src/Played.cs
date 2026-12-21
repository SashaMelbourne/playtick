using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Playtick {
    class Played {
        public string source, name, steamId, manualId;
        public long seconds, last;
        public string Platform {get {return source.Substring(source.LastIndexOf(':')+1);}}
        public static readonly string[] Platforms={"steam","epic","bnet","xbox","gog","ea","ubi","riot","rockstar","psn","other"};
        // Fallback for older records and processes without an accessible path.
        // An explicit store path always takes priority.
        public static string DefaultPlatform(string id) {
            switch (id) {
                case "fortnite":return "epic";
                case "wow":case "hs":return "bnet";
                case "lol":case "valorant":return "riot";
                default:return null;
            }
        }
    }

    // A distribution platform is not an identity. Keep numbers, editions and
    // subtitles, and only collapse alternate titles that are known to match.
    class GameKeys {
        public static string Key(string name) {
            string key=Regex.Replace(name.Normalize(NormalizationForm.FormC).ToLowerInvariant(),@"[^\p{L}\p{Nd}+]","");
            switch (key) {
                case "alanwakeii":return "alanwake2";
                case "callofdutyhq":case "callofdutywarzone":case "callofdutywarzone20":return "callofduty";
                case "fortnitebattleroyale":return "fortnite";
                default:return key;
            }
        }
        static readonly Dictionary<string,string> catalog=Catalog.All.Values.GroupBy(x=>Key(x.name))
            .ToDictionary(g=>g.Key,g=>g.First().id);
        readonly Dictionary<string,string> titles=new Dictionary<string,string>();
        readonly Dictionary<string,string> ids=new Dictionary<string,string>();
        readonly HashSet<string> steam=new HashSet<string>();
        public static bool IsSteam(string id) {return Regex.IsMatch(id,@"^s\d+$");}
        public GameKeys(Data data) {
            if (data==null) return;
            foreach (var g in data.games.Values) {
                if (g.alias!=null) titles[Key(g.alias)]=g.id;
                titles[Key(g.name)]=g.id;
                ids[g.id]=g.id;
                if (g.steamId!=null) ids[g.steamId]=g.id;
                if (g.steamId!=null || IsSteam(g.id)) steam.Add(g.id);
            }
        }
        public string Resolve(string name,string preferred=null) {
            string id;
            if (preferred!=null && ids.TryGetValue(preferred,out id)) return id;
            string key=Key(name);
            if (!titles.TryGetValue(key,out id) || (preferred!=null && steam.Contains(id))) {
                if (preferred!=null) id=preferred;
                else if (!catalog.TryGetValue(key,out id)) id=Detector.Id(name);
            }
            if (preferred!=null) {
                ids[preferred]=id;
                steam.Add(id);
            }
            if (key.Length>0) titles[key]=id;
            return id;
        }
    }
}

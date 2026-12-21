using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using JsonMap=System.Collections.Generic.Dictionary<string,object>;

namespace Playtick {
    // The Windows Xbox app caches the stats of games whose hubs were opened.
    // Product listings, achievements and "last played" are not durations.
    static class Xbox {
#if TEST
        public static readonly string FileName=Path.Combine(Program.Home,"xbox-fixture.db");
#else
        public static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Packages\Microsoft.GamingApp_8wekyb3d8bbwe\LocalState\AsyncCache.db");
#endif
        const string Query=@"SELECT key,NULL,NULL,NULL FROM AsyncCache WHERE scope='user_profile'
            UNION ALL
            SELECT s.key,s.value,t.value,CASE WHEN t.key IS NULL THEN a.value END
            FROM AsyncCache s
            LEFT JOIN AsyncCache t ON t.scope=s.scope AND t.scopeVersion=s.scopeVersion
                AND t.key='titleInfo_'||substr(s.key,11)
            LEFT JOIN AsyncCache a ON a.scope=s.scope AND a.scopeVersion=s.scopeVersion
                AND a.key='achievements_'||substr(s.key,11) AND t.key IS NULL AND length(a.value)<2097152
            WHERE s.scope='achievements' AND s.key GLOB 'userStats_*' AND length(s.value)<2097152
                AND (t.value IS NULL OR length(t.value)<65536)";

        static string Tag(string uid) {
            using (var hash=SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.ASCII.GetBytes("Playtick.Xbox:"+uid)));
        }
        static string Field(JsonMap row,string key) {
            object obj;
            return row!=null && row.TryGetValue(key,out obj)?Convert.ToString(obj,CultureInfo.InvariantCulture):"";
        }
        static string Title(JavaScriptSerializer json,string info,string achievements,string id) {
            if (info.Length!=0) {
                var game=json.DeserializeObject(info) as JsonMap;
                return Field(game,"titleId")==id?Field(game,"name"):"";
            }
            if (achievements.Length==0) return "";
            foreach (var item in (json.DeserializeObject(achievements) as object[]??new object[0]).OfType<JsonMap>()) {
                object raw;
                if (!item.TryGetValue("title",out raw)) continue;
                var title=raw as JsonMap;
                if (Field(title,"id")==id) return Field(title,"name");
            }
            return "";
        }

        public static List<Played> Read(string path,Data data,out string status) {
            status="missing";
            if (!File.Exists(path)) return null;
            var users=new HashSet<string>();
            var stats=new Dictionary<string,Dictionary<string,Played>>();
            var json=new JavaScriptSerializer {RecursionLimit=48};
            LauncherDb.Read(path,Query,stmt=>{
                string key=LauncherDb.Text(stmt,0);
                ulong user;
                if (UInt64.TryParse(key,NumberStyles.None,CultureInfo.InvariantCulture,out user)) {
                    if (user!=0) users.Add(key);
                    return;
                }
                string[] parts=key.Split('_');
                uint titleId;
                if (parts.Length!=3 || parts[0]!="userStats" ||
                    !UInt64.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out user) || user==0 ||
                    !UInt32.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out titleId) || titleId==0) return;
                string uid=parts[1],id=parts[2];
                try {
                    var items=json.DeserializeObject(LauncherDb.Text(stmt,1)) as object[];
                    if (items==null) return;
                    long minutes=0;
                    foreach (var stat in items.OfType<JsonMap>()) {
                        long reading;
                        if (Field(stat,"name")!="MinutesPlayed" || Field(stat,"xuid")!=uid ||
                            !Int64.TryParse(Field(stat,"value"),NumberStyles.None,CultureInfo.InvariantCulture,out reading)
                            || reading<=0 || reading>6000000) continue;
                        minutes=Math.Max(minutes,reading);
                    }
                    if (minutes==0) return;
                    string name=Title(json,LauncherDb.Text(stmt,2),LauncherDb.Text(stmt,3),id).Trim();
                    if (name.Length==0 || name.Length>300 || GameKeys.Key(name).Length==0) return;
                    Dictionary<string,Played> titles;
                    if (!stats.TryGetValue(uid,out titles)) stats[uid]=titles=new Dictionary<string,Played>();
                    Played old;
                    if (!titles.TryGetValue(id,out old) || old.seconds<minutes*60)
                        titles[id]=new Played {name=name,source="xbox",seconds=minutes*60};
                } catch (ArgumentException) { /* Incomplete cache row. */ }
                  catch (InvalidOperationException) {}
            });
            // A cache can contain old accounts. Bind once per local Playtick
            // profile, never merge players, and never store a gamertag or XUID.
            status="empty";
            var candidates=stats.Keys.Where(uid=>users.Count==0 || users.Contains(uid)).ToList();
            if (data.xboxAccount!=null) candidates.RemoveAll(uid=>Tag(uid)!=data.xboxAccount);
            if (candidates.Count!=1) {
                if (stats.Count>0) status="account";
                return new List<Played>();
            }
            string chosen=candidates.Single();
            data.xboxAccount=Tag(chosen);
            status="ok";
            return stats[chosen].Values.ToList();
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Playtick {
    // Galaxy can cache totals from linked stores. Keep the platform on each
    // release: steam_730 is a second report of Steam time, not extra GOG play.
    static class Galaxy {
        public static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"GOG.com\Galaxy\storage\galaxy-2.0.db");
        static string Platform(string value) {
            switch (value) {
                case "xboxone":case "xboxog":case "winstore":return "xbox";
                case "battlenet":return "bnet";
                case "origin":return "ea";
                case "ubisoft":case "uplay":return "ubi";
                default:return Played.Platforms.Contains(value)?value:null;
            }
        }
        static string Title(string value,string field) {
            value=value.Trim();
            try {
                if (value.StartsWith("{")) {
                    var fields=Store.Json.Deserialize<Dictionary<string,object>>(value);
                    object title;
                    if (fields.TryGetValue(field,out title) || fields.TryGetValue("title",out title)) return title as string;
                    return null;
                }
                return value.StartsWith("\"")?Store.Json.Deserialize<string>(value):value;
            } catch (Exception) {return null;}
        }
        public static List<Played> Read(string path) {
            if (!File.Exists(path)) return null;
            const string query=@"SELECT g.releaseKey,g.minutesInGame,p.value,t.type
                FROM GameTimes g JOIN GamePieces p ON p.releaseKey=g.releaseKey
                JOIN GamePieceTypes t ON t.id=p.gamePieceTypeId
                WHERE g.minutesInGame>0 AND t.type IN ('originalTitle','title')
                ORDER BY CASE t.type WHEN 'originalTitle' THEN 0 ELSE 1 END";
            var releases=new Dictionary<string,Played>();
            LauncherDb.Read(path,query,statement=>{
                string key=LauncherDb.Text(statement,0);
                int sep=key.IndexOf('_');
                if (sep<=0 || sep==key.Length-1) return;
                string platform=Platform(key.Substring(0,sep).ToLowerInvariant());
                long minutes=LauncherDb.Number(statement,1);
                if (platform==null || minutes<=0 || minutes>UInt32.MaxValue) return;
                Played old;
                if (releases.TryGetValue(key,out old)) {
                    old.seconds=Math.Max(old.seconds,minutes*60);
                    return;
                }
                string title=Title(LauncherDb.Text(statement,2),LauncherDb.Text(statement,3));
                if (String.IsNullOrWhiteSpace(title)) return;
                string app=key.Substring(sep+1);
                if (platform=="steam" && Steam.IsSoftware(app)) return;
                releases[key]=new Played {name=title,source="galaxy:"+platform,seconds=minutes*60,
                    steamId=platform=="steam" && Regex.IsMatch(app,@"^\d+$") ? "s"+app : null};
            });
            return releases.Values.OrderByDescending(g=>g.steamId!=null).ToList();
        }
    }
}

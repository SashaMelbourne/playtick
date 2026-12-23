using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Playtick {
    public class Game {
        public string id, name, alias, steamId;
        // Keep the original Steam fields readable in existing profiles.
        public long extra, last;
        public Dictionary<string,Counter> imports;
    }
    public class Counter {
        public long extra, last;
    }
    public class Session {
        public string id, source;
        public long start, end;
    }
    public class Rule {
        public string path, name, id;
    }
    public class Data {
        public Dictionary<string, Game> games = new Dictionary<string, Game>();
        public List<Session> sessions = new List<Session>();
        public List<Rule> rules = new List<Rule>();
        public bool widget = true, steam = true, motion = true, paused;
        public string widgetCorner = "tr";
        bool epicEnabled=true, galaxyEnabled=true, xboxEnabled=true;
        internal bool hasEpicSetting,hasGalaxySetting,hasXboxSetting;
        public bool epic {get {return epicEnabled;} set {epicEnabled=value;hasEpicSetting=true;}}
        public bool galaxy {get {return galaxyEnabled;} set {galaxyEnabled=value;hasGalaxySetting=true;}}
        public bool xbox {get {return xboxEnabled;} set {xboxEnabled=value;hasXboxSetting=true;}}
        public string epicAccount,xboxAccount;
        public long sync;
        public void AddGame(string id, string name) {
            Game game;
            if (!games.TryGetValue(id, out game))
                games[id] = new Game { id = id, name = name };
            else if (!name.StartsWith("Steam #")) game.name = name;
        }
    }

    class Store {
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer {MaxJsonLength = 67108864};
        readonly string file;
        bool recovered;
        public Store(string folder) {
            Directory.CreateDirectory(folder);
            file = Path.Combine(folder,"statistics.json");
        }
        public Data ReadProfile(bool switching=false) {
            string dir=Path.GetDirectoryName(file);
            var data=Read();
            // Never opt another Steam profile into this user's other stores.
            if ((!data.hasEpicSetting || !data.hasGalaxySetting || !data.hasXboxSetting) &&
                (switching || Directory.GetDirectories(Path.GetDirectoryName(dir)).Any(p=>
                    !p.Equals(dir,StringComparison.OrdinalIgnoreCase) && (File.Exists(Path.Combine(p,"statistics.json")) ||
                    File.Exists(Path.Combine(p,"statistics.json.bak")))))) {
                if (!data.hasEpicSetting) data.epic=false;
                if (!data.hasGalaxySetting) data.galaxy=false;
                if (!data.hasXboxSetting) data.xbox=false;
            }
            return data;
        }
        public Data Read() {
            if (!File.Exists(file) && !File.Exists(file + ".bak")) return new Data();
            foreach (var path in new [] {file, file + ".bak"}) {
                try {
                    var data = Json.Deserialize<Data>(File.ReadAllText(path));
                    if (data == null || data.games == null || data.sessions == null || data.rules == null) continue;
                    if (data.games.Any(x=>x.Value==null || x.Value.id!=x.Key || x.Value.name==null || x.Value.extra<0 ||
                            (x.Value.imports!=null && x.Value.imports.Values.Any(c=>c==null || c.extra<0))) ||
                        data.sessions.Any(s=>s==null || s.end<s.start || !data.games.ContainsKey(s.id)) ||
                        data.rules.Any(r=>r==null || String.IsNullOrEmpty(r.id) || String.IsNullOrEmpty(r.path) || r.name==null)) continue;
                    recovered=path!=file;
                    return data;
                } catch (Exception) {}
            }
            throw new InvalidDataException(Lang.T("Не удалось прочитать статистику. Файлы сохранены в ","Could not read your stats. Files are in ") + Path.GetDirectoryName(file));
        }
        public void Write(Data data) {
            string temp = file + ".tmp";
            File.WriteAllText(temp, Json.Serialize(data));
            // After recovery our existing backup is the only known good copy.
            if (File.Exists(file)) File.Replace(temp, file, recovered ? null : file + ".bak");
            else File.Move(temp, file);
            recovered=false;
        }
    }
    class Tracker {
        public readonly Data data;
        public readonly Dictionary<string,Session> active = new Dictionary<string,Session>();
        public long previous;
        public Tracker(Data d) {
            data=d;
            foreach (var s in data.sessions.Where(s=>s.source==null))
                s.source=LegacyPlatform(s.id);
        }
        string LegacyPlatform(string id) {
            Game g;
            if (data.games.TryGetValue(id,out g) && (g.extra>0 || g.last>0 || g.steamId!=null)) return "steam";
            return Played.DefaultPlatform(id);
        }
        public static long Now {get {return DateTimeOffset.UtcNow.ToUnixTimeSeconds();}}
        string Platform(string id, IDictionary<string,string> sources) {
            string value;
            if (sources!=null && sources.TryGetValue(id,out value)) return value;
            return LegacyPlatform(id)??"local";
        }
        public bool Tick(long now, IDictionary<string,string> found, IDictionary<string,string> sources=null) {
            bool changed = false;
            // Do not count suspension or a backwards system clock adjustment as time played.
            bool gap = now - previous > 20 || now < previous;
            previous = now;
            foreach (var entry in active.ToList()) {
                if (!gap) entry.Value.end = now;
                if (gap || !found.ContainsKey(entry.Key) || entry.Value.source!=Platform(entry.Key,sources)) {
                    active.Remove(entry.Key);
                    if (entry.Value.start >= entry.Value.end) data.sessions.Remove(entry.Value);
                    changed = true;
                }
            }
            foreach (var entry in found) {
                if (active.ContainsKey(entry.Key)) continue;
                var session = new Session {id = entry.Key, source=Platform(entry.Key,sources), start = now, end = now};
                active[entry.Key] = session;
                data.sessions.Add(session);
                if (!data.games.ContainsKey(entry.Key)) data.AddGame(entry.Key,entry.Value);
                changed = true;
            }
            return changed;
        }
        public void Merge(Dictionary<string,SteamTime> times) {
            Merge(times.Select(p=>new Played { steamId=p.Key, name=p.Value.name, source="steam",
                seconds=p.Value.minutes*60, last=p.Value.last }));
        }
        public bool Merge(IEnumerable<Played> rows) {
            var keys=new GameKeys(data);
            var pending=new List<KeyValuePair<string,Played>>();
            bool changed=false;
            foreach (var row in rows) {
                if (String.IsNullOrWhiteSpace(row.name) || row.seconds<=0) continue;
                string id=row.manualId??keys.Resolve(row.name,row.steamId);
                if (active.ContainsKey(id)) continue;
                Game game;
                if (!data.games.TryGetValue(id,out game)) {
                    data.AddGame(id,row.name);
                    game=data.games[id];
                    changed=true;
                } else if ((row.source=="steam" || (row.steamId!=null && game.name.StartsWith("Steam #"))) &&
                    game.name!=row.name && !row.name.StartsWith("Steam #")) {
                    game.name=row.name;
                    changed=true;
                }
                if (row.steamId!=null && row.steamId!=id && game.steamId!=row.steamId) {
                    game.steamId=row.steamId;
                    changed=true;
                }
                pending.Add(new KeyValuePair<string,Played>(id,row));
            }
            // Resolve late titles first. A session moved from the other card
            // must count against this same refresh of the launcher's clock.
            var moved=new Dictionary<string,string>();
            changed|=Consolidate(moved);
            var sessions=data.sessions.ToLookup(s=>s.id);
            foreach (var item in pending) {
                string id;
                if (!moved.TryGetValue(item.Key,out id)) id=item.Key;
                if (id==null) continue;
                var game=data.games[id];
                var row=item.Value;
                string platform=row.Platform;
                long measured=0;
                foreach (var s in sessions[id]) {
                    // Attribute an unlabelled legacy session once, never against
                    // every subsequent launcher that reports the same game.
                    if (s.source==null && row.manualId==null) {
                        s.source=LegacyPlatform(id)??platform;
                        changed=true;
                    }
                    if (s.source==platform) measured+=s.end-s.start;
                }
                // Subtract only this platform's sessions. Keep the previous
                // baseline while its client is catching up after a game exits.
                if (row.source=="steam") {
                    long extra=Math.Max(game.extra,row.seconds-measured);
                    if (extra!=game.extra || row.last>game.last) changed=true;
                    game.extra=extra; game.last=Math.Max(game.last,row.last);
                } else {
                    if (game.imports==null) game.imports=new Dictionary<string,Counter>();
                    Counter old;
                    if (!game.imports.TryGetValue(row.source,out old) || row.manualId!=null) {
                        old=game.imports[row.source]=new Counter();
                        changed=true;
                    }
                    long extra=Math.Max(old.extra,row.seconds-measured);
                    if (extra!=old.extra || row.last>old.last) changed=true;
                    old.extra=extra; old.last=Math.Max(old.last,row.last);
                }
            }
            return changed;
        }
        bool Consolidate(Dictionary<string,string> moved) {
            // Steam titles can arrive later than their AppID. Once one Steam game
            // and one non-Steam record have the same title, keep the Steam ID.
            // Never merge two different Steam releases just because names match.
            var pairs=data.games.Values.GroupBy(g=>GameKeys.Key(g.name))
                .Where(group=>group.Key.Length>0 && group.Count()==2).ToList();
            bool changed=false;
            foreach (var pair in pairs) {
                var store=pair.Where(g=>g.steamId!=null || GameKeys.IsSteam(g.id)).ToList();
                if (store.Count!=1) continue;
                if (pair.Any(g=>active.ContainsKey(g.id))) {
                    foreach (var g in pair) moved[g.id]=null;
                    continue;
                }
                Game keep=store[0],other=pair.First(g=>g!=keep);
                keep.alias=keep.alias??other.alias;
                if (other.imports!=null) {
                    if (keep.imports==null) keep.imports=new Dictionary<string,Counter>();
                    foreach (var item in other.imports) {
                        Counter old;
                        if (!keep.imports.TryGetValue(item.Key,out old)) keep.imports[item.Key]=item.Value;
                        else {
                            old.extra=Math.Max(old.extra,item.Value.extra);
                            old.last=Math.Max(old.last,item.Value.last);
                        }
                    }
                }
                foreach (var session in data.sessions.Where(s=>s.id==other.id)) session.id=keep.id;
                foreach (var rule in data.rules.Where(r=>r.id==other.id)) rule.id=keep.id;
                data.games.Remove(other.id);
                moved[other.id]=keep.id;
                changed=true;
            }
            return changed;
        }
        public bool SetManual(string id,string name,string platform,long seconds) {
            if (!Played.Platforms.Contains(platform) || seconds<0 || seconds>360000000) return false;
            Game game;
            if (String.IsNullOrEmpty(id)) {
                if (String.IsNullOrWhiteSpace(name) || name.Length>90) return false;
                id=new GameKeys(data).Resolve(name,null);
            }
            if (active.ContainsKey(id)) return false;
            string key="manual:"+platform;
            if (!data.games.TryGetValue(id,out game)) {
                if (seconds==0 || String.IsNullOrWhiteSpace(name) || name.Length>90 || id!=new GameKeys(data).Resolve(name,null)) return false;
            } else {
                name=game.name;
                if (seconds==0) return game.imports!=null && game.imports.Remove(key);
            }
            return Merge(new[]{new Played {name=name,manualId=id,source=key,seconds=seconds}});
        }
    }
}

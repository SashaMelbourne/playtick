using System;
using System.IO;
using System.Linq;

namespace Playtick {
    static class XboxQa {
        public static void Run(Action<bool,string> check) {
            var data=new Data();
            string status;
            Func<string,string> file=name=>Path.Combine(Program.Home,"xbox"+name+".db");
            check(Xbox.Read(file("-missing"),data,out status)==null && status=="missing","Missing Xbox cache is optional");
            check(Xbox.Read(file("-empty"),data,out status).Count==0 && status=="empty" && data.xboxAccount==null,
                "Empty Xbox cache leaves the profile unbound");
            check(Xbox.Read(file("-both"),data,out status).Count==0 && status=="account",
                "Multiple Xbox accounts never silently combine");
            var rows=Xbox.Read(file(""),data,out status);
            check(status=="ok" && rows.Count==2 && rows.All(x=>x.source=="xbox") &&
                rows.Any(x=>x.name=="Test game" && x.seconds==2700) && rows.Any(x=>x.seconds==9000),
                "Xbox title metadata, achievements fallback and valid MinutesPlayed only");
            string tag=data.xboxAccount;
            check(!String.IsNullOrEmpty(tag) && tag!="111" && Xbox.Read(file("-other"),data,out status).Count==0 &&
                status=="account" && data.xboxAccount==tag,"Switching Xbox accounts preserves original identity");
            check(Xbox.Read(file("-both"),data,out status).Count==2 && status=="ok","Pinned cache selects only one account");
            var tracker=new Tracker(data);
            string id="s1938090";
            data.AddGame(id,"Call of Duty");
            data.sessions.Add(new Session {id=id,start=50,end=350,source="xbox"});
            data.sessions.Add(new Session {id=id,start=500,end=620,source="bnet"});
            data.games[id].extra=1600;
            check(tracker.Merge(rows) && data.games.Count==2 && data.games[id].imports["xbox"].extra==8700 &&
                data.games[id].extra==1600,"Xbox only subtracts its own sessions and shares the Steam card");
            check(!tracker.Merge(rows),"Unchanged Xbox import is idempotent");
            var store=new Store(Path.Combine(Program.Home,"qa","xbox"));
            data.xbox=false;store.Write(data);
            var saved=store.Read();
            check(!saved.xbox && saved.xboxAccount==tag && saved.games[id].imports["xbox"].extra==8700,
                "Xbox choice, fingerprint and totals survive restart");
        }
    }
}

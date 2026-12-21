using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Reflection;
using System.Runtime.Serialization;
namespace Playtick {
  static class NativeQa {
    static int fails, checks;
    const BindingFlags priv=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Check(bool result, string title){
      checks++;
      Console.WriteLine((result ? "PASS " : "FAIL ")+title);
      if (!result) fails++;
    }
    static string Config(string id, int minutes, int secondsAgo) {
      string path=Path.Combine(Program.Home,"userdata",id,"config");
      Directory.CreateDirectory(path);
      string file=Path.Combine(path,"localconfig.vdf");
      File.WriteAllText(file,"'UserLocalConfigStore' { 'Software' { 'Valve' { 'Steam' { 'apps' { '730' { 'Playtime' 'MINUTES' 'cloud' { 'Playtime' '900' } } '431960' { 'Playtime' '1000' } } } } } }".Replace("MINUTES",minutes.ToString()).Replace((char)39,(char)34));
      File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(-secondsAgo));
      return file;
    }
    static void ProfileTest() {
      const string a="90000000100", b="90000000101";
      Config(a,60,10);
      var steam=new Steam(Program.Home);
      var rows=steam.Read(false);
      Check(rows.Count==1 && rows["s730"].minutes==60,"Steam excludes software and nested playtime");
      var package=Steam.ParseTimes("'UserLocalConfigStore' { 'Software' { 'Valve' { 'Steam' { 'apps' { '228980' { 'Playtime' '10' } } } } } }".Replace((char)39,(char)34));
      Check(package.Count==0,"Steam common redistributables are not a game");
      var escaped=@"'Root' { 'Software' { 'Valve' { 'Steam' { 'apps' { '730' { 'arg' 'x \' } {' 'path' 'c:\\test\\' 'PLAYTIME' '130' 'LastPlayed' '1700000000' } '812123' { 'Playtime' '77' } } } } } }".Replace((char)39,(char)34);
      var parsed=Steam.ParseTimes(escaped);
      Check(parsed.Count==2 && parsed["s730"].minutes==130 && parsed["s730"].last==1700000000 &&
        parsed["s812123"].minutes==77,"Steam handles escaped quotes, braces, paths and adjacent games");
      bool rejected=false;
      try {Steam.ParseTimes(escaped+"\"incomplete");} catch(InvalidDataException) {rejected=true;}
      Check(rejected,"Reject truncated VDF before replacing last valid import");
      Config(a,70,6);
      Check(steam.Read(false)["s730"].minutes==70,"Steam refresh after client flush");
      // Skip the constructor. It would open the real Steam client files, create a
      // notification icon and start a process monitor. Exercise only profile sync.
      var tray=(Tray)FormatterServices.GetUninitializedObject(typeof(Tray));
      tray.steam=steam;
      tray.detector=new Detector(steam);
      using(var menu=new TrayMenu(tray))
      using(var widget=new Widget())
      using(var icon=new NotifyIcon {Visible=false}) {
        Lang.Load();
        Check(Lang.Code=="ru","Russian remains the default");
        Lang.Set("en");
        Lang.Set("fr");
        Lang.Load();
        menu.UpdateState(new Data {paused=true});
        Check(Lang.English && menu.Items["open"].Text=="Open Playtick" &&
              menu.Items["pause"].Text=="Resume tracking" && menu.Items["timer"].Text=="In-game timer",
              "Windows user language persists across profiles and updates the tray menu");
        Lang.Set("ru");
        Lang.Load();
        menu.UpdateState(new Data());
        Check(!Lang.English && menu.Items["pause"].Text=="Приостановить запись" &&
              menu.Items["exit"].Text=="Выйти","Switching back to Russian also persists");
        typeof(Tray).GetField("menu",priv).SetValue(tray,menu);
        typeof(Tray).GetField("widget",priv).SetValue(tray,widget);
        typeof(Tray).GetField("tray",priv).SetValue(tray,icon);
        typeof(Tray).GetMethod("Profile",priv).Invoke(tray,null);
        tray.data.widget=false;
        tray.data.steam=false;
        tray.data.AddGame("fake","private");
        Config(b,100,1);
        tray.Sync(false);
        Check(tray.steam.profile==b && !tray.data.games.ContainsKey("fake"),"Switch profile with Steam totals off");
        tray.data.steam=true;
        tray.Sync(true);
        Check(tray.steam.profile==b && tray.data.games["s730"].extra==6000,"Switch profiles with Steam totals on");
        Check(!tray.data.epic && !tray.data.galaxy && !tray.data.xbox,"A second Steam account must opt in to other stores");
        var third=new Store(Path.Combine(Program.Home,"profiles","90000000102")).ReadProfile();
        Check(!third.epic && !third.galaxy && !third.xbox,"A cold launch with another account must also opt in");
        var oldDir=Path.Combine(Program.Home,"profiles","90000000103");
        var oldStore=new Store(oldDir);
        File.WriteAllText(Path.Combine(oldDir,"statistics.json"),@"{""games"":{},""sessions"":[],""rules"":[],""widget"":true,""steam"":true}");
        var old=oldStore.ReadProfile(true);
        Check(!old.epic && !old.galaxy,"Secondary Steam profiles from before the multi-store upgrade must opt in");
        old.epic=true; old.galaxy=false;
        oldStore.Write(old);
        var opted=oldStore.ReadProfile(true);
        Check(opted.epic && !opted.galaxy,"Explicit opt-in survives changing Steam users again");
        tray.track.Tick(Tracker.Now-10,new Dictionary<string,string>{{"a","A"},{"b","B"}});
        tray.Toggle("paused");
        Check(tray.data.paused && tray.track.active.Count==0 && tray.data.sessions.Count==2,"Pause stops all active sessions");
        var paused=new Store(Path.Combine(Program.Home,"profiles",b)).ReadProfile();
        Check(paused.paused && paused.sessions.All(s=>s.end>s.start),"Pause and session checkpoints survive restart");
        tray.data.epic=tray.data.galaxy=true;
        tray.data.epicAccount=new string('a',32);
        string id=Detector.Id("Test Galaxy +");
        tray.track.Tick(Tracker.Now-6,new Dictionary<string,string>{{id,"Test Galaxy +"}},new Dictionary<string,string>{{id,"epic"}});
        tray.Sync(false);
        Check(tray.data.games[id].imports==null,"Active game defers initial Epic and Galaxy imports");
        typeof(Tray).GetField("nextScan",priv).SetValue(tray,0L);
        typeof(Tray).GetMethod("Pulse",priv).Invoke(tray,null);
        tray.Sync(false);
        var session=tray.data.sessions.Single(s=>s.id==id);
        Check(tray.data.games[id].imports["epic"].extra+session.end-session.start==3600,
          "Ending a session reapplies an unchanged Epic snapshot exactly once");
        Check(tray.data.games[id].imports["galaxy:gog"].extra==2700,
          "Ending a session reapplies an unchanged Galaxy snapshot");
      }
    }
    static void TraySummaryTest(){
      var d=new Data();
      d.AddGame("a","One");
      d.games["a"].extra=86400;
      Check(Tray.IdleTitle(d,5000,18000)=="Playtick","Tray ignores imported lifetime counters");
      d.sessions.Add(new Session{id="a",start=3000,end=5030});
      d.sessions.Add(new Session{id="a",start=6000,end=6030});
      d.sessions.Add(new Session{id="b",start=7000,end=10600});
      Check(Tray.IdleTitle(d,5000,18000)=="Playtick · Сегодня 1 ч 1 мин · 2 игры","Tray clips overnight play and counts distinct games");
      Check(Tray.IdleTitle(d,10571,18000)=="Playtick · Сегодня 29 с · 1 игра","Tray shows short sessions");
      d.paused=true;
      Check(Tray.IdleTitle(d,5000,18000)=="Playtick · На паузе","Pause has priority over the daily tray total");
    }
    static void DetectTest() {
      var steam=new Steam(Program.Home);
      string root=Path.Combine(Program.Home,"steamapps");
      Directory.CreateDirectory(root);
      File.WriteAllText(Path.Combine(root,"appmanifest_730.acf"),"'appid' '730' 'installdir' 'CS' 'name' 'Counter-Strike 2'".Replace((char)39,(char)34));
      var detector=new Detector(steam);
      var identify=typeof(Detector).GetMethod("Identify",priv);
      var rules=new List<Rule>();
      Func<string,string,string> get=(exe,path)=>{
        var p=identify.Invoke(detector,new object[]{exe,path,rules});
        return p.GetType().GetField("id").GetValue(p) as string;
      };
      string game=Path.Combine(root,"common","CS","bin","game.exe");
      Check(get("game",game)=="s730","Steam directory recognition");
      Check(get("CrashReportClient",game)==null,"Excludes Steam crash reporter");
      Check(get("UnityCrashHandler64",game)==null && get("crashpad_handler",game)==null,"Excludes engine diagnostics");
      var crashlands=Path.Combine(Program.Home,"launcher","Crashlands");
      typeof(Detector).GetMethod("AddFolder",priv).Invoke(detector,new object[]{crashlands,"Crashlands","gog"});
      Check(get("Crashlands",Path.Combine(crashlands,"Crashlands.exe"))!=null,"Games containing Crash are not crash handlers");
      Check(get("game",game.Replace(@"\CS\",@"\CS2\"))==null,"No shared folder prefix collision");
      Check(get("VALORANT-Win64-Shipping","")=="valorant","Catalog detection without path");
      Check(get("AlanWake2","")==Detector.Id("Alan Wake 2") &&
        new GameKeys(null).Resolve("Alan Wake II")==Detector.Id("Alan Wake 2"),"Alan Wake 2 keeps existing library IDs");
      string art=Path.Combine(Program.Home,"appcache","librarycache","42");
      string localized=Path.Combine(art,"logo_russian.png");
      string hires=Path.Combine(art,new string('a',40),"logo_2x.png");
      Directory.CreateDirectory(Path.GetDirectoryName(hires));
      File.WriteAllText(localized,"");
      Check(steam.Logo("s42")==localized,"Recognize localized Steam logos");
      File.WriteAllText(Path.Combine(art,"logo.png"),"");
      File.WriteAllText(hires,"");
      Check(new Steam(Program.Home).Logo("s42")==hires,"Prefer high-density artwork in cache subfolders");
      rules.Add(new Rule{id="custom",path=game,name="Mine"});
      Check(get("game",game)=="custom","Manual game takes priority");
      Check(get("VALORANT-Win64-Shipping",game)=="custom","Manual rule overrides built-in");
      Check(get("App-Win64-Shipping",@"C:\Games\Example\bin\App-Win64-Shipping.exe")==Detector.Id("Example"),"Engine detection");
      Func<string,string,string> platform=(exe,path)=>{
        var p=identify.Invoke(detector,new object[]{exe,path,rules});
        return p.GetType().GetField("source").GetValue(p) as string;
      };
      Check(platform("game",game)=="steam","Manual Steam path retains its platform");
      Check(platform("game",Path.Combine(EpicLibrary.Root,"games","Azure","game.exe"))=="epic","Epic JSONL install folder detection");
      Check(platform("RocketLeague",@"Q:\Epic Games\RL\RocketLeague.exe")=="epic","Epic Games path");
      Check(platform("Cyberpunk2077",@"Q:\GOG Games\CP\Cyberpunk2077.exe")=="gog","GOG path");
      Check(platform("VALORANT-Win64-Shipping",@"Q:\Riot Games\Valorant\game.exe")=="riot","Riot path");
      Check(platform("Minecraft.Windows",@"Q:\XboxGames\Minecraft\game.exe")=="xbox","Xbox path");
      Check(platform("TS4",@"Q:\EA Games\Sims\TS4.exe")=="ea","EA path");
      Check(platform("GTA5",@"Q:\Rockstar Games\GTA\GTA5.exe")=="rockstar","Rockstar path");
      Check(platform("RainbowSix",@"Q:\Ubisoft Game Launcher\games\R6\RainbowSix.exe")=="ubi","Ubisoft path");
      var retail=Path.Combine(Program.Home,"launcher","Call of Duty");
      typeof(Detector).GetMethod("AddFolder",priv).Invoke(detector,new object[]{retail,"Call of Duty","bnet"});
      string cod=Path.Combine(retail,@"_retail_\cod.exe");
      Check(get("cod",cod)=="s1938090" && platform("cod",cod)=="bnet","Battle.net CoD shares the card, not the Steam source");
      Check(get("codCrashHandler",cod)==null && get("CODBrokerInstaller",cod)==null && get("CODSecureAttestationWizard",cod)==null,"CoD utilities do not start playtime");
      Check(get("FortniteClient-Win64-Shipping",@"Q:\XboxGames\Fortnite\game.exe")=="fortnite" &&
        platform("FortniteClient-Win64-Shipping",@"Q:\XboxGames\Fortnite\game.exe")=="xbox","Explicit install path takes precedence over Fortnite's default");
      var data=new Data {steam=false};
      data.AddGame("qa","Own process");
      data.rules.Add(new Rule{id="qa",name="Own process",path=Application.ExecutablePath});
      var first=detector.Scan(data);
      var second=detector.Scan(data);
      Check(first.ContainsKey("qa") && second.ContainsKey("qa") &&
        String.Equals(detector.images["qa"],Application.ExecutablePath,StringComparison.OrdinalIgnoreCase),
        "Current-session rule matches both a fresh and a cached process");
      data.rules.Clear();
      detector.Refresh();
      Check(!detector.Scan(data).ContainsKey("qa"),"Refreshing rules invalidates process recognition");
      data.AddGame("merged","Test Galaxy +");
      data.games["merged"].steamId="s812123";
      data.rules.Add(new Rule{id="s812123",name="Test Galaxy +",path=Application.ExecutablePath});
      detector.Refresh();
      typeof(Detector).GetMethod("AddFolder",priv).Invoke(detector,new object[]{Program.Home,"Test Galaxy +","steam"});
      var matches=detector.Scan(data);
      Check(matches.ContainsKey("merged") && !matches.ContainsKey("s812123") && detector.sources["merged"]=="steam",
        "Steam process still resolves to its existing cross-store card");
    }
    static void StorageTest(){
      var folder=Path.Combine(Program.Home,"save");
      var store=new Store(folder);
      var d=new Data();
      var t=new Tracker(d);
      var found=new Dictionary<string,string>{{"a","A"},{"b","B"}};
      t.Tick(100,found);
      found.Remove("a"); t.Tick(108,found);
      t.Tick(109,found);
      found.Clear();t.Tick(110,found);
      Check(d.sessions.Count==2 && d.sessions.Sum(s=>s.end-s.start)==18,"Parallel sessions keep independent times");
      store.Write(d);store.Write(d);
      var file=Path.Combine(folder,"statistics.json");
      File.WriteAllText(file,"{");
      Check(store.Read().sessions.Count==2,"Read backup after malformed primary");
      var recovered=store.Read();
      store.Write(recovered);
      File.WriteAllText(file,"{");
      try {Check(store.Read().sessions.Count==2,"Keep valid backup after first recovered save");}
      catch(InvalidDataException){Check(false,"Keep valid backup after first recovered save");}
      Check(Widget.Format(3661)=="01:01:01","Overlay duration");
      Check(Widget.DisplayTime(0)=="00:00" && Widget.DisplayTime(3599)=="59:59" &&
        Widget.DisplayTime(3600)=="1:00:00" && Widget.DisplayTime(360000)=="100:00:00",
        "Compact overlay grows only when the hour changes width");
      Program.CacheIcon("qa",Application.ExecutablePath);
      Check(File.Exists(Program.IconPath("qa")),"EXE icon");
      var sourceStore=new Store(Path.Combine(Program.Home,"corrupt-import"));
      var imported=new Data();
      imported.AddGame("fortnite","Fortnite");
      imported.games["fortnite"].imports=new Dictionary<string,Counter>{{"epic",new Counter{extra=3456}}};
      sourceStore.Write(imported);
      imported.games["fortnite"].imports["epic"]=null;
      sourceStore.Write(imported);
      var restored=sourceStore.Read().games["fortnite"].imports["epic"];
      Check(restored!=null && restored.extra==3456,"Invalid null store counters use the intact backup");
    }
    static void CheckClock(){
      var d=new Data();
      var t=new Tracker(d);
      var running=new Dictionary<string,string>{{"fortnite","Fortnite"}};
      var stopped=new Dictionary<string,string>();
      var clock=new[]{new Played{name="Fortnite",source="epic",seconds=600}};
      t.Merge(clock);
      t.Tick(100,running);
      t.Tick(114,running);
      clock[0].seconds+=14;
      t.Merge(clock);
      Check(!t.SetManual("fortnite",null,"epic",800) && d.games["fortnite"].imports["epic"].extra==600,
        "Active games defer imports and reject edits to their totals");
      t.Tick(300,running);
      Check(t.active.Count==1 && t.active["fortnite"].start==300 && d.sessions[0].end==114,
        "A sleep gap closes the old session at its last observed timestamp");
      t.Tick(312,running);
      t.Tick(290,running);
      t.Tick(299,stopped);
      Check(t.active.Count==0 && d.sessions.Count==3 && d.sessions.Sum(s=>s.end-s.start)==35 &&
        d.sessions.All(s=>s.end>s.start),"Clock rollback does not count negative time or discard the checkpoint");
      t.Tick(310,running);t.Tick(310,stopped);
      Check(d.sessions.Count==3,"A zero-duration start and stop adds no history row");
      clock[0].seconds=635;t.Merge(clock);t.Merge(clock);
      Check(d.games["fortnite"].imports["epic"].extra==600,"Delayed store clocks cannot double count measured sessions");
      Check(!t.SetManual(null,"Sample","bogus",60) && !t.SetManual(null,"Sample","xbox",-1)
        && !t.SetManual(null,"Sample","xbox",0) && d.games.Count==1,"Invalid manual data cannot create phantom cards");
      Check(Widget.Format(3599)=="00:59:59" && Widget.Format(3600)=="01:00:00" &&
        Widget.Format(86400)=="24:00:00","Widget has no hour or day rollover error");
    }
    static void CheckStores(){
      var db=Galaxy.FileName;
      var original=File.GetLastWriteTimeUtc(db);
      var galaxy=Galaxy.Read(db);
      Check(original==File.GetLastWriteTimeUtc(db),"Galaxy opened read-only");
      Check(!galaxy.Any(r=>r.steamId=="s431960" || r.steamId=="s228980"),"Steam utility mirrors are also excluded from Galaxy");
      // Isolate failures above from the independent title and arithmetic checks.
      galaxy=galaxy.Where(r=>r.steamId!="s431960" && r.steamId!="s228980").ToList();
      Check(galaxy.Count==9,"Galaxy filters unsupported, empty and malformed rows");
      Check(galaxy.First().steamId=="s812123" && galaxy.First().seconds==7200,"Galaxy Steam app id, minute conversion");
      Check(galaxy.Single(r=>r.name=="TEST Galaxy +").seconds==2700,"Galaxy release de-duplication, original titles");
      Check(galaxy.Any(r=>r.name=="Just a string"),"Galaxy scalar title");
      Check(galaxy.Select(r=>r.Platform).Distinct().OrderBy(x=>x).SequenceEqual(new[]{"bnet","ea","epic","gog","steam","ubi","xbox"}),"Galaxy platform normalization");
      var epic=new EpicLibrary(EpicLibrary.Root);
      var d=new Data {epicAccount=new string('a',32)};
      var rows=epic.Read(d);
      Check(rows.Count==1 && rows[0].name=="Test Galaxy +" && rows[0].seconds==3600,"Epic pinned account, omit DLC, Unreal Engine and foreign clocks");
      Check(rows[0].last==1735689600,"Epic last-played relationship");
      Check(epic.Read(d)==rows,"Unchanged Epic files reuse the last snapshot");
      Check(epic.Read(d,true)!=rows,"Manual Epic refresh bypasses the file cache");
      var other=epic.Read(new Data{epicAccount=new string('b',32)});
      Check(other.All(p=>p.seconds==8888) && epic.Read(d).Single().seconds==3600,"Epic cache is scoped to the pinned account");
      Check(epic.Read(new Data{epicAccount=new string('c',32)})==null,"Epic missing pinned account does not fall back");
      string cache=Path.Combine(EpicLibrary.Root,@"cache\prod\account",d.epicAccount);
      foreach (string file in new[]{Path.Combine(cache,"playtime-cache.json"),Path.Combine(cache,"library-cache.json"),
                                     Path.Combine(EpicLibrary.Root,"last-played.json")}) {
        var before=epic.Read(d);
        var stamp=File.GetLastWriteTimeUtc(file);
        File.SetLastWriteTimeUtc(file,stamp.AddSeconds(5));
        Check(epic.Read(d)!=before,"Epic detects changes to "+Path.GetFileName(file));
      }
      var installs=new List<string>();
      epic.Installations((path,title,exe)=>installs.Add(title));
      Check(installs.SequenceEqual(new[]{"Test Galaxy +"}),"Epic last install state, invalid paths, interrupted final line");
      var tracker=new Tracker(d);
      var steam=new[]{new Played{source="steam",steamId="s812123",name="Test: Galaxy +",seconds=7500}};
      tracker.Merge(rows);tracker.Merge(steam);tracker.Merge(galaxy);
      var game=d.games.Values.Single(g=>g.name=="Test: Galaxy +");
      string id=game.id;
      Check(d.games.Count==3 && game.steamId=="s812123","Match by title first, preserve Steam id, keep sequel separate");
      Check(game.extra==7500 && game.imports["epic"].extra==3600 && game.imports["galaxy:gog"].extra==2700,"Independent Steam, Epic and GOG baselines");
      Check(!tracker.Merge(rows) && !tracker.Merge(steam) && !tracker.Merge(galaxy),"Repeated imports stable");
      var found=new Dictionary<string,string>{{id,game.name}};
      var source=new Dictionary<string,string>{{id,"epic"}};
      tracker.Tick(100,found,source);tracker.Tick(110,found,source);
      source[id]="steam";tracker.Tick(115,found,source);
      tracker.Tick(134,found,source);tracker.Tick(140,new Dictionary<string,string>(),source);
      Check(d.sessions.Count==2 && d.sessions[0].source=="epic" && d.sessions[0].end-d.sessions[0].start==15 && d.sessions[1].source=="steam" && d.sessions[1].end-d.sessions[1].start==25,"Store switch splits a session exactly once");
      rows[0].seconds+=15;steam[0].seconds+=25;
      tracker.Merge(rows);tracker.Merge(steam);tracker.Merge(galaxy);
      Check(game.imports["epic"].extra==3600 && game.extra==7500 && game.imports["galaxy:gog"].extra==2700,"Store-reported sessions do not add twice");
      long total=d.sessions.Sum(s=>s.end-s.start)+new[]{game.extra,game.imports["galaxy:steam"].extra}.Max()+
        game.imports.GroupBy(p=>p.Key.Split(':').Last()).Where(x=>x.Key!="steam").Sum(x=>x.Max(y=>y.Value.extra));
      Check(total==7500+3600+2700+600+300+420+120+40,"All stores plus local measurements count once including Galaxy mirrors");
      Check(tracker.SetManual(id,null,"epic",7300) && game.imports["manual:epic"].extra==7285,"Manual clock subtracts only Epic sessions");
      Check(tracker.SetManual(id,null,"epic",0) && !game.imports.ContainsKey("manual:epic") && game.imports["epic"].extra==3600,"Remove manual clock without deleting import");
      var store=new Store(Path.Combine(Program.Home,"roundtrip"));store.Write(d);
      var saved=store.Read();
      Check(saved.games[id].steamId=="s812123" && saved.sessions[1].source=="steam" && saved.games[id].imports.Count==game.imports.Count,"Store identifiers survive restart");
      var duplicate=new Tracker(new Data());
      duplicate.Merge(new[]{new Played{name="A",steamId="s10",source="steam",seconds=100},new Played{name="A",steamId="s20",source="steam",seconds=100}});
      Check(duplicate.data.games.Count==2,"Do not combine distinct Steam ids with identical names");
      var cod=new Tracker(new Data());
      cod.Merge(new []{new Played{name="Call of Duty HQ",source="steam",steamId="s1938090",seconds=500},
        new Played{name="Call of Duty: Warzone 2.0",source="galaxy:bnet",seconds=200},
        new Played{name="Call of Duty 2",source="epic",seconds=100}});
      Check(cod.data.games.Count==2 && cod.data.games["s1938090"].imports["galaxy:bnet"].extra==200,
          "Known title aliases across Battle.net and Steam preserve numbered sequels");
      var local=new Tracker(new Data());
      var detected=new Dictionary<string,string>{{"a","A"}};
      var from=new Dictionary<string,string>{{"a","local"}};
      local.Tick(100,detected,from);
      local.Tick(112,new Dictionary<string,string>(),from);
      local.Merge(new[]{new Played{name="A",source="epic",seconds=200}});
      Check(local.data.games["a"].imports["epic"].extra==200 && local.data.sessions.Single().source=="local",
          "Explicitly local session is independent of identical title on Epic");
      var prior=new Data();
      prior.AddGame("fortnite","Fortnite");
      prior.sessions.Add(new Session {id="fortnite",start=1,end=61});
      var migration=new Tracker(prior);
      migration.Merge(new[]{new Played {source="epic",name="Fortnite",seconds=300}});
      Check(prior.games["fortnite"].imports["epic"].extra==240 && prior.sessions[0].source=="epic","Legacy Fortnite session credited to Epic once");
      foreach(string channel in new[]{"steam","galaxy:steam"}) {
        var old=new Data();
        var retry=new Tracker(old);
        retry.Merge(new[]{new Played{name="Steam #812123",steamId="s812123",source="steam",seconds=7500}});
        retry.Merge(rows);
        var epicId=old.games.Values.Single(g=>g.name=="Test Galaxy +").id;
        old.rules.Add(new Rule{id=epicId,name="Test Galaxy +",path=Path.Combine(Program.Home,"game.exe")});
        retry.Tick(10,new Dictionary<string,string>{{epicId,"Test Galaxy +"}},new Dictionary<string,string>{{epicId,"epic"}});
        retry.Tick(14,new Dictionary<string,string>());
        var update=new[]{new Played{name="Test: Galaxy +",steamId="s812123",source=channel,seconds=7500}};
        retry.Merge(update);retry.Merge(rows);retry.Merge(update);
        var resolved=old.games.Values.FirstOrDefault(g=>g.id=="s812123"||g.steamId=="s812123");
        Check(old.games.Count==1 && resolved!=null && resolved.extra==7500 && resolved.imports!=null &&
            resolved.imports.ContainsKey("epic") && resolved.imports["epic"].extra==3615 &&
            old.rules.Single().id==resolved.id && old.sessions.Single().id==resolved.id &&
            !resolved.name.StartsWith("Steam #"),"Late title from "+channel+" unifies cards without losing rules or sessions");
      }
      var renamed=new Tracker(new Data());
      renamed.Merge(new[]{new Played{name="Steam #812123",steamId="s812123",source="steam",seconds=7500}});
      renamed.Merge(rows);
      var formerId=renamed.data.games.Values.Single(g=>g.name=="Test Galaxy +").id;
      renamed.Tick(100,new Dictionary<string,string>{{formerId,"Test Galaxy +"}},new Dictionary<string,string>{{formerId,"steam"}});
      renamed.Tick(115,new Dictionary<string,string>());
      var later=new[]{new Played{name="Test: Galaxy +",steamId="s812123",source="steam",seconds=7515}};
      renamed.Merge(later);renamed.Merge(later);
      Check(renamed.data.games.Count==1 && renamed.data.games.Values.Single().extra==7500,
          "Steam source on merged card does not get counted twice");
      var titles=new Tracker(new Data());
      titles.Merge(new[]{
        new Played{steamId="s1938090",name="Call of Duty®",source="steam",seconds=300},
        new Played{name="Call of Duty HQ",source="galaxy:bnet",seconds=120},
        new Played{steamId="s311210",name="Call of Duty®: Black Ops III",source="steam",seconds=90},
        new Played{name="Fortnite",source="epic",seconds=120},
        new Played{name="Fortnite Battle Royale",source="galaxy:xbox",seconds=60}
      });
      Check(titles.data.games.Count==3 && titles.data.games["s1938090"].imports["galaxy:bnet"].extra==120 &&
        titles.data.games["s311210"].extra==90 && titles.data.games["fortnite"].imports.Count==2,
        "Cross-launcher aliases for CoD and Fortnite keep separate releases distinct");
    }
    static void Measure(string name,int count,Action run) {
      run();
      var samples=new List<double>();
      long total=0;
      var domain=AppDomain.CurrentDomain;
      for (int n=0;n<3;n++) {
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        long start=domain.MonitoringTotalAllocatedMemorySize;
        var clock=System.Diagnostics.Stopwatch.StartNew();
        for (int i=0;i<count;i++) run();
        clock.Stop();
        total+=domain.MonitoringTotalAllocatedMemorySize-start;
        samples.Add(clock.Elapsed.TotalMilliseconds/count);
      }
      samples.Sort();
      Console.WriteLine("{0}: {1:f3} ms/op, {2:f1} KiB/op managed",name,samples[1],total/(3.0*count*1024));
    }
    static void Benchmark() {
      AppDomain.MonitoringIsEnabled=true;
      var vdf=new System.Text.StringBuilder("'UserLocalConfigStore' { 'Software' { 'Valve' { 'Steam' { 'apps' {");
      for (int i=0;i<1000;i++)
        vdf.Append("'").Append(90000000+i).Append("' { 'Playtime' '200' 'LastPlayed' '1700000000' 'cloud' { 'Playtime' '400' } 'Settings' 'other' }");
      string input=vdf.Append("} } } } }").ToString().Replace((char)39,(char)34);
      Measure("Parse Steam VDF, 1000 games",10,()=>Steam.ParseTimes(input));
      Config("90000000300",30,10);
      var tray=(Tray)FormatterServices.GetUninitializedObject(typeof(Tray));
      tray.steam=new Steam(Program.Home);
      tray.detector=new Detector(tray.steam);
      typeof(Tray).GetMethod("Profile",priv).Invoke(tray,null);
      var data=tray.data;
      data.steam=false;
      data.epic=data.galaxy=true;
      data.epicAccount=new string('a',32);
      for (int i=0;i<500;i++) {
        string id="s"+(90000000+i);
        data.AddGame(id,"Test title "+i);
        for (int j=0;j<4;j++) data.sessions.Add(new Session{id=id,start=j*200,end=j*200+60});
      }
      using (var menu=new TrayMenu(tray)) {
        typeof(Tray).GetField("menu",priv).SetValue(tray,menu);
        Measure("Unchanged Epic + Galaxy sync, 500 games / 2000 sessions",20,()=>tray.Sync(false));
        Check(tray.epicStatus=="ok" && tray.galaxyStatus=="ok","Benchmark uses both fixture launchers");
      }
      Measure("Scan, idle",50,()=>tray.detector.Scan(data));
      data.rules.Add(new Rule{id="s90000000",name="Test title 0",path=Application.ExecutablePath});
      tray.detector.Refresh();
      Check(tray.detector.Scan(data).ContainsKey("s90000000"),"Benchmark recognizes own test process by rule");
      Measure("Scan, 500 games + known process",50,()=>tray.detector.Scan(data));
    }
    [STAThread] public static int Main(string[] args) {
      Program.Home=AppDomain.CurrentDomain.BaseDirectory;
      Directory.CreateDirectory(Program.Home);
      typeof(EpicLibrary).GetField("Root").SetValue(null,Path.Combine(Program.Home,"epic"));
      typeof(Galaxy).GetField("FileName").SetValue(null,Path.Combine(Program.Home,"galaxy-fixture.db"));
      typeof(Xbox).GetField("FileName").SetValue(null,Path.Combine(Program.Home,"xbox.db"));
      XboxQa.Run(Check);
      if (args.Contains("--benchmark")) { Benchmark();return fails; }
      TraySummaryTest();StorageTest();DetectTest();ProfileTest();CheckStores();CheckClock();
      Console.WriteLine("{0}/{1} checks passed",checks-fails,checks);
      return fails;
    }
  }
}

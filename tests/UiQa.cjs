// node tests/UiQa.cjs — deterministic UI checks without launching Windows or reading a Steam profile.
// Real WebView rendering and PNG decoding are covered by Check.cs.
const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const ui = path.join(__dirname, '../ui');
const read = file => fs.readFileSync(path.join(ui,file),'utf8');
const scripts = [...read('index.html').matchAll(/<script src="\/([^"]+)"/g)]
    .map(([,file])=>new vm.Script(read(file),{filename:file}));
const noon = new Date(2026,0,9,12).getTime() / 1000;
const midnight = new Date(2026,0,9).getTime() / 1000;
const game = (id,extra=0) => ({id,name:id,extra,last:0});
test('artwork keeps its aspect ratio and never enlarges a raster source',()=>{
    const f=fixture();
    assert.ok(f.run('(()=>{const tiny=surface(71,104);return fitLogo(tiny,500,260)===tiny})()'));
    assert.equal(f.run('(()=>{const mark=fitLogo(surface(1280,720),160,100);return mark.width+"x"+mark.height})()'),'160x90');
    assert.equal(f.run('(()=>{const mark=fitLogo(surface(680,960),280,138);return mark.width+"x"+mark.height})()'),'98x138');
});
const session = (id,start,end) => ({id,start,end});

function fixture(data={}) {
    const listeners = {}, nodes = new Map(), sent = [];
    let time = noon, tick;
    const fakeNode = () => ({
        handlers:{}, addEventListener(key,fn){this.handlers[key]=fn},
        dispatch(key){this.handlers[key]?.({target:this})}, querySelectorAll(){return []}, querySelector(){return null},
        showModal(){ this.open=true }, close(){this.open=false}, classList:{toggle(){},add(){},remove(){}},
        append(child){ this.child=child }, focus(){}, dataset:{}, innerHTML:'',value:''
    });
    function node(selector){
        if(!nodes.has(selector)) nodes.set(selector,fakeNode());
        return nodes.get(selector);
    }
    const document = {
        documentElement:fakeNode(), body:fakeNode(), querySelectorAll:()=>[],
        querySelector:s=>s.startsWith('#content ')?null:node(s),
        addEventListener:(key,handler)=>listeners[key]=handler,
        fonts:{load:async()=>{},ready:Promise.resolve()},
        createElement(tag){
            assert.equal(tag,'canvas');
            const out={labels:[],boxes:[],toDataURL:()=> 'data:image/png;base64,PNG'};
            const ctx={save(){},restore(){},translate(){},scale(){},fillRect(){},drawImage(){},stroke(){},clip(){},
                createLinearGradient(){return {addColorStop(){}}},
                beginPath(){},roundRect(x,y,w,h){out.boxes.push({x,y,w,h})},
                measureText(s){return {width:s.length*15}},fillText(s){out.labels.push(s)}};
            out.getContext=()=>ctx;
            return out;
        }
    };
    const webview={postMessage:m=>sent.push(m), addEventListener:(key,fn)=>listeners[key]=fn};
    const context=vm.createContext({
        document, window:{chrome:{webview}}, console,matchMedia:()=>({matches:false}),
        setInterval(fn){tick=fn}, setTimeout(){}, clearTimeout(){},
        Date:class extends Date {
            constructor(...args){super(...(args.length?args:[time*1000]))}
            static now(){return time*1000}
        },
        IntersectionObserver:class {observe(){} disconnect(){}},
        Image:class {async decode(){}},
        XMLSerializer:class {serializeToString(){return '<svg/>'}}
    });
    for(const script of scripts)script.runInContext(context);
    const run=code=>vm.runInContext(code,context);
    // Keep real poster layout, text and share flow. Only replace pixel and image work.
    run('lightField=()=>({});loadLogo=async()=>null');
    const push=state=>listeners.message({data:{type:'state',games:[],active:[],sessions:[],rules:[],
        steam:true,motion:true,paused:false,...state}});
    push(data);
    return { run,node,sent,push,advance(seconds){time+=seconds;tick()},
        click(a,attrs={}){listeners.click({target:{closest:()=>({dataset:{a,...attrs}})}})},
        key(key,options={}){listeners.keydown({key,preventDefault(){},...options})},
        message(data){listeners.message({data})},
        typeSearch(value){listeners.input({target:{id:'searchBox', value}})} };
}

test('update prompts use native state, explicit install and cancellation while playing',()=>{
    const f=fixture({update:{version:'1.1.0',status:'idle'}});
    const sheet=()=>f.node('#modal').innerHTML;
    const send=(status,latest='1.2.0')=>f.message({type:'update',update:{version:'1.1.0',latest,status}});
    f.click('settings');
    assert.doesNotMatch(sheet(),/updateBanner/);
    f.click('update',{key:'check'});
    assert.deepEqual({...f.sent.at(-1)},{action:'update',key:'check'});
    send('available');
    assert.match(sheet(),/Доступна версия 1\.2\.0/);
    assert.match(f.node('.controls [data-a="settings"]').title,/обновление/);
    f.click('update',{key:'install'});
    assert.deepEqual({...f.sent.at(-1)},{action:'update',key:'install'});
    send('downloading');
    assert.doesNotMatch(sheet(),/data-key="install"/);
    send('waiting');
    assert.match(sheet(),/после выхода из игры/);
    f.click('update',{key:'cancel'});
    assert.deepEqual({...f.sent.at(-1)},{action:'update',key:'cancel'});
    send('current',null);
    assert.doesNotMatch(sheet(),/updateBanner/);
    assert.equal(f.node('.controls [data-a="settings"]').title,'Настройки');
});
test('HTML scripts connect to the host, CSS fonts exist, empty state offers no export',()=>{
    const f=fixture();
    assert.equal(f.sent[0].action,'ready');
    assert.match(f.node('#content').innerHTML,/class="empty"/);
    assert.doesNotMatch(f.node('#heading').innerHTML,/data-a="share"/);
    for(const [,file] of read('style.css').matchAll(/url\(['"]?\/(fonts\/[^'")]+)/g)) {
        assert.ok(fs.statSync(path.join(ui,file)).size>0,file);
    }
});
test('opening a profile prefers Today for local sessions, including an overnight game',()=>{
    const gameA=game('A',3600);
    const f=fixture({profile:1,games:[gameA],sessions:[session('A',midnight-60,midnight+9)]});
    assert.equal(f.run('period'),1);
    assert.equal(f.run('current.total'),9);
    assert.match(f.node('#heading').innerHTML,/data-a="period">Сегодня/);
    f.push({profile:2,games:[{...gameA,last:noon}],sessions:[session('A',midnight-60,midnight)]});
    assert.equal(f.run('period'),0);
    assert.equal(f.run('current.total'),3660);
    f.push({profile:3,games:[gameA],sessions:[session('A',noon,noon)]});
    assert.equal(f.run('period'),0);
});
test('opening from the tray reuses the overview and resets transient views and filters',()=>{
    const f=fixture({profile:1,games:[game('A',3600)]});
    f.run('const firstView=current');
    f.message({type:'reopen',update:{status:'available',latest:'1.2.0'}});
    assert.ok(f.run('current===firstView'));
    assert.match(f.node('.controls [data-a="settings"]').title,/обновление/);
    f.run("go('catalog');search='demo';searching=true;expanded=true;launcher='steam';settings()");
    f.message({type:'reopen',update:{status:'current'}});
    assert.ok(f.run("tab==='home'&&!expanded&&!search&&!searching&&!launcher&&!modalKind"));
    assert.equal(f.run('current.total'),3600);
    f.push({profile:1,games:[game('A',3600)],sessions:[session('A',noon-90,noon)],reopen:true});
    assert.equal(f.run('period'),1);
    assert.equal(f.run('current.total'),90);
    f.advance(86400);
    f.message({type:'reopen'});
    assert.equal(f.run('period'),0);
    assert.equal(f.run('current.total'),3690);
});
test('first activity changes an open overview to Today once, including a session recorded while away',()=>{
    const data={profile:3,games:[game('A',3600)]};
    const f=fixture(data);
    const live=session('A',noon,noon);
    assert.equal(f.run('period'),0);
    f.push({...data,sessions:[live],active:[live]});
    assert.equal(f.run('period'),1);
    f.advance(90);
    assert.equal(f.run('current.total'),90);
    f.click('setPeriod',{p:'0'});
    f.push({...data,sessions:[session('A',noon,noon+90)]});
    assert.equal(f.run('period'),0);
    assert.equal(f.run('current.total'),3690);
    const other=fixture(data);
    other.click('history');
    other.push({...data,sessions:[session('A',noon-900,noon)]});
    assert.equal(other.run('tab'),'history');
    other.click('home');
    assert.equal(other.run('period'),1);
    assert.equal(other.run('current.total'),900);
});
test('first session waits for an open dialog and respects explicit filters',()=>{
    const data={profile:3,games:[game('A',3600)]};
    const fresh={...data,sessions:[session('A',noon-300,noon)]};
    const f=fixture(data);
    f.click('settings');
    f.push(fresh);
    assert.equal(f.run('modalKind'),'settings');
    f.click('dismiss');
    assert.equal(f.run('period'),1);
    const other=fixture(data);
    other.click('setPeriod',{p:'2'});
    other.push(fresh);
    assert.equal(other.run('period'),2);
});
test('all-time cards show measured time today above the total without adding store imports',()=>{
    const a=game('A',54000),b=game('B',86400);
    const data={games:[a,b],sessions:[
      {...session('A',midnight-60,midnight+1800),source:'epic'},
      {...session('A',noon-7200,noon),source:'steam'}
    ]};
    const f=fixture(data);
    const recent=()=>f.run("recentPlay(current.games.find(g=>g.id==='A'))");
    assert.equal(recent(),'');
    f.click('allTime');
    assert.equal(f.run('current.games[0].id'),'B');
    assert.equal(f.run('recentPlay(current.games[0])'),'');
    assert.equal(recent(),'Сегодня 2 часа 30 минут');
    assert.equal(f.run('current.games[1].seconds'),63060);
    f.click('setLauncher',{key:'epic'});
    assert.equal(recent(),'Сегодня 30 минут');
    f.click('setLauncher',{key:'steam'});
    assert.equal(recent(),'Сегодня 2 часа');
    f.push({...data,language:'en'});
    assert.equal(recent(),'Today 2 hours');
    f.advance(86400);
    assert.equal(recent(),'Yesterday 2 h 0 min');
});
test('yesterday and older dates total all sessions on the last played day, per launcher',()=>{
    const yesterday=+new Date(2026,0,8)/1000;
    const f=fixture({games:[game('A',54000)],sessions:[
        {...session('A',midnight-332,midnight),source:'bnet'},
        {...session('A',yesterday-3600,yesterday),source:'steam'},
        {...session('A',yesterday+60,yesterday+4899),source:'bnet'},
        {...session('A',yesterday+5000,yesterday+5060),source:'xbox'}
    ]});
    const label=()=>f.run('recentPlay(current.games[0])');
    assert.equal(label(),'Вчера 1 ч 27 мин');
    assert.equal(f.run('current.total'),54000+3600+5171+60);
    f.click('setLauncher',{key:'bnet'});
    assert.equal(label(),'Вчера 1 ч 26 мин');
    f.click('setLauncher',{key:'xbox'});
    assert.equal(label(),'Вчера 1 мин');
    f.click('setLauncher',{key:'bnet'});
    f.advance(86400);
    assert.match(label(),/^8 янв.* 1 ч 26 мин$/);
});
test('yesterday clips an overnight session and adds seconds before rounding',()=>{
    const start=+new Date(2026,0,8)/1000;
    const f=fixture({games:[game('A')],sessions:[
        session('A',start-3600,start+29),session('A',start+120,start+152)
    ]});
    assert.equal(f.run('recentPlay(current.games[0])'),'Вчера 1 мин');
    assert.equal(f.run('current.total'),3661);
});
test('live session caption advances by the second and resets at local midnight',()=>{
    const live=session('A',noon-1,noon);
    const f=fixture({games:[game('A',60)],active:[live],sessions:[live]});
    f.click('allTime');
    const label=()=>f.run('recentPlay(current.games[0])');
    assert.equal(label(),'Сегодня 1 секунда');
    f.advance(61);
    assert.equal(label(),'Сегодня 1 минута');
    f.advance(43200-61+2);
    assert.equal(label(),'Сегодня 2 секунды');
});
test('a just-started session opens Today and sync preserves manual period selection',()=>{
    const live=session('A',noon,noon);
    const data={profile:1, games:[game('A',3600)],sessions:[live],active:[live]};
    const f=fixture(data);
    assert.equal(f.run('period'),1);
    assert.ok(f.run('current.games[0].live'));
    f.run('period=0;render()');
    f.push(data);
    assert.equal(f.run('period'),0);
    assert.equal(f.run('current.total'),3600);
});
test('all-time imported seconds plus measured time, newest sessions first, Steam off',()=>{
    const f=fixture({games:[game('A',3600),game('B',600)],
        sessions:[session('A',midnight-30,midnight+20),session('B',noon-51,noon)]});
    f.run('period=0;render()');
    assert.equal(f.run('current.total'),4301);
    assert.equal(f.run('current.games[0].seconds'),3650);
    assert.equal(f.run('current.sessions[0].id'),'B');
    assert.equal(f.run('state.steam=false;stats().total'),101);
    assert.equal(f.run('stats().games[0].id'),'B');
});
test('one game combines independent clocks and drops mirrors of the same store',()=>{
    const cod={...game('s1938090',3600),name:'Call of Duty',imports:{
        'galaxy:steam':{extra:3580},'galaxy:bnet':{extra:400},'manual:bnet':{extra:600}}};
    const f=fixture({games:[cod],galaxy:true,sessions:[
      {...session(cod.id,midnight-80,midnight-50),source:'steam'},
      {...session(cod.id,midnight-30,midnight),source:'bnet'}]});
    assert.equal(f.run('current.games.length'),1);
    assert.equal(f.run('current.total'),4260);
    assert.equal(f.run('current.totals.steam'),3630);
    assert.equal(f.run('current.totals.bnet'),630);
    f.run('details("s1938090")');
    assert.match(f.node('#modal').innerHTML,/Steam[\s\S]*1 ч 0 мин[\s\S]*Battle\.net[\s\S]*10 мин/);
    assert.equal(f.run('state.steam=false;stats().total'),4240);
    assert.equal(f.run('state.galaxy=false;stats().total'),660);
    assert.equal(f.run('tab="history";stats().total'),60);
});
test('Epic + Xbox show together, filter applies to poster, dates use only local sessions',async()=>{
    const data={profile:3,epic:true,galaxy:true,games:[
        {...game('fortnite'),imports:{epic:{extra:1200,last:noon},'galaxy:epic':{extra:1200},'galaxy:xbox':{extra:720}}},
        game('second',600)
    ],sessions:[{...session('fortnite',noon-61,noon),source:'epic'}]};
    const f=fixture(data);
    assert.equal(f.run('current.total'),61);
    f.run('period=0;render()');
    assert.equal(f.run('current.total'),2581);
    assert.match(f.node('#heading').innerHTML,/Все лаунчеры[\s\S]*Epic Games[\s\S]*Xbox/);
    f.run('launcher="xbox";render()');
    assert.equal(f.run('current.games.length'),1);
    assert.equal(f.run('current.total'),720);
    assert.equal(f.run('current.games[0].last'),0);
    await f.run('share(false)');
    assert.ok(f.run('artwork.labels.includes("Всё время · Xbox")'));
    f.push({...data,profile:4});
    assert.equal(f.run('launcher'),'');
    assert.equal(f.run('tab="history";stats().total'),61);
    assert.equal(f.run('state.epic=false;state.galaxy=false;tab="home";period=0;stats().total'),661);
});
test('Xbox cache, Galaxy, manual hours and native playtime use one Xbox baseline per game',()=>{
    const data={profile:9,xbox:true,xboxStatus:'ok',galaxy:true,games:[
        {...game('s1938090',1800),imports:{xbox:{extra:7000},'galaxy:xbox':{extra:6900},'manual:xbox':{extra:6500}}}],
        sessions:[{...session('s1938090',midnight-300,midnight-100),source:'xbox'},
            {...session('s1938090',midnight-90,midnight-10),source:'bnet'}]};
    const f=fixture(data);
    assert.equal(f.run('current.games.length'),1);
    assert.equal(f.run('current.total'),9080);
    assert.equal(f.run('current.totals.xbox'),7200);
    assert.equal(f.run('current.totals.bnet'),80);
    assert.equal(f.run('current.totals.steam'),1800);
    f.click('setLauncher',{key:'xbox'});
    assert.equal(f.run('current.total'),7200);
    f.push({...data,xbox:false});
    assert.equal(f.run('current.total'),7100);
    f.push({...data,xbox:false,galaxy:false});
    assert.equal(f.run('current.total'),6700);
    assert.equal(f.run('tab="history";stats().total'),200);
});
test('an installed copy with no playtime is labelled without inventing hours',()=>{
    const f=fixture({installed:[{id:'s1938090',source:'bnet'}],games:[game('s1938090',3600)]});
    f.run('details("s1938090")');
    assert.match(f.node('#modal').innerHTML,/Battle\.net[\s\S]*Нет данных/);
    assert.equal(f.run('current.total'),3600);
    assert.equal(f.run('current.totals.bnet'),undefined);
});
test('Yesterday caps a live session at midnight, ignores imports and exports the actual date',async()=>{
    const active={...session('A',midnight-80,noon),source:'epic'};
    const f=fixture({language:'en',games:[game('A',4000)],active:[active],sessions:[
      {...session('A',midnight-86430,midnight-86400),source:'steam'},
      {...session('A',midnight-140,midnight-100),source:'steam'},active
    ]});
    f.click('setPeriod',{p:'5'});
    assert.equal(f.run('current.total'),120);
    assert.equal(f.run('current.sessions.length'),2);
    assert.ok(!f.run('current.games[0].live'));
    assert.equal(f.run('current.sessions[0].end'),midnight);
    f.advance(300);
    assert.equal(f.run('current.total'),120);
    f.click('setLauncher',{key:'epic'});
    assert.equal(f.run('current.total'),80);
    await f.run('share(false)');
    assert.ok(f.node('#preview').child.labels.includes('8 January 2026 · Epic Games'));
    f.key('с',{code:'KeyC',ctrlKey:true});
    assert.equal(f.sent.at(-1).action,'copy');
    assert.equal(f.sent.at(-1).png,'PNG');
    const sent=f.sent.length;
    f.click('dismiss');
    f.key('с',{code:'KeyC',ctrlKey:true});
    assert.equal(f.sent.length,sent);
});
test('history divides one launch into local days, keeping every second and one real session',()=>{
    const f=fixture({games:[game('A')],sessions:[session('A',midnight-60,midnight+65)]});
    f.click('history');f.click('allTime');
    const groups=f.run('historyDays(current.sessions)');
    assert.equal(groups.length,2);
    assert.equal(groups[0].hours[0],65);
    assert.equal(groups[1].hours[23],60);
    assert.equal(f.run('current.total'),125);
    assert.equal(f.run('current.sessions.length'),1);
    assert.match(f.node('#content').innerHTML,/23:59 — 24:00/);
    assert.match(f.node('#content').innerHTML,/00:00 — 00:01/);
});
test('game history uses an exact ID, returns to a scrolled expanded grid and respects filters',()=>{
    const a=game('A'),b=game('B');
    a.name=b.name='Shared title';
    const f=fixture({games:[a,b],sessions:[session('A',midnight-700,midnight-690),session('B',midnight-120,midnight-30)]});
    f.run("expanded=true;$('main').scrollTop=413;details('A')");
    f.click('gameHistory');
    assert.equal(f.run('tab'),'history');
    assert.equal(f.run('current.total'),10);
    assert.match(f.node('#content').innerHTML,/23:48:20 — 23:48:30/);
    f.click('showDay',{day:String(midnight-86400)});
    assert.equal(f.run('tab'),'home');
    assert.equal(f.run('period'),5);
    assert.equal(f.run('current.total'),10);
    assert.doesNotMatch(f.node('#heading').innerHTML,/data-a="back"/);
    f.key('ArrowLeft',{altKey:true});
    assert.equal(f.run('tab'),'history');
    f.key('Escape');
    assert.ok(f.run("tab==='home'&&expanded&&!search&&!exactGame&&!trail.length"));
    assert.equal(f.node('main').scrollTop,413);
    f.run("details('A')");f.click('gameHistory');f.typeSearch('Shared');
    assert.equal(f.run('current.total'),100);
    f.message({type:'reopen'});
    assert.ok(f.run("tab==='home'&&!trail.length&&!exactGame&&!search"));
});
test('selected day and its graph cover 23 and 25 hour local days at clock changes',()=>{
    for (const [month,day] of [[2,8],[2,29],[9,25],[10,1]]) {
        const start=+new Date(2026,month,day)/1000,end=+new Date(2026,month,day+1)/1000;
        const f=fixture({games:[game('Test')],sessions:[session('Test',start-3600,end+3600)]});
        f.click('history');
        f.click('showDay',{day:String(start)});
        assert.equal(f.run('current.total'),end-start);
        assert.equal(f.run('historyDays(current.sessions)[0].hours.reduce((a,b)=>a+b,0)'),end-start);
    }
});
test('local calendar boundaries clip sessions crossing midnight, 7/30 days and year',()=>{
    const f=fixture();
    for(const [index,date] of [[1,new Date(2026,0,9)],[2,new Date(2026,0,3)],[3,new Date(2025,11,11)],[4,new Date(2026,0,1)]]) {
        const d=+date/1000;
        f.run('period='+index);
        f.push({games:[game('A',5000)], sessions:[session('A',d-100,d),session('A',d-15,d+23)]});
        assert.equal(f.run('current.total'),23);
        assert.equal(f.run('current.sessions.length'),1);
        assert.equal(f.run('current.sessions[0].start'),d);
    }
});
test('calendar weeks keep their local midnight across spring and autumn clock changes',()=>{
    for (const [month,day] of [[2,9],[2,30],[3,6],[9,26],[10,2]]) {
        const f=fixture(),end=new Date(2026,month,day,12).getTime()/1000;
        const start=new Date(2026,month,day-6).getTime()/1000;
        f.advance(end-noon);
        f.click('setPeriod',{p:'2'});
        f.push({games:[game('Main')],sessions:[session('Main',start-120,start+42)]});
        assert.equal(f.run('current.total'),42);
        assert.equal(f.run('current.sessions[0].start'),start);
    }
});
test('multiple long sessions, Russian declension and duration formats',()=>{
    const f=fixture();
    assert.equal(f.run('formatted(47)'),'47 с');
    assert.equal(f.run('formatted(7200)'),'2 ч 0 мин');
    assert.equal(f.run('clock(360061)'), '100:01:01');
    assert.equal(f.run('[1,2,5,11,14,21,32,111].map(n=>plural(n,"а","б","в")).join("")'),'абвввабв');
});
test('switch languages in settings without losing period, launcher or session history',()=>{
    const data={profile:9,language:'ru',games:[game('Main',3600)],
        sessions:[{...session('Main',noon-61,noon),source:'steam'}]};
    const f=fixture(data);
    f.click('setPeriod',{p:'2'});
    f.click('setLauncher',{key:'steam'});
    f.click('settings');
    f.click('language',{key:'en'});
    assert.deepEqual({...f.sent.at(-1)},{action:'language',key:'en'});
    f.push({...data,language:'en'});
    assert.equal(f.run('document.documentElement.lang'),'en');
    assert.equal(f.run('modalKind'),'settings');
    assert.match(f.node('#modal').innerHTML,/Settings[\s\S]*Language[\s\S]*In-game timer/);
    assert.match(f.node('#modal').innerHTML,/data-key="en" aria-pressed="true"/);
    assert.match(f.node('#tabs').innerHTML,/Overview[\s\S]*History[\s\S]*Catalog/);
    assert.equal(f.run('scope()'),'7 days · Steam');
    assert.equal(f.run('current.total'),61);
    f.click('dismiss');
    f.click('details',{id:'Main'});
    assert.match(f.node('#modal').innerHTML,/Last played[\s\S]*9 January 2026[\s\S]*1 min · 1 session/);
    f.click('dismiss');
    f.click('history');
    assert.match(f.node('#heading').innerHTML,/1 session/);
    assert.match(f.node('#content').innerHTML,/9 January 2026/);
    f.click('settings');
    f.click('language',{key:'ru'});
    f.push(data);
    assert.equal(f.run('document.documentElement.lang'),'ru');
    assert.match(f.node('#modal').innerHTML,/Настройки/);
    assert.match(f.node('#heading').innerHTML,/1 сессия/);
    assert.equal(f.run('scope()'),'7 дней · Steam');
});
test('English launch uses English units, forms, plurals and shared PNG labels',async()=>{
    const f=fixture({language:'en',games:[game('Beta',3600360),game('Dash',61)]});
    assert.equal(f.run('formatted(47)'),'47 s');
    assert.equal(f.run('formatted(3600360)'),'1,000 h 6 min');
    assert.equal(f.run('gameNoun(1)+","+gameNoun(21)'),'game,games');
    assert.equal(f.run('sessionNoun(1)+","+sessionNoun(21)'),'session,sessions');
    assert.match(f.node('#heading').innerHTML,/2 games/);
    await f.run('share(false)');
    const labels=f.node('#preview').child.labels;
    for (const text of ['All time','2 games','1,000','h','min'])assert.ok(labels.includes(text),text);
    assert.match(f.node('#modal').innerHTML,/Share stats[\s\S]*Save PNG/);
    f.click('dismiss');
    f.click('settings');f.click('addHours');f.click('saveHours');
    assert.equal(f.node('#hoursError').textContent,'Enter a game title.');
    assert.doesNotMatch(f.node('#modal').innerHTML,/[а-яё]/i);
    f.click('dismiss');f.click('catalog');f.click('addGame');
    assert.match(f.node('#modal').innerHTML,/Choose an .exe file/);
    assert.doesNotMatch(f.node('#modal').innerHTML,/[а-яё]/i);
});
test('overview shows the top ten, but counting, sharing and search use every game',async()=>{
    const games=Array.from({length:15},(_,i)=>game('Title-'+(i+1),300+i));
    const f=fixture({games});
    const cards=()=>f.node('#content').innerHTML.match(/data-a="details"/g)?.length||0;
    assert.equal(cards(),10);
    assert.match(f.node('#content').innerHTML,/Показать ещё 5/);
    assert.equal(f.run('current.total'),4605);
    await f.run('share(false)');
    assert.ok(f.node('#preview').child.labels.includes('15 игр'));
    f.run('closeModal()');
    f.typeSearch('Title-2');
    assert.equal(cards(),1);
    assert.match(f.node('#content').innerHTML,/Title-2"/);
    assert.doesNotMatch(f.node('#content').innerHTML,/Показать ещё/);
    f.typeSearch('Title-');
    assert.equal(cards(),15);
    f.typeSearch('');
    f.push({games:games.slice(0,10)});
    assert.equal(cards(),10);
    assert.doesNotMatch(f.node('#content').innerHTML,/Показать ещё/);
});
test('overview pins the active card, keeps export ranked and only resets the daily total at midnight',()=>{
    const a=session('Alpha',noon-3,noon);
    const f=fixture({games:[game('Alpha'),game('Beta')],active:[a],sessions:[session('Beta',noon-50,noon-20),a]});
    f.run('period=1;go("home")');
    assert.equal(f.run('current.games[0].id'),'Alpha');
    assert.equal(f.run('stats(false).games[0].id'),'Beta');
    assert.equal(f.run('sessionClock(current.games[0].elapsed)'),'00:03');
    f.advance(34);
    assert.equal(f.run('current.games[0].id'),'Alpha');
    assert.equal(f.run('current.total'),67);
    f.advance(43200);
    assert.equal(f.run('current.total'),34);
    assert.equal(f.run('current.games.length'),1);
    assert.equal(f.run('sessionClock(current.games[0].elapsed)'),'12:00:37');
    f.click('setPeriod',{p:5});
    assert.equal(f.run('current.games.some(g=>g.live)'),false);
});
test('only the current session drives the card clock, including before and after the hour',()=>{
    const a=session('Alpha',noon-3599,noon);
    const data={games:[game('Alpha',3000),game('Beta',36000)],sessions:[session('Alpha',noon-7200,noon-3600),a]};
    const f=fixture({...data,widget:false,active:[a]});
    assert.equal(f.run('current.games[0].seconds'),7199);
    assert.equal(f.run('sessionClock(current.games[0].elapsed)'),'59:59');
    f.advance(1);
    assert.equal(f.run('sessionClock(current.games[0].elapsed)'),'1:00:00');
    f.click('allTime');
    assert.equal(f.run('current.games[0].seconds'),10200);
    assert.equal(f.run('sessionClock(current.games[0].elapsed)'),'1:00:00');
    f.push(data);
    assert.equal(f.run('current.games[0].id'),'Beta');
    assert.equal(f.run('current.games[1].live'),false);
});
test('corner controls follow the overlay setting and do not pause tracking',()=>{
    const f=fixture({widget:true,widgetCorner:'tr'});
    f.click('settings');
    assert.equal(f.node('#modal').innerHTML.match(/data-a="widgetCorner"/g).length,4);
    f.click('widgetCorner',{key:'bl'});
    assert.deepEqual({...f.sent.at(-1)},{action:'widgetCorner',key:'bl'});
    f.push({widget:true,widgetCorner:'bl',language:'en'});
    assert.match(f.node('#modal').innerHTML,/data-key="bl"[^>]+Bottom left[^>]+aria-pressed="true"/);
    f.push({widget:false});
    assert.doesNotMatch(f.node('#modal').innerHTML,/data-a="widgetCorner"/);
});
test('calendar rollover with no running games closes stale details and resets Today export',()=>{
    const f=fixture({games:[game('Main',36000)],sessions:[session('Main',noon-120,noon)]});
    f.click('details',{id:'Main'});
    assert.equal(f.node('#modal').open,true);
    f.advance(new Date(2026,0,10).getTime()/1000-noon);
    assert.equal(f.run('period'),1);
    assert.equal(f.run('current.total'),0);
    assert.equal(f.node('#modal').open,false);
    assert.doesNotMatch(f.node('#heading').innerHTML,/data-a="share"/);
    f.click('allTime');
    assert.equal(f.run('current.total'),36120);
});
test('with two simultaneous games only a selected store advances its displayed time',()=>{
    const steam={...session('SteamTitle',noon-60,noon),source:'steam'};
    const epic={...session('EpicTitle',noon-5,noon),source:'epic'};
    const f=fixture({games:[game('SteamTitle'),game('EpicTitle')],sessions:[steam,epic],active:[steam,epic]});
    f.click('setLauncher',{key:'epic'});
    f.click('details',{id:'EpicTitle'});
    f.advance(60);
    assert.equal(f.run('current.total'),65);
    assert.equal(f.run('selected.parts.epic.seconds'),65);
    assert.equal(f.run('current.totals.steam'),120);
    f.click('dismiss');f.click('setLauncher');
    assert.equal(f.run('current.total'),185);
    f.click('history');
    assert.equal(f.run('current.sessions.length'),2);
    assert.equal(f.run('current.total'),185);
});
test('search filters visible cards; game aliases are escaped and do not become markup',()=>{
    const f=fixture({games:[game('Beta',30),{...game('s3',100),name:'Steam #3',alias:'Новое <em>ИМЯ</em>'}]});
    f.typeSearch('ИМЯ');
    const html=f.node('#content').innerHTML;
    assert.ok(html.includes('Новое &lt;em&gt;'));
    assert.doesNotMatch(html,/<em>|Beta/);
    f.typeSearch('not found');
    assert.match(f.node('#content').innerHTML,/class="empty"/);
});
test('poster uses 1–5 cards, correct count, no boxes clipped or overlapping', async()=>{
    const f=fixture();
    for(const n of [1,2,3,4,5,8,121]){
        f.push({games:Array.from({length:n},(_,i)=>game('Test'+i,7201-i))});
        const p=await f.run('poster(current.games,current.total,periods[period])');
        assert.equal(p.width,1200);
        const distinct=[...new Map(p.boxes.map(b=>[b.x+":"+b.y,b])).values()];
        assert.equal(distinct.length,Math.min(n,5));
        assert.ok(!p.labels.includes('Test5'));
        assert.ok(p.labels.some(label=>label.startsWith(n+' игр')));
        for(const [i,b] of distinct.entries()){
            assert.ok(b.x>0&&b.y>0&&b.x+b.w<p.width&&b.y+b.h<p.height);
            for(const a of distinct.slice(0,i)){
                assert.ok(b.x>=a.x+a.w||a.x>=b.x+b.w||b.y>=a.y+a.h||a.y>=b.y+b.h);
            }
        }
    }
});
test('time on a single-game poster includes play after opening details',async()=>{
    const live=session('Game',noon-50,noon);
    const f=fixture({games:[game('Game')], sessions:[live], active:[live]});
    f.run('details("Game")');
    f.advance(15);
    await f.run('share(true)');
    assert.ok(f.node('#preview').child.labels.includes('мин'),f.node('#preview').child.labels.join(' '));
});
test('details do not keep displaying a live game after it ends',()=>{
    const live=session('Game',noon-50,noon);
    const f=fixture({games:[game('Game')], sessions:[live], active:[live]});
    f.run('details("Game")');
    f.push({games:[game('Game')], sessions:[live]});
    assert.doesNotMatch(f.node('#modal').innerHTML,/Сейчас/);
});
test('two sessions with equal start times have distinct update keys',()=>{
    const a=session('A',noon-100,noon),b=session('B',noon-100,noon);
    const f=fixture({games:[game('A'),game('B')],sessions:[a,b],active:[a,b]});
    f.run('go("history")');
    const keys=[...f.node('#content').innerHTML.matchAll(/data-session="([^"]+)"/g)].map(m=>m[1]);
    assert.equal(keys.length,2);
    assert.equal(new Set(keys).size,2,'timer selectors must include game identity');
});
test('only the current slice of an overnight session has a live timer in history',()=>{
    const s=session('A',midnight-120,noon);
    const f=fixture({games:[game('A')],sessions:[s],active:[s]});
    f.click('history');f.click('allTime');
    const list=f.node('#content').innerHTML;
    assert.equal(list.match(/data-session=/g).length,1);
    assert.ok(list.includes('data-from="'+midnight+'"'));
    assert.match(list,/23:58 — 24:00/);
    assert.match(list,/>00:02:00</);
    assert.match(list,/>12:00:00</);
});

test('catalog and overview accept process names with or without .exe',()=>{
    const f=fixture({games:[{...game('s730',120),name:'Counter-Strike 2'}]});
    f.run('catalog.set("s730",{id:"s730",name:"Counter-Strike 2",processes:["cs2"]})');
    for(const where of ['catalog','home']) {
        f.run('go("'+where+'")');
        for(const query of ['cs2','CS2.exe']) {
            f.typeSearch(query);
            assert.match(f.node('#content').innerHTML,/Counter-Strike 2/,where+' '+query);
        }
    }
});
test('search limits the total, visibility of export and contents of the poster',async()=>{
    const f=fixture({games:[game('Coop',90),game('Private',1200)]});
    f.typeSearch('COOP');
    assert.equal(f.run('current.total'),90);
    await f.run('share(false)');
    const labels=f.node('#preview').child.labels;
    assert.ok(labels.includes('Coop'));
    assert.ok(!labels.includes('Private'));
    f.run('closeModal()');
    f.typeSearch('No matches');
    assert.doesNotMatch(f.node('#heading').innerHTML,/data-a="share"/);
});
test('a change of Steam profile dismisses an old poster even while drawing',async()=>{
    const f=fixture({profile:'profile1',games:[game('Private',1200)]});
    const pending=f.run('share(false)');
    f.push({profile:'profile2',games:[game('Other',15)]});
    await pending;
    assert.ok(!f.node('#modal').open);
    assert.ok(!f.run('artwork'));
    assert.doesNotMatch(f.node('#content').innerHTML,/Private/);
});
test('the history tab shows only local sessions and exports their measured time',async()=>{
    const f=fixture({games:[game('Main',36000)],sessions:[session('Main',noon-11,noon)]});
    f.run('go("history");details("Main")');
    await f.run('share(true)');
    const labels=f.node('#preview').child.labels;
    assert.ok(labels.includes('11')&&!labels.includes('ч'),labels.join(' '));
});
test('switching stores, editing a search, navigating and resetting filters via UI actions',()=>{
    const fortnite={...game('fortnite'),imports:{epic:{extra:7200},'manual:xbox':{extra:3500}}};
    const f=fixture({epic:true,games:[fortnite,game('Dota',5400)],
        sessions:[{...session('fortnite',noon-20,noon),source:'epic'}]});
    f.click('setPeriod',{p:'0'});
    f.click('setLauncher',{key:'xbox'});
    assert.equal(f.run('current.total'),3500);
    f.click('search');f.typeSearch('Dota');
    assert.doesNotMatch(f.node('#heading').innerHTML,/data-a="share"/);
    f.click('setLauncher');
    assert.equal(f.run('current.total'),5400);
    f.key('Escape');
    assert.equal(f.run('current.total'),16120);
    f.click('history');
    assert.equal(f.run('current.sessions.length'),1);
    assert.equal(f.run('current.total'),20);
    assert.match(f.node('#content').innerHTML,/Epic Games/);
    f.click('catalog');
    assert.doesNotMatch(f.node('#heading').innerHTML,/data-a="share"/);
    f.click('home');f.click('setPeriod',{p:'1'});
    assert.equal(f.run('current.total'),20);
    f.click('setLauncher',{key:'steam'});
    assert.match(f.node('#content').innerHTML,/data-a="setLauncher"/);
    f.click('setLauncher');
    assert.equal(f.run('current.total'),20);
});
test('settings toggles retain the sheet on refresh, pause and sync dispatch distinct commands',()=>{
    const data={profile:9,steam:true,connected:true,epic:true,epicStatus:'ok',galaxy:true,galaxyStatus:'error'};
    const f=fixture(data);
    f.click('settings');
    assert.match(f.node('#modal').innerHTML,/Не удалось прочитать данные/);
    for (const key of ['autostart','widget','motion','steam','epic','galaxy','xbox']){
        f.click('toggle',{key});
        assert.deepEqual({...f.sent.at(-1)},{action:'toggle',key});
    }
    f.push({...data,steam:false,epic:false,galaxy:false});
    assert.equal(f.run('modalKind'),'settings');
    assert.doesNotMatch(f.node('#modal').innerHTML,/data-a="sync"/);
    f.click('dismiss');f.click('paused');
    assert.deepEqual({...f.sent.at(-1)},{action:'toggle',key:'paused'});
    f.push({...data,paused:true});
    assert.match(f.node('#tracking').innerHTML,/На паузе/);
    f.click('sync');
    assert.equal(f.sent.at(-1).action,'sync');
});
test('Xbox settings explain an empty cache or account mismatch in both languages',()=>{
    const data={steam:false,epic:false,galaxy:false,xbox:true,xboxStatus:'empty'};
    const f=fixture(data);
    f.click('settings');
    const modal=()=>f.node('#modal').innerHTML;
    assert.match(modal(),/Откройте статистику игры в приложении Xbox/);
    assert.match(modal(),/data-a="sync"/);
    f.push({...data,xboxStatus:'account'});
    assert.match(modal(),/Выбран другой профиль Xbox/);
    f.push({...data,language:'en',xboxStatus:'account'});
    assert.match(modal(),/A different Xbox profile is active/);
    f.push({...data,language:'en'});
    assert.match(modal(),/Open game stats in the Xbox app/);
    f.push({...data,language:'en',xboxStatus:'ok'});
    assert.match(f.node('#status').innerHTML,/data-a="sync"[^>]*>Xbox/);
    f.push({...data,language:'en',xbox:false});
    assert.doesNotMatch(modal(),/data-a="sync"|Open game stats/);
});
test('manual hours reject invalid values, preserve the form, and send valid seconds once',()=>{
    const f=fixture();
    f.click('settings');f.click('addHours');
    f.node('#hoursSource').value='xbox';
    f.node('#hoursGame').value='   ';
    f.node('#hoursValue').value='2';f.node('#minutesValue').value='30';
    f.click('saveHours');
    assert.equal(f.node('#modal').open,true);
    f.node('#hoursGame').value='  Fortnite  ';
    for (const [hours,minutes] of [[-1,2],[0,60],[1,-1],[0,0],[1.5,20],[100000,0],[0,0.2]]){
        f.node('#hoursValue').value=String(hours);
        f.node('#minutesValue').value=String(minutes);
        f.click('saveHours');
        assert.equal(f.node('#modal').open,true);
    }
    assert.equal(f.sent.filter(m=>m.action==='hours').length,0);
    f.node('#hoursValue').value='2';f.node('#minutesValue').value='30';
    f.click('saveHours');
    assert.deepEqual({...f.sent.at(-1)},{action:'hours',source:'xbox',id:'',name:'Fortnite',seconds:'9000'});
});
test('manual editor switches platform baselines and deletion targets only the chosen platform',()=>{
    const data={games:[{...game('fortnite'),imports:{'manual:xbox':{extra:3500},epic:{extra:7200}}}],epic:true,
        sessions:[{...session('fortnite',midnight-100,midnight),source:'xbox'}]};
    const f=fixture(data);
    f.click('details',{id:'fortnite'});
    f.node('#hoursSource').value='xbox';
    f.click('addHours',{key:'xbox'});
    assert.equal(Number(f.node('#hoursValue').value),1);
    assert.equal(Number(f.node('#minutesValue').value),0);
    const del=f.node('[data-a="removeHours"]');
    assert.equal(del.hidden,false);
    f.node('#hoursSource').value='epic';f.node('#hoursSource').dispatch('change');
    assert.equal(del.hidden,true);
    assert.equal(Number(f.node('#hoursValue').value),2);
    f.node('#hoursSource').value='xbox';f.node('#hoursSource').dispatch('change');
    f.click('removeHours');
    assert.deepEqual({...f.sent.at(-1)},{action:'hours',id:'fortnite',name:'fortnite',source:'xbox',seconds:'0'});
});
test('editing a manual reading without changing the displayed minutes cannot discard recorded seconds',()=>{
    const f=fixture({games:[{...game('fortnite'),imports:{'manual:xbox':{extra:3600}}}],
        sessions:[{...session('fortnite',midnight-59,midnight),source:'xbox'}]});
    f.click('details',{id:'fortnite'});
    f.node('#hoursSource').value='xbox';
    f.click('addHours',{key:'xbox'});
    assert.equal(Number(f.node('#hoursValue').value),1);
    f.click('saveHours');
    const updates=f.sent.filter(m=>m.action==='hours');
    assert.ok(!updates.length || updates.at(-1).seconds==='3659',JSON.stringify(updates));
});
test('filtering out the live copy of a game cannot expose unusable edit actions',()=>{
    const live={...session('fortnite',noon-10,noon),source:'epic'};
    const data={games:[{...game('fortnite'),imports:{'manual:xbox':{extra:600}}}],
        sessions:[live],active:[live]};
    const f=fixture(data);
    f.click('setPeriod',{p:'0'});f.click('setLauncher',{key:'xbox'});
    f.click('details',{id:'fortnite'});
    assert.equal(f.run('selected.seconds'),600);
    assert.doesNotMatch(f.node('#modal').innerHTML,/data-a="addHours"/);
    f.push({...data,active:[]});
    assert.match(f.node('#modal').innerHTML,/data-a="addHours"/);
});
test('active game is protected in settings and a rejected time entry stays editable',()=>{
    const live={...session('s1938090',noon-9,noon),source:'steam'};
    const f=fixture({games:[{...game(live.id),name:'Call of Duty®'}],sessions:[live],active:[live]});
    f.click('settings');f.click('addHours');
    f.node('#hoursSource').value='bnet';
    f.node('#hoursGame').value='call of duty';
    f.node('#hoursValue').value='12';
    f.click('saveHours');
    assert.match(f.node('#hoursError').textContent,/Закройте игру/);
    assert.equal(f.sent.filter(m=>m.action==='hours').length,0);
    f.node('#hoursGame').value='Example';
    f.click('saveHours');
    f.message({type:'hoursResult',error:'Проверьте время'});
    assert.equal(f.node('#modal').open,true);
    assert.equal(f.node('#hoursValue').value,'12');
    assert.equal(f.node('#hoursError').textContent,'Проверьте время');
    f.message({type:'hoursResult',error:'',message:'Время сохранено'});
    assert.equal(f.node('#modal').open,false);
});
test('only a manual reading that contributes to total is labelled manual',()=>{
    const f=fixture({games:[{...game('g',36000),imports:{'manual:steam':{extra:7200}}}]});
    f.click('details',{id:'g'});
    assert.doesNotMatch(f.node('#modal').innerHTML,/вручную/);
    assert.match(f.node('#modal').innerHTML,/data-key="steam"/);
    f.push({games:[{...game('g',1200),imports:{'manual:steam':{extra:7200}}}]});
    assert.match(f.node('#modal').innerHTML,/вручную/);
});
test('sleeping until the same day number next month resets Today without a running game',()=>{
    const f=fixture({games:[game('g')],sessions:[session('g',noon-90,noon)]});
    assert.equal(f.run('current.total'),90);
    f.advance((+new Date(2026,1,9,12)-+new Date(2026,0,9,12))/1000);
    assert.equal(f.run('current.total'),0);
});
test('Ctrl+F opens search on the Russian keyboard layout',()=>{
    const f=fixture({games:[game('Game',100)]});
    f.key('а',{code:'KeyF',ctrlKey:true});
    assert.equal(f.run('searching'),true);
    assert.match(f.node('#heading').innerHTML,/id="searchBox"/);
    f.node('.popup').hidden=true;
    f.key('Escape');
    assert.equal(f.run('searching'),false);
});
test('closed or failed export cannot reopen a modal, copying and saving use the displayed PNG', async()=>{
    const f=fixture({games:[game('Title',200)]});
    const pending=f.run('share(false)');
    f.click('dismiss');f.click('settings');
    await pending;
    assert.equal(f.run('modalKind'),'settings');
    assert.equal(f.run('!!artwork'),false);
    f.click('dismiss');
    await f.run('share(false)');
    for(const action of ['copy','save']){
        f.click(action);
        assert.deepEqual({...f.sent.at(-1)},{action,png:'PNG'});
    }
    f.click('dismiss');
    await f.run('poster=async()=>{throw new Error("unavailable")}; share(false)');
    assert.equal(f.node('#modal').open,false);
    assert.equal(f.run('!!artwork'),false);
    assert.match(f.node('#toast').textContent,/Не удалось/);
});
test('catalog keeps EXEs searchable and in tooltips and details, without a second line or arrows',()=>{
    const f=fixture();
    f.message({type:'catalog',items:[{id:'one',name:'A & B',processes:['demo','demo64']},{id:'two',name:'Other',processes:[]}]});
    f.click('catalog');
    f.typeSearch('Demo64.exe');
    assert.match(f.node('#heading').innerHTML,/1 игра/);
    const html=f.node('#content').innerHTML;
    assert.match(html,/title="A &amp; B · demo\.exe, demo64\.exe"/);
    assert.match(html,/aria-haspopup="dialog"/);
    assert.doesNotMatch(html,/<svg|<h3/);
    assert.equal(html.replace(/<[^>]*>/g,'').trim(),'A &amp; B');
    f.click('entry',{id:'one'});
    assert.match(f.node('#modal').innerHTML,/demo\.exe, demo64\.exe/);
});
test('catalog binding uses the chosen name, handles late file responses and sends no local path',()=>{
    const f=fixture();
    f.message({type:'catalog',items:[{id:'one',name:'Stardust',processes:['dust']}]});
    f.click('catalog');f.click('entry',{id:'one'});f.click('bind');f.click('pick');
    assert.equal(f.sent.at(-1).action,'pick');
    f.message({type:'picked',file:'dust.exe',name:'dust'});
    assert.equal(f.node('#gameName').value,'Stardust');
    f.click('add');
    assert.deepEqual({...f.sent.at(-1)},{action:'add',name:'Stardust'});
    f.click('addGame');f.click('pick');f.click('dismiss');
    f.message({type:'picked',file:'another.exe',name:'another'});
    assert.equal(f.node('#modal').open,false);
    assert.equal(f.sent.filter(m=>m.action==='add').length,1);
});

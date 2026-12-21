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
        document, window:{chrome:{webview}}, console,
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
test('an installed copy with no playtime is labelled without inventing hours',()=>{
    const f=fixture({installed:[{id:'s1938090',source:'bnet'}],games:[game('s1938090',3600)]});
    f.run('details("s1938090")');
    assert.match(f.node('#modal').innerHTML,/Battle\.net[\s\S]*Нет данных/);
    assert.equal(f.run('current.total'),3600);
    assert.equal(f.run('current.totals.bnet'),undefined);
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
test('new live activity crosses ranks and a day change resets Today',()=>{
    const a=session('Alpha',noon-3,noon);
    const f=fixture({games:[game('Alpha'),game('Beta')],active:[a],sessions:[session('Beta',noon-50,noon-20),a]});
    f.run('period=1;go("home")');
    assert.equal(f.run('current.games[0].id'),'Beta');
    f.advance(34);
    assert.equal(f.run('current.games[0].id'),'Alpha');
    assert.equal(f.run('current.total'),67);
    f.advance(43200);
    assert.equal(f.run('current.total'),34);
    assert.equal(f.run('current.games.length'),1);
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
    const a=session('A',noon-100,noon-40),b=session('B',noon-100,noon);
    const f=fixture({games:[game('A'),game('B')],sessions:[a,b],active:[b]});
    f.run('go("history")');
    const spans=[...f.node('#content').innerHTML.matchAll(/<span [^>]*data-session[^>]*>/g)].map(m=>m[0]);
    assert.ok(new Set(spans).size===spans.length,'timer selectors must include game identity');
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
    for (const key of ['autostart','widget','motion','steam','epic','galaxy']){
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

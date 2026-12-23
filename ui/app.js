'use strict';
const $=s=>document.querySelector(s), $$=s=>[...document.querySelectorAll(s)];
const send=(action,params={})=>window.chrome.webview.postMessage({action,...params});
const esc=s=>String(s).replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'})[c]);
const shorten=(s,n)=>s.length>n?s.slice(0,n-1)+'…':s;
const plural=(v,a,b,c)=>v%100>10&&v%100<15?c:v%10===1?a:v%10>=2&&v%10<=4?b:c;
const now=()=>Math.floor(Date.now()/1000);
const pad=n=>String(n).padStart(2,'0');
const clock=t=>[Math.floor(t/3600),Math.floor(t/60)%60,t%60].map(pad).join(':');
const sessionClock=t=>(t>=3600?Math.floor(t/3600)+':':'')+pad(Math.floor(t/60)%60)+':'+pad(t%60);
function tr(ru,en){return state?.language==='en'?en:ru}
const gameNoun=n=>tr(plural(n,'игра','игры','игр'),n===1?'game':'games');
const sessionNoun=n=>tr(plural(n,'сессия','сессии','сессий'),n===1?'session':'sessions');
const num=n=>n.toLocaleString(tr('ru-RU','en-GB')).replace(/\s/g,'\u202f');
let periods,tabs;
const platformNames={steam:'Steam',epic:'Epic Games',bnet:'Battle.net',xbox:'Xbox',gog:'GOG',ea:'EA app',
 ubi:'Ubisoft Connect',riot:'Riot Games',rockstar:'Rockstar',psn:'PlayStation'};
function applyLanguage(){
 document.documentElement.lang=tr('ru','en');
 periods=tr(['Всё время','Сегодня','7 дней','30 дней','Этот год','Вчера'],['All time','Today','7 days','30 days','This year','Yesterday']);
 tabs=[['home',tr('Обзор','Overview')],['history',tr('История','History')],['catalog',tr('Каталог','Catalog')]];
 platformNames.other=tr('Другой','Other');
 platformNames.local=tr('Без лаунчера','No launcher');
 const labels={
   settings:tr('Настройки','Settings'),minimize:tr('Свернуть','Minimize'),
   maximize:tr('Развернуть или восстановить','Maximize or restore'),close:tr('Скрыть в трей','Hide in tray')
 };
 for(const b of $$('.controls button'))b.title=labels[b.dataset.a];
}
let launcher='',exactGame='';
const trail=[];
const scope=()=>(period===yesterdayPeriod?date(startOfPeriod(period)):periodName())+(launcher?' · '+platformNames[launcher]:'');
const catalog=new Map();
const overviewLimit=10;
let expanded=false,pendingToday=false;
let state,tab='home',period=0,search='',searching=false,modalKind='',current,toastTimer,selected,artwork;
function formatted(t,html=false){
 const h=Math.floor(t/3600),m=Math.floor(t/60)%60;
 const pair=(v,u)=>html?`${num(v)}<small>${u}</small>`:`${num(v)} ${u}`;
 if(t>0&&t<60)return pair(t,tr('с','s'));
 return (h?pair(h,tr('ч','h'))+' ':'')+pair(m,tr('мин','min'))
}
function startOfPeriod(p){
 if(p===calendarPeriod)return calendarDay;
 if(p===yesterdayPeriod)return localDay(now(),-1);
 const d=new Date();d.setHours(0,0,0,0);
 if(!p)return 0;
 if(p===2)d.setDate(d.getDate()-6);
 if(p===3)d.setDate(d.getDate()-29);
 if(p===4)d.setMonth(0,1);
 return +d/1000
}
function initialPeriod(data){
 const midnight=startOfPeriod(1);
 // The stores' lifetime totals have no daily breakdown. Use measured sessions.
 const playedToday=data.active.length>0||data.sessions.some(s=>s.end>Math.max(s.start,midnight));
 return playedToday?1:0
}
function date(t,withYear=true){
 return new Date(t*1000).toLocaleDateString(tr('ru-RU','en-GB'),{day:'numeric',month:'long',year:withYear?'numeric':undefined})
}
const hhmm=t=>new Date(t*1000).toLocaleTimeString(tr('ru-RU','en-GB'),{hour:'2-digit',minute:'2-digit'});
function matches(g){
 if(exactGame)return g.id===exactGame;
 const query=search.trim().toLowerCase();
 if(!query)return true;
 const files=g.processes||catalog.get(g.id)?.processes||[];
 const custom=g.file||state.rules.find(r=>r.id===g.id)?.file;
 return [g.name,g.id,custom,...files.map(p=>p+'.exe')].join(' ').toLowerCase().includes(query)
}
const sessionKey=s=>s.id+'-'+s.start;
function part(g,key){
 if(!Object.hasOwn(platformNames,key))key='local';
 return g.parts[key]??={seconds:0,last:0,manual:false,manualWins:false}
}
function imported(g,key,counter){
 const [channel,platform=channel]=key.split(':');
 if(channel!=='manual'&&!state[channel])return;
 // Galaxy may mirror Steam or Epic. A manual entry is also a lifetime
 // reading, so the largest available baseline wins for the same store.
 const row=part(g,platform);
 const seconds=counter.extra||0;
 if(seconds>row.seconds||seconds===row.seconds&&channel!=='manual')row.manualWins=channel==='manual';
 row.seconds=Math.max(row.seconds,seconds);
 row.last=Math.max(row.last,counter.last||0);
 row.manual||=channel==='manual';
}
function stats(pinLive=tab==='home'){
 const from=startOfPeriod(period);
 const to=period===yesterdayPeriod||period===calendarPeriod?localDay(from,1):Infinity;
 const lifetime=tab==='home'&&!from;
 const byId=new Map();
 for(const g of state.games){
   const game={id:g.id,name:g.alias||g.name.replace(/[®™]/g,''),unknown:g.name.startsWith('Steam #'),
     seconds:0,last:0,latest:null,live:false,history:[],parts:{},legacy:g.extra||g.last?'steam':'local'};
   if(!matches(game))continue;
   byId.set(g.id,game);
   if(lifetime){
     if(g.extra||g.last)imported(game,'steam',g);
     for(const [key,counter] of Object.entries(g.imports||{}))imported(game,key,counter);
   }
 }
 const active=new Map(state.active.map(s=>[s.id,s.start]));
 const sessions=[];
 for(const s of state.sessions) {
   const g=byId.get(s.id),running=active.get(s.id)===s.start;
   const until=Math.min(to,running?Math.max(now(),s.start):s.end);
   const live=running&&until<to;
   if(!g||(!live&&until<=Math.max(s.start,from)))continue;
   const duration=Math.max(0,until-Math.max(s.start,from));
   const source=s.source||g.legacy;
   const row=part(g,source);
   row.seconds+=duration;row.last=Math.max(row.last,until);
   if(launcher&&launcher!==source)continue;
   const session={...s,source,start:Math.max(s.start,from),end:until,seconds:duration,live,name:g.name};
   if(lifetime&&(!g.latest||session.end>g.latest.end))g.latest=session;
   if(live){
     g.live=true;
     // Keep the session clock continuous even when the period clips its start.
     g.elapsed=until-s.start;
   }
   g.history.unshift(session);sessions.push(session);
 }
 const totals={};
 for(const g of byId.values())for(const [key,row] of Object.entries(g.parts)){
   if(row.seconds>0)totals[key]=(totals[key]||0)+row.seconds;
   if(launcher&&key!==launcher)continue;
   g.seconds+=row.seconds;g.last=Math.max(g.last,row.last)
 }
 // Pin only in the overview. Exported rankings still use total time.
 const games=[...byId.values()].filter(g=>g.seconds>0||g.live)
   .sort((a,b)=>(pinLive&&b.live-a.live)||b.seconds-a.seconds||b.last-a.last);
 return {games,sessions:sessions.reverse(),total:games.reduce((t,g)=>t+g.seconds,0),totals}
}
function btn(action,text,key,cls=''){
 return `<button class="btn ${cls}" data-a="${action}">${key?icon(key,17):''}${text}</button>`
}
function filters(){
 const sources=Object.entries(current.totals).sort((a,b)=>b[1]-a[1]);
 const all=sources.reduce((sum,[,t])=>sum+t,0);
 const order=[0,1,yesterdayPeriod,2,3,4];
 if(period===calendarPeriod)order.unshift(calendarPeriod);
 const times=order.map(i=>`<button data-a="setPeriod" data-p="${i}" class="${i===period?'chosen':''}">${periodName(i)}${i===period?icon('check',16):''}</button>`).join('');
 const stores=sources.length>1||launcher?`<div class="stores">${[['',all],...sources].map(([key,t])=>
   `<button data-a="setLauncher" data-key="${key}" class="${key===launcher?'chosen':''}" aria-pressed="${key===launcher}">${platformNames[key]||tr('Все лаунчеры','All launchers')}<span>${formatted(t)}</span>${key===launcher?icon('check',16):''}</button>`).join('')}</div>`:'';
 return `<div class="popup" hidden><div>${times}</div>${stores}</div>`
}
function title(typing=false){
 const n=tab==='catalog'?new Set([...catalog.values(),...state.rules].filter(matches).map(g=>g.id)).size:
   tab==='history'?current.sessions.length:current.games.length;
 const summary=tab==='catalog'?`<h1>${tr('Каталог','Catalog')}</h1><span>${num(n)} ${gameNoun(n)}</span>`:
 `<h1 id="total" title="${tr('Время в играх','Playtime')}">${formatted(current.total,true)}</h1>
   <span>${num(n)} ${tab==='history'?sessionNoun(n):gameNoun(n)}</span>`;
 const shareAction=n&&tab==='home'?`<button data-a="share" title="${tr('Поделиться статистикой','Share stats')}" aria-label="${tr('Поделиться','Share')}">${icon('export',19)}</button>`:'';
 // Keep the input and its caret intact while typing or composing text.
 if(typing&&document.activeElement?.id==='searchBox'){
   $('#heading .summary').innerHTML=summary;
   if($('.popup'))$('.popup').outerHTML=filters();
   const button=$('#heading [data-a="share"]');
   if(!shareAction)button?.remove();
   else if(!button)$('#heading .actions').insertAdjacentHTML('beforeend',shareAction);
   return
 }
 const searchBox=`<label class="input">${icon('search',16)}<input type="text" autocomplete="off" id="searchBox" placeholder="${tr('Поиск игр','Search games')}" value="${esc(search)}"><button data-a="clear" title="${tr('Очистить поиск','Clear search')}">${icon('x',15)}</button></label>`;
 const actions=tab==='catalog'?searchBox+btn('addGame',tr('Добавить игру','Add game'),'plus'):
 `${searching?searchBox:`<button class="find" title="${tr('Найти игру (Ctrl + F)','Find a game (Ctrl + F)')}" data-a="search">${icon('search',18)}</button>`}
  <div class="select"><button class="btn" title="${tr('Период и лаунчер','Period and launcher')}" data-a="period">${periodName()}${launcher?`<span class="filterStore">${platformNames[launcher]}</span>`:''}${icon('down',14)}</button>
   ${filters()}
  </div>
  ${shareAction}`;
 $('#heading').innerHTML=`<div class="summary">${summary}</div><div class="actions">${actions}</div>`
}
function footer(){
 $('#tracking').innerHTML=`<button data-a="paused" class="track ${state.paused?'paused':''}" title="${state.paused?tr('Возобновить отслеживание','Resume tracking'):tr('Приостановить отслеживание','Pause tracking')}">
 <b></b>${state.paused?tr('На паузе','Paused'):tr('Автозапись','Tracking')} ${icon(state.paused?'play':'pause',14)}</button>`;
 const connected=[state.steam&&state.connected&&'Steam',state.epic&&state.epicStatus==='ok'&&'Epic Games',state.galaxy&&state.galaxyStatus==='ok'&&'GOG Galaxy',state.xbox&&state.xboxStatus==='ok'&&'Xbox'].filter(Boolean);
 $('#status').innerHTML=state.error?esc(state.error):connected.length?
 `<button data-a="sync" title="${state.sync?tr('Последнее обновление в ','Last updated at ')+hhmm(state.sync)+'. ':''}${tr('Обновить','Refresh')}">${connected.join(' · ')} ${icon('sync',14)}</button>`:btn('settings',tr('Источники','Sources'),'sync','plain')
}
// Empty buttons keep the bento geometry and keyboard order without loading artwork.
function cardSlot(g,kind,index){
 return `<button class="card ${kind}" data-a="details" data-id="${g.id}" data-index="${index}" aria-label="${esc(g.name)}"></button>`
}
function recentPlay(g,brief=false){
 if(period||!g.latest)return '';
 // A finished session excludes its end instant. Use the last played local
 // day even when the game closed at exactly midnight. History is already
 // filtered by launcher, and no session extends beyond the latest end.
 const lastDay=new Date((g.latest.end-(g.live?0:1))*1000);
 const since=lastDay.setHours(0,0,0,0)/1000;
 const seconds=g.history.reduce((sum,s)=>sum+Math.max(0,s.end-Math.max(s.start,since)),0);
 const today=startOfPeriod(1);
 if(since===today){
   if(brief)return tr('Сегодня ','Today ')+formatted(seconds);
   const hours=Math.floor(seconds/3600),minutes=Math.floor(seconds/60)%60;
   const parts=[];
   if(hours)parts.push(hours+' '+tr(plural(hours,'час','часа','часов'),hours===1?'hour':'hours'));
   if(minutes)parts.push(minutes+' '+tr(plural(minutes,'минута','минуты','минут'),minutes===1?'minute':'minutes'));
   if(!parts.length)parts.push(seconds+' '+tr(plural(seconds,'секунда','секунды','секунд'),seconds===1?'second':'seconds'));
   return tr('Сегодня','Today')+' '+parts.join(' ')
 }
 const yesterday=new Date(today*1000);
 yesterday.setDate(yesterday.getDate()-1);
 const when=since===+yesterday/1000?tr('Вчера','Yesterday'):
   lastDay.toLocaleDateString(tr('ru-RU','en-GB'),{day:'numeric',month:'short'});
 return when+' '+formatted(seconds)
}
function mountCard(el){
 const index=Number(el.dataset.index),g=current.games[index];
 el.game=g;
 el.style.setProperty('--shine','#'+palette(g)[3]);
 el.style.setProperty('--delay',Math.min(index,6)*10+'ms');
 const pct=current.total?Math.round(g.seconds*100/current.total):0;
 const recent=recentPlay(g);
 el.innerHTML=`
  <span class="glow" aria-hidden="true"></span>
  <span class="cap"><span>${esc(g.name)}</span></span>
  <span class="up">${icon('arrow',18)}</span><span class="logo"></span>
  <span class="duration">${recent?`<span class="recent" data-recent="${g.id}" data-brief="${recentPlay(g,true)}"><span>${recent}</span></span>`:''}
   <span class="digits" data-time="${g.id}">${formatted(g.seconds,true)}</span></span>
  ${g.live?`<span class="ambient" aria-hidden="true"></span>
   <span class="live" role="timer" aria-label="${tr('Текущая сессия','Current session')}"><b></b><span data-elapsed="${g.id}">${sessionClock(g.elapsed)}</span></span>`
   :current.games.length>1?`<span class="percent">${pct===0?'&lt;1':pct}%</span>`:''}`;
 el.removeAttribute('aria-label');
 el.addEventListener('pointermove',followLight);
 el.addEventListener('pointerenter',followLight);
}
function unmountCard(el){
 el.setAttribute('aria-label',el.game.name);
 el.replaceChildren();
 el.game=null;
 el.removeEventListener('pointermove',followLight);
 el.removeEventListener('pointerenter',followLight);
 if(el.frame)cancelAnimationFrame(el.frame);
 el.frame=0;
 el.removeAttribute('style')
}
function listRow(g,detail,tail,action='details'){
 const history=action==='details';
 const title=history?esc(g.name):esc(g.name)+' · '+detail;
 return `<button class="row" data-a="${action}" data-id="${g.id}" aria-haspopup="dialog" title="${title}" style="--shine:#${palette(g)[3]}">
  <span class="thumbnail" aria-hidden="true"><span class="logo"></span></span>
  <span class="rowtitle">${esc(g.name)}${history?`<span>${detail}</span>`:''}</span>${tail?`<span class="tail">${tail}</span>`:''}</button>`
}
function empty(head,message,action){
 return `<section class="empty">${icon('game',44)}<h2>${head}</h2><p>${message}</p>${action||''}</section>`
}
// One pointer update per frame. Movement is local to the highlighted tile.
function followLight(event){
 const card=event.currentTarget;
 if(!state.motion || event.pointerType==='touch'||matchMedia('(prefers-reduced-motion: reduce)').matches)return;
 card.px=event.clientX;
 card.py=event.clientY;
 if(card.frame)return;
 card.frame=requestAnimationFrame(()=>{
   card.frame=0;
   if(!card.isConnected||!card.game)return;
   const bounds=card.getBoundingClientRect();
   card.style.setProperty('--dx',((card.px-bounds.left)/bounds.width-.5).toFixed(3));
   card.style.setProperty('--dy',((card.py-bounds.top)/bounds.height-.5).toFixed(3));
 })
}
function observe(root){
 const visible=[];
 let viewport;
 for(const el of root.querySelectorAll('.card,.row,.detailhero')){
   if(el.classList.contains('card')){
     cardObserver.observe(el);
     // Mount the first screen before the browser paints empty slots. Keep
     // layout reads together and leave the rest of the library to the observer.
     if(Number(el.dataset.index)<overviewLimit){
       viewport??=$('main').getBoundingClientRect();
       const box=el.getBoundingClientRect();
       if(box.top<viewport.bottom&&box.bottom>viewport.top)visible.push(el)
     }
     continue;
   }
   const id=el.dataset.id;
   const name=el.querySelector('.cap span,.rowtitle')?.firstChild?.textContent||
      current.games.find(g=>g.id===id)?.name||catalog.get(id)?.name||
      state.rules.find(g=>g.id===id)?.name||el.closest('dialog')?.querySelector('h2')?.textContent;
   el.game={id,name:name||'?'};
   if(el.classList.contains('detailhero')){
     el.style.setProperty('--shine','#'+palette(el.game)[3]);
     prepareCard(el);
     continue;
   }
   cardObserver.observe(el)
 }
 for(const el of visible)prepareCard(el)
}
function moreLabel(){
 const hidden=num(current.games.length-overviewLimit);
 return (expanded?tr('Только топ-10','Show top 10'):tr('Показать ещё '+hidden,'Show '+hidden+' more'))+icon('down',16)
}
function moreSlots(){
 return current.games.slice(overviewLimit).map((g,i)=>cardSlot(g,'',overviewLimit+i)).join('')
}
function toggleMore(button){
 const grid=$('#moreGames');
 expanded=!expanded;
 button.setAttribute('aria-expanded',String(expanded));
 button.innerHTML=moreLabel();
 if(expanded){
   grid.innerHTML=moreSlots();
   observe(grid);
   const smooth=state.motion&&!matchMedia('(prefers-reduced-motion: reduce)').matches;
   button.scrollIntoView({block:'start',behavior:smooth?'smooth':'instant'})
 }else{
   for(const el of grid.children){
     cardObserver.unobserve(el);
     waitingForPaint.delete(el)
   }
   grid.replaceChildren();
   button.scrollIntoView({block:'nearest'})
 }
}
function content(){
 cardObserver.disconnect();
 waitingForPaint.clear();
 let html='';
 if(tab==='home'){
   const limited=!search.trim()&&current.games.length>overviewLimit;
   const games=limited?current.games.slice(0,overviewLimit):current.games,n=games.length;
   // Keep the hierarchy when a short library would leave a large empty row.
   const stacked=[3,6,7,9,10,11].includes(n);
   const thirds=n===6?3:n===9?6:n===10?3:0;
   const entering=!search && !$('#content .grid:not(.skeleton)');
   html=`<div class="grid n${n} ${stacked?'stacked':''} ${entering?'enter':''}">${games.map((g,i)=>{
     let kind='';
     if(i===0)kind='big';
     else if((i===1&&n!==5)||(i===2&&stacked))kind='wide';
     else if(i>=3&&i<3+thirds)kind='third';
     return cardSlot(g,kind,i)
   }).join('')}</div>`;
   if(limited)html+=`<button class="moreGames" data-a="moreGames" aria-controls="moreGames" aria-expanded="${expanded}">${moreLabel()}</button>
     <div class="grid extraGrid" id="moreGames">${expanded?moreSlots():''}</div>`;
   if(!n&&!search) html=period?empty(tr('За этот период игр нет','No games in this period'),tr('Здесь появятся сессии, записанные Playtick на этом компьютере.','This view shows sessions recorded on this PC.'),btn('allTime',tr('Показать всё время','Show all time'),'history')):
     empty(tr('Пока нет сыгранных игр','No games yet'),tr('Запустите игру. Playtick сам начнёт отсчёт и добавит её сюда.','Start a game. Playtick will track your time and add it here.'),btn('catalog',tr('Посмотреть каталог','Browse catalog'),'game'));
   if(!n&&search)html='';
 }else if(tab==='history'){
   html=historyList();
   if(!html&&!search)html=empty(tr('Сессий пока нет','No sessions yet'),tr('Здесь появятся сессии, которые Playtick запишет на этом компьютере.','Sessions recorded on this PC will appear here.'),btn('home',tr('К обзору','Back to overview'),'grid'))
 }else{
   const manual=state.rules.filter(matches);
   const games=[...catalog.values()].filter(matches).sort((a,b)=>a.name.localeCompare(b.name));
   if(manual.length) html=`<h3>${tr('Добавлены вручную','Added manually')}</h3>`+manual.map(g=>listRow(g,esc(g.file),tr('Изменить','Edit'),'rule')).join('');
   if(games.length){
     if(manual.length)html+=`<h3>${tr('Автоматическое распознавание','Detected automatically')}</h3>`;
     html+=`<div class="library">${games.map(g=>listRow(g,
       g.processes.length?esc(g.processes.map(p=>p+'.exe').join(', ')):tr('По папке Steam','Steam folder'),'','entry')).join('')}</div>`;
   }
 }
 if(launcher&&tab!=='catalog'&&(tab==='home'?!current.games.length:!current.sessions.length))
   html=empty(tr('Здесь пока пусто','No results'),tr('У выбранного лаунчера нет игр с такими фильтрами.','No games from this launcher match your filters.'),btn('setLauncher',tr('Все лаунчеры','All launchers'),'grid'));
 $('#content').innerHTML=html||empty(tr('Ничего не найдено','No games found'),tr('Попробуйте другое название или выберите EXE игры.','Try a different title or choose the game executable.'),btn('addGame',tr('Добавить игру','Add game'),'plus'));
 observe($('#content'))
}
function selectTodayIfIdle(){
 if(!pendingToday||tab!=='home'||modalKind||searching||search||launcher)return false;
 pendingToday=false;
 if(period||!initialPeriod(state))return false;
 period=1;expanded=false;$('main').scrollTop=0;
 return true
}
function renderTabs(){
 const nav=$('#tabs'),key=document.documentElement.lang+'-'+tab;
 if(nav.dataset.current===key)return;
 const previous=nav.querySelector('.active');
 const move=previous&&state.motion&&!matchMedia('(prefers-reduced-motion: reduce)').matches;
 const old=move&&previous.getBoundingClientRect();
 nav.dataset.current=key;
 nav.innerHTML=tabs.map(([id,text,key])=>btn(id,text,key,tab===id?'active':'')).join('');
 const active=nav.querySelector('.active');
 if(!active)return;
 active.setAttribute('aria-current','page');
 if(!old||!old.width)return;
 const next=active.getBoundingClientRect();
 const dx=old.left+old.width/2-next.left-next.width/2;
 if(next.width&&Math.abs(dx)>1)active.animate([
   {transform:`translateX(${dx}px) scaleX(${old.width/next.width})`},
   {transform:'none'}
 ],{pseudoElement:'::after',duration:245,easing:'cubic-bezier(.22,.74,.28,1)'})
}
function cardPositions(){
 return new Map($$('#content .card[data-drawn]').map(el=>[el.dataset.id,el.getBoundingClientRect()]))
}
function moveCards(before){
 for(const el of $$('#content .card[data-drawn]')){
   const from=before.get(el.dataset.id),to=el.getBoundingClientRect();
   if(!from){
     el.animate([{opacity:0},{opacity:1}],{duration:210});
     continue
   }
   if(!to.width||!to.height||from.x===to.x&&from.y===to.y&&from.width===to.width&&from.height===to.height)continue;
   const x=from.left-to.left,y=from.top-to.top;
   el.animate([
     {transformOrigin:'top left',transform:`translate(${x}px,${y}px) scale(${from.width/to.width},${from.height/to.height})`},
     {transformOrigin:'top left',transform:'none'}
   ],{duration:340,easing:'cubic-bezier(.22,.74,.28,1)'})
 }
}
function render(sessionChange=false){
 const changedPeriod=selectTodayIfIdle();
 const before=sessionChange&&!changedPeriod&&tab==='home'&&!modalKind&&state.motion&&
   !matchMedia('(prefers-reduced-motion: reduce)').matches&&cardPositions();
 current=stats();
 renderTabs();
 document.body.classList.toggle('still',!state.motion);
 const input=document.activeElement?.id==='searchBox'?document.activeElement:null;
 title();content();footer();
 if(before?.size)moveCards(before);
 if(input){
   $('#searchBox')?.focus();
   $('#searchBox')?.setSelectionRange(input.selectionStart,input.selectionEnd)
 }
 if(modalKind==='details')details(selected.id);
}
function toast(text){
 const el=$('#toast');clearTimeout(toastTimer);
 const parent=$('#modal').open?$('#modal'):document.body;
 parent.append(el);el.textContent=text;el.classList.add('show');
 toastTimer=setTimeout(()=>el.classList.remove('show'),3100)
}
let shareVersion=0;
function closeModal(){
 document.body.append($('#toast'));$('#modal').close();$('#modal').innerHTML='';
 modalKind='';artwork=null;selected=null;shareVersion++;
 if(selectTodayIfIdle())render()
}
function modal(kind,heading,body,actions=''){
 const dialog=$('#modal');
 const same=dialog.open&&modalKind===kind;
 const scroll=same?dialog.querySelector('.modalbody')?.scrollTop||0:0;
 const focus=same?document.activeElement?.dataset?.key:null;
 document.body.append($('#toast'));modalKind=kind;
 dialog.className=kind;
 dialog.innerHTML=`<div class="modalhead"><h2 id="modalTitle" tabindex="-1">${esc(heading)}</h2><button data-a="dismiss" title="${tr('Закрыть','Close')}">${icon('x',20)}</button></div>
 <div class="modalbody">${body}</div>${actions?`<div class="modalbuttons">${actions}</div>`:''}`;
 if(!dialog.open)dialog.showModal();
 if(same&&focus)dialog.querySelector(`[data-key="${focus}"]`)?.focus({preventScroll:true});
 if(!same)dialog.querySelector('input:not([type=hidden])')?.focus({preventScroll:true});
 if(scroll)dialog.querySelector('.modalbody').scrollTop=scroll;
 observe(dialog)
}
function updateBadge(){
 const gear=$('.controls [data-a="settings"]');
 const ready=!!state.update?.latest;
 gear.classList.toggle('has-update',ready);
 gear.title=tr('Настройки','Settings')+(ready?tr(' · Доступно обновление',' · Update available'):'')
}
function updateBanner(){
 const u=state.update;
 if(!u?.latest)return '';
 const busy=u.status==='downloading'||u.status==='installing';
 const waiting=u.status==='waiting';
 const messages={
   downloading:tr('Загрузка и проверка…','Downloading and verifying…'),
   installing:tr('Перезапускаем Playtick…','Restarting Playtick…'),
   waiting:tr('Установим после выхода из игры','Will install when the game closes'),
   retry:tr('Не удалось загрузить или проверить файл','Could not download or verify the file'),
   blocked:tr('Не удалось сохранить данные или заменить файл','Could not save your data or replace the file')
 };
 const label=waiting?tr('Отменить','Cancel'):messages[u.status]?tr('Повторить','Retry'):tr('Обновить','Update');
 return `<section class="updateBanner" role="status">
   <div><strong>${tr('Доступна версия','New version')} ${esc(u.latest)}</strong>
   <p>${messages[u.status]||tr('Playtick перезапустится','Playtick will restart')}</p></div>
   ${busy?'':`<button data-a="update" data-key="${waiting?'cancel':'install'}">${waiting?'':icon('download',15)}${label}</button>`}
 </section>`
}
function updateFooter(){
 const u=state.update;
 if(!u||u.latest)return '';
 const label=({
   checking:tr('Проверяем…','Checking…'),
   current:tr('Установлена последняя версия','Up to date'),
   unreachable:tr('Ошибка сети · Повторить','Check failed · Retry'),
   failed:tr('Обновление отменено · Повторить','Update rolled back · Retry')
 })[u.status]||tr('Проверить обновления','Check for updates');
 return `<div class="updateFooter"><span>Playtick ${esc(u.version)}</span>
    <button data-a="update" data-key="check" ${u.status==='checking'?'disabled':''}>${label}</button></div>`
}
function settings(){
 const setting=(key,title,desc)=>`<button class="setting" data-a="toggle" data-key="${key}" role="switch" aria-checked="${!!state[key]}"><span>${title}<p>${desc}</p></span><span class="switch ${state[key]?'on':''}" aria-hidden="true"></span></button>`;
 const timerTitle=tr('Таймер поверх игры','In-game timer');
 const corners={tl:tr('Слева сверху','Top left'),tr:tr('Справа сверху','Top right'),
   bl:tr('Слева снизу','Bottom left'),br:tr('Справа снизу','Bottom right')};
 const corner=Object.hasOwn(corners,state.widgetCorner)?state.widgetCorner:'tr';
 function status(key,result){
   if(!state[key])return tr('Отключено','Off');
   if(result==='ok')return tr('Данные доступны','Stats available');
   if(result==='error')return tr('Не удалось прочитать данные','Could not read stats');
   if(key==='xbox'&&result==='empty')return tr('Откройте статистику игры в приложении Xbox','Open game stats in the Xbox app');
   if(key==='xbox'&&result==='account')return tr('Выбран другой профиль Xbox','A different Xbox profile is active');
   return tr('Нет локальных данных','No local stats')
 }
 const language=tr('Язык','Language');
 modal('settings',tr('Настройки','Settings'),[
  updateBanner(),
  `<div class="setting language"><span>${language}</span><div role="group" aria-label="${language}">
   <button lang="ru" data-a="language" data-key="ru" aria-pressed="${state.language!=='en'}">Русский</button>
   <button lang="en" data-a="language" data-key="en" aria-pressed="${state.language==='en'}">English</button>
  </div></div>`,
  setting('autostart',tr('Запускать вместе с Windows','Start with Windows'),tr('Открывать в трее без окна статистики','Start in the system tray')),
  state.widget?`<div class="setting language timerSetting">
    <span>${timerTitle}<p>${corners[corner]}</p></span>
    <div role="group" aria-label="${tr('Положение таймера','Timer position')}">
      ${Object.entries(corners).map(([key,label])=>`<button data-a="widgetCorner" data-key="${key}" aria-label="${label}" title="${label}" aria-pressed="${key===corner}"><i></i></button>`).join('')}
    </div>
    <button data-a="toggle" data-key="widget" role="switch" aria-label="${timerTitle}" aria-checked="true"><span class="switch on"></span></button>
  </div>`:setting('widget',timerTitle,tr('Показывать только в активной игре','Show only in the focused game')),
  setting('motion',tr('Анимация карточек','Card animations'),tr('Свет следует за курсором при наведении','The glow follows your cursor')),
  `<h3>${tr('Импорт за всё время','Playtime sources')}</h3>`,
  setting('steam','Steam',status('steam',state.connected?'ok':'')),
  setting('epic','Epic Games',status('epic',state.epicStatus)),
  setting('galaxy','GOG Galaxy',status('galaxy',state.galaxyStatus)),
  setting('xbox','Xbox',status('xbox',state.xboxStatus)),
  `<div class="setting note">${btn('addHours',tr('Указать часы','Set playtime'),'plus')}${state.steam||state.epic||state.galaxy||state.xbox?btn('sync',tr('Обновить часы','Refresh stats'),'sync'):''}</div>`,
  `<p class="hint">${tr('Если лаунчер не передаёт время, укажите его вручную. Новые сессии Playtick записывает на этом ПК.','If a launcher has no playtime data, enter it manually. Playtick records new sessions on this PC.')}</p>`,
  updateFooter()
 ].join(''))
}
const canEditHours=id=>!period&&tab==='home'&&!state.active.some(s=>s.id===id);
function breakdown(g){
 const rows=Object.entries(g.parts).filter(([key,row])=>(!launcher||key===launcher)&&(row.seconds||row.manual||g.live))
   .sort((a,b)=>b[1].seconds-a[1].seconds);
 const lifetime=!period&&tab==='home';
 if(lifetime&&!launcher)for(const install of state.installed||[]){
   if(install.id===g.id&&!g.parts[install.source]&&platformNames[install.source]&&
       !rows.some(([key])=>key===install.source))rows.push([install.source,null])
 }
 return `<section class="breakdown">${rows.map(([key,row])=>{
   const edit=canEditHours(g.id)&&(!row||row.manual);
   const time=row?formatted(row.seconds):tr('Нет данных','No data');
   return `<div class="pair"><span>${platformNames[key]}${row?.manualWins?` <small>${tr('вручную','manual')}</small>`:''}</span>
     ${edit?`<button data-a="addHours" data-key="${key}" title="${row?clock(row.seconds)+tr(' · Изменить время',' · Edit playtime'):tr('Указать часы','Set playtime')}">${time} ${icon(row?'arrow':'plus',14)}</button>`:`<span data-part="${key}" title="${row?clock(row.seconds):''}">${time}</span>`}</div>`
 }).join('')}</section>`
}
function details(id) {
 const g=current.games.find(g=>g.id===id);
 if(!g)return closeModal();
 const count=g.history.length,oneDay=singleDay();
 const soleSource=oneDay&&count&&g.history.every(s=>s.source===g.history[0].source)&&platformNames[g.history[0].source];
 const recent=count>6?tr('Недавние сессии','Recent sessions'):sessionCount(count);
 const periodLabel=oneDay&&period!==calendarPeriod?periodName()+' · '+date(startOfPeriod(period),false):periodName();
 const local=g.history.reduce((sum,s)=>sum+s.seconds,0);
 const actions=(g.unknown?btn('rename',tr('Назвать','Name game')):'')+
   (canEditHours(g.id)?btn('addHours',tr('Указать часы','Set playtime'),'plus'):'')+
   btn('shareGame',tr('Поделиться','Share'),'share','primary');
 modal('details',g.name,`<div class="detailhero" data-id="${g.id}"><span class="logo"></span><span class="duration" title="${clock(g.seconds)}" data-time="${g.id}">${formatted(g.seconds,true)}</span></div>
 ${soleSource?'':breakdown(g)}
 <div class="pair"><span>${soleSource||tr('Период','Period')}</span>${periodLabel}</div>
 ${oneDay?'':`<div class="pair"><span>${tr('Последняя игра','Last played')}</span>${g.live?tr('Сейчас','Now'):g.last?date(g.last-(period&&g.last===localDay(g.last)?1:0)):tr('Нет даты','Unknown')}</div>`}
 ${count&&!oneDay?`<div class="pair"><span>${tr('Записано в Playtick','Tracked by Playtick')}</span><span id="localTime">${localLabel(local,count)}</span></div>`:''}
 ${count?`<h3 class="recentTitle">${oneDay?recent:tr('Недавние сессии','Recent sessions')}${tab==='home'?`<button data-a="gameHistory">${tr('В историю','View history')}${icon('arrow',14)}</button>`:''}</h3>${g.history.slice(0,6).map(s=>`<div class="pair"><span>${oneDay?'':date(s.start,false)+' · '}${sessionRange(s,true)}${soleSource?'':`<small>${platformNames[s.source]}</small>`}</span><span data-session="${sessionKey(s)}">${clock(s.seconds)}</span></div>`).join('')}`:''}
 `,actions);
 selected=g;
}
function addHours(key){
 const g=modalKind==='details'?selected:null;
 selected=g;
 const manual=state.games.find(x=>x.id===g?.id)?.imports||{};
 const keys=Object.keys(platformNames).filter(k=>k!=='local');
 key=key||keys.find(k=>manual['manual:'+k])||state.installed?.find(x=>x.id===g?.id&&!g.parts[x.source])?.source||
   (g?.id==='s1938090'?'bnet':'xbox');
 modal('add hours',g?.name||tr('Указать часы','Set playtime'),`${g?'':`<label>${tr('Игра','Game')}<input id="hoursGame" maxlength="90" placeholder="${tr('Название игры','Game title')}"></label>`}
  <label>${tr('Лаунчер','Launcher')}<select id="hoursSource">${keys.map(k=>`<option value="${k}" ${k===key?'selected':''}>${platformNames[k]}</option>`).join('')}</select></label>
  <div class="fields"><label>${tr('Часы','Hours')}<input id="hoursValue" type="number" min="0" max="99999" placeholder="0"></label>
   <label>${tr('Минуты','Minutes')}<input id="minutesValue" type="number" min="0" max="59" placeholder="0"></label></div>
  <p id="hoursHint">${tr('Укажите всё время в этом лаунчере. Если есть несколько записей, учитывается наибольшее значение.','Enter total playtime for this launcher. Playtick uses the highest total when entries overlap.')}</p>
  <p id="hoursError" role="alert" hidden></p>
  <div class="modalbuttons"><button data-a="removeHours" hidden>${tr('Удалить запись','Remove entry')}</button>${btn('cancelHours',tr('Отмена','Cancel'))}${btn('saveHours',tr('Сохранить','Save'),null,'primary')}</div>`);
 function fill(){
   const source=$('#hoursSource').value,counter=manual['manual:'+source];
   const local=state.sessions.filter(s=>s.id===g?.id&&(s.source||g?.legacy)===source).reduce((t,s)=>t+s.end-s.start,0);
   const t=counter?counter.extra+local:g?.parts[source]?.seconds;
   $('#hoursSource').dataset.original=String(counter?t:0);
   $('#hoursValue').value=t?Math.floor(t/3600):'';
   $('#minutesValue').value=t?Math.floor(t/60)%60:'';
   $('[data-a="removeHours"]').hidden=!counter
 }
 $('#hoursSource').addEventListener('change',fill);fill()
}
function hoursError(text,field){
 $('#hoursError').textContent=text;
 $('#hoursError').hidden=false;
 $('#hoursHint').hidden=true;
 if(field)$(field).focus()
}
function recordingGame(name){
 if(selected)return state.active.some(s=>s.id===selected.id);
 const normalize=value=>value.replace(/[®™]/g,'').trim().toLowerCase();
 const query=normalize(name);
 return state.active.some(s=>{
   const game=state.games.find(g=>g.id===s.id);
   return game&&[game.name,game.alias].some(label=>label&&normalize(label)===query)
 })
}
function saveHours(remove){
 const h=Number($('#hoursValue').value),m=Number($('#minutesValue').value);
 const name=selected?.name||$('#hoursGame').value.trim(),source=$('#hoursSource').value;
 if(!name)return hoursError(tr('Укажите название игры.','Enter a game title.'),'#hoursGame');
 if(!remove&&(!Number.isInteger(h)||h<0||h>99999||$('#hoursValue').validity?.badInput))return hoursError(tr('Часы должны быть целым числом от 0 до 99 999.','Enter a whole number of hours from 0 to 99,999.'),'#hoursValue');
 if(!remove&&(!Number.isInteger(m)||m<0||m>59||$('#minutesValue').validity?.badInput))return hoursError(tr('Укажите от 0 до 59 минут.','Enter minutes from 0 to 59.'),'#minutesValue');
 const original=Number($('#hoursSource').dataset.original);
 let seconds=h*3600+m*60;
 if(seconds===original-original%60)seconds=original;
 if(!remove&&!seconds)return hoursError(tr('Укажите хотя бы одну минуту.','Enter at least one minute.'),'#hoursValue');
 if(recordingGame(name))return hoursError(tr('Закройте игру перед изменением времени.','Close the game before editing playtime.'));
 send('hours',{id:selected?.id||'',name,source,seconds:String(remove?0:seconds)})
}
function localLabel(seconds,count){
 return formatted(seconds)+' · '+num(count)+' '+sessionNoun(count)
}
function entry(id,custom){
 const g=custom?state.rules.find(r=>r.id===id):catalog.get(id);
 if(!g)return;
 selected=g;
 modal('entry',g.name,`<div class="detailhero" data-id="${id}"><span class="logo"></span></div>
 <p class="hint">${custom?tr('Выбран файл ','Selected file · ')+esc(g.file):g.processes.length?tr('Отслеживание начнётся при запуске ','Tracking starts when you run ')+esc(g.processes.map(p=>p+'.exe').join(', ')):tr('Игра распознаётся по каталогу установки Steam.','Playtick detects this game by its Steam installation folder.')}</p>
 <div class="modalbuttons">${custom?btn('remove',tr('Убрать привязку','Unlink file'),'x'):''}${btn('bind',tr('Указать EXE','Choose EXE'),'folder','primary')}</div>`)
}
let binding='';
function addGame(name=''){
 binding=name;
 modal('add',tr('Добавить игру','Add game'),`<p>${tr('Выберите саму игру, чтобы Playtick начинал отсчёт при её запуске.','Choose the game executable to start tracking when you launch it.')}</p>
 <button data-a="pick" class="file">${icon('folder')}<span id="fileName">${tr('Выбрать файл .exe','Choose an .exe file')}</span></button>
 <label>${tr('Название','Name')}<input id="gameName" maxlength="90" value="${esc(name)}" placeholder="${tr('Название игры','Game title')}"></label>
 <div class="modalbuttons">${btn('dismiss',tr('Отмена','Cancel'))}<button class="btn primary" data-a="add" disabled>${tr('Добавить','Add')}</button></div>`)
}
async function share(single){
 const snapshot=stats(false);
 const games=single?snapshot.games.filter(g=>g.id===selected?.id):snapshot.games;
 if(!games.length)return;
 const version=++shareVersion;
 modal('share',tr('Поделиться статистикой','Share stats'),'<div class="loader"></div>');
 let image;
 try {
   image=await poster(games,single?games[0].seconds:snapshot.total,scope());
 } catch {
   if(version===shareVersion&&modalKind==='share'){closeModal();toast(tr('Не удалось создать картинку','Could not create image'))}
   return
 }
 if(version!==shareVersion||modalKind!=='share')return;
 artwork=image;
 modal('share',tr('Поделиться статистикой','Share stats'),`<div id="preview"></div><p>${games.length>5?tr('На картинке — общее время и пять игр, в которые вы играли дольше всего. ','The image shows total playtime and your five most played games. '):''}${tr('Скопируйте картинку и вставьте в Telegram через Ctrl + V.','Copy the image and press Ctrl + V to paste it into Telegram.')}</p>
 <div class="modalbuttons">${btn('save',tr('Сохранить PNG','Save PNG'),'download')}${btn('copy',tr('Скопировать','Copy'),'copy','primary')}</div>`);
 $('#preview').append(image);
 $('[data-a="copy"]').title=tr('Скопировать','Copy')+' (Ctrl+C)'
}
// Remember the exact grid (or history list) behind a drill-down. Back also
// restores an expanded top ten and the scroll position of the original row.
function drillInto(action,b){
 const byGame=action==='gameHistory';
 if(byGame&&!selected)return;
 const origin=byGame?selected.id:b.dataset.day;
 trail.push({tab,search,searching,launcher,period,calendarDay,exactGame,expanded,origin,scroll:$('main').scrollTop});
 if(trail.length>8)trail.shift();
 expanded=pendingToday=false;
 if(byGame){
   exactGame=selected.id;search=selected.name;searching=true;
   closeModal();tab='history'
 }else{
   calendarDay=Number(origin);
   period=calendarDay===startOfPeriod(1)?1:calendarDay===startOfPeriod(yesterdayPeriod)?yesterdayPeriod:calendarPeriod;
   tab='home'
 }
 render();$('main').scrollTop=0;
 $('#tabs .active')?.focus({preventScroll:true})
}
function backToList(){
 const prev=trail.pop();
 if(!prev)return;
 ({tab,search,searching,launcher,period,calendarDay,exactGame,expanded}=prev);
 pendingToday=false;
 render();$('main').scrollTop=prev.scroll;
 const key=tab==='home'?'id':'day';
 const item=$$(tab==='home'?'.card':'.dayHeader').find(el=>el.dataset[key]===prev.origin);
 item?.focus({preventScroll:true})
}
function go(where){
 trail.length=0;exactGame='';
 if(where==='home')expanded=false;
 tab=where; search='';searching=false;render();$('main').scrollTop=0
}
document.addEventListener('click',e=>{
 const b=e.target.closest('button'),a=b?.dataset.a;
 if(a!=='period'&&$('.popup'))$('.popup').hidden=true;
 if(!a)return;
 switch(a){
   case 'home':case 'history':case 'catalog':go(a);break;
   case 'gameHistory':case 'showDay':drillInto(a,b);break;
   case 'settings':settings();break;
   case 'update':case 'language':case 'widgetCorner':send(a,{key:b.dataset.key});break;
   case 'details':details(b.dataset.id);break;
   case 'addHours':addHours(b.dataset.key);break;
   case 'cancelHours':if(selected)details(selected.id);else settings();break;
   case 'saveHours':case 'removeHours':saveHours(a==='removeHours');break;
   case 'moreGames':toggleMore(b);break;
   case 'paused':send('toggle',{key:'paused'});break;
   case 'toggle':send(a,{key:b.dataset.key});break;
   case 'period':{
     const open=$('.popup').hidden;
     if(open)$('.popup').outerHTML=filters();
     $('.popup').hidden=!open;break;
   }
   case 'setLauncher':launcher=b.dataset.key||'';expanded=false;render();$('main').scrollTop=0;break;
   case 'allTime':case 'setPeriod':pendingToday=false;expanded=false;period=Number(b.dataset.p||0);render();$('main').scrollTop=0;break;
   case 'search':searching=true;title();$('#searchBox').focus();break;
   case 'clear':exactGame=search='';searching=false;render();break;
   case 'dismiss':closeModal();break;
   case 'shareGame':case 'share':share(a==='shareGame');break;
   case 'copy':case 'save':send(a,{png:artwork.toDataURL('image/png').split(',')[1]});break;
   case 'entry':case 'rule':entry(b.dataset.id,a==='rule');break;
   case 'rename':
     modal('add',tr('Название игры','Game title'),`<label>Steam #${esc(selected.id.slice(1))}<input maxlength="90" value="${esc(selected.name)}" id="customName"></label>
       <div class="modalbuttons">${btn('dismiss',tr('Отмена','Cancel'))}${btn('saveName',tr('Сохранить','Save'),null,'primary')}</div>`);
     $('#customName').select();break;
   case 'saveName':
     if($('#customName').value.trim()){send('rename',{id:selected.id,name:$('#customName').value.trim()});closeModal()}
     break;
   case 'addGame':addGame();break;
   case 'bind':addGame(selected.name);break;
   case 'remove':send('remove',{id:selected.id});closeModal();break;
   case 'add':if($('#gameName').value.trim()){send('add',{name:$('#gameName').value});closeModal();go('catalog')}break;
   case 'pick':case 'sync':case 'minimize':case 'maximize':case 'close':send(a);break;
 }
});
document.addEventListener('input',e=>{
 if(modalKind==='add hours'){$('#hoursError').hidden=true;$('#hoursHint').hidden=false}
 if(e.target.id==='searchBox'){exactGame='';search=e.target.value;current=stats();title(true);content();$('main').scrollTop=0}
 if(e.target.id==='gameName')$('[data-a="add"]').disabled=!e.target.value.trim()||!$('#fileName').dataset.ready
});
function navigateBack(e){
 if($('#modal').open||!trail.length)return;
 e.preventDefault();
 if(!e.repeat)backToList()
}
document.addEventListener('mouseup',e=>{
 if(e.button===3)navigateBack(e)
});
document.addEventListener('keydown',e=>{
 if(e.altKey&&!e.ctrlKey&&!e.shiftKey&&e.key==='ArrowLeft')return navigateBack(e);
 if($('#modal').open){
   if(modalKind==='share'&&artwork&&$('#preview canvas')&&e.ctrlKey&&!e.altKey&&!e.shiftKey&&e.code==='KeyC'){
     e.preventDefault();
     if(!e.repeat)send('copy',{png:artwork.toDataURL('image/png').split(',')[1]})
   }
   return
 }
 if(e.key==='Escape'){
   if($('.popup')&&!$('.popup').hidden)$('.popup').hidden=true;
   else if(trail.length&&(!searching||exactGame))backToList();
   else if(searching||search){exactGame=search='';searching=false;render()}
 }
 if(e.ctrlKey&&!e.altKey&&(e.code==='KeyF'||e.key.toLowerCase()==='f')){
   e.preventDefault();searching=true;title();$('#searchBox').focus()
 }
});
$('#modal').addEventListener('cancel',e=>{e.preventDefault();closeModal()});
$('#modal').addEventListener('click',e=>{
 if(e.target!==$('#modal'))return;
 const {left,right,top,bottom}=e.target.getBoundingClientRect();
 if(e.clientX<left||e.clientX>right||e.clientY<top||e.clientY>bottom)closeModal()
});
for(const el of $$('[data-icon]'))el.innerHTML=icon(el.dataset.icon,el.dataset.icon==='settings'?20:16);
$('#resize').addEventListener('mousedown',e=>{
 const edge=e.target.dataset.edge;
 if(edge&&e.button===0){
   e.preventDefault();
   const px=n=>String(Math.round(n*window.devicePixelRatio));
   send('resize',{edge,x:px(e.clientX),y:px(e.clientY)})
 }
});
window.chrome.webview.addEventListener('message',({data:d})=>{
 if(d.type==='reopen'||d.reopen){
   pendingToday=false;
   const next=initialPeriod(d.reopen?d:state);
   const rebuild=trail.length||tab!=='home'||expanded||period!==next||searching||search||launcher||day!==startOfPeriod(1);
   day=startOfPeriod(1);
   if(modalKind)closeModal();
   clearTimeout(toastTimer);
   $('#toast').classList.remove('show');
   const popup=$('.popup');
   if(popup)popup.hidden=true;
   tab='home';trail.length=0;exactGame='';expanded=false;period=next;searching=false;search='';binding='';launcher='';
   $('main').scrollTop=0;
   if(d.type==='reopen'){
     state.update=d.update;updateBadge();
     if(rebuild)render();
     return
   }
 }
 if(d.type==='theme'){
   document.documentElement.style.setProperty('--bg',d.tint);
   document.documentElement.classList.toggle('glass',d.glass);
 }
 if(d.type==='frame')$('#resize').hidden=d.maximized;
 if(d.type==='catalog')for(const g of d.items)catalog.set(g.id,g);
 if(d.type==='notify')toast(d.message);
 if(d.type==='hoursResult'&&modalKind==='add hours'){
   if(d.error)return hoursError(d.error);
   if(selected)details(selected.id);else closeModal();
   toast(d.message)
 }
 if(d.type==='picked'&&modalKind==='add'&&$('#fileName')){
   $('#fileName').textContent=d.file;$('#fileName').dataset.ready='1';$('#gameName').value=binding||d.name;$('[data-a="add"]').disabled=false
 }
 if(d.type==='update'&&state){
   const reveal=!state.update?.latest&&d.update?.latest;
   state.update=d.update;updateBadge();
   if(modalKind==='settings'){
     settings();
     if(reveal)$('#modal .modalbody').scrollTop=0
   }
 }
 if(d.type==='state'){
   if(!state||state.profile!==d.profile){
     pendingToday=false;
     if(modalKind)closeModal();
     search='';searching=false;binding='';
     trail.length=0;exactGame='';expanded=false;launcher='';period=initialPeriod(d);
   }else if(!d.reopen&&!period&&!initialPeriod(state)&&initialPeriod(d)){
     // Select Today once when tracking first starts in an already-open window.
     // Subsequent syncs must leave a manually chosen period alone.
     pendingToday=true
   }
   const sessionChange=state&&state.profile===d.profile&&!d.reopen&&
     (state.active.length!==d.active.length||state.active.some(s=>!d.active.some(next=>next.id===s.id)));
   const localize=!state||d.language!==state.language;
   state=d;
   if(localize)applyLanguage();
   updateBadge();
   render(sessionChange);
   if(modalKind==='settings')settings()
 }
});
let day=startOfPeriod(1);
setInterval(()=>{
 if(!state)return;
 if(day!==startOfPeriod(1)){
   day=startOfPeriod(1);
   render();
 }
 if(!state.active.length)return;
 const previous=current;
 current=stats();
 if(tab==='home'&&current.games.some((g,i)=>g.id!==previous.games[i]?.id))content();
 if(tab==='history'&&previous.total!==current.total)updateHistoryDay();
 if(tab==='home'&&previous.total!==current.total){
   const times=new Map(current.games.map(g=>[g.id,g.seconds]));
   for(const el of $$('.card .percent')){
     const percentage=Math.round(100*times.get(el.parentElement.dataset.id)/current.total);
     const label=percentage?percentage+'%':'<1%';
     if(el.textContent!==label)el.textContent=label;
   }
 }
 if($('#total'))$('#total').innerHTML=formatted(current.total,true);
 for(const g of current.games.filter(g=>g.live)){
   const timer=document.querySelector(`.card [data-elapsed="${g.id}"]`);
   if(timer)timer.textContent=sessionClock(g.elapsed);
   if(modalKind==='details'&&selected?.id===g.id){
     selected=g;
     for(const el of $$('[data-part]')){
       const row=g.parts[el.dataset.part];
       if(row){el.textContent=formatted(row.seconds);el.title=clock(row.seconds)}
     }
     const local=$('#localTime');
     if(local)local.textContent=localLabel(g.history.reduce((sum,s)=>sum+s.seconds,0),g.history.length)
   }
   for(const el of $$(`[data-time="${g.id}"]`)){el.innerHTML=formatted(g.seconds,true);el.title=clock(g.seconds)}
   for(const el of $$(`[data-recent="${g.id}"]`)){
     const label=recentPlay(g);
     if(el.textContent!==label){el.firstElementChild.textContent=label;el.dataset.brief=recentPlay(g,true)}
   }
   const s=g.history.find(s=>s.live);
   for(const el of $$(`[data-session="${sessionKey(s)}"]`))el.textContent=clock(s.end-Number(el.dataset.from??s.start))
 }
},1000);
send('ready');

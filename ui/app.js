'use strict';
const $=s=>document.querySelector(s), $$=s=>[...document.querySelectorAll(s)];
const send=(action,params={})=>window.chrome.webview.postMessage({action,...params});
const esc=s=>String(s).replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'})[c]);
const shorten=(s,n)=>s.length>n?s.slice(0,n-1)+'…':s;
const plural=(v,a,b,c)=>v%100>10&&v%100<15?c:v%10===1?a:v%10>=2&&v%10<=4?b:c;
const now=()=>Math.floor(Date.now()/1000);
const pad=n=>String(n).padStart(2,'0');
const clock=t=>[Math.floor(t/3600),Math.floor(t/60)%60,t%60].map(pad).join(':');
const num=n=>n.toLocaleString('ru-RU').replace(/\s/g,'\u202f');
const periods=['Всё время','Сегодня','7 дней','30 дней','Этот год'];
const platformNames={steam:'Steam',epic:'Epic Games',bnet:'Battle.net',xbox:'Xbox',gog:'GOG',ea:'EA app',
 ubi:'Ubisoft Connect',riot:'Riot Games',rockstar:'Rockstar',psn:'PlayStation',other:'Другой',local:'Без лаунчера'};
let launcher='';
const scope=()=>periods[period]+(launcher?' · '+platformNames[launcher]:'');
const catalog=new Map();
const overviewLimit=10;
let expanded=false;
let state,tab='home',period=0,search='',searching=false,modalKind='',current,toastTimer,selected,artwork;
function formatted(t,html=false){
 const h=Math.floor(t/3600),m=Math.floor(t/60)%60;
 const pair=(v,u)=>html?`${num(v)}<small>${u}</small>`:`${num(v)} ${u}`;
 if(t>0&&t<60)return pair(t,'с');
 return (h?pair(h,'ч')+' ':'')+pair(m,'мин')
}
function startOfPeriod(p){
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
 return new Date(t*1000).toLocaleDateString('ru-RU',{day:'numeric',month:'long',year:withYear?'numeric':undefined})
}
const hhmm=t=>new Date(t*1000).toLocaleTimeString('ru-RU',{hour:'2-digit',minute:'2-digit'});
function matches(g){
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
function stats(){
 const from=startOfPeriod(period);
 const lifetime=tab==='home'&&!from;
 const byId=new Map();
 for(const g of state.games){
   const game={id:g.id,name:g.alias||g.name.replace(/[®™]/g,''),unknown:g.name.startsWith('Steam #'),
     seconds:0,last:0,live:false,history:[],parts:{},legacy:g.extra||g.last?'steam':'local'};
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
   const g=byId.get(s.id),live=active.get(s.id)===s.start;
   const until=live?Math.max(now(),s.start):s.end;
   if(!g||(!live&&until<=Math.max(s.start,from)))continue;
   const duration=Math.max(0,until-Math.max(s.start,from));
   const source=s.source||g.legacy;
   const row=part(g,source);
   row.seconds+=duration;row.last=Math.max(row.last,until);
   if(launcher&&launcher!==source)continue;
   const session={...s,source,start:Math.max(s.start,from),end:until,seconds:duration,live,name:g.name};
   g.live||=live;
   g.history.unshift(session);sessions.push(session);
 }
 const totals={};
 for(const g of byId.values())for(const [key,row] of Object.entries(g.parts)){
   if(row.seconds>0)totals[key]=(totals[key]||0)+row.seconds;
   if(launcher&&key!==launcher)continue;
   g.seconds+=row.seconds;g.last=Math.max(g.last,row.last)
 }
 const games=[...byId.values()].filter(g=>g.seconds>0||g.live).sort((a,b)=>b.seconds-a.seconds||b.last-a.last);
 return {games,sessions:sessions.reverse(),total:games.reduce((t,g)=>t+g.seconds,0),totals}
}
function btn(action,text,key,cls=''){
 return `<button class="btn ${cls}" data-a="${action}">${key?icon(key,17):''}${text}</button>`
}
const tabs=[['home','Обзор'],['history','История'],['catalog','Каталог']];
function filters(){
 const sources=Object.entries(current.totals).sort((a,b)=>b[1]-a[1]);
 const all=sources.reduce((sum,[,t])=>sum+t,0);
 const times=periods.map((p,i)=>`<button data-a="setPeriod" data-p="${i}" class="${i===period?'chosen':''}">${p}${i===period?icon('check',16):''}</button>`).join('');
 const stores=sources.length>1||launcher?`<div class="stores">${[['',all],...sources].map(([key,t])=>
   `<button data-a="setLauncher" data-key="${key}" class="${key===launcher?'chosen':''}" aria-pressed="${key===launcher}">${platformNames[key]||'Все лаунчеры'}<span>${formatted(t)}</span>${key===launcher?icon('check',16):''}</button>`).join('')}</div>`:'';
 return `<div class="popup" hidden><div>${times}</div>${stores}</div>`
}
function title(typing=false){
 const n=tab==='history'?current.sessions.length:current.games.length;
 const summary=tab==='catalog'?`<h1>Каталог</h1><span>${catalog.size} ${plural(catalog.size,'игра','игры','игр')}</span>`:
 `<h1 id="total" title="Время в играх">${formatted(current.total,true)}</h1>
   <span>${n} ${tab==='history'?plural(n,'сессия','сессии','сессий'):plural(n,'игра','игры','игр')}</span>`;
 const shareAction=n&&tab==='home'?`<button data-a="share" title="Поделиться статистикой" aria-label="Поделиться">${icon('export',19)}</button>`:'';
 // Keep the input and its caret intact while typing or composing text.
 if(typing&&document.activeElement?.id==='searchBox'){
   $('#heading .summary').innerHTML=summary;
   if($('.popup'))$('.popup').outerHTML=filters();
   const button=$('#heading [data-a="share"]');
   if(!shareAction)button?.remove();
   else if(!button)$('#heading .actions').insertAdjacentHTML('beforeend',shareAction);
   return
 }
 const searchBox=`<label class="input">${icon('search',16)}<input type="text" autocomplete="off" id="searchBox" placeholder="Поиск игр" value="${esc(search)}"><button data-a="clear" title="Очистить поиск">${icon('x',15)}</button></label>`;
 const actions=tab==='catalog'?searchBox+btn('addGame','Добавить игру','plus'):
 `${searching?searchBox:'<button class="find" title="Найти игру (Ctrl + F)" data-a="search">'+icon('search',18)+'</button>'}
  <div class="select"><button class="btn" title="Период и лаунчер" data-a="period">${periods[period]}${launcher?`<span class="filterStore">${platformNames[launcher]}</span>`:''}${icon('down',14)}</button>
   ${filters()}
  </div>
  ${shareAction}`;
 $('#heading').innerHTML=`<div class="summary">${summary}</div><div class="actions">${actions}</div>`
}
function footer(){
 $('#tracking').innerHTML=`<button data-a="paused" class="track ${state.paused?'paused':''}" title="${state.paused?'Возобновить':'Приостановить'} отслеживание">
 <b></b>${state.paused?'На паузе':'Автозапись'} ${icon(state.paused?'play':'pause',14)}</button>`;
 const connected=[state.steam&&state.connected&&'Steam',state.epic&&state.epicStatus==='ok'&&'Epic Games',state.galaxy&&state.galaxyStatus==='ok'&&'GOG Galaxy'].filter(Boolean);
 $('#status').innerHTML=state.error?esc(state.error):connected.length?
 `<button data-a="sync" title="${state.sync?'Последнее обновление в '+hhmm(state.sync)+'. ':''}Обновить">${connected.join(' · ')} ${icon('sync',14)}</button>`:btn('settings','Источники','sync','plain')
}
// Empty buttons keep the bento geometry and keyboard order without loading artwork.
function cardSlot(g,kind,index){
 return `<button class="card ${kind}" data-a="details" data-id="${g.id}" data-index="${index}" aria-label="${esc(g.name)}"></button>`
}
function mountCard(el){
 const index=Number(el.dataset.index),g=current.games[index];
 el.game=g;
 el.style.setProperty('--shine','#'+palette(g)[3]);
 el.style.setProperty('--delay',Math.min(index,6)*10+'ms');
 const pct=current.total?Math.round(g.seconds*100/current.total):0;
 el.innerHTML=`
  <span class="glow" aria-hidden="true"></span>
  <span class="cap"><span>${esc(g.name)}</span></span>
  <span class="up">${icon('arrow',18)}</span><span class="logo"></span>
  <span class="duration" data-time="${g.id}">${formatted(g.seconds,true)}</span>
  ${g.live?'<span class="live"><b></b> В игре</span>':`<span class="percent">${pct===0?'&lt;1':pct}%</span>`}`;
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
 return `<button class="row" data-a="${action}" data-id="${g.id}"><span class="thumbnail" style="--shine:#${palette(g)[3]}"><span class="logo"></span></span>
  <span class="rowtitle">${esc(g.name)}<span>${detail}</span></span><span class="tail">${tail}</span>${icon('arrow',16)}</button>`
}
function empty(head,message,action){
 return `<section class="empty">${icon('game',44)}<h2>${head}</h2><p>${message}</p>${action||''}</section>`
}
// One pointer update per frame. Movement is local to the highlighted tile.
function followLight(event){
 const card=event.currentTarget;
 if(document.body.classList.contains('still') || event.pointerType==='touch')return;
 card.px=event.clientX;
 card.py=event.clientY;
 if(card.frame)return;
 card.frame=requestAnimationFrame(()=>{
   card.frame=0;
   if(!card.isConnected)return;
   const bounds=card.getBoundingClientRect();
   card.style.setProperty('--dx',((card.px-bounds.left)/bounds.width-.5).toFixed(3));
   card.style.setProperty('--dy',((card.py-bounds.top)/bounds.height-.5).toFixed(3));
 })
}
function observe(root){
 for(const el of root.querySelectorAll('.card,.row,.detailhero')){
   if(el.classList.contains('card')){
     cardObserver.observe(el);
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
}
function moreLabel(){
 return (expanded?'Только топ-10':'Показать ещё '+num(current.games.length-overviewLimit))+icon('down',16)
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
   if(!n&&!search) html=period?empty('За этот период игр нет','Здесь появятся сессии, записанные Playtick на этом компьютере.',btn('allTime','Показать всё время','history')):
     empty('Пока нет сыгранных игр','Запустите игру. Playtick сам начнёт отсчёт и добавит её сюда.',btn('catalog','Посмотреть каталог','game'));
   if(!n&&search)html='';
 }else if(tab==='history'){
   let group='';
   for(const s of current.sessions){
     const day=date(s.start);
     if(day!==group){group=day;html+=`<h3>${day}</h3>`}
     html+=listRow(s,hhmm(s.start)+' — '+(s.live?'в игре':hhmm(s.end))+' · '+platformNames[s.source],`<span data-session="${sessionKey(s)}">${clock(s.seconds)}</span>`)
   }
   if(!html&&!search)html=empty('Сессий пока нет','Здесь появятся сессии, которые Playtick запишет на этом компьютере.',btn('home','К обзору','grid'))
 }else{
   const manual=state.rules.filter(matches);
   const games=[...catalog.values()].filter(matches).sort((a,b)=>a.name.localeCompare(b.name));
   if(manual.length) html='<h3>Добавлены вручную</h3>'+manual.map(g=>listRow(g,esc(g.file),'Изменить','rule')).join('');
   if(games.length)html+=`<h3>Автоматическое распознавание</h3><div class="library">${games.map(g=>listRow(g,
     g.processes.length?esc(g.processes[0]+'.exe'):'По папке Steam','','entry')).join('')}</div>`;
 }
 if(launcher&&tab!=='catalog'&&(tab==='home'?!current.games.length:!current.sessions.length))
   html=empty('Здесь пока пусто','У выбранного лаунчера нет игр с такими фильтрами.',btn('setLauncher','Все лаунчеры','grid'));
 $('#content').innerHTML=html||empty('Ничего не найдено','Попробуйте другое название или выберите EXE игры.',btn('addGame','Добавить игру','plus'));
 observe($('#content'))
}
function render(){
 current=stats();
 $('#tabs').innerHTML=tabs.map(([id,text,key])=>btn(id,text,key,tab===id?'active':'')).join('');
 document.body.classList.toggle('still',!state.motion);
 const input=document.activeElement?.id==='searchBox'?document.activeElement:null;
 title();content();footer();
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
 modalKind='';artwork=null;selected=null;shareVersion++
}
function modal(kind,heading,body){
 const dialog=$('#modal');
 const same=dialog.open&&modalKind===kind;
 const scroll=same?dialog.querySelector('.modalbody')?.scrollTop||0:0;
 const focus=same?document.activeElement?.dataset?.key:null;
 document.body.append($('#toast'));modalKind=kind;
 dialog.className=kind;
 dialog.innerHTML=`<div class="modalhead"><h2 id="modalTitle">${esc(heading)}</h2><button data-a="dismiss" title="Закрыть">${icon('x',20)}</button></div><div class="modalbody">${body}</div>`;
 if(!dialog.open)dialog.showModal();
 if(same&&focus)dialog.querySelector(`[data-key="${focus}"]`)?.focus({preventScroll:true});
 if(!same)dialog.querySelector('input:not([type=hidden])')?.focus({preventScroll:true});
 if(scroll)dialog.querySelector('.modalbody').scrollTop=scroll;
 observe(dialog)
}
function settings(){
 const setting=(key,title,desc)=>`<button class="setting" data-a="toggle" data-key="${key}" role="switch" aria-checked="${!!state[key]}"><span>${title}<p>${desc}</p></span><span class="switch ${state[key]?'on':''}" aria-hidden="true"></span></button>`;
 const status=(key,result)=>!state[key]?'Отключено':result==='ok'?'Данные доступны':result==='error'?'Не удалось прочитать данные':'Нет локальных данных';
 modal('settings','Настройки',[
  setting('autostart','Запускать вместе с Windows','Открывать в трее без окна статистики'),
  setting('widget','Таймер поверх игры','В правом верхнем углу, без перехвата мыши'),
  setting('motion','Анимация карточек','Свет следует за курсором при наведении'),
  '<h3>Импорт за всё время</h3>',
  setting('steam','Steam',status('steam',state.connected?'ok':'')),
  setting('epic','Epic Games',status('epic',state.epicStatus)),
  setting('galaxy','GOG Galaxy',status('galaxy',state.galaxyStatus)),
  `<div class="setting note">${btn('addHours','Указать часы','plus')}${state.steam||state.epic||state.galaxy?btn('sync','Обновить','sync'):''}</div>`,
  '<p class="hint">Если лаунчер не отдаёт время, его можно указать вручную. Новые сессии Playtick записывает сам. Все данные остаются на этом ПК.</p>'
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
   const time=row?formatted(row.seconds):'Нет данных';
   return `<div class="pair"><span>${platformNames[key]}${row?.manualWins?' <small>вручную</small>':''}</span>
     ${edit?`<button data-a="addHours" data-key="${key}" title="${row?clock(row.seconds)+' · Изменить время':'Указать часы'}">${time} ${icon(row?'arrow':'plus',14)}</button>`:`<span data-part="${key}" title="${row?clock(row.seconds):''}">${time}</span>`}</div>`
 }).join('')}</section>`
}
function details(id) {
 const g=current.games.find(g=>g.id===id);
 if(!g)return closeModal();
 const count=g.history.length;
 const local=g.history.reduce((sum,s)=>sum+s.seconds,0);
 modal('details',g.name,`<div class="detailhero" data-id="${g.id}"><span class="logo"></span><span class="duration" title="${clock(g.seconds)}" data-time="${g.id}">${formatted(g.seconds,true)}</span></div>
 ${breakdown(g)}
 <div class="pair"><span>Период</span>${periods[period]}</div>
 <div class="pair"><span>Последняя игра</span>${g.live?'Сейчас':g.last?date(g.last):'Нет даты'}</div>
 ${count?`<div class="pair"><span>Записано в Playtick</span><span id="localTime">${localLabel(local,count)}</span></div>
 <h3>Недавние сессии</h3>${g.history.slice(0,6).map(s=>`<div class="pair"><span>${date(s.start,false)} · ${hhmm(s.start)} — ${s.live?'сейчас':hhmm(s.end)}<small>${platformNames[s.source]}</small></span><span data-session="${sessionKey(s)}">${clock(s.seconds)}</span></div>`).join('')}`:''}
 <div class="modalbuttons">${g.unknown?btn('rename','Назвать'):''}${canEditHours(g.id)?btn('addHours','Указать часы','plus'):''}${btn('shareGame','Поделиться','share','primary')}</div>`);
 selected=g;
}
function addHours(key){
 const g=modalKind==='details'?selected:null;
 selected=g;
 const manual=state.games.find(x=>x.id===g?.id)?.imports||{};
 const keys=Object.keys(platformNames).filter(k=>k!=='local');
 key=key||keys.find(k=>manual['manual:'+k])||state.installed?.find(x=>x.id===g?.id&&!g.parts[x.source])?.source||
   (g?.id==='s1938090'?'bnet':'xbox');
 modal('add hours',g?.name||'Указать часы',`${g?'':'<label>Игра<input id="hoursGame" maxlength="90" placeholder="Название игры"></label>'}
  <label>Лаунчер<select id="hoursSource">${keys.map(k=>`<option value="${k}" ${k===key?'selected':''}>${platformNames[k]}</option>`).join('')}</select></label>
  <div class="fields"><label>Часы<input id="hoursValue" type="number" min="0" max="99999" placeholder="0"></label>
   <label>Минуты<input id="minutesValue" type="number" min="0" max="59" placeholder="0"></label></div>
  <p id="hoursHint">Укажите всё время в этом лаунчере. Если есть несколько записей, учитывается наибольшее значение.</p>
  <p id="hoursError" role="alert" hidden></p>
  <div class="modalbuttons"><button data-a="removeHours" hidden>Удалить запись</button>${btn('cancelHours','Отмена')}${btn('saveHours','Сохранить',null,'primary')}</div>`);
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
 if(!name)return hoursError('Укажите название игры.','#hoursGame');
 if(!remove&&(!Number.isInteger(h)||h<0||h>99999||$('#hoursValue').validity?.badInput))return hoursError('Часы должны быть целым числом от 0 до 99 999.','#hoursValue');
 if(!remove&&(!Number.isInteger(m)||m<0||m>59||$('#minutesValue').validity?.badInput))return hoursError('Укажите от 0 до 59 минут.','#minutesValue');
 const original=Number($('#hoursSource').dataset.original);
 let seconds=h*3600+m*60;
 if(seconds===original-original%60)seconds=original;
 if(!remove&&!seconds)return hoursError('Укажите хотя бы одну минуту.','#hoursValue');
 if(recordingGame(name))return hoursError('Закройте игру перед изменением времени.');
 send('hours',{id:selected?.id||'',name,source,seconds:String(remove?0:seconds)})
}
function localLabel(seconds,count){
 return formatted(seconds)+' · '+count+' '+plural(count,'сессия','сессии','сессий')
}
function entry(id,custom){
 const g=custom?state.rules.find(r=>r.id===id):catalog.get(id);
 if(!g)return;
 selected=g;
 modal('entry',g.name,`<div class="detailhero" data-id="${id}"><span class="logo"></span></div>
 <p class="hint">${custom?'Выбран файл '+esc(g.file):g.processes.length?'Отслеживание начнётся при запуске '+esc(g.processes.map(p=>p+'.exe').join(', ')):'Игра распознаётся по каталогу установки Steam.'}</p>
 <div class="modalbuttons">${custom?btn('remove','Убрать привязку','x'):''}${btn('bind','Указать EXE','folder','primary')}</div>`)
}
let binding='';
function addGame(name=''){
 binding=name;
 modal('add','Добавить игру',`<p>Выберите саму игру, чтобы Playtick начинал отсчёт при её запуске.</p>
 <button data-a="pick" class="file">${icon('folder')}<span id="fileName">Выбрать файл .exe</span></button>
 <label>Название<input id="gameName" maxlength="90" value="${esc(name)}" placeholder="Название игры"></label>
 <div class="modalbuttons">${btn('dismiss','Отмена')}<button class="btn primary" data-a="add" disabled>Добавить</button></div>`)
}
async function share(single){
 const snapshot=stats();
 const games=single?snapshot.games.filter(g=>g.id===selected?.id):snapshot.games;
 if(!games.length)return;
 const version=++shareVersion;
 modal('share','Поделиться статистикой','<div class="loader"></div>');
 let image;
 try {
   image=await poster(games,single?games[0].seconds:snapshot.total,scope());
 } catch {
   if(version===shareVersion&&modalKind==='share'){closeModal();toast('Не удалось создать картинку')}
   return
 }
 if(version!==shareVersion||modalKind!=='share')return;
 artwork=image;
 modal('share','Поделиться статистикой',`<div id="preview"></div><p>${games.length>5?'На картинке — общее время и пять игр, в которые вы играли дольше всего. ':''}Скопируйте картинку и вставьте в Telegram через Ctrl + V.</p>
 <div class="modalbuttons">${btn('save','Сохранить PNG','download')}${btn('copy','Скопировать','copy','primary')}</div>`);
 $('#preview').append(image)
}
function go(where){
 if(where==='home')expanded=false;
 tab=where; search='';searching=false;render();$('main').scrollTop=0
}
document.addEventListener('click',e=>{
 const b=e.target.closest('button'),a=b?.dataset.a;
 if(a!=='period'&&$('.popup'))$('.popup').hidden=true;
 if(!a)return;
 switch(a){
   case 'home':case 'history':case 'catalog':go(a);break;
   case 'settings':settings();break;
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
   case 'allTime':case 'setPeriod':expanded=false;period=Number(b.dataset.p||0);render();$('main').scrollTop=0;break;
   case 'search':searching=true;title();$('#searchBox').focus();break;
   case 'clear':search='';searching=false;render();break;
   case 'dismiss':closeModal();break;
   case 'shareGame':case 'share':share(a==='shareGame');break;
   case 'copy':case 'save':send(a,{png:artwork.toDataURL('image/png').split(',')[1]});break;
   case 'entry':case 'rule':entry(b.dataset.id,a==='rule');break;
   case 'rename':
     modal('add','Название игры',`<label>Steam #${esc(selected.id.slice(1))}<input maxlength="90" value="${esc(selected.name)}" id="customName"></label>
       <div class="modalbuttons">${btn('dismiss','Отмена')}${btn('saveName','Сохранить',null,'primary')}</div>`);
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
 if(e.target.id==='searchBox'){search=e.target.value;current=stats();title(true);content();$('main').scrollTop=0}
 if(e.target.id==='gameName')$('[data-a="add"]').disabled=!e.target.value.trim()||!$('#fileName').dataset.ready
});
document.addEventListener('keydown',e=>{
 if($('#modal').open)return;
 if(e.key==='Escape'){
   if($('.popup')&&!$('.popup').hidden)$('.popup').hidden=true;
   else if(searching||search){search='';searching=false;render()}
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
 if(d.type==='state'){
   if(!state||state.profile!==d.profile){
     if(modalKind)closeModal();
     search='';searching=false;binding='';
     expanded=false;launcher='';period=initialPeriod(d);
   }
   state=d;render();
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
   const s=g.history.find(s=>s.live);
   for(const el of $$(`[data-session="${sessionKey(s)}"]`))el.textContent=clock(s.seconds)
 }
},1000);
send('ready');

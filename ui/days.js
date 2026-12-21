// Periods 0–4 are the original menu IDs. A date opened from History can
// point further back than the presets, without changing any saved sessions.
const yesterdayPeriod=5,calendarPeriod=6;
let calendarDay=0;
function localDay(time,offset=0){
 const d=new Date(time*1000);
 if(offset)d.setDate(d.getDate()+offset);
 return d.setHours(0,0,0,0)/1000
}
function periodName(p=period){
 return p===calendarPeriod?date(calendarDay):periods[p]
}
function singleDay(){
 return period===1||period===yesterdayPeriod||period===calendarPeriod
}
function sessionCount(n){
 return num(n)+' '+sessionNoun(n)
}
// Only the list is split at local midnight. The statistics and details still
// count one launch, even for an overnight game.
function historyDays(sessions){
 const days=new Map();
 for(const s of sessions){
   let start=s.start,day=localDay(start);
   do{
     const next=localDay(day,1),end=Math.min(next,s.end);
     if(!days.has(day))days.set(day,{day,seconds:0,rows:[],hours:Array(24).fill(0)});
     const group=days.get(day);
     group.seconds+=end-start;
     const row={...s,start,end,seconds:end-start,live:s.live&&end===s.end&&end<next,key:sessionKey(s),mask:0};
     group.rows.push(row);
     // Step in elapsed time, folding repeated hours into the same local column.
     for(let t=start;t<end;){
       const d=new Date(t*1000);
       const elapsed=Math.min(end-t,3600-d.getMinutes()*60-d.getSeconds());
       group.hours[d.getHours()]+=elapsed;
       row.mask|=1<<d.getHours();
       t+=elapsed
     }
     start=day=next;
   }while(start<s.end || (s.live&&start===s.end))
 }
 return [...days.values()].sort((a,b)=>b.day-a.day)
}
function dayHeader({day,seconds,rows,hours}){
 const full=date(day);
 const single=singleDay();
 const label=single?tr('Обзор за ','Overview for ')+date(day,false):
   day===startOfPeriod(1)?tr('Сегодня','Today'):
   day===startOfPeriod(yesterdayPeriod)?tr('Вчера','Yesterday'):full;
 const open=tr('Открыть обзор за ','View games for ')+full;
 return `<button class="dayHeader" data-a="showDay" data-day="${day}" title="${open}" aria-label="${open} · ${sessionCount(rows.length)} · ${formatted(seconds)}">
  <span class="dayName">${label}${icon('arrow',14)}</span>${single?'':`<span class="dayCount">${sessionCount(rows.length)}</span>`}
  <span class="activity" aria-hidden="true" title="">${activityBars(hours)}</span>
  ${single?'':`<span class="dayTime" title="${clock(seconds)}">${formatted(seconds)}</span>`}</button>`
}
function hourTip(h,t){return pad(h)+':00–'+pad(h+1)+':00 · '+formatted(t)}
function hourHeight(t){return Math.max(4,Math.round(16*Math.min(t/3600,1)))+'px'}
function activityBars(hours){
 return hours.map((t,h)=>{
   return `<i data-hour="${h}" data-tip="${hourTip(h,t)}"${t?` style="--level:${hourHeight(t)}"`:''}></i>`
 }).join('')
}
function updateHistoryDay(){
 const today=startOfPeriod(1);
 const header=$(`.dayHeader[data-day="${today}"]`);
 if(!header?.querySelector('.activity'))return;
 const group=historyDays(current.sessions.filter(s=>s.live||s.end>today)
   .map(s=>({...s,start:Math.max(s.start,today)})))[0];
 if(!group)return;
 const time=header.querySelector('.dayTime');
 if(time)time.title=clock(group.seconds);
 const label=formatted(group.seconds);
 if(time?.textContent!==label){
   if(time)time.textContent=label;
   header.setAttribute('aria-label',header.title+' · '+sessionCount(group.rows.length)+' · '+label)
 }
 const bars=header.querySelector('.activity').children;
 group.hours.forEach((seconds,h)=>{
   if(!seconds)return;
   const bar=bars[h],tip=hourTip(h,seconds),height=hourHeight(seconds);
   if(bar.dataset.tip!==tip)bar.dataset.tip=tip;
   if(bar.style.getPropertyValue('--level')!==height)bar.style.setProperty('--level',height)
 });
 const timers=header.parentElement.querySelectorAll('[data-from]');
 for(const row of group.rows)if(row.live){
   const timer=[...timers].find(el=>el.dataset.session===row.key);
   if(timer&&Number(timer.dataset.hours)!==row.mask)timer.dataset.hours=row.mask
 }
}
function sessionRange(s,details=false){
 const precise=!s.live && Math.floor(s.start/60)===Math.floor(s.end/60);
 const time=t=>hhmm(t)+(precise?':'+pad(new Date(t*1000).getSeconds()):'');
 const label=details?tr('сейчас','now'):tr('в игре','playing');
 const end=s.live?label:s.end>s.start&&localDay(s.end)===s.end?'24:00':time(s.end);
 return time(s.start)+' — '+end
}
function historyRow(s){
 return listRow(s,sessionRange(s)+' · '+platformNames[s.source],
   `<span data-hours="${s.mask}" ${s.live?`data-session="${s.key}" data-from="${s.start}"`:''}>${clock(s.seconds)}</span>`)
}
function historyList(){
 return historyDays(current.sessions).map(group=>
   `<section class="historyDay">${dayHeader(group)}${group.rows.sort((a,b)=>b.start-a.start).map(historyRow).join('')}</section>`
 ).join('')
}
// A 24-bit mask per visible interval links the chart and its rows both ways.
function traceHour(event){
 const target=event.target.closest('.row,[data-hour]');
 if(!target||target.contains(event.relatedTarget))return;
 const day=target.closest('.historyDay');
 if(!day)return;
 const show=event.type==='pointerover'||event.type==='focusin';
 if(target.dataset.hour!==undefined){
   const bit=1<<target.dataset.hour;
   for(const time of day.querySelectorAll('[data-hours]'))
     time.closest('.row').classList.toggle('hourMatch',show&&!!(bit&time.dataset.hours))
 }else{
   const mask=Number(target.querySelector('[data-hours]').dataset.hours);
   for(const bar of day.querySelectorAll('[data-hour]'))
     bar.classList.toggle('hourMatch',show&&!!(mask&(1<<bar.dataset.hour)))
 }
}
for(const name of ['pointerover','pointerout','focusin','focusout'])
 document.querySelector('#content').addEventListener(name,traceHour);

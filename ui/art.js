// The static light field is independent of pointer movement. The response is a CSS layer.
const colors={
 lime:['0f140f','162816','2d7119','75c911','c2fc4c','f7ffde'],
 mint:['0b1514','0d2b24','096345','07bd72','60f9ab','ddfffd'],
 orange:['17110f','341b13','89330f','f8630c','ffb847','fff5cc'],
 red:['170e13','39101a','971324','f92a39','ff796a','fff2e4'],
 gold:['17140c','33250c','85530c','e99809','ffd95e','fffecc'],
 purple:['121024','20184b','4325a4','7046ff','aa86ff','eeeaff'],
 blue:['0b111c','0d2046','103e98','226bff','70c4ff','dbf9ff'],
 cyan:['0a1419','072531','035c77','009dce','63e8ff','dcfeff'],
 pink:['190f1a','391136','8b1770','ee39ae','ff88dc','fff1fe']
};
function hash(id){let n=0; for(const c of id)n=(n*31+c.charCodeAt(0))>>>0;return n}
function palette(g){
 return colors[catalog.get(g.id)?.color]||Object.values(colors)[hash(g.id)%9]
}
function surface(w,h){
 const canvas=document.createElement('canvas');canvas.width=Math.ceil(w);canvas.height=Math.ceil(h);return canvas
}
let grainTile;
function grain(){
 if(grainTile)return grainTile;
 grainTile=surface(153,137);
 const ctx=grainTile.getContext('2d'),data=ctx.createImageData(grainTile.width,grainTile.height);
 let seed=127;
 const rand=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296);
 for(let i=0;i<data.data.length;i+=4){
   const noise=rand()+rand()-1;
   data.data[i]=data.data[i+1]=data.data[i+2]=noise>0?255:0;
   data.data[i+3]=Math.abs(noise)*10;
 }
 ctx.putImageData(data,0,0);
 return grainTile;
}
function lightField(g,width,height,large=false) {
 // The light varies slowly. Sample it on a small grid and keep the fine texture
 // and highlights at display resolution, even for the largest card.
 const w=Math.min(128,width),h=Math.min(112,height);
 const base=surface(w,h),small=base.getContext('2d'),data=small.createImageData(w,h),p=data.data;
 const paletteRGB=palette(g).map(c=>c.match(/../g).map(a=>parseInt(a,16)));
 let seed=hash(g.id);
 const rand=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296);
 const phase=rand()*6.28, side=rand(), wide=width/height>1.8;
 const cx=large?.79:.69+.19*side, cy=wide?1.01:1.07;
 const bump=(x,y)=>Math.exp(-x*x-y*y);
 const fade=v=>{const t=Math.max(0,Math.min(1,v));return t*t*(3-2*t)};
 const stops=[0,.185,.40,.68,.94,1.14];
 const ramp=[],underText=[];
 let limit=511;
 for(let i=0;i<512;i++){
   let f=i/511*1.14, j=0;
   while(j<4 && f>stops[j+1])j++;
   const [r,g,b]=ramp[i]=paletteRGB[j].map((v,k)=>v+(paletteRGB[j+1][k]-v)*(f-stops[j])/(stops[j+1]-stops[j]));
   if(limit===511&&.213*r*r+.715*g*g+.072*b*b>=108*108)limit=i;
 }
 // Smoothly compress bright stops along the original color ramp. Dimming the
 // white end of the ramp directly would put a grey band under the time.
 for(let i=0;i<512;i++){
   const excess=Math.max(0,i-limit+48);
   underText[i]=excess*excess/(48+excess)
 }
 for(let i=0,y=0;y<h;y++) {
   let v=(y+.5)/h;
   for(let x=0;x<w;x++,i+=4) {
     let u=(x+.5)/w;
     const dx=u-cx, dy=v-cy;
     const wave=.058*Math.sin(phase+u*5)+.07*Math.sin(1.7+u*3.2);
     let f=.024+.095*bump((u-.17)*2.1,(v+.1)*2.9)
       +.38*bump((dx+.04)*1.6,(dy+.03+wave)*1.95)
       +.42*bump((dx+dy*.40)*2.3,(dy+.02+wave)*3.3)
       +.43*bump(dx*4.8,(dy+.022+wave*.4)*5)
       +.25*bump((u-1.08)*4,(v-.55-wave)*2.15)
       +.13*bump((u+.05)*3,(v-.87)*3);
     if(large) f+=.15*bump((u-.97)*4,(v-.23)*2.7)+.09*bump((u+.1)*3,(v-.5)*3);
     // Broad tinted edges and a narrow specular reflection around a darker center.
     let edge=.29*bump((u-.35)*1.25, v*6.6) + .21*bump(u*8.6,(v-.32)*1.5)
        + .19*bump((u-1)*11,(v-.38)*1.6)+.19*bump((u-.35)*1.3,(v-1)*7);
     f=f*.83+edge;
     const index=Math.max(0,Math.min(511,Math.floor(f*448)));
     const mask=fade((v-.59)/.18)*fade((1-v)/.086)*fade(((wide?.84:.93)-u)/.30);
     const rgb=ramp[Math.round(index-mask*underText[index])];
     const glint=37*bump((u-.27)*2.1,v*22)+20*bump(u*27,(v-.46)*2)+18*bump((u-1)*24,(v-.4)*1.6);
     p[i]=rgb[0]+glint;p[i+1]=rgb[1]+glint;p[i+2]=rgb[2]+glint;p[i+3]=255;
   }
 }
 small.putImageData(data,0,0);
 const out=surface(width,height),ctx=out.getContext('2d');
 ctx.drawImage(base,0,0,width,height);
 ctx.fillStyle=ctx.createPattern(grain(),'repeat');
 ctx.fillRect(0,0,width,height);
 for(let i=0;i<width*height/8500;i++){
   const x=rand()*width,y=rand()*height;
   ctx.fillStyle=`rgba(255,255,255,${.15+rand()*.45})`;
   ctx.beginPath();ctx.arc(x,y,rand()*1+.4,0,Math.PI*2);ctx.fill();
 }
 return out;
}

const logos=new Map();
let logoPixels=0;
const whiteMarks=new Set(['s730','valorant','fortnite','roblox','genshin','s289070','s1295660','s292030','g616C616E2077616B652032']);
// Keep the shaded emblems and the colored portions of two-tone logos intact.
const brighterMarks=new Map([['s766570',2.65],['s1172710',1.6],['s2198510',2],['s752590',1.6],['s3919760',1.8]]);
const twoToneMarks=new Set(['s1551360','s1293830','s1644960','s231350']);
async function loadLogo(id) {
 if(logos.has(id)){
   const hit=logos.get(id);
   logos.delete(id);logos.set(id,hit);
   return hit.job
 }
 const job=(async()=>{
   try {
     const img=new Image();img.src='/art/'+id;
     await img.decode();
     // Keep the 2x Steam artwork. Only vector files gain detail when enlarged.
     const k=Math.min(catalog.get(id)?.vector?Infinity:1,1280/img.naturalWidth,960/img.naturalHeight);
     const w=Math.ceil(k*img.naturalWidth),h=Math.ceil(k*img.naturalHeight);
     const c=surface(w,h),a=c.getContext('2d');
     a.imageSmoothingQuality='high';
     a.drawImage(img,0,0,w,h);
     const pixels=a.getImageData(0,0,w,h),d=pixels.data;
     const darkInk=twoToneMarks.has(id);
     let l=w,r=0,t=h,b=0,sum=0,lightPixels=0,count=0,min=255,max=0;
     for(let i=0;i<d.length;i+=4){
       if(d[i+3]<45)continue;
       const x=i/4%w,y=Math.floor(i/4/w);
       l=Math.min(l,x);r=Math.max(r,x);t=Math.min(t,y);b=Math.max(b,y);
       const peak=Math.max(d[i],d[i+1],d[i+2]);
       min=Math.min(min,d[i],d[i+1],d[i+2]);max=Math.max(max,peak);
       if(darkInk && peak<60)d[i]=d[i+1]=d[i+2]=255;
       if(peak>128)lightPixels++;
       count++;
       sum+=.3*d[i]+.6*d[i+1]+.1*d[i+2];
     }
     if(!count || (count>w*h*.99 && max-min<4))return null;
     const logo=surface(r-l+1,b-t+1),ctx=logo.getContext('2d');
     // Silhouette only transparent wordmarks. A dark icon can still contain
     // bright lettering or colored detail that would vanish with its background.
     const isMask=count<logo.width*logo.height*.85;
     if(darkInk)a.putImageData(pixels,0,0);
     if(isMask && (whiteMarks.has(id) || lightPixels<count*.005))
       ctx.filter='brightness(0) invert(1)';
     else if(brighterMarks.has(id) || (isMask && sum/count<76))
       ctx.filter='brightness('+(brighterMarks.get(id)||1.45)+')';
     ctx.drawImage(c,-l,-t);
     if(id==='s231670'){
       // The Steam artwork includes a rectangular burst behind the wordmark.
       ctx.filter='none';
       ctx.scale(logo.width,logo.height);
       const fade=ctx.createRadialGradient(.5,.5,.35,.5,.5,.52);
       fade.addColorStop(0,'black');fade.addColorStop(1,'transparent');
       ctx.globalCompositeOperation='destination-in';
       ctx.fillStyle=fade;ctx.fillRect(0,0,1,1)
     }
     return logo;
   } catch {return null}
 })();
 const item={job,pixels:0};
 logos.set(id,item);
 job.then(img=>{
   if(logos.get(id)!==item)return;
   item.pixels=img?img.width*img.height:0;
   logoPixels+=item.pixels;
   // Bound decoded memory as well as entry count, including after a long scroll.
   while(logoPixels>9e6 || logos.size>54){
     const first=logos.keys().next().value;
     logoPixels-=logos.get(first).pixels;logos.delete(first)
   }
 });
 return job;
}
function initials(name){
 const words=name.split(/[\s.:_-]+/).filter(Boolean);
 return (words.length>1?words[0][0]+words[1][0]:name.slice(0,2)).toUpperCase()
}
function placeLogo(ctx,logo,name,cx,cy,maxw,maxh) {
 ctx.save();ctx.shadowColor='#08081955';ctx.shadowBlur=maxh*.23;
 if(logo){
   const mark=fitLogo(logo,maxw,maxh);
   ctx.drawImage(mark,Math.round(cx-mark.width/2),Math.round(cy-mark.height/2));
 }else{
   ctx.fillStyle='#fffe';ctx.font=`600 ${maxh*.88}px JetBrainsMono`;
   ctx.textAlign='center';ctx.textBaseline='middle';ctx.fillText(initials(name),cx,cy,maxw);
 }
 ctx.restore()
}
// Downsample in stages to retain thin strokes. Never magnify a small EXE icon.
function fitLogo(source,width,height){
 const k=Math.min(1,width/source.width,height/source.height);
 const w=Math.max(1,Math.round(source.width*k)),h=Math.max(1,Math.round(source.height*k));
 let mark=source;
 while(mark.width>w||mark.height>h){
   const next=surface(Math.max(w,mark.width/2),Math.max(h,mark.height/2));
   const ctx=next.getContext('2d');
   ctx.imageSmoothingQuality='high';
   ctx.drawImage(mark,0,0,next.width,next.height);
   mark=next;
 }
 return mark;
}
function mountLogo(target,source){
 // Track the box in physical pixels, independent of hover transforms. A move
 // between monitors or a grid resize always samples the original artwork.
 const canvas=surface(1,1);
 target.replaceChildren(canvas);
 const observer=new ResizeObserver(([entry])=>{
   if(!canvas.isConnected){observer.disconnect();return}
   const dpr=window.devicePixelRatio||1;
   const box=entry.devicePixelContentBoxSize?.[0];
   const mark=fitLogo(source,box?.inlineSize??entry.contentRect.width*dpr,
                           box?.blockSize??entry.contentRect.height*dpr);
   canvas.width=mark.width;canvas.height=mark.height;
   canvas.style.width=mark.width/dpr+'px';canvas.style.height=mark.height/dpr+'px';
   canvas.getContext('2d').drawImage(mark,0,0);
 });
 target.logoObserver=observer;
 observer.observe(target,{box:'device-pixel-content-box'});
}
// Reuse recent surfaces when a sync, filter change or scroll remounts the same game.
// Keep the background cache bounded independently of the Steam library size.
const surfaces=new Map();
function cardSurface(el,g){
 const large=el.classList.contains('big');
 const width=el.clientWidth, height=el.clientHeight;
 const key=[g.id,large,Math.round(width/height*4)].join(':');
 let painting=surfaces.get(key);
 if(painting){
   surfaces.delete(key);
   if(painting.isConnected){
     const copy=surface(painting.width,painting.height);
     copy.getContext('2d').drawImage(painting,0,0);
     painting=copy;
   }
 }else{
   const scale=Math.min(1.25,850/width,650/height);
   painting=lightField(g,Math.ceil(width*scale),Math.ceil(height*scale),large);
 }
 painting.className='painting';
 surfaces.set(key,painting);
 if(surfaces.size>24)surfaces.delete(surfaces.keys().next().value);
 return painting;
}
const waitingForPaint=new Set();
let scheduledPaint=0;
function paintNext(){
 const deadline=performance.now()+5;
 for(const el of waitingForPaint){
   waitingForPaint.delete(el);
   if(!el.isConnected||!el.dataset.drawn)continue;
   el.prepend(cardSurface(el,el.game));
   if(performance.now()>=deadline)break;
 }
 scheduledPaint=waitingForPaint.size?requestAnimationFrame(paintNext):0;
}
function prepareCard(el){
 if(el.dataset.drawn)return;
 if(el.classList.contains('card'))mountCard(el);
 el.dataset.drawn='true';
 const g=el.game,target=el.querySelector('.logo');
 loadLogo(g.id).then(img=>{
   if(!target?.isConnected||!el.dataset.drawn)return;
   if(!img){target.textContent=initials(g.name);return}
   mountLogo(target,img);
 });
 if(el.classList.contains('detailhero'))el.prepend(cardSurface(el,g));
 if(el.classList.contains('card')){
   waitingForPaint.add(el);
   if(!scheduledPaint)scheduledPaint=requestAnimationFrame(paintNext);
 }
}
const cardObserver=new IntersectionObserver(entries=>{
 for(const {target:el,isIntersecting,intersectionRatio} of entries){
   if(!el.isConnected)continue;
   if(isIntersecting&&intersectionRatio>0)prepareCard(el);
   else if(el.dataset.drawn){
     waitingForPaint.delete(el);
     const target=el.querySelector('.logo');
     target?.logoObserver?.disconnect();
     if(el.classList.contains('card'))unmountCard(el);
     else if(target){target.replaceChildren();delete target.logoObserver}
     delete el.dataset.drawn;
   }
 }
},{root:document.querySelector('main'),threshold:0.00001});

function box(ctx,x,y,w,h,r,fill) {
 ctx.beginPath();ctx.roundRect(x,y,w,h,r);
 if(fill){ctx.fillStyle=fill;ctx.fill()}
}
function writing(ctx,text,x,y,font,color,align='left',maxW=2000) {
 ctx.save();
 ctx.letterSpacing=(-.025*parseFloat(font.split(' ')[1]))+'px';
 ctx.fillStyle=color;ctx.font=font+' JetBrainsMono';ctx.textAlign=align;ctx.fillText(text,x,y,maxW);
 ctx.restore()
}
function posterTime(ctx,seconds,x,y,size,limit,total=false) {
 // Match the dashboard's baselines. Explicit optical gaps keep the units next
 // to their values instead of giving every space a full monospace advance.
 const units=formatted(seconds).split(/(\d[\d,\u202f]*)/).map(s=>s.trim()).filter(Boolean);
 ctx.save();
 ctx.translate(x,y);
 const parts=units.map((s,i)=>{
   const digits=/^\d/.test(s);
   const font=digits?(total?'500 '+size+'px JetBrainsMono':'700 '+size+'px Doto'):
      '400 '+Math.round(size*(total?.58:.48))+'px JetBrainsMono';
   const tracking=(digits?(total?-.045:.03):-.017)*size+'px';
   const gap=(i===units.length-1?0:digits?(total?.15:.075):.30)*size;
   ctx.font=font;
   ctx.letterSpacing=tracking;
   return {s,font,tracking,digits,width:ctx.measureText(s).width+gap};
 });
 const scale=Math.min(1,limit/parts.reduce((sum,p)=>sum+p.width,0));
 ctx.scale(scale,scale);ctx.textAlign='left';ctx.fillStyle='#fff';
 for(const p of parts){
   ctx.font=p.font;ctx.letterSpacing=p.tracking;
   ctx.fillStyle=total&&!p.digits?'#d1d1dc':'#fff';
   ctx.fillText(p.s,0,0);ctx.translate(p.width,0)
 }
 ctx.restore()
}
async function poster(games,seconds,period) {
 const top=games.slice(0,5), count=top.length;
 const W=1200,H=count>=4?1030:850;
 const out=surface(W,H),ctx=out.getContext('2d');
 ctx.fillStyle='#0d0d10';ctx.fillRect(0,0,W,H);
 await document.fonts.load('700 44px Doto','0123456789');
 await document.fonts.ready;
 const art=await Promise.all(top.map(g=>loadLogo(g.id)));
 const brand=new Image();
 brand.src='/mark.svg';
 await brand.decode();
 ctx.drawImage(brand,52,45,34,41);
 const ink=ctx.createLinearGradient(101,45,267,78);
 ink.addColorStop(0,'#eefefb');ink.addColorStop(.54,'#9defe4');ink.addColorStop(1,'#e0d2ff');
 writing(ctx,'Playtick',101,78,'600 36px',ink);
 writing(ctx,period,1146,75,'400 27px','#bdbac9','right');
 posterTime(ctx,seconds,50,182,76,795,true);
 writing(ctx,num(games.length)+' '+gameNoun(games.length),1146,182,'400 34px','#c8c7d2','right',268);
 const gap=18,span=1096,full=H-289;
 const split=count===1?1:count===3?.55:.5;
 top.forEach((g,i)=>{
   let x=52,y=234,w=span,h=full;
   if(count===2){w=(span-gap)/2;x+=i*(w+gap)}
   if(count===3){w=(span-gap)*(i?1-split:split);if(i){h=(full-gap)/2;x+=span-w;y+=(i-1)*(h+gap)}}
   if(count>=4){
     const n=i<2?2:count-2;
     h=(full-gap)*(i<2?.55:.45);w=(span-(n-1)*gap)/n;
     x+=(i<2?i:i-2)*(w+gap);if(i>=2)y+=full-h;
   }
   ctx.save();box(ctx,x,y,w,h,32);ctx.clip();
   ctx.drawImage(lightField(g,Math.ceil(w),Math.ceil(h),i===0),x,y,w,h);
   writing(ctx,shorten(g.name,Math.floor((w-52)/13.8)),x+26,y+47,'500 24px','#fffffff4','left',w-52);
   placeLogo(ctx,art[i],g.name,x+w/2,y+h*.455,w*.64,h*.31);
   ctx.shadowBlur=15;ctx.shadowColor='#0007';
   posterTime(ctx,g.seconds,x+25,y+h-30,w>450?52:41,w-50);
   ctx.restore();box(ctx,x,y,w,h,32);ctx.strokeStyle='#ffffff2c';ctx.lineWidth=2;ctx.stroke()
 });
 return out;
}

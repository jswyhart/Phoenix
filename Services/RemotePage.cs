namespace Halcyon.Services;

/// <summary>
/// The page a phone (or any browser on the home network) opens from Phoenix on a computer: the whole collection to
/// browse and search, and a switch for where the music plays. "On the PC" makes it a remote control for Phoenix there;
/// "on this device" streams the songs from the computer to the phone or other computer holding it, with no app needed.
/// One self-contained page (no outside scripts or fonts), shared by the Windows app and the Mac/Linux helper.
/// </summary>
public static class RemotePage
{
    public const string Html = """
<!doctype html>
<html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
<meta name="theme-color" content="#0b0b0b">
<title>Phoenix remote</title>
<style>
:root{--bg:#0b0b0b;--bg2:#161616;--fg:#f2f2f2;--dim:#a6a6a6;--faint:#6a6a6a;--line:#262626;--accent:#f0447a;--grad:linear-gradient(90deg,#f26a3d,#e0447c)}
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent}
html,body{margin:0;background:var(--bg);color:var(--fg);font:16px/1.35 "Segoe UI",system-ui,sans-serif}
body{max-width:620px;margin:0 auto;padding:0 16px 96px}
button{background:none;border:0;color:var(--fg);font:inherit;padding:0;cursor:pointer}
header{position:sticky;top:0;background:var(--bg);z-index:5;padding:12px 0 8px}
.top{display:flex;justify-content:space-between;align-items:center;color:var(--faint);font-size:12px;letter-spacing:.12em;text-transform:uppercase}
.where{display:flex;background:var(--bg2);border-radius:20px;padding:3px;margin:10px 0 6px}
.where button{flex:1;padding:8px 6px;border-radius:17px;font-size:14px;color:var(--dim)}
.where button.on{background:var(--grad);color:#fff;font-weight:600}
.tabs{display:flex;gap:22px;font-size:24px;font-weight:300;margin-top:4px}
.tabs button{color:var(--faint)} .tabs button.on{color:var(--fg)}
#art{width:100%;aspect-ratio:1;background:#1c1c1c center/cover no-repeat;display:flex;align-items:center;justify-content:center;color:#444;font-size:64px;margin-top:8px}
h1{font-weight:300;font-size:28px;margin:14px 0 0;overflow-wrap:anywhere}
#artist{color:var(--dim);font-size:18px;font-weight:300}
#album{color:var(--faint);font-size:14px;margin-top:2px;min-height:19px}
.row{display:flex;align-items:center;gap:10px}
.time{font-size:12px;color:var(--dim);font-variant-numeric:tabular-nums;min-width:40px}
.time:last-child{text-align:right}
input[type=range]{flex:1;accent-color:var(--accent);height:28px;margin:0;min-width:0}
#buttons{justify-content:space-between;margin:10px 0 6px}
.b{width:52px;height:52px;border-radius:50%;display:flex;align-items:center;justify-content:center}
.b svg{width:26px;height:26px;fill:currentColor}
.b.small svg{width:20px;height:20px}
.b.big{width:74px;height:74px;border:2px solid var(--fg)}
.b.big svg{width:34px;height:34px}
.b.on{color:var(--accent)} .b.off{color:var(--faint)}
.b:active{background:#1e1e1e}
#note{color:var(--accent);font-size:13px;min-height:18px;margin:6px 0}
h2{font-size:12px;letter-spacing:.12em;color:var(--faint);font-weight:400;margin:20px 0 4px;text-transform:uppercase}
ul{list-style:none;margin:0;padding:0}
li.item{display:flex;align-items:center;gap:12px;padding:8px 0;border-bottom:1px solid var(--line);cursor:pointer}
li.item .pic{width:48px;height:48px;flex:none;background:#1c1c1c center/cover no-repeat;display:flex;align-items:center;justify-content:center;color:#444}
li.item .txt{flex:1;min-width:0}
li.item .t{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
li.item .a{color:var(--faint);font-size:13px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
li.item.cur .t{color:var(--accent);font-weight:600}
li.item .more{width:40px;height:40px;color:var(--dim);font-size:22px;flex:none}
li.item .dur{color:var(--faint);font-size:12px;font-variant-numeric:tabular-nums}
.chips{display:flex;gap:16px;font-size:16px;margin:10px 0 4px;flex-wrap:wrap}
.chips button{color:var(--faint)} .chips button.on{color:var(--fg)}
#search{width:100%;font:inherit;background:var(--bg2);color:var(--fg);border:1px solid var(--line);padding:9px 12px;margin-top:8px}
.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(140px,1fr));gap:14px 12px;margin-top:10px}
.tile{cursor:pointer}
.tile .pic{width:100%;aspect-ratio:1;background:#1c1c1c center/cover no-repeat;display:flex;align-items:center;justify-content:center;color:#444;font-size:34px}
.tile .t{margin-top:6px;font-size:14px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.tile .a{color:var(--faint);font-size:12px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.crumb{display:flex;align-items:center;gap:8px;margin-top:12px}
.crumb button{color:var(--dim);font-size:22px}
.crumb .h{font-size:22px;font-weight:300;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.acts{display:flex;gap:10px;margin:10px 0 4px}
.pill{background:var(--grad);color:#fff;font-weight:600;font-size:14px;padding:8px 18px;border-radius:18px}
.pill.plain{background:var(--bg2);color:var(--fg);font-weight:400}
#menu{position:fixed;left:0;right:0;bottom:0;background:#1a1a1a;border-top:1px solid var(--line);padding:8px 16px 22px;display:none;z-index:20}
#menu .h{color:var(--dim);font-size:13px;padding:8px 0;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
#menu button{display:block;width:100%;text-align:left;padding:13px 0;font-size:17px;border-top:1px solid var(--line)}
#mini{position:fixed;left:0;right:0;bottom:0;background:#141414;border-top:2px solid var(--accent);display:none;z-index:10}
#mini .in{max-width:620px;margin:0 auto;display:flex;align-items:center;gap:12px;padding:8px 16px}
#mini .pic{width:44px;height:44px;background:#1c1c1c center/cover no-repeat;flex:none}
#mini .txt{flex:1;min-width:0;cursor:pointer}
#mini .t{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
#mini .a{color:var(--faint);font-size:12px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
#pair{display:none;margin-top:28vh;text-align:center}
#pair input{font:inherit;font-size:28px;letter-spacing:.2em;text-align:center;width:9em;background:#161616;color:var(--fg);border:1px solid var(--line);padding:10px;margin:14px 0}
#pair button{border:1px solid var(--fg);border-radius:20px;padding:8px 26px}
.empty{color:var(--faint);padding:24px 0;text-align:center}
/* a phone or tablet turned sideways (any wide window): one compact line on top, the cover on the left as tall as
   the screen allows, and the song, its controls and the queue in a column beside it */
@media (orientation:landscape) and (min-width:640px){
 body{max-width:1100px;padding-bottom:70px}
 header{display:flex;flex-wrap:wrap;align-items:center;gap:4px 18px;padding:6px 0}
 .top{display:none}
 .where{margin:0;flex:1 1 300px;max-width:440px}
 .where button{padding:6px}
 .tabs{margin:0;font-size:20px}
 .np{display:grid;grid-template-columns:auto minmax(0,1fr);gap:20px;align-items:start}
 #art{width:min(calc(100vh - 78px),46vw,620px);margin-top:4px}
 .side{max-height:calc(100vh - 66px);overflow-y:auto;padding-right:4px}
 h1{margin-top:2px;font-size:24px}
 .b{width:46px;height:46px}.b.big{width:60px;height:60px}.b.big svg{width:28px;height:28px}
 .grid{grid-template-columns:repeat(auto-fill,minmax(120px,1fr))}
 #menu{left:auto;right:16px;bottom:12px;width:340px;border:1px solid var(--line)}
}
</style></head><body>
<div id="pair"><div>Enter the pairing code shown in Phoenix on the computer<br><span style="color:var(--faint);font-size:13px">settings → phone → sync options</span></div>
<input id="code" inputmode="numeric" maxlength="6" autocomplete="off"><br><button id="go">connect</button><div id="pairnote" style="color:var(--accent);margin-top:12px;min-height:20px"></div></div>
<div id="main" style="display:none">
<header>
 <div class="top"><span>Phoenix</span><span id="pc"></span></div>
 <div class="where" role="group" aria-label="where the music plays">
  <button id="onpc" class="on">play on the computer</button><button id="onhere">play on this device</button>
 </div>
 <div class="tabs"><button id="tabnow" class="on">now playing</button><button id="tablib">collection</button></div>
</header>

<section id="nowview"><div class="np">
<div id="art">&#9835;</div>
<div class="side">
<h1 id="title">nothing playing</h1><div id="artist"></div><div id="album"></div>
<div class="row" style="margin-top:14px"><span class="time" id="pos"></span><input type="range" id="seek" min="0" max="1" step="1" value="0" aria-label="position"><span class="time" id="dur"></span></div>
<div class="row" id="buttons">
<button class="b small" id="shuffle" aria-label="shuffle"><svg viewBox="0 0 24 24"><path d="M17 3l4 4-4 4V8h-2.6l-2.2 3-1.3-1.7L13.4 6H17V3zM3 6h4.4l8 10H17v-3l4 4-4 4v-3h-2.6l-8-10H3V6zm0 10h3.4l1.5-2 1.3 1.7L7.4 18H3v-2z"/></svg></button>
<button class="b" id="prev" aria-label="previous"><svg viewBox="0 0 24 24"><path d="M6 5h2v14H6zM20 5v14L9 12z"/></svg></button>
<button class="b big" id="toggle" aria-label="play or pause"><svg viewBox="0 0 24 24"><path id="playicon" d="M8 5v14l11-7z"/></svg></button>
<button class="b" id="next" aria-label="next"><svg viewBox="0 0 24 24"><path d="M16 5h2v14h-2zM4 5l11 7-11 7z"/></svg></button>
<button class="b small" id="repeat" aria-label="repeat"><svg viewBox="0 0 24 24"><path d="M7 7h10v3l4-4-4-4v3H5v6h2V7zm10 10H7v-3l-4 4 4 4v-3h12v-6h-2v4z"/></svg></button>
</div>
<div class="row"><button class="b small" id="like" aria-label="like"><svg viewBox="0 0 24 24"><path d="M12 21l-1.5-1.3C5.4 15.4 2 12.3 2 8.5 2 5.4 4.4 3 7.5 3c1.7 0 3.4.8 4.5 2.1C13.1 3.8 14.8 3 16.5 3 19.6 3 22 5.4 22 8.5c0 3.8-3.4 6.9-8.5 11.2L12 21z"/></svg></button>
<input type="range" id="volume" min="0" max="1" step="0.01" value="0.8" aria-label="volume">
<button class="b small off" id="sleep" aria-label="sleep timer"><svg viewBox="0 0 24 24"><path d="M12 3a9 9 0 1 0 9 9 7 7 0 0 1-9-9z"/></svg></button></div>
<div id="note"></div>
<h2 id="queuehead"></h2><ul id="queue"></ul>
</div></div>
</section>

<section id="libview" style="display:none">
<input id="search" type="search" placeholder="search the collection" autocomplete="off">
<div class="chips" id="chips"><button data-k="artists" class="on">artists</button><button data-k="albums">albums</button><button data-k="playlists">playlists</button><button data-k="songs">songs</button></div>
<div id="lib"></div>
</section>
</div>

<div id="mini"><div class="in"><div class="pic" id="minipic"></div><div class="txt" id="minitxt"><div class="t" id="minit"></div><div class="a" id="minia"></div></div>
<button class="b small" id="miniplay" aria-label="play or pause"><svg viewBox="0 0 24 24"><path id="miniicon" d="M8 5v14l11-7z"/></svg></button>
<button class="b small" id="mininext" aria-label="next"><svg viewBox="0 0 24 24"><path d="M16 5h2v14h-2zM4 5l11 7-11 7z"/></svg></button></div></div>
<div id="menu"></div>
<audio id="player" preload="auto"></audio>

<script>
const $=id=>document.getElementById(id);
let code=(location.hash.match(/code=([^&]+)/)||[])[1]||localStorage.getItem('phoenix-code')||'';
code=decodeURIComponent(code);
if(location.hash)history.replaceState(null,'',location.pathname);
let target=localStorage.getItem('phoenix-where')||'pc';   // 'pc' or 'here'
let tab='now',chip='artists',crumbs=[];
let state=null,artId=null,dragging=false,volDragging=false,stamp=0;
let lib=null,byId=new Map();
const fmt=s=>{s=Math.max(0,Math.floor(s));const h=Math.floor(s/3600),m=Math.floor(s%3600/60),x=String(s%60).padStart(2,'0');return h?`${h}:${String(m).padStart(2,'0')}:${x}`:`${m}:${x}`};
const k=()=>'k='+encodeURIComponent(code);
const artUrl=id=>`/sync/art/${id}?${k()}`;
const fileUrl=id=>`/sync/file/${id}?${k()}`;
function needCode(msg){$('main').style.display='none';$('mini').style.display='none';$('pair').style.display='block';$('pairnote').textContent=msg||'';}
async function call(path,body){
  const r=await fetch(path,{method:body?'POST':'GET',headers:{'X-Halcyon-Code':code},body:body?JSON.stringify(body):undefined,cache:'no-store'});
  if(r.status===401){needCode(code?'That code was not accepted.':'');throw new Error('code');}
  return r;
}

// ---------- the collection ----------
async function loadLibrary(){
  try{
    lib=await (await call('/sync/library')).json();
    byId=new Map(lib.tracks.map(t=>[t.id,t]));
    if(tab==='lib')drawLib();
  }catch(e){}
}
const albumKey=t=>(t.albumArtist||t.artist)+'\u001f'+t.album;
function albums(tracks){
  const m=new Map();
  for(const t of tracks){const key=albumKey(t);if(!m.has(key))m.set(key,{key,title:t.album,artist:t.albumArtist||t.artist,year:t.year,art:t.hasArt?t.id:null,tracks:[]});
    const a=m.get(key);a.tracks.push(t);if(!a.art&&t.hasArt)a.art=t.id;}
  for(const a of m.values())a.tracks.sort((x,y)=>(x.discNo-y.discNo)||(x.trackNo-y.trackNo)||x.title.localeCompare(y.title));
  return [...m.values()];
}
function pic(el,id,glyph){if(id!=null)el.style.backgroundImage=`url("${artUrl(id)}")`;else el.textContent=glyph||'♫';}
function songRow(t,list,i,opts){
  const li=document.createElement('li');li.className='item';
  const p=document.createElement('div');p.className='pic';if(opts&&opts.noPic)p.style.display='none';else pic(p,t.hasArt?t.id:null);
  const x=document.createElement('div');x.className='txt';
  const a=document.createElement('div');a.className='t';a.textContent=t.title;
  const b=document.createElement('div');b.className='a';b.textContent=[t.artist,opts&&opts.noAlbum?'':t.album].filter(v=>v).join('  ·  ');
  x.append(a,b);
  const d=document.createElement('span');d.className='dur';d.textContent=fmt(t.durationMs/1000);
  const more=document.createElement('button');more.className='more';more.textContent='⋯';more.setAttribute('aria-label','more');
  more.onclick=e=>{e.stopPropagation();songMenu(t)};
  li.append(p,x,d,more);
  li.onclick=()=>playList(list,i);
  return li;
}
function tile(title,sub,artId,onclick){
  const d=document.createElement('div');d.className='tile';
  const p=document.createElement('div');p.className='pic';pic(p,artId,'♫');
  const t=document.createElement('div');t.className='t';t.textContent=title;
  const a=document.createElement('div');a.className='a';a.textContent=sub;
  d.append(p,t,a);d.onclick=onclick;return d;
}
function listItem(title,sub,artId,onclick){
  const li=document.createElement('li');li.className='item';
  const p=document.createElement('div');p.className='pic';pic(p,artId,'♫');
  const x=document.createElement('div');x.className='txt';
  const a=document.createElement('div');a.className='t';a.textContent=title;const b=document.createElement('div');b.className='a';b.textContent=sub;
  x.append(a,b);li.append(p,x);li.onclick=onclick;return li;
}
function actions(tracks){
  const d=document.createElement('div');d.className='acts';
  const p=document.createElement('button');p.className='pill';p.textContent='play';p.onclick=()=>playList(tracks,0);
  const s=document.createElement('button');s.className='pill plain';s.textContent='shuffle';s.onclick=()=>playList(tracks,0,true);
  const n=document.createElement('button');n.className='pill plain';n.textContent='play next';n.onclick=()=>addTo(tracks,'playNext');
  d.append(p,s,n);return d;
}
function crumbHead(title){
  const c=document.createElement('div');c.className='crumb';
  const back=document.createElement('button');back.textContent='←';back.setAttribute('aria-label','back');back.onclick=()=>{crumbs.pop();drawLib()};
  const h=document.createElement('div');h.className='h';h.textContent=title;c.append(back,h);return c;
}
function drawLib(){
  const box=$('lib');box.textContent='';
  if(!lib){box.innerHTML='<div class="empty">reading the collection…</div>';return;}
  const q=$('search').value.trim().toLowerCase();
  const top=crumbs[crumbs.length-1];
  if(top){
    box.append(crumbHead(top.title));
    if(top.kind==='artist'){
      const own=lib.tracks.filter(t=>(t.albumArtist||t.artist)===top.title||t.artist===top.title);
      box.append(actions(own));
      const g=document.createElement('div');g.className='grid';
      for(const a of albums(own).sort((x,y)=>(x.year||0)-(y.year||0)))g.append(tile(a.title,a.year?String(a.year):'',a.art,()=>{crumbs.push({kind:'album',title:a.title,key:a.key});drawLib()}));
      box.append(g);return;
    }
    const tracks=top.kind==='album'?(albums(lib.tracks).find(a=>a.key===top.key)||{tracks:[]}).tracks
      :(lib.playlists.find(p=>p.name===top.title)||{trackIds:[]}).trackIds.map(id=>byId.get(id)).filter(t=>t);
    box.append(actions(tracks));
    const ul=document.createElement('ul');tracks.forEach((t,i)=>ul.append(songRow(t,tracks,i,{noAlbum:top.kind==='album',noPic:top.kind==='album'})));box.append(ul);return;
  }
  const hit=t=>!q||[t.title,t.artist,t.album,t.albumArtist,t.genre].some(v=>(v||'').toLowerCase().includes(q));
  const tracks=lib.tracks.filter(hit);
  if(q&&tracks.length===0){box.innerHTML='<div class="empty">Nothing in the collection matches that.</div>';return;}
  if(chip==='artists'){
    const m=new Map();for(const t of tracks){const n=t.albumArtist||t.artist;if(!m.has(n))m.set(n,{n,count:0,art:null});const x=m.get(n);x.count++;if(!x.art&&t.hasArt)x.art=t.id;}
    const ul=document.createElement('ul');
    for(const x of [...m.values()].sort((a,b)=>a.n.localeCompare(b.n)))ul.append(listItem(x.n,`${x.count} song${x.count===1?'':'s'}`,x.art,()=>{crumbs.push({kind:'artist',title:x.n});drawLib()}));
    box.append(ul);
  }else if(chip==='albums'){
    const g=document.createElement('div');g.className='grid';
    for(const a of albums(tracks).sort((x,y)=>x.title.localeCompare(y.title)))g.append(tile(a.title,a.artist,a.art,()=>{crumbs.push({kind:'album',title:a.title,key:a.key});drawLib()}));
    box.append(g);
  }else if(chip==='playlists'){
    const ul=document.createElement('ul');
    const lists=lib.playlists.filter(p=>!q||p.name.toLowerCase().includes(q));
    if(!lists.length)box.innerHTML='<div class="empty">No playlists with songs on the computer.</div>';
    for(const p of lists){const first=byId.get(p.trackIds.find(id=>byId.get(id)?.hasArt));ul.append(listItem(p.name,`${p.trackIds.length} songs`,first?first.id:null,()=>{crumbs.push({kind:'playlist',title:p.name});drawLib()}))}
    box.append(ul);
  }else{
    const list=tracks.slice().sort((a,b)=>a.title.localeCompare(b.title)).slice(0,600);
    const ul=document.createElement('ul');list.forEach((t,i)=>ul.append(songRow(t,list,i)));box.append(ul);
  }
}
function songMenu(t){
  const m=$('menu');m.textContent='';
  const h=document.createElement('div');h.className='h';h.textContent=`${t.title}  ·  ${t.artist}`;m.append(h);
  const opt=(label,f)=>{const b=document.createElement('button');b.textContent=label;b.onclick=()=>{m.style.display='none';f()};m.append(b)};
  opt('play',()=>playList([t],0));opt('play next',()=>addTo([t],'playNext'));opt('add to the queue',()=>addTo([t],'enqueue'));
  opt('cancel',()=>{});
  m.style.display='block';
}
document.addEventListener('click',e=>{const m=$('menu');if(m.style.display==='block'&&!m.contains(e.target)&&!e.target.classList.contains('more'))m.style.display='none'});

// ---------- where the music plays ----------
function playList(tracks,i,shuffle){
  if(!tracks.length)return;
  if(target==='pc'){send('playTracks',0,{ids:tracks.map(t=>t.id),start:shuffle?-1:i,shuffle:!!shuffle});show('now');return;}
  let list=tracks.slice();if(shuffle){list=list.sort(()=>Math.random()-.5);i=0;}
  here.queue=list;here.at=i;startHere();show('now');
}
function addTo(tracks,how){
  if(target==='pc'){send(how,0,{ids:tracks.map(t=>t.id)});note(how==='playNext'?'plays next on the computer':'added to the queue on the computer');return;}
  if(!here.queue.length){here.queue=tracks.slice();here.at=0;startHere();return;}
  if(how==='playNext')here.queue.splice(here.at+1,0,...tracks);else here.queue.push(...tracks);
  note(how==='playNext'?'plays next':'added to the queue');drawNow();
}
function note(t){$('note').textContent=t;setTimeout(()=>{if($('note').textContent===t)$('note').textContent=''},3000)}

// this device: the browser plays the files straight from the computer
const audio=$('player');
const here={queue:[],at:-1,shuffle:false,repeat:0};
function hereCur(){return here.queue[here.at]}
function startHere(){
  const t=hereCur();if(!t)return;
  audio.src=fileUrl(t.id);audio.play().catch(()=>{});
  if('mediaSession' in navigator){
    navigator.mediaSession.metadata=new MediaMetadata({title:t.title,artist:t.artist,album:t.album,artwork:t.hasArt?[{src:artUrl(t.id),sizes:'512x512'}]:[]});
  }
  drawNow();
}
function hereNext(auto){
  if(!here.queue.length)return;
  if(auto&&here.repeat===2){audio.currentTime=0;audio.play();return;}
  if(here.shuffle&&here.queue.length>1){let n;do{n=Math.floor(Math.random()*here.queue.length)}while(n===here.at);here.at=n;}
  else if(here.at+1<here.queue.length)here.at++;
  else if(here.repeat===1||!auto)here.at=0;
  else{audio.pause();drawNow();return;}
  startHere();
}
function herePrev(){if(audio.currentTime>3){audio.currentTime=0;return;}if(here.at>0){here.at--;startHere();}else audio.currentTime=0;}
audio.addEventListener('ended',()=>hereNext(true));
audio.addEventListener('play',drawNow);audio.addEventListener('pause',drawNow);
audio.addEventListener('error',()=>{if(target==='here'&&hereCur())note("can't play “"+hereCur().title+"” here (this browser may not play its kind of file)")});
if('mediaSession' in navigator){
  navigator.mediaSession.setActionHandler('play',()=>audio.play());
  navigator.mediaSession.setActionHandler('pause',()=>audio.pause());
  navigator.mediaSession.setActionHandler('nexttrack',()=>hereNext(false));
  navigator.mediaSession.setActionHandler('previoustrack',herePrev);
}

// ---------- now playing: the computer's, or this device's ----------
const send=(cmd,value,extra)=>call('/remote/command',Object.assign({cmd,value},extra||{})).then(refresh).catch(()=>{});
async function refresh(){
  if(!code){needCode();return;}
  try{
    state=await (await call('/remote/state')).json();stamp=Date.now();
    localStorage.setItem('phoenix-code',code);
    if($('main').style.display==='none'){$('pair').style.display='none';$('main').style.display='block';if(!lib)loadLibrary();}
    if(target==='pc')drawNow();
  }catch(e){if(e.message!=='code'&&target==='pc')$('note').textContent="can't reach Phoenix on the computer";}
}
function setPic(el,url){if(url){el.style.backgroundImage=`url("${url}")`;el.textContent='';}else{el.style.backgroundImage='';el.textContent='♫';}}
function drawNow(){
  const onPc=target==='pc';
  let title,artist,album,playing,artUrlNow,rating=0,canRate=false;
  if(onPc){const s=state;if(!s)return;title=s.title;artist=s.artist;album=s.album;playing=s.playing;canRate=s.canRate;rating=s.rating;
    $('pc').textContent=s.pc;
    if(s.art!==artId){artId=s.art;
      if(!s.art)setPic($('art'),null);
      else call('/remote/art').then(r=>r.ok?r.blob():null).then(b=>{const u=b?URL.createObjectURL(b):null;setPic($('art'),u);setPic($('minipic'),u)}).catch(()=>{});}
  }else{const t=hereCur();title=t?t.title:'';artist=t?t.artist:'';album=t?t.album:'';playing=!audio.paused&&!!t;artUrlNow=t&&t.hasArt?artUrl(t.id):null;setPic($('art'),artUrlNow);setPic($('minipic'),artUrlNow);artId=null;}
  $('title').textContent=title||'nothing playing';$('artist').textContent=artist||'';$('album').textContent=album||'';
  const icon=playing?'M6 5h4v14H6zM14 5h4v14h-4z':'M8 5v14l11-7z';$('playicon').setAttribute('d',icon);$('miniicon').setAttribute('d',icon);
  $('shuffle').className='b small '+((onPc?state&&state.shuffle:here.shuffle)?'on':'off');
  $('repeat').className='b small '+((onPc?state&&state.repeat:here.repeat)?'on':'off');
  $('like').style.visibility=onPc?'visible':'hidden';$('like').className='b small '+(rating>0?'on':canRate?'':'off');
  $('sleep').style.visibility=onPc?'visible':'hidden';$('sleep').className='b small '+(onPc&&state&&state.sleep?'on':'off');
  if(!volDragging)$('volume').value=onPc?(state?state.volume:0.8):audio.volume;
  $('minit').textContent=title||'';$('minia').textContent=artist||'';
  $('mini').style.display=title&&tab!=='now'?'block':'none';
  if(onPc&&state)$('note').textContent=[state.casting?'playing on '+state.casting:'',state.sleep].filter(x=>x).join('  ·  ')||$('note').textContent;
  // the queue
  const q=$('queue');q.textContent='';
  if(onPc&&state){
    $('queuehead').textContent=state.queueCount?`queue on the computer  ·  ${state.queueCount}`:'';
    for(const item of state.queue){const li=document.createElement('li');li.className='item'+(item.current?' cur':'');
      const x=document.createElement('div');x.className='txt';const a=document.createElement('div');a.className='t';a.textContent=item.title;const b=document.createElement('div');b.className='a';b.textContent=item.artist;
      x.append(a,b);li.append(x);li.onclick=()=>send('play',item.index);q.append(li);}
  }else if(!onPc){
    $('queuehead').textContent=here.queue.length?`queue on this device  ·  ${here.queue.length}`:'';
    here.queue.slice(Math.max(0,here.at-3),here.at+60).forEach((t,j)=>{const i=Math.max(0,here.at-3)+j;const li=document.createElement('li');li.className='item'+(i===here.at?' cur':'');
      const x=document.createElement('div');x.className='txt';const a=document.createElement('div');a.className='t';a.textContent=t.title;const b=document.createElement('div');b.className='a';b.textContent=t.artist;
      x.append(a,b);li.append(x);li.onclick=()=>{here.at=i;startHere()};q.append(li);});
  }
  tick();
}
function tick(){
  if(dragging)return;
  let p,d,has;
  if(target==='pc'){if(!state)return;p=state.position+(state.playing?(Date.now()-stamp)/1000:0);d=state.duration;has=!!state.title;}
  else{p=audio.currentTime||0;d=isFinite(audio.duration)?audio.duration:(hereCur()?hereCur().durationMs/1000:0);has=!!hereCur();}
  const at=d>0?Math.min(p,d):p;
  $('seek').max=Math.max(1,Math.floor(d));$('seek').value=at;$('pos').textContent=has?fmt(at):'';$('dur').textContent=d>0?fmt(d):'';
}
function control(id){
  if(target==='pc'){send(id);return;}
  if(id==='toggle'){if(!hereCur())return;audio.paused?audio.play():audio.pause();}
  else if(id==='next')hereNext(false);else if(id==='prev')herePrev();
  else if(id==='shuffle'){here.shuffle=!here.shuffle;drawNow();}
  else if(id==='repeat'){here.repeat=(here.repeat+1)%3;drawNow();}
}
for(const id of['toggle','next','prev','shuffle','repeat','like'])$(id).onclick=()=>control(id);
$('miniplay').onclick=()=>control('toggle');$('mininext').onclick=()=>control('next');$('minitxt').onclick=()=>show('now');
$('sleep').onclick=()=>{send('sleep',state&&state.sleep?0:30);note(state&&state.sleep?'sleep timer off':'the computer stops playing in 30 minutes')};
$('seek').oninput=()=>{dragging=true;$('pos').textContent=fmt($('seek').value)};
$('seek').onchange=()=>{dragging=false;const v=Number($('seek').value);if(target==='pc')send('seek',v);else audio.currentTime=v};
$('volume').oninput=()=>{volDragging=true;const v=Number($('volume').value);if(target==='pc')call('/remote/command',{cmd:'volume',value:v}).catch(()=>{});else audio.volume=v};
$('volume').onchange=()=>{volDragging=false};

// ---------- tabs and the switch ----------
function show(t){tab=t;$('tabnow').className=t==='now'?'on':'';$('tablib').className=t==='lib'?'on':'';
  $('nowview').style.display=t==='now'?'block':'none';$('libview').style.display=t==='lib'?'block':'none';if(t==='lib')drawLib();drawNow();}
$('tabnow').onclick=()=>show('now');$('tablib').onclick=()=>show('lib');
function where(t){target=t;localStorage.setItem('phoenix-where',t);$('onpc').className=t==='pc'?'on':'';$('onhere').className=t==='here'?'on':'';
  if(t==='pc'&&!audio.paused)audio.pause();drawNow();}
$('onpc').onclick=()=>where('pc');$('onhere').onclick=()=>where('here');
$('chips').onclick=e=>{const b=e.target.closest('button');if(!b)return;chip=b.dataset.k;crumbs=[];for(const x of $('chips').children)x.className=x===b?'on':'';drawLib()};
let searchTimer=0;$('search').oninput=()=>{clearTimeout(searchTimer);searchTimer=setTimeout(()=>{crumbs=[];drawLib()},200)};
$('go').onclick=()=>{code=$('code').value.trim();refresh()};
$('code').onkeydown=e=>{if(e.key==='Enter')$('go').click()};
where(target);
setInterval(tick,250);setInterval(()=>{if(target==='pc'||!state)refresh()},1500);refresh();
</script></body></html>
""";
}

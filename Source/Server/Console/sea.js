'use strict';
const $=id=>document.getElementById(id), pages={overview:'运行概览',players:'玩家与浮城',stock:'库存管理',income:'离线收益',bans:'IP 黑名单',security:'安全审计',game:'游戏审计',runtime:'运行日志',history:'世界存档',rules:'海域设置',settings:'服务器设置'};
const icons=['M3 3h7v7H3zM14 3h7v4h-7zM3 14h7v7H3zM14 11h7v10h-7z','M14 8a4 4 0 1 1-8 0 4 4 0 1 1 8 0M2 21a8 7 0 0 1 16 0M17 4q6 4 0 8M19 15q3 1 3 6','M3 7l9-5 9 5v10l-9 5-9-5zM3 7l9 5 9-5M12 12v10M7 5l9 5','M12 2l9 4v6q0 6-9 10-9-4-9-10V6zM8 12h8','M5 2h10l4 4v16H5zM9 8h4M9 12h7M9 16h7','M2 7q2-3 5 0t5 0t5 0t5 0M2 13q2-3 5 0t5 0t5 0t5 0M2 19q2-3 5 0t5 0t5 0t5 0', 'M3 6h5m4 0h9M3 12h11m4 0h3M3 18h3m4 0h11M8 4h4v4H8zM14 10h4v4h-4zM6 16h4v4H6z'];
const esc=v=>String(v??'—').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const stamp=t=>t?new Date(t*1000).toLocaleString(locale,{hour12:false}):'—';
const state={queued:'已排队',sent:'执行中',done:'已保存'}, kind={join:'加入',leave:'离线',admin:'管理',system:'系统',error:'错误',stock:'库存',note:'备注',guard:'反作弊'};
const nav=document.querySelector('nav');nav.innerHTML=Object.entries(pages).map(([id,title],i)=>`<button data-page="${id}"><svg viewBox="0 0 24 24" width="19" height="19" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round"><path d="${icons[[0,1,2,0,3,4,4,4,2,5,6][i]]}"/></svg>${title}</button>`).join('');
Object.assign(kind,{alert:'历史记录',auth:'身份验证',network:'网络异常',decoy:'隔离演示',inventory:'库存变化',collect:'采集入库',pickup:'打捞确认',bonus:'倍率奖励',gift:'赠与',trade:'交易',adjust:'库存调整',death:'遇难'});
const gameKinds=new Set(['stock','inventory','collect','pickup','bonus','gift','trade','adjust','death']);
const audit=id=>id==='security'||id==='game';
let stockView=[],stockId=null,stockHistory=false,setup=false;
let page='overview',data,logs=[],slice=0,selected=new Set(),pending=0,noticeTimer,refreshTimer,visible=[],roomTimer;
function notice(text){$('notice').hidden=false;$('notice').textContent=text;clearTimeout(noticeTimer);noticeTimer=setTimeout(()=>$('notice').hidden=true,4000)}
function signOut(){closeLive();reportPlayer=reportId=null;$('incomeList').replaceChildren();$('incomeItems').replaceChildren();tail=[];cursor=0;$('terminal').textContent='';dirty=false;++pending;clearTimeout(refreshTimer);stockView=[];selected.clear();logs=[];$('access').hidden=false;$('app').hidden=true;$('password').value='';data=null;hideCode();$('modal').close();$('roomForm').reset();$('adminForm').reset()}
const liveActions=new Set(['stock','editStock','cancelStock','freeze','thaw','rules','multiplier','kick','ban','unban','invite','uninvite','rename','delete','note','editNote','logDelete','worldSave','worldLoad']);
const calls=new Map(),uncertain='操作结果未知，请先核对记录，切勿重复提交';
const commandTimeout=action=>['worldLoad','worldSave'].includes(action)?130000:15000;
function settle(id,error,result){
 const call=calls.get(id);if(!call)return;
 calls.delete(id);clearTimeout(call.timer);
 if(error)call.reject(new Error(tr(error)));else call.resolve(result);
}
function abortCalls(){for(const id of calls.keys())settle(id,uncertain)}
function command(ws,body){
 if(calls.size>=4)throw new Error(tr('请稍后再试'));
 const id=Array.from(crypto.getRandomValues(new Uint8Array(16)),b=>b.toString(16).padStart(2,'0')).join('');
 const text=JSON.stringify({RequestId:id,Command:body});
 if(new TextEncoder().encode(text).length>65536)throw new Error(tr('请求过大，请分批操作'));
 return new Promise((resolve,reject)=>{
  const timer=setTimeout(()=>settle(id,uncertain),commandTimeout(body.Action));
  calls.set(id,{resolve,reject,timer});
  try{ws.send(text)}catch{settle(id,uncertain)}
 });
}
async function api(path,body={},generation=null){
 // Choose the transport once. A timed-out or disconnected write is never retried.
 if(path==='manage'&&liveActions.has(body.Action)&&live?.readyState===WebSocket.OPEN)return command(live,body);
 const response=await fetch('/api/'+path,{method:'POST',headers:{'Content-Type':'application/json','X-Sea':'1'},body:JSON.stringify(body),cache:'no-store',signal:AbortSignal.timeout(commandTimeout(body.Action))}).catch(error=>{
  if(path==='manage'&&liveActions.has(body.Action))throw new Error(tr(uncertain));throw error
 });
 if(response.status===401&&(generation===null||generation===pending))signOut();if(path==='export'&&response.ok)return response.blob();const json=await response.json();if(!response.ok)throw Object.assign(new Error(json.error||'操作失败'),{status:response.status});return json;
}
function run(fn){return async e=>{e?.preventDefault();try{await fn(e)}catch(error){notice(error.message)}}}
$('login').onsubmit=async e=>{
 e.preventDefault();const submit=$('login').querySelector('button');if(submit.disabled)return;
 const title=submit.textContent;submit.disabled=true;submit.textContent=tr('登录中…');$('loginError').textContent='';++pending;
 try{
  const value=$('password').value;$('password').value='';
  if(setup){await api('setup',{Value:value});setup=false;location.reload();return}
  const answer=await api('login',{Value:value});if(answer.preview){showPreview();return}if(answer.setup){initSetup();return}
  go('overview');$('loginError').textContent=tr('登录成功，正在加载概览…');
 }catch(error){$('loginError').textContent=error.message}
 finally{submit.disabled=false;submit.textContent=setup?tr('设置并返回登录'):title}
};
$('logout').onclick=run(async()=>{await api('logout');signOut()});$('address').textContent=location.host;
function hideCode(){clearTimeout(roomTimer);$('room').textContent='';$('showRoom').textContent='查看口令'}
function go(id){$('income').hidden=id!=='income';reportPlayer=reportId=null;stockId=null;stockHistory=false;$('runtime').hidden=id!=='runtime';$('notice').hidden=true;dirty=false;stockView=[];hideCode();page=id;slice=0;selected.clear();$('title').textContent=pages[id];$('search').value='';$('from').value='';$('to').value='';
 document.querySelectorAll('nav button').forEach(btn=>btn.classList.toggle('active',btn.dataset.page===id));
 $('overview').hidden=id!=='overview';$('history').hidden=id!=='history';$('manage').hidden=['income','history','overview','settings','rules','runtime'].includes(id);$('rules').hidden=id!=='rules';$('settings').hidden=id!=='settings';$('from').hidden=$('to').hidden=!audit(id);$('extra').hidden=true;
 const options=id==='players'?{online:'在线',offline:'离线',dead:'遇难'}:audit(id)?Object.fromEntries(Object.entries(kind).filter(([k])=>gameKinds.has(k)===(id==='game'))):{};
 $('filter').innerHTML='<option value="">全部状态</option>'+Object.entries(options).map(([v,l])=>`<option value="${v}">${l}</option>`).join('');$('filter').hidden=['bans','stock'].includes(id);$('search').placeholder=audit(id)?'搜索日志内容':id==='bans'?'搜索 IP、备注':'搜索昵称、IP、物品';$('list').textContent='';$('actions').textContent='';refresh();}
document.querySelectorAll('[data-page]').forEach(btn=>btn.onclick=()=>go(btn.dataset.page));
let items={},catalogZh={},catalogEn={},editable=[],dirty=false;
let onCatalog;
function loadCatalog(){return onCatalog??=Promise.all(['/items.json','/items-en.json'].map(path=>fetch(path,{signal:AbortSignal.timeout(6000)}).then(r=>r.json()))).then(([zh,en])=>{
 catalogZh=zh;catalogEn=en;items=english?en:zh;editable=Object.keys(items).filter(k=>!/^DEPRECATED|^QuestItem_|^RawFish$/.test(k)).sort((a,b)=>items[a].localeCompare(items[b],'zh-CN'));
}).catch(()=>{onCatalog=null;notice('物品目录读取失败，请刷新页面')})}
const searchable=id=>[id,catalogZh[id],catalogEn[id]].join(' ').toLowerCase();
const pretty=id=>items[id]?`${items[id]} · ${id}`:id;
const itemCell=id=>`<b class="name">${esc(items[id]||id)}</b>${items[id]?`<small class="id">${esc(id)}</small>`:''}`;
function attachPicker(input,initial){
 input.placeholder='输入中文名称或 ID';input.type='search';input.value=initial?pretty(initial):'';
 const list=document.createElement('select');list.setAttribute('aria-label','匹配物品');list.size=5;list.className='picker';input.after(list);
 function find(){input.setCustomValidity('');const query=input.value.trim().toLowerCase();
  const matches=editable.filter(id=>searchable(id).includes(query));
  list.replaceChildren(...matches.map(id=>new Option(pretty(id),id)));
  if(matches.length===1)list.selectedIndex=0;
  if(!matches.length)list.append(new Option('没有匹配的物品',''));
 }
 input.oninput=find;list.onchange=()=>{if(list.value){input.value=pretty(list.value);input.setCustomValidity('')}};find();
}
const ruleKeys=['Harvest','Debris','Islands','SaveSeconds','AutoSave','AutoKeep','ManualKeep','Guard','Clock','Capacity','Honeypot'];
function explain(){
 $('guardInfo').textContent=['保留基础校验与防重复结算','管理员查看记录后手动处置','异常玩家可重新加入','同一 IP 下的所有玩家都会受影响'][Number($('Guard').value)];
 $('dirty').textContent=dirty?'有尚未保存的修改':'与服务器设置一致';
}
function readRules(){if(!data?.fleet?.Rules)return;for(const k of ruleKeys)$(k).value=Number(data.fleet.Rules[k]);dirty=false;explain()}
$('rulesForm').oninput=()=>{dirty=true;explain()};$('undo').onclick=readRules;
$('incidents').onclick=()=>{go('security');$('filter').value='guard';$('find').click()};
$('rulesForm').onsubmit=run(async()=>{
 const Rules=Object.fromEntries(ruleKeys.map(k=>[k,Number($(k).value)]));Rules.Honeypot=!!Rules.Honeypot;Rules.AutoSave=!!Rules.AutoSave;const old=data.fleet.Rules;
 const warnings=[];
 if(Rules.Guard>=2&&Rules.Guard!==old.Guard)warnings.push(Rules.Guard===3?'异常时会封禁整个 IP，可能影响共用网络的其他玩家。':'异常时会立即移出玩家。');
 if(Rules.Debris>old.Debris||Rules.Islands>old.Islands)warnings.push('扩容后，已生成的岛屿和漂浮点不会随倍率降低而移除。');
 if(warnings.length&&!await dialog('确认更改海域设置',[],warnings.join(' '),true))return;
 $('applyRules').disabled=true;
 try{const r=await api('manage',{Action:'rules',Rules});dirty=false;notice(r.Notice);await refresh()}finally{$('applyRules').disabled=false}
});

// Only classify known events. Historical messages stay verbatim, including timestamps.
function auditEvent(e){
 const raw=esc(logText(e.message));
 if(page!=='security'||!e.observed)return raw;
 const fields=[['观察到的操作',e.observed],['意图（推测）',e.intent],['操作系统',e.os]];
 return `<div class="audit-event">${raw}<div class="evidence">${fields.map(([label,value])=>`<b>${esc(tr(label))}</b> · ${esc(tr(value))}`).join('<br>')}</div></div>`;
}
function logQuery(){const text=$('search').value.trim();const match=Object.keys(catalogEn).find(k=>catalogEn[k].toLowerCase()===text.toLowerCase());return {Category:page,Item:$('filter').value,Value:page==='game'&&match?match:text,From:Date.parse($('from').value)/1000||0,To:Date.parse($('to').value)/1000+59||0}}
let live=null,watchdog,retryDelay=1000,reportPlayer=null,reportId=null;
function closeLive(){clearTimeout(watchdog);clearTimeout(refreshTimer);const old=live;live=null;abortCalls();old?.close()}
function arm(ws){clearTimeout(watchdog);watchdog=setTimeout(()=>{if(live===ws)ws.close()},8500)}
function subscribe(){if(live?.readyState===WebSocket.OPEN){
 live.send(JSON.stringify({Page:page,Generation:pending,Minutes:Number($('period').value),Cursor:cursor,Filter:audit(page)?logQuery():null}));arm(live)
}}
function onFrame(frame,online){
 if(frame.generation!==pending||frame.page!==page)return;
 if(frame.metrics?.pending){$('updated').textContent=tr('服务器正在保存，稍后自动刷新…');return}
 if(frame.runtime?.length){cursor=frame.runtime.at(-1).seq;tail=tail.concat(frame.runtime).slice(-3000);if(!paused)paintTail()}
 data=frame.metrics;historyRows=frame.history||[];logs=frame.logs||[];
 $('access').hidden=true;$('app').hidden=false;
 $('updated').textContent=tr(data.stale?'游戏状态待更新':online?'实时推送':'正在重连')+' · '+new Date().toLocaleTimeString(locale,{hour12:false});
 $('connection').textContent=tr(online?'已连接':'正在重连');
 const scroll=$('list').querySelector('.scroll')?.scrollLeft;
 render();if(scroll)$('list').querySelector('.scroll')?.scrollTo(scroll,0);
}
function connectLive(){
 if(live)return;
 const ws=live=new WebSocket('wss://'+location.host+'/api/live');arm(ws);
 ws.onopen=()=>{if(live===ws)subscribe()};
 ws.onmessage=e=>{
  if(live!==ws)return;retryDelay=1000;arm(ws);
  const frame=JSON.parse(e.data);
  if(frame.ack)settle(frame.ack,frame.error,frame.result);else onFrame(frame,true);
 };
 ws.onclose=e=>{if(live!==ws)return;live=null;abortCalls();clearTimeout(watchdog);
   if(e.code===1008){signOut();return}
   $('connection').textContent=$('updated').textContent=tr('正在重连');
   refreshTimer=setTimeout(refresh,retryDelay);retryDelay=Math.min(10000,retryDelay*2)
 };
}
async function refresh(){const call=++pending;clearTimeout(refreshTimer);
 try{
  if(['overview','income','players','stock','game'].includes(page))await loadCatalog();if(call!==pending)return;
  if(live){subscribe();return}
  // One bootstrap on entry or connection loss, never a parallel refresh timer during streaming.
  const metrics=await api('dashboard',{Category:page,Quantity:Number($('period').value)},call);if(call!==pending)return;
  if(metrics.setup){initSetup();return}
  const frame={metrics,page,generation:call};
  if(page==='history')frame.history=await api('manage',{Action:'worldList'},call);
  if(audit(page))frame.logs=await api('logs',logQuery(),call);
  if(page==='runtime')frame.runtime=await api('runtime',{From:cursor},call);
  if(call!==pending)return;onFrame(frame,false);connectLive();
 }catch(e){if(call!==pending||e.status===401)return;
  if($('app').hidden)$('loginError').textContent=e.message;else $('updated').textContent=tr('正在重连');
  refreshTimer=setTimeout(refresh,5000)
 }
}
function ranking(id,values){
 const rows=Array.from(values.entries()).sort((a,b)=>b[1]-a[1]).slice(0,6),max=rows[0]?.[1]||1;
 $(id).innerHTML=rows.map(([key,n])=>`<div class="rank"><span class="literal" title="${esc(key)}">${esc(items[key]||key)}</span><meter min="0" max="${max}" value="${n}"></meter><strong>${n.toLocaleString(locale)}</strong></div>`).join('')||'<div class="empty">暂无记录</div>';
}
function overviewBars(all){
 const income=new Map(),resources=new Map();
 for(const r of data.reports||[])for(const i of r.items)if(!['spent','used'].includes(i.kind))income.set(i.item,(income.get(i.item)||0)+i.qty);
 for(const p of all)if(!p.Dead)for(const [key,n] of Object.entries(p.Stock))if(n>0)resources.set(key,(resources.get(key)||0)+n);
 ranking('incomeBars',income);ranking('resourceBars',resources);
}
function duration(r){const seconds=Math.max(0,(r.end||data.now)-r.start);return `${Math.floor(seconds/3600)} h ${Math.floor(seconds%3600/60)} min ${seconds%60} s`}
function reportTime(v){const d=new Date(v*1000),pad=n=>String(n).padStart(2,'0');return `${d.getFullYear()}.${pad(d.getMonth()+1)}.${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`}
function showReports(all){
 const reports=data.reports||[],player=all.find(x=>x.Id===reportPlayer),trips=reports.filter(x=>x.ship===reportPlayer);
 const trip=trips.find(r=>r.id===reportId)||trips[0];
 $('incomeList').innerHTML=table(['船长','状态','最近离线','入库总数','操作'],all.map(p=>{
   const r=reports.find(x=>x.ship===p.Id),n=r?.items.reduce((a,i)=>a+(['spent','used'].includes(i.kind)?0:i.qty),0);
   return {cells:[`<b class="literal">${esc(p.Name)}</b>`,badge(p.Dead?'遇难':p.Online?'在线':'离线',p.Online),stamp(r?.start),n??'—',`<button class="link" data-report="${esc(p.Id)}">查看报告</button>`]}
 }));
 const details=$('incomeDetails');details.hidden=!player;if(!player)return;
 $('incomeName').textContent=player.Name;
 const options=trips.map(r=>`<option value="${r.id}">${reportTime(r.start)}</option>`).join('');
 const picker=$('trip');if(picker.innerHTML!==options)picker.innerHTML=options;picker.hidden=trips.length<2;
 if(trip)picker.value=trip.id;
 $('incomePeriod').textContent=trip?tr('离线时间')+'  '+reportTime(trip.start)+'  –  '+(trip.end?reportTime(trip.end):tr('当前'))+'  ·  '+duration(trip):tr('暂无离线记录');
 $('incomeItems').innerHTML=trip?[['gather','采集入库'],['made','工坊产出'],['spent','生产消耗'],['received','托管净增加'],['used','托管净减少']].map(([k,label])=>{
    const rows=trip.items.filter(i=>i.kind===k);return rows.length?`<div><h3>${tr(label)}</h3>`+rows.map(i=>`<div class="bar gain"><span>${itemCell(i.item)}</span><strong>× ${i.qty.toLocaleString(locale)}</strong></div>`).join('')+'</div>':''
 }).join('')||'<div class="empty">本次离线尚无入库或消耗</div>':'';
}
$('incomeList').onclick=e=>{const btn=e.target.closest('tr')?.querySelector('[data-report]');if(btn){reportPlayer=btn.dataset.report;reportId=null;render();$('incomeDetails').scrollIntoView({behavior:'smooth',block:'nearest'})}};
$('trip').onchange=e=>{reportId=Number(e.target.value);render()};
$('closeReport').onclick=()=>{reportPlayer=null;render()};
$('freeze').onclick=run(async()=>{if(!data||$('freeze').disabled)return;$('freeze').disabled=true;
 try{await update(data.speed?'freeze':'thaw',{})}finally{$('freeze').disabled=false}});
$('refresh').onclick=refresh;$('period').onchange=refresh;$('find').onclick=()=>{stockView=[];slice=0;selected.clear();refresh()};$('filter').onchange=$('find').onclick;$('search').onkeydown=e=>{if(e.key==='Enter')$('find').click()};
$('prev').onclick=()=>{slice--;render()};$('next').onclick=()=>{slice++;render()};
function chart(){if(!data||page!=='overview')return;
 const cvs=$('chart'),w=cvs.clientWidth,h=216,dpr=window.devicePixelRatio||1;if(!w)return;cvs.width=w*dpr;cvs.height=h*dpr;const ctx=cvs.getContext('2d');ctx.scale(dpr,dpr);ctx.font='12px system-ui';ctx.textAlign='right';
 const scale=Math.max(4,data.limit,...data.samples.map(r=>r[3])),rows=data.samples,first=rows[0]?.[0]||data.now,last=rows.at(-1)?.[0]||data.now;
 for(let i=0;i<5;i++){const y=10+i*48;ctx.fillStyle='#71878a';ctx.fillText((100-i*25)+'%',35,y+5);ctx.fillText(String(Math.ceil(scale*(4-i)/4)),w-2,y+5);ctx.strokeStyle='#e6eeef';ctx.beginPath();ctx.moveTo(43,y);ctx.lineTo(w-21,y);ctx.stroke()}
 for(const [index,color] of [[1,'#2766ed'],[2,'#00a582'],[3,'#e0982b']]){ctx.beginPath();ctx.lineWidth=2;ctx.strokeStyle=color;ctx.lineJoin='round';let x,y,previous=0;
 for(const r of rows){x=43+(r[0]-first)/Math.max(1,last-first)*(w-65);y=202-192*r[index]/(index===3?scale:100);if(!previous||r[0]-previous>35)ctx.moveTo(x,y);else ctx.lineTo(x,y);previous=r[0]}ctx.stroke();if(rows.length){ctx.beginPath();ctx.arc(x,y,3,0,Math.PI*2);ctx.fillStyle=color;ctx.fill()}}
 $('time').innerHTML=`<span>${stamp(first)}</span><span>${stamp(last)}</span>`;
}
window.addEventListener('resize',chart);
const badge=(label,on)=>`<span class="badge ${on?'':'off'}">${esc(label)}</span>`;
const playerCols=['船长','状态','最近 IP','居民','世界日','延迟','运动上行','上次同步'];
const playerRow=p=>['<span class="literal">'+esc(p.Name)+'</span>',badge(p.Dead?'遇难':p.Worker?'托管':p.Online?'在线':'离线',p.Online),esc(p.Ip),p.Population,p.Day,p.Online?Math.round(p.Ping)+' ms':'—',p.Online&&p.MotionHz?p.MotionHz+' Hz':'—',stamp(p.Updated)];
function table(cols,rows,boxes=false){if(!rows.length)return '<div class="empty">暂无符合条件的记录</div>';return `<div class="scroll"><table><thead><tr>${boxes?'<th><input aria-label="本页全选" id="selectall" type="checkbox"></th>':''}${cols.map(c=>`<th>${c}</th>`).join('')}</tr></thead><tbody>${rows.map(r=>`<tr>${boxes?`<td><input type="checkbox" aria-label="选择记录" data-id="${esc(r.key)}" ${selected.has(r.key)?'checked':''}></td>`:''}${r.cells.map(c=>`<td>${c}</td>`).join('')}</tr>`).join('')}</tbody></table></div>`}
function action(caption,method,red=false){const b=document.createElement('button');b.textContent=caption;b.onclick=run(method);if(red)b.className='red';$('actions').append(b)}
function pick(one=false){const ids=[...selected];if(!ids.length||(one&&ids.length!==1))throw new Error(one?'请选择一项':'请先勾选记录');return ids}
function players(){const ids=pick();return data.fleet.Players.filter(p=>ids.includes(p.Id))}
function ips(){const ids=[...new Set(players().map(p=>p.Ip).filter(Boolean))];if(!ids.length)throw new Error('暂无可用 IP，请等待玩家上线');return ids}
function dialog(title,fields=[],info='',danger=false){return new Promise(resolve=>{
 const box=$('modal'),form=$('editor'),target=$('fields');$('modalTitle').textContent=title;target.replaceChildren();if(info){const p=document.createElement('p');p.textContent=info;target.append(p)}
 for(const [name,label,value='',type='text'] of fields){const l=document.createElement('label');l.textContent=label;const f=document.createElement('input');f.name=name;f.value=value;f.type=type;f.autocomplete='off';f.required=name!=='Note';if(name==='Quantity'){f.min=-99;f.max=99}if(name==='Confirm')f.pattern='RESET';l.append(f);target.append(l);if(name==='Item')attachPicker(f,value)}
 $('confirm').className=danger?'red':'primary';$('confirm').textContent=danger?'确认执行':'确认';form.onsubmit=e=>{e.preventDefault();const values=Object.fromEntries(new FormData(form));if('Quantity'in values)values.Quantity=Number(values.Quantity);
 if('Item'in values){const key=values.Item.trim().toLowerCase();const exact=editable.filter(id=>[id,catalogZh[id],catalogEn[id],pretty(id)].some(v=>v.toLowerCase()===key));
  if(exact.length!==1){const input=form.elements.Item;input.setCustomValidity('请从列表中选择具体物品');input.reportValidity();return}
  values.Item=exact[0];}
 resolve(values);box.close()};$('cancel').onclick=()=>box.close();box.onclose=()=>resolve(null);box.showModal();})}
async function update(Action,values){if(!values)return;const r=await api('manage',{Action,...values});notice(r.Notice||'已完成');selected.clear();hideCode();await refresh()}
async function confirmAction(title,actionName,ids,note=''){if(await dialog(title,[],note,true))await update(actionName,{Ids:ids,Confirm:'DELETE'})}
async function ban(Ids){const v=await dialog('封禁 IP',[['Note','备注（选填）']],Ids.join('、')+' 连接的所有玩家将断开',true);if(v)await update('ban',{Ids,...v})}
async function adjust(Ids,current,initial){if(!editable.length)throw Error('物品目录未就绪，请刷新');
 const v=await dialog(current?'编辑调整':'调整玩家资源',[['Item','物品名称或 ID',current?.Item||initial||''],['Quantity','增减数量，负数扣除',current?.Quantity||1,'number']],`已选择 ${Ids.length} 项，单次可调整 1–99 件。`);if(v)await update(current?'editStock':'stock',{Ids,...v})}
let historyRows=[],historyBusy=false;
async function doHistory(Action,values){
 if(historyBusy)return;historyBusy=true;$('worldSave').disabled=true;notice(Action==='worldLoad'?'正在读取世界存档…':'正在同步船队并存档…');
 try{await update(Action,values)}finally{historyBusy=false;$('worldSave').disabled=false}
}
$('worldSave').onclick=run(()=>doHistory('worldSave',{}));$('saveType').onchange=()=>render();
$('worldList').onclick=run(async e=>{
 const entry=historyRows.find(v=>v.id===e.target.closest('[data-load]')?.dataset.load);if(!entry||historyBusy)return;
 const text=stamp(entry.stamp)+' · '+tr('世界日')+' '+entry.day+'。 '+tr('所有玩家将断开连接，整个世界会回到该时刻。');
 if(await dialog('确认读取世界存档？',[],text,true))await doHistory('worldLoad',{Ids:[entry.id],Confirm:'RESTORE'});
});
function render(){if(!data)return;const fleet=data.fleet,all=fleet.Players;if(page==='income'){showReports(all);return}
 if(page==='history'){
   const r=fleet.Rules,labels={manual:'手动档',auto:'自动档',safety:'回档前保护档'};
   $('retention').textContent=tr('自动存档')+' '+(r.AutoSave?r.SaveSeconds+' s':tr('关闭'))+'  ·  '+tr('自动档')+' '+r.AutoKeep+'  /  '+tr('手动档')+' '+r.ManualKeep;
   $('historyTitle').textContent=tr('世界日')+' '+data.worldDay+'  ·  '+(data.speed?data.speed+'×':tr('已冻结'));
   $('worldList').innerHTML=table(['存档时间','类型','世界日','大小','操作'],historyRows.filter(a=>!$('saveType').value||$('saveType').value===a.kind).map(a=>({cells:[stamp(a.stamp),badge(labels[a.kind],a.kind==='manual'),a.day,(a.bytes/1048576).toFixed(2)+' MB',`<button data-load="${esc(a.id)}">读取</button>`]})));return;
 }
 if(page==='rules'){if(!dirty)readRules();return}
 if(page==='overview'){
 overviewBars(all);const rule=fleet.Rules;
 $('worldDay').textContent=tr('世界日')+' '+data.worldDay+'  ·  '+(data.speed?data.speed+'×':tr('已冻结'));
 $('worldMode').textContent=tr(!data.speed?'世界时钟与模拟已暂停':data.simulation?'离线船由模拟实例托管':'无人在线时继续计时，按离线指令采集和生产');
 $('freeze').textContent=tr(data.speed?'冻结世界':'解冻世界');
 $('ruleSummary').innerHTML=[['采集收益',rule.Harvest+' 倍'],['漂浮资源点',rule.Debris+' 倍'],['资源岛屿',rule.Islands+' 倍'],['自动存档',rule.AutoSave?rule.SaveSeconds+' 秒':'关闭'],['反作弊',['关闭','仅记录','记录并踢出','记录并封禁 IP'][rule.Guard]]].map(([k,v])=>`<div><span>${k}</span><b>${esc(v)}</b></div>`).join('');
 const r=data.samples.at(-1)||[0,0,0,0,0];$('metrics').innerHTML=[['在线玩家',`${data.online} / ${data.limit||'∞'}`,`${data.saves} 艘浮城`],['CPU',r[1]+'%',`服务内存 ${r[4]} MB`],['系统内存',r[2]+'%',`磁盘剩余 ${data.disk} GB`],['成交次数',data.trades,`已拾取 ${data.loot} 份物资`]].map(([n,v,d],i)=>`<div class="card stat"><div class="statHead">${n}<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linejoin="round"><path d="${[icons[1],'M6 6h12v12H6zM9 2v4M15 2v4M9 18v4M15 18v4M2 9h4M2 15h4M18 9h4M18 15h4M9 9h6v6H9z','M2 6h20v12H2zM6 9v5M10 9v5M14 9v5M18 9v5M6 18v3M18 18v3','M3 7h17l-4-4M21 17H4l4 4'][i]}"/></svg></div><strong>${v}</strong><em>${d}</em></div>`).join('');chart();$('online').innerHTML=data.online?table(playerCols,all.filter(p=>p.Online).map(p=>({cells:playerRow(p)}))):'<div class="empty">当前没有在线玩家</div>';return}
 if(page==='settings'||page==='runtime')return;
 const q=$('search').value.trim().toLowerCase(),filter=$('filter').value;let rows=[],cols=[];$('actions').replaceChildren();$('extra').hidden=true;
 if(page==='players'){
 cols=playerCols;rows=all.filter(p=>!filter||(filter==='dead'?p.Dead:filter==='online'?p.Online:!p.Online)).map(p=>({key:p.Id,cells:playerRow(p)}));
 action('查看库存',()=>{stockView=pick();render();$('extra').scrollIntoView({behavior:'smooth'})});
 action('调整资源',()=>adjust(pick()));action('移出',()=>confirmAction('移出同 IP 玩家','kick',ips(),ips().join('、')));action('封禁',()=>ban(ips()),true);
 action('修改昵称',async()=>{const Ids=pick(true),v=await dialog('修改离线昵称',[['Value','新昵称',players()[0].Name]]);if(v)await update('rename',{Ids,...v})});
 action('删除浮城',()=>confirmAction('删除选中浮城及其库存？','delete',pick(),'此操作不可撤销，仅限离线玩家。'),true);
 action('新增待加入昵称',async()=>update('invite',await dialog('登记待加入昵称',[['Value','船长昵称']],'玩家首次登录后创建浮城，登记本身不占用船位。')));
 if(data.invites?.length){$('extra').hidden=false;$('extra').innerHTML='<h2>待加入昵称</h2><div class="buttons"></div>';for(const name of data.invites){const b=document.createElement('button');b.textContent=name+'  ×';b.onclick=run(()=>update('uninvite',{Ids:[name]}));$('extra').lastChild.append(b)}}
 const viewing=all.filter(p=>stockView.includes(p.Id));
 if(viewing.length){$('extra').hidden=false;$('extra').innerHTML='<div class="bar"><strong>库存详情</strong><button id="closeStock">收起</button></div>'+viewing.map(p=>`<h2>${esc(p.Name)} · 可用库存</h2>`+table(['物品名称 / ID','数量'],Object.entries(p.Stock).map(([k,v])=>({cells:[itemCell(k),v]})))).join('');$('closeStock').onclick=()=>{stockView=[];render()}}
 }else if(page==='stock'){
 const p=all.find(p=>p.Id===stockId);
 if(!p&&!stockHistory){
   cols=['船长','状态','物资种类','可用数量','上次同步','操作'];rows=all.map(p=>({key:p.Id,cells:[`<b class="literal">${esc(p.Name)}</b>`,badge(p.Online?'在线':'离线',p.Online),Object.keys(p.Stock).length,Object.values(p.Stock).reduce((a,b)=>a+b,0),stamp(p.Updated),`<button class="link" data-stock="${p.Id}">查看库存</button>`]}));
   action('批量调整',()=>adjust(pick()));action('调整历史',()=>openStock(null,true));
 }else{
   action('返回玩家列表',()=>openStock(null));
   if(p)action('新增调整',()=>adjust([p.Id]));
   if(stockHistory){
    cols=['船长','物品名称 / ID','数量变化','状态','提交时间'];rows=fleet.Changes.filter(c=>!p||c.Player===p.Id).map(c=>({key:c.Id,cells:[esc(all.find(p=>p.Id===c.Player)?.Name),itemCell(c.Item),c.Quantity>0?'+'+c.Quantity:c.Quantity,badge(state[c.Status]||c.Status,c.Status==='done'),stamp(c.Created)]}));
    action('编辑待办',()=>{const ids=pick(true);return adjust(ids,fleet.Changes.find(c=>c.Id===ids[0]))});action('取消或删除记录',()=>confirmAction('取消等待中的调整，或移除已结束记录？','cancelStock',pick(),'已保存的物品数量将保留。'),true);
   }else{
    $('title').textContent=pages.stock+'  /  '+p.Name;cols=['物品名称 / ID','可用数量','操作'];rows=Object.entries(p.Stock).filter(([id])=>searchable(id).includes(q)).map(([id,n])=>({key:id,cells:[itemCell(id),n,`<button data-adjust="${esc(id)}">调整</button>`]}));
    action('调整历史',()=>openStock(p.Id,true));
   }
 }
 }else if(page==='bans'){
 cols=['IP 地址','备注','封禁时间'];rows=fleet.Bans.map(b=>({key:b.Ip,cells:[esc(b.Ip),esc(b.Note),stamp(b.Since)]}));
 action('批量添加',async()=>{const v=await dialog('新增封禁',[['Value','IP，以空格或逗号分隔'],['Note','备注（选填）']]);if(v)await update('ban',{Ids:v.Value.split(/[\s,，]+/).filter(Boolean),Note:v.Note})});action('修改备注',()=>ban(pick()));action('解除封禁',()=>confirmAction('解除所选 IP 的封禁？','unban',pick()));
 }else if(audit(page)){
 cols=['时间','类型','事件'];rows=logs.map(e=>({key:String(e.seq),cells:[stamp(e.stamp),esc(kind[e.kind]||e.kind),auditEvent(e)]}));
 action('下载查询结果',async()=>{const url=URL.createObjectURL(await api('export',logQuery()));const a=document.createElement('a');a.href=url;a.download='shared-sea.log';a.click();setTimeout(()=>URL.revokeObjectURL(url),3000)});
 action('添加备注',async()=>update('note',await dialog('新增备注',[['Value','内容']])));action('编辑备注',async()=>{const ids=pick(true),line=logs.find(e=>String(e.seq)===ids[0]);if(line?.kind!=='note')throw new Error('仅可编辑手工备注');const v=await dialog('修改备注',[['Value','内容',line.message]]);if(v)await update('editNote',{Ids:ids,...v})});
 action('删除记录',()=>confirmAction('删除所选日志？','logDelete',pick(),'管理操作审计将保留。'),true);
 }
 if(!audit(page)&&q&&!(page==='stock'&&stockId&&!stockHistory))rows=rows.filter(row=>row.cells.join(' ').toLowerCase().includes(q)||['players','stock'].includes(page)&&Object.keys(all.find(p=>p.Id===row.key)?.Stock||{}).some(id=>searchable(id).includes(q)));const activeKeys=new Set(rows.map(r=>r.key));for(const key of selected)if(!activeKeys.has(key))selected.delete(key);const max=Math.max(0,Math.ceil(rows.length/12)-1);slice=Math.max(0,Math.min(slice,max));visible=rows.slice(slice*12,slice*12+12);$('list').innerHTML=table(cols,visible,!(page==='stock'&&stockId&&!stockHistory));
 $('list').querySelectorAll('[data-stock]').forEach(b=>{b.closest('tr').onclick=e=>{if(!e.target.closest('input'))openStock(b.dataset.stock)}});
 $('list').querySelectorAll('[data-adjust]').forEach(b=>b.onclick=run(()=>adjust([stockId],null,b.dataset.adjust)));
 const summary=()=>{$('total').textContent=`${rows.length} 条 · 第 ${slice+1} / ${max+1} 页 · 已选 ${selected.size}`;if($('selectall'))$('selectall').checked=visible.every(row=>selected.has(row.key))};summary();$('prev').disabled=slice===0;$('next').disabled=slice===max;
 $('list').querySelectorAll('input[data-id]').forEach(el=>el.onchange=()=>{el.checked?selected.add(el.dataset.id):selected.delete(el.dataset.id);summary()});if($('selectall'))$('selectall').onchange=e=>{const all=e.target.checked;for(const row of visible)all?selected.add(row.key):selected.delete(row.key);render()};
}
$('showRoom').onclick=run(async()=>{if($('room').textContent){hideCode();return}const result=await api('manage',{Action:'view'});$('room').textContent=result.Admin.Room;$('showRoom').textContent='隐藏口令';roomTimer=setTimeout(hideCode,15000)});
$('roomForm').onsubmit=run(async()=>{await update('password',{Value:$('newRoom').value});$('roomForm').reset()});
$('adminForm').onsubmit=run(async()=>{await api('manage',{Action:'adminPassword',Value:$('newAdmin').value,Note:$('oldAdmin').value});signOut();notice('请使用新密码登录')});
$('reset').onclick=run(async()=>{const v=await dialog('永久清空海域',[['Confirm','请输入 RESET 确认重置']],'所有船只和游戏进度将永久删除。',true);if(v){await update('reset',v);go('overview')}});
function openStock(id,history=false){stockId=id;stockHistory=history;slice=0;selected.clear();$('search').value='';$('title').textContent=history?'调整历史':pages.stock;render()}
function initSetup(){setup=true;$('login').querySelector('h1').textContent='设置本机管理密码';$('login').querySelector('button').textContent='设置并返回登录';$('password').minLength=12;$('password').placeholder='独立密码，最少 12 位';$('password').autocomplete='new-password'}
let tail=[],cursor=0,paused=false;
function paintTail(){const t=$('terminal'),q=$('tailFilter').value.toLowerCase();t.textContent=tail.map(e=>`${stamp(e.stamp)}  [${e.kind}]  ${logText(e.message)}`).filter(s=>s.toLowerCase().includes(q)).join('\n');if(!paused)t.scrollTop=t.scrollHeight}
$('tailFilter').oninput=paintTail;$('pauseTail').onclick=()=>{paused=!paused;$('pauseTail').textContent=paused?'继续滚动':'暂停滚动';if(!paused)paintTail()};
$('downloadTail').onclick=()=>{const a=document.createElement('a');a.href=URL.createObjectURL(new Blob([$('terminal').textContent],{type:'text/plain;charset=utf-8'}));a.download='runtime.log';a.click();setTimeout(()=>URL.revokeObjectURL(a.href),5000)};
function showPreview(){
 ++pending;data=null;closeLive();
 clearTimeout(refreshTimer);document.body.innerHTML='<main class="preview"><header><h1>同一片海</h1><small>SHARED SEA</small></header><div class="buttons" id="sandbox"></div><article class="card" id="sample"></article></main>';
 const panels={overview:'在线玩家 · 3 / 12   CPU · 19%   内存 · 42%',players:'01   Northwind     /     02   Siren     /     03   Luna',stock:'Wet Wood × 48   /   Plastic × 21',logs:'10:31:12  SAVE   #1   184 KB',settings:'自动保存 · 30 s',save:'已保存',kick:'已移出'};
 const render=id=>{$('sample').textContent=tr(panels[id])};render('overview');
 for(const id of Object.keys(panels)){const btn=document.createElement('button');btn.textContent=pages[id]||({logs:'运行日志',kick:'移出',save:'保存'})[id];btn.onclick=async()=>{try{const r=await api('preview',{Action:id});if(!r.end){render(id);return}$('sandbox').replaceChildren();$('sample').textContent=tr('操作已记录')}catch{location.reload()}};$('sandbox').append(btn)}
}
refresh();

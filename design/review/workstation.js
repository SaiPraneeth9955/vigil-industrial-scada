'use strict';
const $ = id => document.getElementById(id);
const workspaces = [
  ['operations', 'Operations Overview', '▤', 'Parcel sorting line / A01'],
  ['historian', 'Historian & Trends', '⌁', 'Recorded parcel telemetry'],
  ['journal', 'Alarm & Event Journal', '◇', 'Diagnostic events and supervisory review'],
  ['archive', 'Batch Archive Review', '▥', 'Fictional archive records'],
  ['diagnostics', 'System Diagnostics & Validation', '⊞', 'Connection, ingestion, and validation']
];
const colors = ['#33679d','#278171','#956636'];
const signals = ['Speed','SpeedTarget','Drive'];
const details = {
  feed: ['Infeed conveyor', 'The optical sensor reports a clear beam. Encoder feedback is available.'],
  gate: ['Diverter gate', 'Current indicated route is left. Gate command and feedback agree.'],
  out: ['Discharge', 'Left and right totals come from the simulated runtime counters.']
};
let page = 'operations', concept = 'console', observer, range = 30, cursor = 73;
let selected = new Set(signals), filter = 'All events', latest = 'Start · accepted';
let archive = 'AR-25-003', comparison = '', note = '', review = 'Pending review';
const alarms = [
  { utc:'14:27:18.406', severity:'Warning', event:'Stale encoder sample', source:'Parcel line / Encoder', state:'Cleared', review:'Pending' },
  { utc:'14:26:53.280', severity:'High', event:'Parcel jam detected', source:'Parcel line / Diverter', state:'Active', review:'Pending' },
  { utc:'14:23:12.902', severity:'Advisory', event:'Session restored', source:'OPC UA / Client', state:'Recorded', review:'Reviewed' },
  { utc:'14:22:58.107', severity:'Warning', event:'Link interrupted', source:'OPC UA / Client', state:'Cleared', review:'Reviewed' },
  { utc:'14:15:43.001', severity:'Advisory', event:'Recorder observation missing', source:'Archive / AR-25-003', state:'Recorded', review:'Reviewed' }
];
const archives = ['AR-25-001','AR-25-002','AR-25-003','AR-25-004','AR-25-005'];
const esc = value => String(value).replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const pill = (text, kind = '') => '<span class="pill ' + kind + '">' + text + '</span>';
const btn = (text, action, style = '') => '<button type="button" class="' + style + '" data-action="' + action + '">' + text + '</button>';
const panel = (title, body, right = '', extra = '') => '<section class="panel ' + extra + '"><div class="panel-head"><h2>' + title + '</h2>' + right + '</div>' + body + '</section>';
const content = body => '<div class="panel-content">' + body + '</div>';
const pairs = rows => rows.map(([label, value]) => '<div class="pair"><span>' + label + '</span><strong>' + value + '</strong></div>').join('');
const table = (headers, rows) => '<div class="table-overflow" tabindex="0" role="region" aria-label="' + esc(headers.join(', ')) + '"><table><thead><tr>' + headers.map(h => '<th scope="col">'+h+'</th>').join('') + '</tr></thead><tbody>' + rows.map(row => '<tr>' + row.map(cell => '<td>'+cell+'</td>').join('') + '</tr>').join('') + '</tbody></table></div>';
const mono = text => '<span class="mono">' + text + '</span>';
const head = (title, subtitle, meta, archivePage = false) =>
  '<div class="context"><span><b>' + (archivePage ? 'Archive' : 'Supervision') + '</b> &nbsp;/&nbsp; ' + (archivePage ? 'Training records' : 'Interlock simulation') + '</span><span class="mono">STATION VGL-01</span></div>' +
  '<div class="heading"><div><h1>' + title + '</h1><p>' + subtitle + '</p></div>' + meta + '</div>';
const metrics = () => '<div class="metrics">' + [
  ['Line state','Running','','State observed from simulator',true],
  ['Belt speed','0.84','m/s','Good · OPC UA'],
  ['Speed target','0.90','m/s','Target from controller'],
  ['Transfers','128','','76 left · 52 right'],
  ['Publishing interval','100','ms','Requested 100 ms']
].map(([label, value, unit, foot, words]) => '<div class="metric"><span class="label">'+label+'</span><div class="value'+(words?' words':'')+'">'+value+(unit?'<small>'+unit+'</small>':'')+'</div><p>'+foot+'</p></div>').join('') + '</div>';
const signalTable = () => table(['Signal','Value','Unit','Quality','Acquired UTC'],[
  ['Speed',mono('0.84'),'m/s',pill('Good','good'),mono('14:28:09.604')],
  ['Encoder',mono('24.61'),'m',pill('Good','good'),mono('14:28:09.604')],
  ['Drive',mono('0.58'),'ratio',pill('Good','good'),mono('14:28:09.604')],
  ['GateActual','Left','—',pill('Good','good'),mono('14:28:09.603')]
]);
const command = () => panel('Supervisor commands',content('<p class="muted">Parcel line A01 · Operator</p><div class="command-grid">'+btn('Hold','cmd:Hold','primary')+btn('Stop','cmd:Stop','danger')+'</div><div class="command-last"><span class="label">Latest write response</span><p class="mono" id="latest-write">'+latest+'</p></div>'),pill('Simulator'));
const linkPanel = () => panel('Session health',content(pairs([
  ['Endpoint',mono('127.0.0.1:4840')],['Transport',pill('Connected','good')],['Namespace','Validated · 24 nodes'],
  ['Publishing',mono('100 ms')],['Data freshness','Receiving updates']
])),mono('OPC UA'));
const eventSummary = () => panel('Recent events',table(['UTC','Event','Review'],alarms.slice(0,2).map((event,i)=>[
  mono(event.utc.slice(0,8)),btn(esc(event.event),'event:'+i,'link'),pill(event.review,event.review==='Pending'?'warn':'good')
])),'<a class="link" href="#journal">Open journal</a>');
function operations() {
  const title = head('Operations Overview','Parcel sorting line · A01',pill('Connected','good'));
  const equipment = panel('Parcel flow',
    '<div class="diagram" tabindex="0" role="region" aria-label="Parcel flow schematic"><canvas id="flow" role="img" aria-label="Infeed conveyor leads through an optical sensor to a diverter and two discharge branches"></canvas></div><div class="caption"><div class="chart-tools">'+btn('Infeed','device:feed','link')+btn('Diverter','device:gate','link')+btn('Discharge','device:out','link')+'</div><span>Equipment feedback · preview sample</span></div>',
    '<small class="mono">INTERLOCK / A01</small>');
  if (concept === 'register')
    return title + metrics() + '<div class="shift-grid"><div class="stack">'+panel('Shift event register',eventsTable())+panel('Line signal register',signalTable())+'</div><div class="stack">'+equipment+command()+linkPanel()+'</div></div>';
  return title + metrics() + '<div class="main-grid"><div class="stack">'+equipment+panel('Signal readings',signalTable(),'<a class="link" href="#historian">Open trends</a>')+'</div><aside class="stack">'+command()+linkPanel()+eventSummary()+'</aside></div>';
}
function historian() {
  const time = '<div class="segments" aria-label="Time range">'+[15,30,60].map(n=>'<button type="button" data-action="range:'+n+'" aria-pressed="'+(range===n)+'">'+n+' min</button>').join('')+'</div>';
  const legend = '<div class="legend">'+signals.map((name,i)=>'<label><input type="checkbox" data-signal="'+name+'" '+(selected.has(name)?'checked':'')+'><i class="trace" style="--trace:'+colors[i]+'"></i>'+name+'</label>').join('')+'</div>';
  const chart = panel('Acquisition time', '<div class="toolbar">'+time+btn('Export sample CSV','csv','push')+'</div>'+legend+
    '<div class="chart"><canvas id="trend" role="img" aria-label="Three historical traces with an inspection cursor and a missing-data gap"></canvas></div>'+
    '<div class="caption"><label class="chart-tools">Inspect time <input type="range" min="0" max="100" value="'+cursor+'" id="cursor"></label><span>Dashed line · alarm occurrence</span></div>',pill('Persisted sample'));
  const inspection = panel('Cursor readings',content('<p class="mono" id="cursor-time">14:21:54 UTC</p>'+pairs([
    ['Speed','<span class="mono" id="cursor-speed">0.84 m/s</span>'],['SpeedTarget',mono('0.90 m/s')],['Drive',mono('0.58 ratio')],['Data quality',pill('Good','good')]
  ])));
  return head('Historian & Trends','Parcel line A01 · acquisition timestamps in UTC', btn('Go to operations','nav:operations'))+
    '<div class="main-grid"><div class="stack">'+chart+panel('Trace summary',table(['Signal','Unit','Sample minimum','Sample maximum','Quality'],[
      ['Speed','m/s',mono('0.00'),mono('0.93'),'Recorded gap'],
      ['SpeedTarget','m/s',mono('0.60'),mono('0.90'),'Good'],
      ['Drive','ratio',mono('0.00'),mono('0.69'),'Recorded gap']
    ]))+'</div><aside class="stack">'+inspection+eventSummary()+'</aside></div>';
}
function eventsTable() {
  const rows = alarms.map((event,i)=>[event,i]).filter(([event]) => filter==='All events'||(filter==='Active'&&event.state==='Active')||(filter==='Pending review'&&event.review==='Pending')||(filter==='Archive'&&event.source.startsWith('Archive')));
  return table(['Occurred UTC','Severity','Diagnostic event','Source','Lifecycle','Review'], rows.map(([event,i])=>[
    mono(event.utc),pill(event.severity,event.severity==='High'?'alert':event.severity==='Warning'?'warn':''),
    btn(esc(event.event),'event:'+i,'link'),event.source,event.state,pill(event.review,event.review==='Pending'?'warn':'good')
  ]));
}
function journal() {
  const select = ['All events','Active','Pending review','Archive'].map(item=>'<option '+(filter===item?'selected':'')+'>'+item+'</option>').join('');
  return head('Alarm & Event Journal','Inspect equipment diagnostics and record supervisory review',pill(alarms.filter(e=>e.review==='Pending').length+' pending','warn'))+
    '<div class="main-grid"><div class="stack">'+panel('Event register','<div class="toolbar"><label>Show <select id="filter">'+select+'</select></label>'+btn('Export sample CSV','csv','push')+'</div>'+eventsTable())+'</div><aside class="stack">'+
    panel('Event review',content('<span class="label">Selected example</span><h3>Parcel jam detected</h3>'+pairs([
      ['Lifecycle',pill('Active','alert')],['Review',pill(alarms[1].review,alarms[1].review==='Pending'?'warn':'good')],['Observed',mono('14:26:53.280 UTC')]
    ])+'<div class="command-grid">'+btn('Open event','event:1','primary')+'</div>'))+'</aside></div>';
}
function archiveView() {
  const records = panel('Archive catalogue',content('<p class="label">Archive series A</p><div class="archive-list">'+archives.map(id=>'<button type="button" data-action="archive:'+id+'" aria-pressed="'+(id===archive)+'">'+id+'<small>Training unit '+(Number(id.slice(-1))%2+1)+'</small></button>').join('')+'</div>'));
  const record = panel(archive,content(pairs([['Group','Archive series A'],['Provenance',pill('Synthetic record')],['Review',pill(review,review==='Reviewed'?'good':'warn')]]))+
    '<div class="toolbar"><label>Compare with <select id="compare"><option value="">Select record</option>'+archives.filter(id=>id!==archive).map(id=>'<option '+(id===comparison?'selected':'')+'>'+id+'</option>').join('')+'</select></label>'+btn('Download sample report','report','push')+'</div>'+
    '<div class="legend"><span>● Recorder channel A</span><span>'+(comparison?'● '+comparison:'○ Recorder channel B')+'</span></div><div class="chart small"><canvas id="record-chart" role="img" aria-label="Recorded training observations with a missing sample"></canvas></div>'+
    table(['Recorded UTC','Quality','Diagnostic note'],[
      [mono('09:45:00'),pill('Missing','warn'),'Observation absent from archive'],
      [mono('09:50:00'),pill('Uncertain','warn'),'Recorder flagged one observation']
    ]),pill('Observation only'));
  const reviewPanel=panel('Review annotation',content('<label for="annotation">Reviewer note</label><textarea id="annotation" rows="3" maxlength="500">'+esc(note)+'</textarea><div class="command-grid">'+btn('Mark reviewed','review','primary')+'</div><p class="muted" id="review-status" role="status">'+review+'</p>'));
  return head('Batch Archive Review','Educational record inspection and comparison',pill('Fictional archive'),true)+
    '<div class="main-grid"><div class="stack">'+record+'</div><aside class="stack">'+records+reviewPanel+'</aside></div>';
}
function diagnostics() {
  return head('System Diagnostics & Validation','Station VGL-01 · integration and persistence',pill('Engineer'))+
    '<div class="main-grid"><div class="stack">'+panel('Contract validation',table(['Check','Expected','Observed','Result'],[
      ['Namespace',mono('urn:interlock:industrial-control:v1'), 'Resolved on session open',pill('Pass','good')],
      ['Address space','24 scalar nodes','24 browsed',pill('Pass','good')],
      ['Access metadata','Read / write as declared','Matches published contract',pill('Pass','good')],
      ['Publishing period','100 ms requested','100 ms revised',pill('Pass','good')]
    ]),'<small>Design fixture</small>')+panel('Verification register',table(['Evidence','Category','Availability'],[
      ['Subscription recreation','Fault recovery',pill('Example')],
      ['Persistence after restart','Historian',pill('Example')],
      ['Independent archive review','Capability boundary',pill('Example')]
    ]))+'</div><aside class="stack">'+linkPanel()+panel('Historian ingestion',content(pairs([
      ['Queue depth',mono('12 / 4,096')],['Latest commit',mono('2.4 ms')],['Discarded samples',mono('0')],['Retained telemetry','7 days']
    ])))+'</aside></div>';
}
function current() {
  const query = new URLSearchParams(location.search);
  page = workspaces.some(row=>row[0]===location.hash.slice(1)) ? location.hash.slice(1) : 'operations';
  concept = query.get('concept') === 'register' ? 'register' : 'console';
}
function render(focusSelector) {
  current();
  document.body.className = concept;
  $('concept').value = concept;
  $('navigation').innerHTML = workspaces.map(([id,title,icon])=>'<a href="#'+id+'" '+(page===id?'aria-current="page"':'')+'><span aria-hidden="true" class="nav-icon">'+icon+'</span>'+title+'</a>').join('');
  $('workspace').innerHTML = ({operations,historian,journal,archive:archiveView,diagnostics})[page]();
  $('navigation').querySelector('[aria-current]').scrollIntoView({block:'nearest',inline:'nearest'});
  document.getElementById('workspace-menu').innerHTML = workspaces.map(([id,title]) =>
    '<option value="'+id+'" '+(page===id?'selected':'')+'>'+title+'</option>').join('');
  observer?.disconnect();
  observer = new ResizeObserver(draw);
  document.querySelectorAll('canvas').forEach(canvas=>observer.observe(canvas));
  if (focusSelector) document.querySelector(focusSelector)?.focus();
}
function box(ctx,x,y,w,h,fill,stroke='#7890a8') { ctx.fillStyle=fill;ctx.fillRect(x,y,w,h);ctx.strokeStyle=stroke;ctx.strokeRect(x,y,w,h); }
function label(ctx,text,x,y,color='#334e67',size=14,weight=600) {ctx.fillStyle=color;ctx.font=weight+' '+size+'px Segoe UI, sans-serif';ctx.fillText(text,x,y);}
function drawFlow(ctx,w,h) {
  ctx.save();ctx.scale(w/900,h/286);ctx.lineWidth=1.5;
  function line(points,color,width) {ctx.beginPath();points.forEach(([x,y],i)=>i?ctx.lineTo(x,y):ctx.moveTo(x,y));ctx.strokeStyle=color;ctx.lineWidth=width;ctx.lineJoin='round';ctx.lineCap='round';ctx.stroke();}
  const route=[[316,145],[488,145],[596,77],[820,77]];
  const alternate=[[488,145],[596,213],[820,213]];
  for(const [path,live] of [[alternate,false],[route,true]]) {line(path,live?'#517598':'#8597a7',30);line(path,live?'#dce9f2':'#edf1f4',26);line(path,live?'#6489aa':'#a4b2bf',1.6);}
  for(const [x,y] of [[608,77],[670,77],[732,77],[794,77],[608,213],[670,213],[732,213],[794,213]]) {
    ctx.beginPath();ctx.moveTo(x,y-12);ctx.lineTo(x,y+12);ctx.lineWidth=1;ctx.strokeStyle='#a3b1be';ctx.stroke();
  }
  box(ctx,53,125,273,40,'#dce6ef','#56799a');
  for(let x=64;x<325;x+=16){ctx.beginPath();ctx.moveTo(x,128);ctx.lineTo(x,162);ctx.strokeStyle='#a9bac8';ctx.stroke();}
  box(ctx,91,133,34,24,'#9f7546','#775839');box(ctx,223,133,34,24,'#b38955','#775839');
  line([[269,76],[269,115]],'#627e98',1.3);
  line([[269,114],[269,176]],'#2e735c',2);
  box(ctx,262,110,14,8,'#518a72','#2e735c');box(ctx,262,173,14,8,'#518a72','#2e735c');
  ctx.beginPath();ctx.arc(488,145,13,0,Math.PI*2);ctx.fillStyle='#3b6284';ctx.fill();
  ctx.beginPath();ctx.arc(488,145,4,0,Math.PI*2);ctx.fillStyle='#e5eef5';ctx.fill();
  line([[488,161],[488,207]],'#658097',1.3);
  label(ctx,'INFEED CONVEYOR',55,104,'#263f57',15,700);
  label(ctx,'CV-101  ·  0.84 m/s',55,198,'#466782',14);
  label(ctx,'OPTICAL SENSOR',207,60,'#263f57',14,700);
  label(ctx,'DIVERTER GATE',430,228,'#263f57',14,700);
  label(ctx,'DV-201  ·  LEFT',430,250,'#466782',13);
  label(ctx,'LEFT DISCHARGE',620,49,'#263f57',14,700);
  label(ctx,'RIGHT DISCHARGE',620,251,'#263f57',14,700);
  box(ctx,800,38,66,26,'#e7f2ec','#b3cfc0');label(ctx,'76 parcels',808,56,'#256149',12);
  box(ctx,800,234,66,26,'#edf1f5','#c0cbd5');label(ctx,'52 parcels',808,252,'#435e77',12);
  ctx.restore();
}
function drawFlowCompact(ctx,w,h) {
  ctx.save();
  ctx.translate(Math.max(0,(w-346)/2),Math.max(0,(h-220)/2));
  ctx.scale(Math.min(1,w/346),Math.min(1,h/220));
  const stroke = (points,color,width) => {
    ctx.beginPath();ctx.strokeStyle=color;ctx.lineWidth=width;ctx.lineCap='round';ctx.lineJoin='round';
    points.forEach(([x,y],i)=>i?ctx.lineTo(x,y):ctx.moveTo(x,y));ctx.stroke();
  };
  const left = [[27,110],[176,110],[224,66],[316,66]];
  const right = [[176,110],[224,154],[316,154]];
  for (const [path,edge,inside] of [[right,'#879cab','#edf2f6'],[left,'#53789b','#d6e5f0']]) {
    stroke(path,edge,22);stroke(path,inside,19);
  }
  for (let x=31;x<=157;x+=14) stroke([[x,102],[x,118]],'#a4b7c7',1);
  for (const y of [66,154]) for (let x=231;x<=308;x+=16) stroke([[x,y-8],[x,y+8]],'#a4b7c7',1);
  box(ctx,54,104,19,12,'#b38955','#85623f');
  box(ctx,100,104,19,12,'#9f7546','#765839');
  stroke([[130,67],[130,129]],'#2e735c',1.8);
  ctx.beginPath();ctx.arc(176,110,9,0,Math.PI*2);ctx.fillStyle='#3b6284';ctx.fill();
  ctx.beginPath();ctx.arc(176,110,3,0,Math.PI*2);ctx.fillStyle='#eaf3fa';ctx.fill();
  stroke([[176,123],[176,164]],'#658097',1);
  label(ctx,'Infeed conveyor',24,90,'#233e55',12,700);
  label(ctx,'Optical sensor',78,55,'#233e55',12,700);
  label(ctx,'Diverter',152,181,'#233e55',12,700);
  label(ctx,'0.84 m/s',24,144,'#385b78',12,500);
  label(ctx,'Left discharge',230,41,'#233e55',12,700);
  label(ctx,'76 parcels',235,91,'#2d6a53',11,600);
  label(ctx,'Right discharge',228,178,'#233e55',12,700);
  label(ctx,'52 parcels',235,195,'#46647c',11,600);
  ctx.restore();
}
function trace(i,t) {
  if(i===1)return t<.25?.60:.90;
  const v = Math.max(0, Math.min(.88, (t-.064)*4.4));
  return i===0 ? Math.max(0,v+.025*Math.sin(t*70)+.013*Math.sin(t*176)-(t>.79&&t<.83?.16:0)) :
    Math.max(0,v*.65+.040*Math.sin(t*48)+.015*Math.sin(t*192));
}
function drawChart(ctx,w,h,record) {
  const left=46, right=w-20, top=16, bottom=h-29, span=right-left;
  ctx.lineWidth=1;
  ctx.fillStyle='#fff';ctx.fillRect(0,0,w,h);
  for(let j=0;j<=5;j++){
    const y=top+(bottom-top)*j/5;
    ctx.strokeStyle='#e2e8ef';ctx.beginPath();ctx.moveTo(left,y);ctx.lineTo(right,y);ctx.stroke();
    label(ctx,record?String(70-j*8):(1-j/5).toFixed(1),10,y+4,'#546a7d',11,500);
  }
  const columns=w<450?4:6;
  for(let j=0;j<=columns;j++){
    const x=left+span*j/columns;
    ctx.strokeStyle='#e9eef3';ctx.beginPath();ctx.moveTo(x,top);ctx.lineTo(x,bottom);ctx.stroke();
    if(j<columns){const mins=28-Math.round(range*(1-j/columns));label(ctx,record?('0'+(8+j)+':00').slice(-5):((mins<0?'13:':'14:')+String((mins+60)%60).padStart(2,'0')),x,bottom+20,'#546a7d',11,500);}
  }
  const gapStart=left+span*.49;
  ctx.fillStyle='#f9eee0';ctx.fillRect(gapStart,top,span*.08,bottom-top);
  const traces=record?[0,1]:[0,1,2].filter(i=>selected.has(signals[i]));
  for(const i of traces){
    ctx.beginPath();ctx.lineWidth=i===0?2.3:1.75;ctx.strokeStyle=colors[i];
    let valid=false;
    for(let j=0;j<=180;j++){
      const t=j/180;
      if(i!==1&&t>.49&&t<.57){valid=false;continue;}
      const value=record ? .58-i*.23+.072*Math.sin(20*t+i)+.09*Math.cos(51*t+i+(comparison?2:0)) : trace(i,t);
      const x=left+t*span,y=bottom-value*(bottom-top);
      if(valid)ctx.lineTo(x,y);else ctx.moveTo(x,y);
      valid=true;
    }
    ctx.stroke();
  }
  if(!record){
    ctx.setLineDash([4,3]);ctx.strokeStyle='#a46f47';ctx.beginPath();ctx.moveTo(left+span*.53,top);ctx.lineTo(left+span*.53,bottom);ctx.stroke();ctx.setLineDash([]);
    ctx.strokeStyle='#415d77';ctx.lineWidth=1;ctx.beginPath();ctx.moveTo(left+span*cursor/100,top);ctx.lineTo(left+span*cursor/100,bottom);ctx.stroke();
    if($('cursor-time'))$('cursor-time').textContent='14:'+String(Math.round((28-range)+cursor*range/100+60)%60).padStart(2,'0')+':00 UTC';
    if($('cursor-speed'))$('cursor-speed').textContent=cursor>49&&cursor<57?'Missing':trace(0,cursor/100).toFixed(2)+' m/s';
  }
}
function draw() {
  document.querySelectorAll('canvas').forEach(canvas=>{
    const w=canvas.clientWidth,h=canvas.clientHeight,dpr=window.devicePixelRatio||1;
    if (!w||!h)return;
    canvas.width=Math.round(w*dpr);canvas.height=Math.round(h*dpr);
    const ctx=canvas.getContext('2d');ctx.scale(dpr,dpr);
    if(canvas.id==='flow')(w<600?drawFlowCompact:drawFlow)(ctx,w,h);else drawChart(ctx,w,h,canvas.id==='record-chart');
  });
}
function openDialog(markup) { $('dialog-body').innerHTML=markup; if(!$('detail').open)$('detail').showModal(); }
function download(filename, text, type) {
  const url=URL.createObjectURL(new Blob([text],{type}));const a=document.createElement('a');a.href=url;a.download=filename;a.click();setTimeout(()=>URL.revokeObjectURL(url),1000);
}
document.addEventListener('change',event=>{
  const node=event.target;
  if(node.id==='concept'){ location.search='?concept='+node.value;return; }
  if(node.dataset.signal){ if(node.checked)selected.add(node.dataset.signal);else selected.delete(node.dataset.signal);draw(); }
  if(node.id==='workspace-menu'){location.hash=node.value;return;}
  if(node.id==='filter'){filter=node.value;render('#filter');}
  if(node.id==='compare'){comparison=node.value;render('#compare');}
});
document.addEventListener('input',event=>{
  if(event.target.id==='cursor'){cursor=Number(event.target.value);draw();}
  if(event.target.id==='annotation') note=event.target.value;
});
document.addEventListener('click',event=>{
  const target=event.target.closest('button[data-action]');
  if (!target) return;
  const [action,arg]=target.dataset.action.split(':');
  if(action==='nav')location.hash=arg;
  if(action==='device')openDialog('<h2>'+details[arg][0]+'</h2><p>'+details[arg][1]+'</p>');
  if(action==='range'){range=Number(arg);render('[data-action="range:'+arg+'"]');}
  if(action==='cmd')openDialog('<h2>'+arg+' parcel line A01?</h2><p>This action previews command confirmation for the simulated parcel line.</p>'+btn('Confirm '+arg,'confirm:'+arg,'primary'));
  if(action==='confirm'){latest=arg+' · preview accepted';$('detail').close();$('latest-write').textContent=latest;}
  if(action==='event'){
    const e=alarms[Number(arg)];
    openDialog('<h2>'+esc(e.event)+'</h2><p>'+esc(e.source)+' · '+e.utc+' UTC</p><p>'+pill(e.state,e.state==='Active'?'alert':'')+' '+pill(e.review,e.review==='Pending'?'warn':'good')+'</p>'+
      (e.review==='Pending'?'<label for="event-note">Review note</label><textarea id="event-note" rows="3" maxlength="500"></textarea>'+btn('Acknowledge event','ack:'+arg,'primary'):(e.note?'<p>'+esc(e.note)+'</p>':'<p>Review recorded.</p>')));
  }
  if(action==='ack'){alarms[Number(arg)].note=$('event-note').value;alarms[Number(arg)].review='Reviewed';$('detail').close();render('[data-action="event:'+arg+'"]');}
  if(action==='archive'){archive=arg;if(comparison===arg)comparison='';review='Pending review';note='';render('[data-action="archive:'+arg+'"]');}
  if(action==='review'){review='Reviewed';render('[data-action="review"]');}
  if(action==='report')download(archive+'-preview.json',JSON.stringify({provenance:'Fictional design fixture',archive,comparison,review,note},null,2),'application/json');
  if(action==='csv') {
    const lines=page==='journal'?['UTC,Severity,Event,Source,Lifecycle,Review',...alarms.map(e=>[e.utc,e.severity,e.event,e.source,e.state,e.review].join(','))]:
      ['Minute,Speed,SpeedTarget,Drive',...Array.from({length:range+1},(_,i)=>[i,...[0,1,2].map(series=>trace(series,i/range).toFixed(3))].join(','))];
    download('vigil-design-fixture.csv',lines.join('\r\n'),'text/csv');
  }
});
window.addEventListener('hashchange',()=>{render();$('workspace').focus();});
render();

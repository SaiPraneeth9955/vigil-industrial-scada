'use strict';

const assert = require('node:assert/strict');
const { spawn, execFile } = require('node:child_process');
const { randomUUID } = require('node:crypto');
const fs = require('node:fs/promises');
const path = require('node:path');
const { performance } = require('node:perf_hooks');
const { setTimeout: pause } = require('node:timers/promises');
const { promisify } = require('node:util');
const { chromium } = require('playwright');

const root = path.resolve(__dirname, '../..');
const port = Number(process.env.VIGIL_BROWSER_PORT || 5191);
const origin = 'http://127.0.0.1:' + port;
const dll = process.env.VIGIL_BROWSER_APP || path.join(root, 'src/Vigil.Host/bin/Release/net10.0/Vigil.Host.dll');
const binary = process.env.VIGIL_WIRE_DAEMON_EXE;
const distribution = process.env.VIGIL_WIRE_DAEMON_WSL;
const evidence = process.env.VIGIL_BROWSER_OUT || path.join(root, 'data/browser');
const password = randomUUID() + '!';
const local = path.join(root, 'data/browser-runs', randomUUID());
const dimensions = [[1920,1080],[1440,900],[1280,720],[1024,768],[390,844]];
const routes = [
  ['/', 'Operations Overview', 'operations'], ['/historian', 'Historian & Trends', 'historian'],
  ['/journal', 'Alarm & Event Journal', 'journal'], ['/archive', 'Batch Archive Review', 'archive'],
  ['/diagnostics', 'System Diagnostics & Validation', 'diagnostics']
];
const timings = [];
const errors = [];
const checks = [];
const assets = [];
let app, daemon, browser, demoPage, appLog = "";
let offlineDetectionMs, recoveryMs;

function launch(file, args, options = {}) {
  const child = spawn(file, args, { windowsHide:true, stdio:['ignore','pipe','pipe'], ...options });
  child.finished = new Promise(resolve => child.once('exit', resolve));
  child.on('error', error => errors.push(error.message));
  return child;
}

async function startInterlock() {
  assert.ok(binary, 'Set VIGIL_WIRE_DAEMON_EXE to the pinned daemon');
  const began = performance.now();
  daemon = distribution
    ? launch('wsl.exe', ['-d', distribution, '--exec', 'sh', '-c', 'echo $$; exec "$1"', 'vigil-daemon', binary])
    : launch(binary, []);
  const owned = daemon;
  owned.stderr.resume();
  let log = '';
  await new Promise((resolve, reject) => {
    const timeout = setTimeout(() => reject(Error('Interlock startup timed out: ' + log.slice(-500))), 12000);
    owned.stdout.on('data', chunk => {
      log = (log + chunk).slice(-24000);
      if (distribution && !owned.interlockPid) {
        const pid = log.match(/^([0-9]+)\r?\n/);
        if (pid) owned.interlockPid = Number(pid[1]);
      }
      if (log.includes('Interlock simulation only')) { clearTimeout(timeout); resolve(); }
    });
    owned.once('exit', code => { clearTimeout(timeout); reject(Error('Interlock exited: ' + code + ' ' + log.slice(-500))); });
  });
  return began;
}

async function waitExit(child) {
  await Promise.race([child.finished, pause(8000).then(() => {
    if (child.exitCode === null && child.signalCode === null) throw Error('Owned process did not stop');
  })]);
}

async function stopInterlock() {
  if (!daemon) return;
  const child=daemon;
  daemon=null;
  if (child.exitCode !== null || child.signalCode !== null) return;
  if (distribution) {
    assert.ok(child.interlockPid > 1, 'Missing owned WSL daemon PID');
    try {
      await promisify(execFile)('wsl.exe', ['-d',distribution,'--exec','kill','-TERM',String(child.interlockPid)], {windowsHide:true});
    } catch (error) {
      if (!String(error.stderr).includes('No such process')) throw error;
    }
  } else child.kill('SIGTERM');
  await waitExit(child);
}

async function startApp() {
  app = launch('dotnet', [dll], {
    cwd:path.dirname(dll),
    env:{...process.env,Vigil__Port:String(port),Vigil__Data:local,Vigil__BootstrapPassword:password}
  });
  app.stdout.on('data', chunk => appLog = (appLog+chunk).slice(-12000));
  app.stderr.on('data', chunk => appLog = (appLog+chunk).slice(-12000));
  for (let n=0;n<80;n++) {
    try { if ((await fetch(origin+'/sign-in')).ok) return; } catch {}
    if (app.exitCode !== null) break;
    await pause(150);
  }
  throw Error('Vigil startup failed: ' + appLog);
}

async function login(page, name) {
  await page.goto(origin+'/sign-in');
  await page.waitForFunction(() => document.body.dataset.vigilReady === 'true', undefined, {timeout:12000});
  await page.getByLabel('User name',{exact:true}).fill(name);
  await page.getByLabel('Password',{exact:true}).fill(password);
  await page.getByRole('button',{name:'Sign in',exact:true}).click();
  await page.getByRole('heading',{name:'Operations Overview'}).waitFor();
}

async function visit(page, route, title) {
  const t = performance.now();
  await page.goto(origin+route);
  await page.waitForFunction(() => document.body.dataset.vigilReady === 'true', undefined, {timeout:12000});
  await page.getByRole('heading',{name:title,exact:true}).waitFor();
  timings.push({route,browserHeadingMs:performance.now()-t});
}

async function adminSetup() {
  const page = await browser.newPage();
  page.on('console', message => { if (message.type() === 'error' && /Unhandled|Error:\\s*There was an error|blazor/i.test(message.text())) errors.push(message.text()); });
  await login(page,'admin');
  await visit(page,'/diagnostics','System Diagnostics & Validation');
  for (const [name, role] of [['operator','Operator'], ['engineer','Engineer'], ['reviewer','Viewer']]) {
    await page.getByLabel('User name',{exact:true}).fill(name);
    await page.getByLabel('Password',{exact:true}).fill(password);
    await page.getByLabel('Role',{exact:true}).selectOption(role);
    await page.getByRole('button',{name:'Create account',exact:true}).click();
    await page.getByRole('cell',{name,exact:true}).waitFor();
  }
  await page.close();
}

async function command(page, name, expected) {
  await page.getByRole('button',{name,exact:true}).click();
  await page.getByRole('dialog').getByRole('button',{name:'Send request',exact:true}).click();
  await page.getByTestId('write-response').filter({hasText:'Accepted'}).waitFor();
  if (expected) await page.getByTestId('line-state').filter({hasText:expected}).waitFor();
}

async function assertDownload(page, name, filenamePattern) {
  const [download] = await Promise.all([
    page.waitForEvent('download'), page.getByRole('button',{name,exact:true}).click()
  ]);
  assert.match(download.suggestedFilename(), filenamePattern);
  const downloaded = await download.path();
  assert.ok((await fs.stat(downloaded)).size > 50);
}

async function verifyRoles() {
  const page = await browser.newPage();
  page.on('console', message => { if (message.type() === 'error' && /Unhandled|Error:\\s*There was an error|blazor/i.test(message.text())) errors.push(message.text()); });
  await login(page,'reviewer');
  assert.equal(await page.getByRole('button',{name:'Initialize',exact:true}).count(),0);
  const result = await page.evaluate(() => window.vigil.post('/api/operations/commands/Command',{value:1}));
  assert.equal(result.status,403);
  await visit(page,'/archive','Batch Archive Review');
  assert.equal(await page.getByRole('button',{name:'Save review',exact:true}).count(),0);
  await page.getByRole('button',{name:'Sign out',exact:true}).click();
  await page.getByRole('heading',{name:'Sign in',exact:true}).waitFor();
  const blocked = await page.request.get(origin+'/api/operations');
  assert.equal(blocked.status(),401);
  await page.close();
}

async function guidedDemo(engineer) {
  const videoDir=path.join(local,'recording');
  const video = process.env.VIGIL_RECORD === '1';
  const dwell = (ms=1600) => video ? pause(ms) : Promise.resolve();
  const context=await browser.newContext({
    viewport:{width:1440,height:900},
    ...(video ? {recordVideo:{dir:videoDir,size:{width:1440,height:900}}} : {})
  });
  const page=await context.newPage();
  demoPage=page;
  page.on('pageerror', error => errors.push(error.message));
  await login(page,'operator');
  await page.getByTestId('link-state').filter({hasText:'Disconnected'}).waitFor();
  await dwell();
  await visit(page,'/archive','Batch Archive Review');
  await page.getByText('Fictional archive',{exact:true}).waitFor();
  await dwell();
  const first = await startInterlock();
  await visit(page,'/','Operations Overview');
  await page.getByTestId('link-state').filter({hasText:'Connected'}).waitFor();
  const startupMs=performance.now()-first;
  await command(page,'Initialize','Ready');
  await dwell();
  await command(page,'Start','Running');
  await pause(video ? 2900 : 1500);
  await visit(page,'/historian','Historian & Trends');
  await page.getByRole('slider',{name:'Inspect time'}).focus();
  await page.keyboard.press('ArrowLeft');
  await page.getByRole('button',{name:'Zoom around cursor',exact:true}).click();
  await assertDownload(page,'Export CSV',/^vigil-history\.csv$/);
  await dwell();

  await visit(engineer,'/','Operations Overview');
  await engineer.getByLabel('Diagnostic injection',{exact:true}).selectOption('4');
  await engineer.getByRole('button',{name:'Apply injection',exact:true}).click();
  await engineer.getByRole('button',{name:'Send request',exact:true}).click();
  await engineer.getByTestId('write-response').filter({hasText:'Accepted'}).waitFor();
  let event;
  for (let attempt=0;attempt<80 && !event;attempt++) {
    const response=await page.request.get(origin+'/api/alarms',{headers:{'Cache-Control':'no-store'}});
    assert.equal(response.status(),200);
    event=(await response.json()).find(row=>row.fault===4);
    if (!event) await pause(150);
  }
  assert.ok(event,'Jam must be persisted before inspecting the journal');
  await visit(page,'/journal','Alarm & Event Journal');
  await page.getByRole('button',{name:'Refresh',exact:true}).click();
  await page.getByRole('button',{name:'Jam',exact:true}).waitFor({timeout:5000});
  await page.getByRole('combobox',{name:'Severity',exact:true}).selectOption('High');
  await page.getByLabel('Search',{exact:true}).fill('Jam');
  await page.getByRole('button',{name:'Jam',exact:true}).click({timeout:6000});
  await dwell();
  await page.getByLabel('Reviewer note',{exact:true}).fill('Training run · obstruction reviewed');
  await page.getByRole('button',{name:'Acknowledge event',exact:true}).click();
  await page.getByText('Review recorded.',{exact:true}).waitFor();
  await assertDownload(page,'Export CSV',/^vigil-journal\.csv$/);
  await dwell();

  await visit(page,'/','Operations Overview');
  const interrupted=performance.now();
  await stopInterlock();
  await page.getByTestId('link-state').filter({hasText:'Disconnected'}).waitFor();
  offlineDetectionMs=performance.now()-interrupted;
  await page.getByText('Connection interrupted. Showing the last observed readings.',{exact:true}).waitFor();
  await pause(video ? 2600 : 700);
  const restarted=await startInterlock();
  await page.getByTestId('link-state').filter({hasText:'Connected'}).waitFor();
  recoveryMs=performance.now()-restarted;
  await page.getByTestId('line-state').filter({hasText:'Idle'}).waitFor();
  await dwell();
  await visit(page,'/archive','Batch Archive Review');
  await page.getByRole('combobox',{name:'Compare with',exact:true}).selectOption('AR-25-002');
  await dwell();
  await page.getByLabel('Reviewer note',{exact:true}).fill('Training archive · missing observation checked');
  await page.getByRole('button',{name:'Save review',exact:true}).click();
  await page.getByText('Review recorded.',{exact:true}).waitFor();
  await assertDownload(page,'Download report',/^AR-25-001\.json$/);
  await page.reload();
  await page.getByText('Training archive · missing observation checked',{exact:true}).first().waitFor();

  if (video) {
    await dwell(2500);
    const recording=page.video();
    await context.close();
    const raw=await recording.path();
    const file=path.join(evidence,'vigil-demo.webm');
    await fs.copyFile(raw,file);
    assets.push('vigil-demo.webm');
  } else await context.close();
  return startupMs;
}

async function capture(engineer) {
  if (process.env.VIGIL_CAPTURE !== '1') return;
  const operator=await browser.newPage();
  await login(operator,'operator');
  await command(operator,'Initialize','Ready');
  await command(operator,'Start','Running');
  const alarms=await operator.request.get(origin+'/api/alarms').then(response=>response.json());
  const eventId=alarms.find(item=>item.fault===4)?.id;
  const out = path.join(evidence,'screens');
  await fs.mkdir(out,{recursive:true});
  for (const [width,height] of dimensions) {
    for (const [route,title,key] of routes) {
      const page=key==='diagnostics'?engineer:operator;
      await page.setViewportSize({width,height});
      await visit(page,key==='journal'&&eventId?route+'?eventId='+eventId:route,title);
      if (key==='historian') await page.getByRole('button',{name:'1 min',exact:true}).click();
      const overflow=await page.evaluate(()=>document.documentElement.scrollWidth>window.innerWidth);
      assert.equal(overflow,false,key+' exceeds viewport '+width);
      await page.addScriptTag({path:require.resolve('axe-core/axe.min.js')});
      const result=await page.evaluate(()=>window.axe.run({runOnly:{type:'tag',values:['wcag2a','wcag2aa','wcag21a','wcag21aa','best-practice']}}));
      checks.push({workspace:key,width,height,violations:result.violations.map(v=>({id:v.id,targets:v.nodes.map(n=>n.target)}))});
      if(width===1440 || width===390) {
        await page.screenshot({path:path.join(out,key+'-'+width+'.png'),fullPage:true,animations:'disabled'});
        assets.push('screens/'+key+'-'+width+'.png');
      }
    }
  }
  for (const page of [engineer,operator]) {
    await page.setViewportSize({width:1440,height:900});
    await page.getByRole('combobox',{name:'Language',exact:true}).selectOption('de');
    await page.locator('html[lang="de"]').waitFor();
  }
  for (const [route,title,key] of routes.map(([route,_,key],i) =>
    [route,['Betriebsübersicht','Historian und Trends','Alarm- und Ereignisjournal','Chargenarchiv prüfen','Systemdiagnose und Validierung'][i],key])) {
    const page=key==='diagnostics'?engineer:operator;
    await visit(page,key==='journal'&&eventId?route+'?eventId='+eventId:route,title);
    if (key==='historian') await page.getByRole('button',{name:'1 Min.',exact:true}).click();
    await page.addScriptTag({path:require.resolve('axe-core/axe.min.js')});
    const result=await page.evaluate(()=>window.axe.run({runOnly:{type:'tag',values:['wcag2a','wcag2aa','wcag21a','wcag21aa','best-practice']}}));
    checks.push({workspace:key,language:'de',width:1440,height:900,violations:result.violations.map(v=>({id:v.id,targets:v.nodes.map(n=>n.target)}))});
    const file='screens/'+key+'-de.png';
    await page.screenshot({path:path.join(evidence,file),fullPage:true,animations:'disabled'});
    assets.push(file);
  }
  await operator.close();
}

async function lighthouse() {
  if (process.env.VIGIL_LIGHTHOUSE !== '1') return;
  const lighthouse = (await import('lighthouse')).default;
  const debuggingPort = port + 100;
  const chrome = await chromium.launchPersistentContext(path.join(local,'lighthouse-chrome'),{channel:'chrome',headless:true,args:['--remote-debugging-port='+debuggingPort]});
  try {
    const page=await chrome.newPage({viewport:{width:1440,height:900}});
    await login(page,'engineer');
    const result=await lighthouse(origin+'/historian',{
      port:debuggingPort,output:'html',logLevel:'error',preset:'desktop',
      onlyCategories:['performance','accessibility','best-practices'],
      disableStorageReset:true
    });
    assert.match(result.lhr.finalDisplayedUrl,/\/historian$/);
    await fs.writeFile(path.join(evidence,'lighthouse-historian.html'),result.report);
    await fs.writeFile(path.join(evidence,'lighthouse-summary.json'),JSON.stringify({
      url:result.lhr.finalDisplayedUrl,
      categories:Object.fromEntries(Object.entries(result.lhr.categories).map(([key,value])=>[key,value.score])),
      audits:Object.fromEntries(['largest-contentful-paint','cumulative-layout-shift','total-blocking-time','speed-index']
        .map(key=>[key,result.lhr.audits[key]?.numericValue ?? null]))
    },null,2));
  } finally { await chrome.close(); }
}

(async () => {
  await fs.mkdir(evidence,{recursive:true});
  await startApp();
  browser=await chromium.launch({channel:'chrome',headless:true});
  await adminSetup();
  console.log('Admin account creation passed.');
  await verifyRoles();
  console.log('Viewer and sign-out boundaries passed.');
  const engineer=await browser.newPage();
  engineer.on('pageerror', error=>errors.push(error.message));
  await login(engineer,'engineer');
  const startupMs=await guidedDemo(engineer);
  console.log('Recorded operator workflow and Interlock restart passed.');
  await capture(engineer);
  if (process.env.VIGIL_CAPTURE === '1') console.log('Viewport captures complete.');
  await lighthouse();
  const summary={browser:browser.version(),checks,timings,startupMs,offlineDetectionMs,recoveryMs,assets,errors};
  await fs.writeFile(path.join(evidence,'browser-validation.json'),JSON.stringify(summary,null,2));
  assert.deepEqual(errors,[]);
  assert.deepEqual(checks.filter(item=>item.violations.length>0),[]);
  console.log('Vigil browser workflows, genuine restart and persisted review passed.');
})().catch(async error=>{
  console.error(error);
  if (demoPage && !demoPage.isClosed()) {
    await demoPage.screenshot({path:path.join(evidence,'failure.png'),fullPage:true}).catch(()=>{});
  }
  await fs.writeFile(path.join(evidence,'application-log.txt'),appLog);
  process.exitCode=1;
}).finally(async () => {
  await browser?.close();
  await stopInterlock();
  if (app && app.exitCode === null && app.signalCode === null) {
    app.kill();
    await waitExit(app);
  }
});

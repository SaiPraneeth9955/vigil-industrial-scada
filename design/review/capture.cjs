const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const { chromium } = require(process.env.VIGIL_PLAYWRIGHT || 'playwright');

(async () => {
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  const out = path.join(__dirname, 'screens');
  fs.mkdirSync(out, {recursive:true});
  const base = pathToFileURL(path.join(__dirname, 'index.html'));
  const routes = {
    operations: 'Operations Overview', historian: 'Historian & Trends', journal: 'Alarm & Event Journal',
    archive: 'Batch Archive Review', diagnostics: 'System Diagnostics & Validation'
  };
  const errors = [];
  const checks = [];
  const axePath = process.env.VIGIL_AXE || require.resolve('axe-core/axe.min.js');
  const violations = [];
  try {
    for (const [width,height] of [[1440,900],[390,844]]) {
      const page = await browser.newPage({viewport:{width,height},deviceScaleFactor:1});
      page.on('pageerror', error => errors.push(error.message));
      for (const [route, title] of Object.entries(routes)) {
        await page.goto(base.href+'#'+route);
        await page.getByRole('heading',{name:title,exact:true}).waitFor();
        await page.screenshot({path:path.join(out,route+'-'+width+'.png'),fullPage:true,animations:'disabled'});
        assert.equal(await page.evaluate(() => document.documentElement.scrollWidth),width,route+' overflow');
        checks.push({route,width,height});
        if (axePath) {
          await page.addScriptTag({path:axePath});
          const audit = await page.evaluate(async () => window.axe.run());
          violations.push(...audit.violations.map(item => ({route,width,id:item.id,targets:item.nodes.map(node => node.target)})));
        }
      }
      if (width===1440) {
        await page.goto(base.href+'?concept=register#operations');
        await page.getByRole('heading',{name:'Shift event register'}).waitFor();
        await page.screenshot({path:path.join(out,'shift-register-1440.png'),fullPage:true,animations:'disabled'});
        await page.goto(base.href+'#operations');
        await page.getByRole('button',{name:'Hold',exact:true}).click();
        await page.getByRole('button',{name:'Confirm Hold'}).click();
        await page.getByText('Hold · preview accepted',{exact:true}).waitFor();
        await page.getByRole('link',{name:'Historian & Trends',exact:true}).click();
        await page.getByRole('button',{name:'60 min'}).click();
        assert.equal(await page.getByRole('button',{name:'60 min'}).getAttribute('aria-pressed'),'true');
        await page.getByRole('checkbox',{name:'Drive'}).uncheck();
        await page.getByRole('slider',{name:'Inspect time'}).focus();
        await page.keyboard.press('ArrowLeft');
        assert.equal(await page.getByRole('slider',{name:'Inspect time'}).inputValue(),'72');
        await page.getByRole('link',{name:'Alarm & Event Journal',exact:true}).click();
        await page.getByLabel('Show').selectOption('Active');
        await page.getByRole('button',{name:'Parcel jam detected',exact:true}).click();
        await page.getByLabel('Review note').fill('Preview acknowledgement');
        await page.getByRole('button',{name:'Acknowledge event'}).click();
        await page.getByText('1 pending',{exact:true}).waitFor();
        await page.getByRole('link',{name:'Batch Archive Review',exact:true}).click();
        await page.getByLabel('Compare with').selectOption('AR-25-001');
        await page.getByLabel('Reviewer note').fill('Preview note');
        await page.getByRole('button',{name:'Mark reviewed'}).click();
        assert.equal(await page.getByRole('status').textContent(),'Reviewed');
        const [report] = await Promise.all([page.waitForEvent('download'),page.getByRole('button',{name:'Download sample report'}).click()]);
        assert.equal(report.suggestedFilename(),'AR-25-003-preview.json');
      }
      await page.close();
    }
    assert.deepEqual(errors,[]);
    assert.deepEqual(violations,[]);
    fs.writeFileSync(path.join(out,'browser-checks.json'),JSON.stringify({browser:browser.version(),checks,errors,axe:axePath ? {violations} : null,interactionChecks:'passed'},null,2));
    console.log('Rendered 11 previews and passed scripted interaction and viewport checks.');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode=1; });

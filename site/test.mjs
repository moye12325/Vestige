import { chromium } from 'playwright-core';
import { strict as assert } from 'node:assert';
import { mkdir, readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';

const base = process.env.SITE_URL || 'http://127.0.0.1:8080/Vestige/';
const folder = fileURLToPath(new URL('../dist/screens-lab/', import.meta.url));
await mkdir(folder, {recursive:true});
const version = (await readFile(new URL('../docs/releases/current.txt', import.meta.url),'utf8')).trim();
const download = `https://github.com/moye12325/Vestige/releases/download/${version}/Vestige-${version}-win-x64.zip`;
const browser = await chromium.launch({channel:'chrome'});
const errors = [];
try {
  for (const [width,height] of [[1440,900],[390,844],[768,1024],[320,640],[1024,768]]) {
    for (const lang of ['zh-CN','en']) {
      const page = await browser.newPage({viewport:{width,height}, reducedMotion:'reduce',permissions:['clipboard-read','clipboard-write']});
      page.setDefaultTimeout(8000);
      page.on('pageerror', e => errors.push(e.message));
      page.on('console', m => { if (m.type()==='error') errors.push(m.text()); });
      page.on('response', r => { if (r.status()>=400) errors.push(`${r.url()} ${r.status()}`); });
      const url = base + (lang==='en'?'en.html':'');
      assert.equal((await page.goto(url)).status(),200);
      const check = async () => {
        assert.deepEqual(await page.evaluate(() => [...document.querySelectorAll('img[src]')].filter(i=>i.complete && !i.naturalWidth).map(i=>i.src)), []);
        assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth),width);
      };
      assert.equal(await page.locator('html').getAttribute('lang'), lang);
      assert.equal(await page.locator('.download').first().getAttribute('href'),download);
      assert.equal(await page.locator('.hash').getAttribute('href'),download+'.sha256');
      assert.equal(await page.locator('meta[property="og:url"]').getAttribute('content'),url.replace(base,'https://moye12325.github.io/Vestige/'));
      assert.deepEqual(await page.evaluate(()=>[...document.querySelectorAll('a[href^="#"]')].filter(a=>!document.getElementById(a.hash.slice(1))).map(a=>a.href)),[]);
      await check();
      if (width===1440 || width===390) {
        const path = folder+lang+'-'+width;
        await page.screenshot({path:path+'.png'});
        await page.locator('footer').scrollIntoViewIfNeeded();
        await page.evaluate(()=>Promise.all([...document.querySelectorAll('img[src]')].map(i=>i.decode())));
        await page.screenshot({path:path+'-full.png',fullPage:true});
        await page.evaluate(()=>window.scrollTo(0,0));
      }
      const film = page.locator('#walkthrough');
      assert.equal(await film.count(),1);
      assert.equal(await film.getAttribute('preload'),'none');
      assert.equal(await page.locator('#showcase figure').count(),3);
      assert.match(await page.locator('#submit-photo').getAttribute('href'), /template=showcase.yml$/);
      if (width===390 || width===1440) {
        await film.evaluate(video => video.play());
        await page.waitForFunction(() => document.querySelector('video').currentTime > 0);
        const info = await film.evaluate(video => {
          video.pause();
          return [video.duration,video.videoWidth,video.videoHeight,
            [...video.textTracks].find(t=>t.mode==='showing')?.language];
        });
        assert.deepEqual(info,[60,1920,1080,lang]);
        for (const track of ['zh-CN','en']) {
          await film.evaluate((v,track) => {
            for (const t of v.textTracks) t.mode = t.language===track ? 'showing' : 'disabled';
          }, track);
          await page.waitForFunction(track => [...document.querySelector('video').textTracks]
            .some(t=>t.language===track && t.cues?.length===15 && t.cues[14].endTime===60), track);
        }
        await page.locator('#showcase').screenshot({path:folder+lang+'-'+width+'-showcase.png'});
      }
      const search = page.locator('#camera-search');
      const results = page.locator('#camera-list li:visible');
      if (width===1440 || width===390) {
        await page.locator('#cameras').screenshot({path:folder+lang+'-'+width+'-cameras.png'});
      }
      await search.fill('D750');
      assert.equal(await results.count(), 2);
      await search.fill('x t4');
      assert.match(await results.first().innerText(), /X-T4/);
      await search.fill('not a camera');
      assert.equal(await results.count(), 0);
      assert.equal(await page.locator('#no-camera').isVisible(), true);
      await page.click('#reset-camera');
      assert.equal(await results.count(), 14);
      await page.selectOption('#brand', 'Canon');
      assert.equal(await results.count(), 3);
      await search.fill('cr3');
      assert.equal(await results.count(), 2);
      await check();
      await page.click('#reset-camera');
      await page.click('#next');
      await page.waitForFunction(()=>document.querySelector('.hero-photo').currentSrc.includes('lake'));
      await page.click('#prev');
      await page.locator('.thumb').last().click();
      await page.waitForFunction(()=>document.querySelector('.hero-photo').currentSrc.includes('mist'));
      await page.click('#play');
      await page.waitForFunction(()=>document.querySelector('dialog img').src.endsWith('pick0.webp'));
      await page.click('#pause');
      await page.keyboard.press('Escape');
      assert.equal(await page.locator('dialog').isVisible(),false);
      if (await page.locator('#menu').isVisible()) await page.click('#menu');
      await page.click('nav a[href="#workflow"]');
      assert.equal(new URL(page.url()).hash,'#workflow');
      await page.locator('#workflow summary').last().click();
      await page.waitForFunction(()=>document.querySelector('#workspace').src.endsWith('frame.webp'));
      await page.click('#zoom');
      await page.click('#close');
      await page.click('#copy');
      assert.equal((await page.evaluate(()=>navigator.clipboard.readText())).replaceAll('\r',''), await page.locator('pre').textContent());
      await page.locator('#faq summary').first().click();
      assert.equal(await page.locator('#faq details[open]').count(),1);
      await check();
      await page.click('#language');
      await page.waitForURL(base+(lang==='en'?'':'en.html'));
      await page.close();
      console.log('OK',lang,width,height);
    }
  }
  assert.deepEqual(errors,[]);
} finally {await browser.close();}

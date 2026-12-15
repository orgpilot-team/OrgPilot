// Run with Node and an existing Playwright installation on NODE_PATH.
const { chromium } = require('playwright-core')
const assert = require('node:assert/strict')
const { pathToFileURL } = require('node:url')
const fs = require('node:fs')
const file = __dirname + '/index.html'
assert.ok(fs.existsSync(file), 'Missing showcase')
;(async () => {
  const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH})
  try {
    const page = await browser.newPage()
    const errors = []
    page.on('pageerror', e => errors.push(e.message))
    await page.goto(pathToFileURL(file).href)
    await page.evaluate(() => document.fonts.ready)
    assert(await page.evaluate(() => document.fonts.check('600 18px Dastkhat')))
    for (const width of [1024, 1440]) {
      await page.setViewportSize({width,height:900})
      for (let i=0;i<5;i++) {
        await page.locator('#choices button').nth(i).click()
        await page.locator('#theme').click()
        if(i){
          await page.click('#compare')
          assert(await page.isVisible('#original'))
          await page.click('#compare')
        }
        await page.click('#still')
        assert.equal(await page.evaluate(()=>document.getAnimations().length),0)
        await page.click('#live')
        await page.evaluate(()=>{
          Object.defineProperty(document,'hidden',{value:true,configurable:true})
          document.dispatchEvent(new Event('visibilitychange'))
        })
        assert(await page.evaluate(()=>document.getAnimations().every(a=>a.playState==='paused')))
        await page.evaluate(()=>{
          delete document.hidden
          document.dispatchEvent(new Event('visibilitychange'))
        })
        assert.deepEqual(await page.locator('.rail,.tabIcon').evaluateAll(nodes=>nodes.map(n=>n.offsetWidth)),[228,80,16,32])
        assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth && document.getAnimations().length>0))
        assert(await page.evaluate(()=>document.getAnimations().every(a=>a.playState==='running')))
        assert.deepEqual(await page.locator('.brand').allInnerTexts(),['دستیار هوشمند',''])
        assert(await page.evaluate(()=>{
          const brand=document.querySelector('.brand')
          return brand.scrollWidth<=brand.clientWidth && brand.querySelector('svg').getBoundingClientRect().right===brand.getBoundingClientRect().right
        }))
        await page.locator('#play').press('Enter')
        assert(await page.evaluate(()=>document.getAnimations().every(a=>a.playState==='paused')))
        await page.locator('#play').click()
        await page.emulateMedia({reducedMotion:'reduce'})
        assert.equal(await page.evaluate(()=>document.getAnimations().length),0)
        await page.emulateMedia({reducedMotion:'no-preference'})
        for (const button of await page.locator('#exports button').all()) {
          const pending=page.waitForEvent('download',{timeout:5000})
          await button.click()
          const download=await pending
          const bytes=fs.readFileSync(await download.path())
          if(download.suggestedFilename().endsWith('.svg')){
            assert(await page.evaluate(xml=>{
              const doc=new DOMParser().parseFromString(xml,'image/svg+xml')
              return doc.documentElement.localName==='svg' && !!doc.querySelector('path') && !doc.querySelector('parsererror')
            },bytes.toString()))
          } else assert([16,32].includes(bytes.readUInt32BE(16)))
        }
      }
    }
    assert.deepEqual(errors,[])
    console.log('Passed both desktop widths, five variants, themes, motion and exports.')
  } finally {await browser.close()}
})().catch(error=>{console.error(error);process.exitCode=1})

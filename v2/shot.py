import asyncio,sys,time
from playwright.async_api import async_playwright
async def main():
    async with async_playwright() as p:
        b=await p.chromium.launch()
        pg=await b.new_page(viewport={"width":1400,"height":850})
        errs=[]; pg.on("pageerror",lambda e:errs.append(str(e))); pg.on("console",lambda m:errs.append(m.text) if m.type=="error" else None)
        await pg.goto(__import__("pathlib").Path("Goz/CrimsonEye.html").resolve().as_uri())
        for i,w in enumerate([3,4,4]):
            await pg.wait_for_timeout(w*1000)
            if i==1: await pg.mouse.move(1100,650); 
            await pg.screenshot(path=f"s{i}.png")
            print(i, await pg.evaluate("document.getElementById('fps').textContent+' '+document.getElementById('state').textContent"))
        print("errs",errs[:5])
        await b.close()
asyncio.run(main())

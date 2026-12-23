// Скриншоты для руководства из работающей системы (Chrome DevTools Protocol, без лишних элементов браузера).
// node shoot.mjs <jobs.json> [имя задания ...]
// Задание: { name, url, as, w, h, scale, mobile, wait, steps: [...], clip, marks: [...], dark }
//   as      — файл токена входа (cookie company2_token): tokens/<as>
//   steps   — действия по очереди: {click:"текст"} {clickSel:"css"} {fill:{label|placeholder|sel, value, nth}} {select:{label|sel, option}} {type:{target:{text|sel|field}, value}}
//             {key:"Enter"} {wait:мс} {waitText:"текст"} {eval:"js"} {scrollTo:"текст"} {hover:"текст"} {upload:{sel, file}}
//   clip    — {sel|text|dialog:true, pad} — снимок только области (окно, карточка)
//   marks   — пометки: {n, text|sel|field|placeholder, say:"подпись", side:"right|left|top|bottom", nth, box:false, dx, dy}
// Результат: screenshots/<name>.png и screenshots/<name>.json (размер, координаты пометок в CSS-пикселях снимка).
import { spawn } from "node:child_process";
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, "../..");
const [jobsFile, ...only] = process.argv.slice(2);
const cfg = JSON.parse(readFileSync(jobsFile, "utf8"));
const base = process.env.BASE_URL ?? cfg.base ?? "http://localhost:3180";
// Папка демо-окружения (токены, файлы для загрузки): $ONEBASE_MANUAL_DEMO, по умолчанию <временная папка>/onebase-manual-demo.
// В заданиях пути пишутся как "$ONEBASE_MANUAL_DEMO/…".
const demoDir = process.env.ONEBASE_MANUAL_DEMO ?? join(tmpdir(), "onebase-manual-demo");
const demoPath = (p) => (typeof p === "string" ? p.replace(/^\$ONEBASE_MANUAL_DEMO(?=\/|$)/, demoDir) : p);
const tokens = process.env.TOKENS ?? demoPath(cfg.tokens ?? "$ONEBASE_MANUAL_DEMO/tokens");
const outDir = join(root, "screenshots");
mkdirSync(outDir, { recursive: true });
const jobs = cfg.jobs.filter((j) => only.length === 0 || only.includes(j.name) || only.some((o) => o.endsWith("*") && j.name.startsWith(o.slice(0, -1))));

const CHROME = process.env.CHROME ?? "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome";
const profile = mkdtempSync(join(process.env.TMPDIR ?? tmpdir(), "manual-shots-"));
const port = 9800 + Math.floor(Math.random() * 150);
const chrome = spawn(CHROME, ["--headless=new", `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, "--no-first-run", "--hide-scrollbars", "--lang=ru-RU", "about:blank"], { stdio: "ignore" });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// Помощники в странице: поиск элемента по тексту, подписи поля, плейсхолдеру; ввод значения так, чтобы React увидел изменение.
const HELPERS = `
window.__vis = (e) => { if (!e) return false; const r = e.getBoundingClientRect(); const s = getComputedStyle(e); return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none' && Number(s.opacity) > 0.05; };
window.__norm = (t) => (t || '').replace(/\\s+/g, ' ').trim();
window.__byText = (text, nth = 0, exact = false) => {
  const want = __norm(text);
  const all = [...document.querySelectorAll('button, a, [role=tab], [role=button], [role=menuitem], [role=option], label, h1, h2, h3, h4, th, td, li, p, span, div, dt, dd, summary, legend, option')]
    .filter((e) => __vis(e) && (exact ? __norm(e.innerText) === want : __norm(e.innerText).includes(want)));
  // Самый глубокий элемент с этим текстом; кнопки и ссылки — в приоритете.
  const leaf = all.filter((e) => !all.some((o) => o !== e && e.contains(o)));
  const pref = leaf.map((e) => e.closest('button, a, [role=tab], [role=button], [role=menuitem], [role=option], label') || e);
  const uniq = [...new Set(pref)];
  uniq.sort((a, b) => { const ea = __norm(a.innerText) === want ? 0 : 1, eb = __norm(b.innerText) === want ? 0 : 1; return ea - eb; });
  return uniq[nth] || null;
};
window.__field = (spec) => {
  if (spec.sel) return [...document.querySelectorAll(spec.sel)].filter(__vis)[spec.nth || 0] || null;
  if (spec.placeholder) return [...document.querySelectorAll('input, textarea')].filter((e) => __vis(e) && (e.placeholder || '').includes(spec.placeholder))[spec.nth || 0] || null;
  if (spec.label) {
    const labels = [...document.querySelectorAll('label, span, p, div, dt')].filter((e) => __vis(e) && __norm(e.childNodes.length ? [...e.childNodes].filter(n => n.nodeType === 3).map(n => n.textContent).join(' ') || e.innerText : e.innerText).startsWith(__norm(spec.label)));
    for (const l of labels) {
      if (l.htmlFor) { const f = document.getElementById(l.htmlFor); if (f && __vis(f)) return f; }
      const inner = l.querySelector('input, textarea, select, [role=combobox], button[aria-haspopup]'); if (inner && __vis(inner)) return inner;
      let n = l.nextElementSibling; for (let i = 0; i < 3 && n; i++, n = n.nextElementSibling) { const f = n.matches('input, textarea, select, [role=combobox], button[aria-haspopup]') ? n : n.querySelector('input, textarea, select, [role=combobox], button[aria-haspopup]'); if (f && __vis(f)) return f; }
      const box = l.parentElement && l.parentElement.querySelector('input, textarea, select, [role=combobox], button[aria-haspopup]'); if (box && __vis(box)) return box;
    }
  }
  return null;
};
window.__setValue = (el, value) => {
  const proto = el.tagName === 'TEXTAREA' ? HTMLTextAreaElement.prototype : el.tagName === 'SELECT' ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
  const setter = Object.getOwnPropertyDescriptor(proto, 'value').set;
  el.focus(); setter.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true }));
};
window.__find = (m) => m.sel ? [...document.querySelectorAll(m.sel)].filter(__vis)[m.nth || 0] : m.field ? __field({ label: m.field, nth: m.nth }) : m.placeholder ? __field(m) : __byText(m.text, m.nth || 0, !!m.exact);
window.__rect = (e) => { const r = e.getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height }; };
`;
const HIDE_CSS = `
[class*="z-[2147483647]"] { display: none !important; }
nextjs-portal, #__next-build-watcher { display: none !important; }
*, *::before, *::after { caret-color: transparent !important; }
`;

let ver;
for (let i = 0; i < 100 && !ver; i++) { try { ver = await (await fetch(`http://127.0.0.1:${port}/json/version`)).json(); } catch { await sleep(150); } }
const ws = new WebSocket(ver.webSocketDebuggerUrl);
await new Promise((r) => ws.addEventListener("open", r));
let id = 0; const pending = new Map(); const events = [];
ws.addEventListener("message", (m) => { const d = JSON.parse(m.data); if (d.id && pending.has(d.id)) { pending.get(d.id)(d); pending.delete(d.id); } else events.push(d); });
const send = (method, params = {}, sessionId) => new Promise((r) => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method, params, sessionId })); });
const { result: { targetId } } = await send("Target.createTarget", { url: "about:blank" });
const { result: { sessionId: s } } = await send("Target.attachToTarget", { targetId, flatten: true });
await send("Network.enable", {}, s); await send("Page.enable", {}, s); await send("Runtime.enable", {}, s); await send("DOM.enable", {}, s);
const THEME = process.env.THEME ?? cfg.theme ?? "light";
await send("Page.addScriptToEvaluateOnNewDocument", { source: `try { localStorage.setItem('onebase-theme', ${JSON.stringify(THEME)}); } catch (e) {} ${HELPERS}; document.addEventListener('DOMContentLoaded', () => { const st = document.createElement('style'); st.textContent = ${JSON.stringify(HIDE_CSS)}; document.head.appendChild(st); });` }, s);
const js = async (expr) => {
  const r = await send("Runtime.evaluate", { expression: `(async () => { ${HELPERS}; return (${expr}); })()`, returnByValue: true, awaitPromise: true }, s);
  if (r.result?.exceptionDetails) throw new Error(r.result.exceptionDetails.exception?.description ?? r.result.exceptionDetails.text);
  return r.result?.result?.value;
};
const center = async (spec) => {
  const r = await js(`(() => { const e = __find(${JSON.stringify(spec)}); if (!e) return null; e.scrollIntoView({ block: 'center', inline: 'nearest' }); return __rect(e); })()`);
  if (!r) throw new Error(`не найдено: ${JSON.stringify(spec)}`);
  await sleep(150);
  const r2 = await js(`__rect(__find(${JSON.stringify(spec)}))`);
  return { x: r2.x + r2.w / 2, y: r2.y + r2.h / 2 };
};
const mouse = async (type, x, y) => send("Input.dispatchMouseEvent", { type, x, y, button: "left", clickCount: 1 }, s);
const clickAt = async (p) => { await mouse("mouseMoved", p.x, p.y); await mouse("mousePressed", p.x, p.y); await mouse("mouseReleased", p.x, p.y); };
const waitFor = async (expr, timeout = 15000) => { const t = Date.now(); while (Date.now() - t < timeout) { if (await js(expr).catch(() => false)) return true; await sleep(200); } return false; };

let currentToken = null;
const failures = [];
for (const j of jobs) {
  try {
    const tok = j.as ? readFileSync(join(tokens, j.as), "utf8").trim() : null;
    if (tok !== currentToken) {
      await send("Network.clearBrowserCookies", {}, s);
      if (tok) await send("Network.setCookie", { name: "company2_token", value: tok, domain: "localhost", path: "/", httpOnly: true }, s);
      currentToken = tok;
    }
    const w = j.w ?? 1440, h = j.h ?? 900;
    await send("Emulation.setDeviceMetricsOverride", { width: w, height: h, deviceScaleFactor: j.scale ?? 2, mobile: !!j.mobile }, s);
    await send("Emulation.setTouchEmulationEnabled", { enabled: !!j.mobile }, s);
    await send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: j.dark ? "dark" : "light" }, { name: "prefers-reduced-motion", value: "reduce" }] }, s);
    await send("Page.navigate", { url: j.url.startsWith("http") ? j.url : base + j.url }, s);
    await sleep(800);
    await waitFor("document.readyState === 'complete'", 20000);
    await waitFor("!document.querySelector('[aria-busy=true]')", j.busyTimeout ?? 8000);
    await sleep(j.wait ?? 1200);
    if (j.theme) await js(`(document.documentElement.dataset.theme = ${JSON.stringify(j.theme)}, true)`);
    for (const st of j.steps ?? []) {
      if (st.click) await clickAt(await center({ text: st.click, nth: st.nth, exact: st.exact }));
      else if (st.clickSel) await clickAt(await center({ sel: st.clickSel, nth: st.nth }));
      else if (st.hover) { const p = await center({ text: st.hover }); await mouse("mouseMoved", p.x, p.y); }
      else if (st.fill) {
        const ok = await js(`(() => { const e = __field(${JSON.stringify(st.fill)}); if (!e) return false; __setValue(e, ${JSON.stringify(st.fill.value)}); return true; })()`);
        if (!ok) throw new Error(`поле не найдено: ${JSON.stringify(st.fill)}`);
      } else if (st.type) {
        await clickAt(await center(st.type.target)); await send("Input.insertText", { text: st.type.value }, s);
      } else if (st.select) {
        const ok = await js(`(() => { const e = __field(${JSON.stringify(st.select)}); if (!e || e.tagName !== 'SELECT') return false; const o = [...e.options].find(o => __norm(o.textContent).includes(${JSON.stringify(st.select.option)})); if (!o) return false; __setValue(e, o.value); return true; })()`);
        if (!ok) throw new Error(`список не найден: ${JSON.stringify(st.select)}`);
      } else if (st.key) {
        await send("Input.dispatchKeyEvent", { type: "keyDown", key: st.key, code: st.key, windowsVirtualKeyCode: st.key === "Enter" ? 13 : st.key === "Escape" ? 27 : 0 }, s);
        await send("Input.dispatchKeyEvent", { type: "keyUp", key: st.key, code: st.key }, s);
      } else if (st.waitText) { if (!(await waitFor(`!!__byText(${JSON.stringify(st.waitText)})`, st.timeout ?? 15000))) throw new Error(`не дождались: ${st.waitText}`); }
      else if (st.eval) await js(st.eval);
      else if (st.scrollTo) await center({ text: st.scrollTo });
      else if (st.scrollTop) await js(`(() => { const sc = document.querySelector('[data-app-scroll]') || document.scrollingElement; sc.scrollTop = ${st.scrollTop}; return true; })()`);
      else if (st.upload) {
        const { result: { root: d } } = await send("DOM.getDocument", { depth: -1, pierce: true }, s);
        const ids = (await send("DOM.querySelectorAll", { nodeId: d.nodeId, selector: st.upload.sel ?? "input[type=file]" }, s)).result.nodeIds;
        await send("DOM.setFileInputFiles", { files: [demoPath(st.upload.file)], nodeId: ids[st.upload.nth ?? 0] }, s);
      }
      await sleep(st.after ?? 600);
    }
    await js("document.activeElement && document.activeElement.blur && document.activeElement.blur(), true");
    await sleep(j.settle ?? 500);
    // Область снимка.
    let clip = null;
    if (j.clip) {
      const spec = j.clip.dialog ? { sel: "[role=dialog]" } : j.clip;
      const r = await js(`(() => { const e = __find(${JSON.stringify(spec)}); return e ? __rect(e) : null; })()`);
      if (!r) throw new Error(`область не найдена: ${JSON.stringify(j.clip)}`);
      const pad = j.clip.pad ?? 16;
      clip = { x: Math.max(0, r.x - pad), y: Math.max(0, r.y - pad), width: Math.min(w, r.w + 2 * pad), height: Math.min(h - Math.max(0, r.y - pad), r.h + 2 * pad) };
    }
    const marks = [];
    for (const m of j.marks ?? []) {
      const r = await js(`(() => { const e = __find(${JSON.stringify(m)}); return e ? __rect(e) : null; })()`);
      if (!r) { failures.push(`${j.name}: пометка ${m.n} не найдена (${m.text ?? m.sel ?? m.field ?? m.placeholder})`); continue; }
      const rect = clip ? { x: r.x - clip.x, y: r.y - clip.y, w: r.w, h: r.h } : r;
      marks.push({ n: m.n, say: m.say ?? "", side: m.side ?? "right", box: m.box !== false, rect, ...(m.dx ? { dx: m.dx } : {}), ...(m.dy ? { dy: m.dy } : {}) });
    }
    const shot = await send("Page.captureScreenshot", { format: "png", ...(clip ? { clip: { ...clip, scale: 1 } } : {}) }, s);
    writeFileSync(join(outDir, `${j.name}.png`), Buffer.from(shot.result.data, "base64"));
    const size = clip ? { w: clip.width, h: clip.height } : { w, h };
    writeFileSync(join(outDir, `${j.name}.json`), JSON.stringify({ name: j.name, url: j.url, as: j.as ?? null, ...size, scale: j.scale ?? 2, mobile: !!j.mobile, marks }, null, 1));
    const errs = events.splice(0).filter((e) => e.method === "Runtime.exceptionThrown").map((e) => (e.params.exceptionDetails.exception?.description ?? e.params.exceptionDetails.text).slice(0, 200));
    console.log(`✓ ${j.name}${errs.length ? `  (ошибки страницы: ${errs.join(" | ")})` : ""}`);
  } catch (e) {
    failures.push(`${j.name}: ${e.message}`);
    console.log(`✗ ${j.name}: ${e.message}`);
  }
}
ws.close(); chrome.kill(); await sleep(300); rmSync(profile, { recursive: true, force: true });
if (failures.length) { console.log("\nНе получилось:\n" + failures.join("\n")); process.exitCode = 1; }

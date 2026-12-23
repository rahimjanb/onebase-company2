// Печать HTML в PDF через Chrome (DevTools Protocol): размер страниц из CSS (@page), фон, закладки по заголовкам, теги.
// node print-pdf.mjs <input.html> <output.pdf>
import { spawn } from "node:child_process";
import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { pathToFileURL } from "node:url";

const [input, output] = process.argv.slice(2);
if (!input || !output) throw new Error("usage: node print-pdf.mjs <input.html> <output.pdf>");
const CHROME = process.env.CHROME ?? "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome";
const profile = mkdtempSync(join(process.env.TMPDIR ?? tmpdir(), "manual-chrome-"));
const port = 9400 + Math.floor(Math.random() * 400);
const chrome = spawn(CHROME, ["--headless=new", `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, "--no-first-run", "--allow-file-access-from-files", "about:blank"], { stdio: "ignore" });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
try {
  let ver;
  for (let i = 0; i < 100 && !ver; i++) { try { ver = await (await fetch(`http://127.0.0.1:${port}/json/version`)).json(); } catch { await sleep(150); } }
  const ws = new WebSocket(ver.webSocketDebuggerUrl);
  await new Promise((r) => ws.addEventListener("open", r));
  let id = 0; const pending = new Map();
  ws.addEventListener("message", (m) => { const d = JSON.parse(m.data); if (d.id && pending.has(d.id)) { pending.get(d.id)(d); pending.delete(d.id); } });
  const send = (method, params = {}, sessionId) => new Promise((r) => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method, params, sessionId })); });
  const { result: { targetId } } = await send("Target.createTarget", { url: "about:blank" });
  const { result: { sessionId: s } } = await send("Target.attachToTarget", { targetId, flatten: true });
  await send("Page.enable", {}, s);
  await send("Page.navigate", { url: pathToFileURL(resolve(input)).href }, s);
  // Ждём шрифты и картинки.
  for (let i = 0; i < 200; i++) {
    const r = await send("Runtime.evaluate", { expression: "document.readyState === 'complete' && [...document.images].every(i => i.complete) && document.fonts.status === 'loaded'", returnByValue: true }, s);
    if (r.result?.result?.value) break;
    await sleep(100);
  }
  await sleep(500);
  const res = await send("Page.printToPDF", { printBackground: true, preferCSSPageSize: true, displayHeaderFooter: false, generateDocumentOutline: true, generateTaggedPDF: true, transferMode: "ReturnAsBase64" }, s);
  if (!res.result) throw new Error(JSON.stringify(res.error));
  writeFileSync(output, Buffer.from(res.result.data, "base64"));
  ws.close();
} finally {
  chrome.kill();
  await sleep(300);
  rmSync(profile, { recursive: true, force: true });
}

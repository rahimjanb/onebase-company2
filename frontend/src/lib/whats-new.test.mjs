// Окно «Что нового» (lib/whats-new.ts): node --test src/lib/whats-new.test.mjs.
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { test } from "node:test";
import { CURRENT_RELEASE, compareVersions, pluralRu, seenRelease, shouldShow, visibleSteps } from "./whats-new.ts";

const ids = (access) => visibleSteps(CURRENT_RELEASE, access).map((s) => s.id);
const all = ["stock-sale", "corrections", "quotes", "quote-settings", "sheets-import"];

test("релиз: карточки, у каждой заголовок, 2–4 пункта, путь и раздел", () => {
  assert.deepEqual(CURRENT_RELEASE.steps.map((s) => s.id), all);
  for (const s of CURRENT_RELEASE.steps) {
    assert.ok(s.heading && s.description && s.descriptionShort && s.alt, s.id);
    assert.ok(s.bullets.length >= 2 && s.bullets.length <= 4, s.id);
    assert.ok(s.path.length >= 1 && s.route.startsWith("/"), s.id);
    assert.ok(s.descriptionShort.length < s.description.length, s.id);
  }
});

test("карточки — только разделов, открытых пользователю", () => {
  // Релиз 17.12: продажа со склада, отмена и исправление, КП, настройки КП, перенос из Google-таблиц.
  assert.deepEqual(ids({ permissions: ["crm.use", "crm.manage"] }), all);
  // Менеджер CRM: без настроек КП и переноса — это руководителю продаж (crm.manage).
  assert.deepEqual(ids({ permissions: ["crm.use"] }), ["stock-sale", "corrections", "quotes"]);
  // crm.manage без crm.use раздел CRM не открывает.
  assert.deepEqual(ids({ permissions: ["crm.manage"] }), []);
  // Остальные разделы не менялись: окна нет.
  assert.deepEqual(ids({ permissions: ["procurement.warehouse"] }), []);
  assert.deepEqual(ids({ permissions: ["work.tasks"] }), []);
  assert.deepEqual(ids({ permissions: [] }), []);
});

test("версии: по дню, затем по номеру за день", () => {
  assert.ok(compareVersions("2026-11-13", "2026-11-12") > 0);
  assert.ok(compareVersions("2026-11-13.2", "2026-11-13") > 0);
  assert.ok(compareVersions("2026-11-13.10", "2026-11-13.9") > 0);
  assert.equal(compareVersions("2026-11-13", "2026-11-13"), 0);
  assert.equal(seenRelease("2026-12-01", "2026-11-13"), true);
  assert.equal(seenRelease("2026-11-01", "2026-11-13"), false);
  assert.equal(seenRelease(null, "2026-11-13"), false);
});

test("показ один раз: закрыто на сервере или в браузере — нет; этот релиз — и новым пользователям", () => {
  const r = CURRENT_RELEASE;
  assert.equal(r.version, "2026-12-17");
  const old = "2026-10-01T09:00:00Z";
  assert.equal(shouldShow(r, { whatsNewSeen: null, createdAt: old }, null, 3), true);
  assert.equal(shouldShow(r, { whatsNewSeen: "2026-12-17", createdAt: old }, null, 3), false);
  assert.equal(shouldShow(r, { whatsNewSeen: null, createdAt: old }, "2026-12-17", 3), false); // запрос не дошёл — окно не повторяется
  assert.equal(shouldShow(r, { whatsNewSeen: "2026-12-08", createdAt: old }, "2026-12-08", 3), true); // прошлое окно закрыто, это — нет
  assert.equal(shouldShow(r, { whatsNewSeen: null, createdAt: old }, null, 0), false); // ни одной открытой карточки
  // Релиз для всех: сотрудник, заведённый после обновления, тоже видит окно (один раз).
  assert.equal(shouldShow(r, { whatsNewSeen: null, createdAt: "2026-12-20T09:00:00Z" }, null, 3), true);
  assert.equal(shouldShow(r, { whatsNewSeen: "2026-12-17", createdAt: "2026-12-20T09:00:00Z" }, null, 3), false);
  // Обычный релиз: пришёл в день релиза по Ташкенту (16.12 19:30 UTC = 17.12 00:30) — новый пользователь, окна нет; накануне вечером — есть.
  const usual = { ...r, forEveryone: false };
  assert.equal(shouldShow(usual, { whatsNewSeen: null, createdAt: "2026-12-16T19:30:00Z" }, null, 3), false);
  assert.equal(shouldShow(usual, { whatsNewSeen: null, createdAt: "2026-12-16T18:30:00Z" }, null, 3), true);
});

test("у каждой надписи окна и превью есть перевод на узбекский", () => {
  // Ключи всех словарей i18n/uz (окно переводит строки релиза через общий словарь); кириллица строится из латиницы сама.
  const dir = new URL("../i18n/uz/", import.meta.url);
  const keys = new Set();
  for (const file of readdirSync(dir).filter((f) => f.endsWith(".ts"))) {
    for (const m of readFileSync(new URL(file, dir), "utf8").matchAll(/^\s*"((?:[^"\\]|\\.)+)":/gm)) keys.add(m[1]);
  }
  const preview = readFileSync(new URL("../components/whats-new/WhatsNewPreview.tsx", import.meta.url), "utf8");
  const texts = [
    ...CURRENT_RELEASE.steps.flatMap((s) => [s.title, s.heading, s.description, s.descriptionShort, s.alt, ...s.bullets, ...s.path]),
    ...[...preview.matchAll(/t\("([^"]+)"\)/g)].map((m) => m[1]),
  ];
  assert.deepEqual(texts.filter((x) => !keys.has(x)), []);
});

test("склонение «нововведений»", () => {
  assert.equal(pluralRu(1, ["нововведение", "нововведения", "нововведений"]), "нововведение");
  assert.equal(pluralRu(3, ["нововведение", "нововведения", "нововведений"]), "нововведения");
  assert.equal(pluralRu(7, ["нововведение", "нововведения", "нововведений"]), "нововведений");
  assert.equal(pluralRu(11, ["нововведение", "нововведения", "нововведений"]), "нововведений");
});

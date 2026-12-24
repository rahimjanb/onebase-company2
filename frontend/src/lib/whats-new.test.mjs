// Окно «Что нового» (lib/whats-new.ts): node --test src/lib/whats-new.test.mjs.
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { test } from "node:test";
import { CURRENT_RELEASE, compareVersions, pluralRu, seenRelease, shouldShow, visibleSteps } from "./whats-new.ts";

const ids = (access) => visibleSteps(CURRENT_RELEASE, access).map((s) => s.id);
const crm = ["deal-scheme", "deal-files", "deal-quotes", "quote-invoice", "supplier-payments"];
const all = ["warehouse", ...crm];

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
  // Релиз 24.12.2: «Склад» — всем, кому открыт раздел (продажи, сервис, товары, снабжение, склад, качество). Прямой договор, файлы договора,
  // КП в сделке — всем с CRM; КП из инвойса — с правом на себестоимость; оплаты поставщику — с правом на себестоимость или «Финансы: план»
  // (и CRM: без раздела CRM поставку не открыть).
  assert.deepEqual(ids({ permissions: ["crm.use", "crm.cost", "work.tasks"] }), all);
  assert.deepEqual(ids({ permissions: ["crm.use"] }), ["warehouse", "deal-scheme", "deal-files", "deal-quotes"]);
  assert.deepEqual(ids({ permissions: ["crm.use", "finance.plan"] }), ["warehouse", "deal-scheme", "deal-files", "deal-quotes", "supplier-payments"]);
  assert.deepEqual(ids({ permissions: ["finance.read", "finance.plan"] }), []);
  // Модуль выключен — карточек раздела нет; «Склад» — отдельный раздел.
  assert.deepEqual(ids({ permissions: ["crm.use", "crm.cost", "module.off:/crm"] }), ["warehouse"]);
  assert.deepEqual(ids({ permissions: ["goods.read", "module.off:/warehouse"] }), []);
  // crm.manage без crm.use не открывает ни CRM, ни «Склад».
  assert.deepEqual(ids({ permissions: ["crm.manage", "crm.cost"] }), []);
  assert.deepEqual(ids({ permissions: ["service.use", "goods.read"] }), ["warehouse"]);
  assert.deepEqual(ids({ permissions: ["procurement.warehouse"] }), ["warehouse"]);
  assert.deepEqual(ids({ permissions: ["quality.check"] }), ["warehouse"]);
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
  assert.equal(r.version, "2026-12-24.2");
  const old = "2026-10-01T09:00:00Z";
  assert.equal(shouldShow(r, { whatsNewSeen: null, createdAt: old }, null, 3), true);
  assert.equal(shouldShow(r, { whatsNewSeen: "2026-12-24.2", createdAt: old }, null, 3), false);
  assert.equal(shouldShow(r, { whatsNewSeen: null, createdAt: old }, "2026-12-24.2", 3), false); // запрос не дошёл — окно не повторяется
  assert.equal(shouldShow(r, { whatsNewSeen: "2026-12-23", createdAt: old }, "2026-12-23", 3), true); // прошлое окно закрыто, это — нет
  assert.equal(shouldShow(r, { whatsNewSeen: "2026-12-24", createdAt: old }, "2026-12-24", 3), true); // утреннее окно 24.12 закрыто — «Склад» покажется
  assert.equal(shouldShow(r, { whatsNewSeen: null, createdAt: old }, null, 0), false); // ни одной открытой карточки
  // Релиз для всех: сотрудник, заведённый после обновления, тоже видит окно (один раз).
  assert.equal(shouldShow(r, { whatsNewSeen: null, createdAt: "2026-12-26T09:00:00Z" }, null, 3), true);
  assert.equal(shouldShow(r, { whatsNewSeen: "2026-12-24.2", createdAt: "2026-12-26T09:00:00Z" }, null, 3), false);
  // Обычный релиз: пришёл в день релиза по Ташкенту (23.12 19:30 UTC = 24.12 00:30) — новый пользователь, окна нет; накануне вечером — есть.
  const usual = { ...r, forEveryone: false };
  assert.equal(shouldShow(usual, { whatsNewSeen: null, createdAt: "2026-12-23T19:30:00Z" }, null, 3), false);
  assert.equal(shouldShow(usual, { whatsNewSeen: null, createdAt: "2026-12-23T18:30:00Z" }, null, 3), true);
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

// «Товары» в интерфейсе (lib/goods.ts): запас в месяцах, дни до заказа, разница пересчёта: node --test src/lib/goods.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  coverBar,
  coverDays,
  coverLabel,
  coverTone,
  csvCell,
  daysUntil,
  diffLabel,
  exactSum,
  fileStockStale,
  freshness,
  goodsItemHref,
  goodsItemPriceHref,
  goodsState,
  millions,
  orderByView,
  pageList,
  planCsv,
  planCsvName,
  planGroupMeta,
  planMain,
  shortAmount,
  stockImportReady,
  stockTabs,
  unitPrice,
} from "./goods.ts";
import { canOpen } from "./navigation.ts";

test("запас в месяцах — одна цифра после запятой, больше двух лет — «> 24», без расхода — прочерк", () => {
  assert.equal(coverLabel(8), "8,0");
  assert.equal(coverLabel(0.25), "0,3");
  assert.equal(coverLabel(30), "> 24");
  assert.equal(coverLabel(null), "—");
});

test("дни до даты заказа: прошло — минус, нет даты — null", () => {
  assert.equal(daysUntil("2026-12-25", "2026-12-10"), 15);
  assert.equal(daysUntil("2026-11-25", "2026-12-10"), -15);
  assert.equal(daysUntil(null, "2026-12-10"), null);
});

test("разница пересчёта — со знаком: плюс излишек, минус недостача", () => {
  assert.equal(diffLabel(3), "+3");
  assert.equal(diffLabel(-1250.5), "−1\u00a0250,5");
  assert.equal(diffLabel(0), "0");
  assert.equal(diffLabel(null), "—");
});

test("ссылка на товар 1С экранирует код; раздел открывает право goods.read", () => {
  assert.equal(goodsItemHref("a/1 b"), "/goods?item=a%2F1%20b");
  assert.equal(canOpen("/goods", ["goods.read"]), true);
  assert.equal(canOpen("/goods", ["goods.manage"]), false);
  assert.equal(canOpen("/goods", ["crm.use"]), false);
});

// ---------- Редизайн «Остатков» и «Плана закупок» ----------
test("«хватит на» в днях — остаток ÷ расход в день (30,4 дня в месяце), вниз до целых; без расхода — null", () => {
  assert.equal(coverDays(48_000, 62_000), 23);
  assert.equal(coverDays(6, 2.5), 72);
  assert.equal(coverDays(8_400, 6_000), 42);
  assert.equal(coverDays(800, 100), 243);
  assert.equal(coverDays(-5, 10), 0);
  assert.equal(coverDays(22, 0), null);
});

test("цвет полосы: меньше срока или «заказать» — красный, заказ в ближайшие 30 дней — жёлтый, иначе зелёный", () => {
  assert.equal(coverTone(23, 60, "order"), "bad");
  assert.equal(coverTone(42, 45, "soon"), "bad");
  assert.equal(coverTone(70, 60, "soon"), "warn");
  assert.equal(coverTone(85, 60, "ok"), "warn");
  assert.equal(coverTone(114, 60, "ok"), "ok");
  assert.equal(coverTone(200, 60, "order"), "bad");
  assert.equal(coverTone(null, 60, "stale"), "none");
});

test("полоса на шкале 0–180 дней: заливка и риска срока в процентах, дальше шкалы — до края", () => {
  assert.deepEqual(coverBar(90, 60), { fill: 50, mark: 33.3 });
  assert.deepEqual(coverBar(400, 200), { fill: 100, mark: 100 });
  assert.deepEqual(coverBar(null, 45), { fill: 0, mark: 25 });
});

test("«ниже минимума» — позиция «заказать» с остатком не выше минимума", () => {
  assert.equal(goodsState({ status: "order", qty: 48_000, minQty: 50_000 }), "belowmin");
  assert.equal(goodsState({ status: "order", qty: 6, minQty: null }), "order");
  assert.equal(goodsState({ status: "ok", qty: 6, minQty: 10 }), "ok");
});

test("«заказать до»: уже пора, дата (скоро — отдельно), прочерк у залежавшихся", () => {
  assert.deepEqual(orderByView({ status: "order", orderBy: "2026-11-01" }), { kind: "now" });
  assert.deepEqual(orderByView({ status: "soon", orderBy: "2026-12-30" }), { kind: "date", date: "2026-12-30", soon: true });
  assert.deepEqual(orderByView({ status: "ok", orderBy: "2027-02-12" }), { kind: "date", date: "2027-02-12", soon: false });
  assert.deepEqual(orderByView({ status: "stale", orderBy: "2027-02-12" }), { kind: "none" });
  assert.deepEqual(orderByView({ status: "ok", orderBy: null }), { kind: "none" });
});

test("суммы: на десктопе от миллиона — «млн» с одним знаком, на телефоне — коротко", () => {
  assert.deepEqual(millions(3_845_200_000), { value: "3 845,2", mn: true });
  assert.deepEqual(millions(96_000_000), { value: "96,0", mn: true });
  assert.deepEqual(millions(450_000), { value: "450 000", mn: false });
  assert.equal(shortAmount(38_400_000), "38,4 млн");
  assert.equal(shortAmount(1_250_000_000), "1,3 млрд");
  assert.equal(shortAmount(18_920), "18 920");
  assert.equal(unitPrice(0.0205), "0,0205");
});

test("свежесть 1С — время по Ташкенту; старше суток — stale; загрузок не было — null", () => {
  const now = new Date("2026-12-20T00:30:00Z");
  assert.deepEqual(freshness("2026-12-19T23:00:00Z", now), { label: "20.12.2026, 04:00", stale: false });
  assert.deepEqual(freshness("2026-12-18T20:00:00Z", now), { label: "19.12.2026, 01:00", stale: true });
  assert.equal(freshness(null, now), null);
});

test("счётчики вкладок — из итогов сервера", () => {
  const totals = { items: 1284, value: 0, toOrder: 12, soon: 18, stale: 37, staleValue: 0, belowMin: 5, ok: 1212, none: 5 };
  assert.deepEqual(stockTabs.map((t) => [t.status, t.count(totals)]), [[null, 1284], ["order", 12], ["belowmin", 5], ["soon", 18], ["stale", 37], ["ok", 1212]]);
});

test("план: поставщик — позиции без цены, валюты, срок; сумма — основная валюта и остальные", () => {
  const row = (over) => ({ itemId: "1", name: "Клипсы", code: "C1", article: null, unit: "шт", qty: 1, minQty: null, perMonth: 1, leadTimeDays: 60, need: 10, price: 1, currency: "EUR", amount: 10, orderBy: null, wearPart: false, status: "order", ...over });
  const group = { supplier: "Tipper", rows: [row({}), row({ itemId: "2", price: null, amount: null, currency: null, leadTimeDays: 30 })], totals: [{ currency: "EUR", amount: 10 }] };
  assert.deepEqual(planGroupMeta(group), { noPrice: 1, currencies: ["EUR"], leadMin: 30, leadMax: 60 });
  assert.deepEqual(planMain([{ currency: "EUR", amount: 30_350 }, { currency: "UZS", amount: 38_400_000 }]), {
    main: { currency: "EUR", amount: 30_350 },
    rest: [{ currency: "UZS", amount: 38_400_000 }],
  });
  assert.deepEqual(planMain([]), { main: null, rest: [] });
  const csv = planCsv([group]).split("\n");
  assert.equal(csv.length, 3);
  assert.ok(csv[0].startsWith("﻿Поставщик;Товар;"));
  assert.equal(csv[2].split(";")[10], "");
  assert.equal(csvCell('a;"b"'), '"a;""b"""');
  assert.equal(planCsvName("2026-12-20"), "plan-zakupok-2026-12-20.csv");
  assert.equal(planCsvName("2026-12-20", "ООО «Pakinvest»"), "plan-zakupok-ооо-pakinvest-2026-12-20.csv");
  assert.equal(goodsItemPriceHref("a/1"), "/goods?item=a%2F1&focus=price");
});

test("страницы: первая, последняя, текущая с соседями, пропуски — «…»", () => {
  assert.deepEqual(pageList(1, 5), [1, 2, 3, 4, 5]);
  assert.deepEqual(pageList(1, 129), [1, 2, 3, 4, null, 129]);
  assert.deepEqual(pageList(60, 129), [1, null, 59, 60, 61, null, 129]);
  assert.deepEqual(pageList(129, 129), [1, null, 126, 127, 128, 129]);
});

test("остатки из файла: точная сумма с копейками, готовность загрузки, файл старше недели", () => {
  assert.equal(exactSum(5452946705.57), "5 452 946 705,57");
  assert.equal(exactSum(-1500.25), "-1 500,25");
  assert.equal(exactSum(0), "0,00");

  const result = { errors: [], positions: 3, created: 3, updated: 0, removed: 0 };
  assert.equal(stockImportReady(result), true);
  assert.equal(stockImportReady({ ...result, errors: ["Строка 4: нет названия товара."] }), false, "ошибка в файле — загрузка закрыта");
  assert.equal(stockImportReady({ ...result, positions: 0 }), false, "нет строк с остатком");
  assert.equal(stockImportReady({ ...result, created: 0 }), false, "уже загружено — менять нечего");
  assert.equal(stockImportReady({ ...result, created: 0, removed: 2 }), true, "замена месяца убирает позиции");

  const file = { date: "2026-12-15", loadedAt: "2026-12-15T10:00:00+05:00", positions: 182 };
  assert.equal(fileStockStale(file, "2026-12-22"), false, "ровно неделя — ещё свежий");
  assert.equal(fileStockStale(file, "2026-12-23"), true);
  assert.equal(fileStockStale(file, "2026-12-15"), false);
});

test("остатки из файла: сообщения сервера и строки файла переводятся на узбекский", async () => {
  const { translate } = await import("../i18n/core.ts");
  const { default: uz } = await import("../i18n/uz/goods.ts");
  const cases = [
    ["Строка 12: нет названия товара.", "12-qator: tovar nomi yo'q."],
    ["Строка 9: счёт «4010» — не счёт товаров (29xx) или материалов (10xx).", "9-qator: «4010» schyoti"],
    ["Строка 7: «2910» — похоже на строку итога по счёту, а не товар: уберите её.", "7-qator: «2910» — tovar emas"],
    ["Строка 4: Количество: «abc» — не число.", "4-qator:"],
    ["В файле ошибки (3) — остатки не загружены. Исправьте файл и загрузите снова.", "Faylda xatolar (3)"],
    ["Дата остатков 10.01.2027 позже сегодняшней.", "Qoldiqlar sanasi 10.01.2027"],
    ["Остатки склада уже приходят из 1С — загрузка из файла не нужна: её остатки не учитывались бы.", "allaqachon 1C dan"],
    ["Файл 1С · на 22.12.2026", "1C fayli · 22.12.2026"],
  ];
  for (const [ru, part] of cases) assert.ok(translate(uz, ru).includes(part), ru);
});

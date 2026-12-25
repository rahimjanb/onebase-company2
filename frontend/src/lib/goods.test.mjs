// «Товары» в интерфейсе (lib/goods.ts): запас в месяцах, дни до заказа, разница пересчёта: node --test src/lib/goods.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  actualQty,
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
  goodsPrefill,
  goodsState,
  millions,
  orderByView,
  pageList,
  planCsv,
  planCsvName,
  planGroupMeta,
  planExportPath,
  planMain,
  planOrderLines,
  planRequest,
  requestUnit,
  salesImportReady,
  shortAmount,
  stockExportPath,
  stockImportReady,
  stockTabs,
  unitPrice,
  visibleSorts,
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
  assert.deepEqual(stockTabs.map((t) => [t.status, t.count(totals)]), [
    [null, 1284], ["order", 12], ["belowmin", 5], ["soon", 18], ["stale", 37], ["onorder", 0], ["unrecorded", 0], ["overstock", 0], ["ok", 1212],
  ]);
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

test("фактический остаток — без недостачи, не списанной в 1С; «Ниже минимума» считается от него", () => {
  assert.equal(actualQty({ qty: 100 }), 100);
  assert.equal(actualQty({ qty: 100, unrecorded: 30 }), 70);
  assert.equal(goodsState({ status: "order", qty: 100, minQty: 80 }), "order");
  assert.equal(goodsState({ status: "order", qty: 100, minQty: 80, unrecorded: 30 }), "belowmin", "фактически 70 ≤ 80 — ниже минимума");
});

test("вкладки «Остатков»: заказано, не списано в 1С, лишний запас; маржа в порядке — только тому, кто её видит", () => {
  const totals = { items: 10, toOrder: 2, belowMin: 1, soon: 1, stale: 1, ok: 5, onOrder: 3, unrecorded: 4, overstock: 2 };
  const count = (status) => stockTabs.find((x) => x.status === status).count(totals);
  assert.equal(count("onorder"), 3);
  assert.equal(count("unrecorded"), 4);
  assert.equal(count("overstock"), 2);
  assert.equal(stockTabs.find((x) => x.status === "unrecorded").tone, "bad");
  assert.equal(stockTabs.find((x) => x.status === "onorder").count({ ...totals, onOrder: undefined }), 0, "старый сервер — 0");
  assert.ok(!visibleSorts(false).some((x) => x.value === "margin"));
  assert.ok(visibleSorts(true).some((x) => x.value === "margin"));
  assert.ok(visibleSorts(false).some((x) => x.value === "excess"));
});

test("Excel: имя файла в пути, отборы в запросе; бланк заказа — с поставщиком", () => {
  const params = new URLSearchParams("q=нож&status=order&group=Ножи&page=3&months=12");
  const stock = stockExportPath((k) => params.get(k), "26.12.2026");
  const [path, query] = stock.split("?");
  assert.equal(decodeURIComponent(path), "/bff/api/goods/export/Остатки товаров 26.12.2026.xlsx");
  const q = new URLSearchParams(query);
  assert.equal(q.get("q"), "нож");
  assert.equal(q.get("group"), "Ножи");
  assert.equal(q.get("status"), "order");
  assert.equal(q.get("page"), null, "выгрузка — все строки, без страницы");

  const plan = new URLSearchParams("horizon=6");
  assert.equal(decodeURIComponent(planExportPath((k) => plan.get(k), "26.12.2026").split("?")[0]), "/bff/api/goods/plan/export/План закупок 26.12.2026.xlsx");
  const order = planExportPath((k) => plan.get(k), "26.12.2026", "ООО «Альфа»/Склад");
  assert.equal(decodeURIComponent(order.split("?")[0]), "/bff/api/goods/plan/export/Заказ поставщику ООО Альфа Склад 26.12.2026.xlsx", "кавычки и косая черта — не в имени файла");
  assert.equal(new URLSearchParams(order.split("?")[1]).get("supplier"), "ООО «Альфа»/Склад", "поставщик — как в плане");
  assert.equal(new URLSearchParams(order.split("?")[1]).get("horizon"), "6");
});

const planGroup = (supplier, rows) => ({ supplier, rows, totals: [] });
const planRow = (over) => ({
  itemId: "i1", code: "0001", article: "A-1", name: "Нож 120 мм", unit: "шт", qty: 5, minQty: null, perMonth: 10, leadTimeDays: 30,
  need: 20, price: 1000, currency: "UZS", amount: 20000, supplier: null, ...over,
});

test("план → «Отметить заказ»: позиции с количеством к заказу, поставщик группы («не указан» — без поставщика)", () => {
  const g = planGroup("Альфа", [planRow({}), planRow({ itemId: "i2", need: 0 })]);
  assert.deepEqual(planOrderLines(g), [{ itemId: "i1", quantity: 20, supplier: "Альфа" }]);
  assert.deepEqual(planOrderLines(planGroup("Поставщик не указан", [planRow({})])), [{ itemId: "i1", quantity: 20, supplier: null }]);
});

test("план → «Создать заявку»: название по поставщику, артикул в названии, цена — только в сумах", () => {
  const g = planGroup("Альфа", [
    planRow({}),
    planRow({ itemId: "i2", article: null, code: "0002", name: "Лента", unit: null, need: 3, price: 2.5, currency: "EUR" }),
    planRow({ itemId: "i3", need: 0 }),
  ]);
  const r = planRequest(g, "26.12.2026");
  assert.equal(r.title, "Закупка товаров: {supplier}", "без t — ключ перевода");
  assert.equal(r.lines.length, 2, "без количества к заказу — не в заявке");
  assert.deepEqual(r.lines[0], { name: "Нож 120 мм (A-1)", sku: "A-1", unitCode: "шт", quantity: 20, price: 1000 });
  assert.deepEqual(r.lines[1], { name: "Лента", sku: "0002", unitCode: "шт", quantity: 3, price: null });
  const t = (s, v = {}) => s.replace(/\{(\w+)\}/g, (_, k) => String(v[k]));
  assert.equal(planRequest(g, "26.12.2026", t).title, "Закупка товаров: Альфа");
  assert.equal(planRequest(planGroup("Поставщик не указан", [planRow({})]), "26.12.2026", t).title, "Закупка товаров по плану");
  assert.match(planRequest(g, "26.12.2026", t).reason, /План закупок от 26\.12\.2026: позиций — 2/);
});

test("продажи из файла: загрузить можно без ошибок и со строками", () => {
  const r = { errors: [], lines: 120, items: 40, created: 0, from: "2026-07-01", to: "2026-12-25", replaced: 0, notFound: [] };
  assert.equal(salesImportReady(r), true);
  assert.equal(salesImportReady({ ...r, errors: ["Строка 4: дата «x» не распознана."] }), false);
  assert.equal(salesImportReady({ ...r, lines: 0 }), false);
});

test("планирование товаров: сообщения сервера переводятся на узбекский", async () => {
  const { translate } = await import("../i18n/core.ts");
  const { default: uz } = await import("../i18n/uz/goods.ts");
  const cases = [
    ["Строка 14: дата «32.13.2026» не распознана.", "14-qator: sana «32.13.2026» aniqlanmadi."],
    ["Строка 7: товар «Нож 120 мм» не найден в номенклатуре 1С.", "7-qator: «Нож 120 мм» tovari"],
    ["Строка 3: в коробке — число больше нуля; не загружено.", "3-qator: qutida"],
    ["В файле ошибки (3) — продажи не загружены. Исправьте файл и загрузите снова.", "Faylda xatolar (3) — sotuvlar"],
    ["Товары: пора заказать — 4 поз., из них ниже минимума — 2", "shundan minimumdan past — 2"],
    ["Товары: пора заказать — 4 поз.", "Tovarlar: buyurtma qilish vaqti — 4 ta poz."],
    ["Заказ уже закрыт.", "Buyurtma allaqachon yopilgan."],
    ["Страховой запас — от 0 до 24 месяцев.", "Sug'urta zaxirasi"],
  ];
  for (const [ru, part] of cases) assert.ok(translate(uz, ru).includes(part), ru);
});

test("заявка из плана: единица — из единиц заявки, категория — если подходящая одна", () => {
  const units = [{ code: "шт", name: "Штука" }, { code: "кг", name: "Килограмм" }, { code: "м", name: "Метр" }];
  assert.equal(requestUnit("кг", units), "кг");
  assert.equal(requestUnit("Кг.", units), "кг", "регистр и точка не мешают");
  assert.equal(requestUnit("метр", units), "м", "по названию");
  assert.equal(requestUnit("упак", units), "шт", "нет такой — штуки");
  assert.equal(requestUnit("упак", [{ code: "л", name: "Литр" }]), "л", "нет и штук — первая");

  const draft = { title: "Закупка товаров: Альфа", reason: "План", lines: [{ name: "Нож (A-1)", sku: "A-1", unitCode: "кг", quantity: 20, price: 1000 }] };
  const categories = [
    { id: "c1", isActive: true, isProduction: false },
    { id: "c2", isActive: true, isProduction: true },
    { id: "c3", isActive: false, isProduction: false },
  ];
  const one = goodsPrefill(draft, { categories, units }, "2026-12-26");
  assert.equal(one.priority, "Normal");
  assert.equal(one.desiredDate, "2026-12-26");
  assert.deepEqual(one.items, [{ itemId: null, sku: "A-1", name: "Нож (A-1)", categoryId: "c1", unitCode: "кг", available: null, quantity: 20, price: 1000 }]);
  const two = goodsPrefill(draft, { categories: [...categories, { id: "c4", isActive: true }], units }, "2026-12-26");
  assert.equal(two.items[0].categoryId, "", "две подходящие — выбрать у позиции");
});

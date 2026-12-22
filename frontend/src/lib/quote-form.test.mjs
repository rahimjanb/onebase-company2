// «Новое КП» (lib/quote-form.ts): форма редактора — node --test src/lib/quote-form.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  addDays,
  belowPlan,
  calcForm,
  costParts,
  daysBetween,
  formFromDraft,
  formFromQuote,
  formSnapshot,
  groupedText,
  lossLines,
  mergeUnits,
  newLine,
  parseNum,
  placeLine,
  problems,
  quoteBody,
  setLineUnit,
  toggleUnit,
  unitHeads,
  unitTitle,
} from "./quote-form.ts";
import { pdfUnitHeads, quoteDocDefinition, quotePdfInput } from "./quotePdf.ts";

const settings = {
  supplier: { name: "ООО «Поставщик»", accentColor: "#2f4bdb" },
  vatPercent: 12,
  marginPercent: 40,
  dutyPercent: 10,
  roundTo: 1000,
  paymentTerms: "50% предоплата",
  deliveryTime: null,
  deliveryTerms: null,
  validDays: null,
  eurRate: 13900,
  usdRate: null,
  canEdit: false,
  warranty: "12 месяцев",
};
const draft = (over = {}) => ({
  number: "21/12-3",
  date: "2026-12-21",
  validUntil: "2026-12-31",
  client: { id: "c1", name: "Мясокомбинат" },
  buyerName: "ООО «Мясокомбинат»",
  buyerCity: "г. Ташкент",
  equipment: [],
  settings,
  clientCard: {
    id: "c1",
    name: "Мясокомбинат",
    legalName: "ООО «Мясокомбинат»",
    inn: null,
    city: "г. Ташкент",
    status: "Active",
    equipmentCount: 1,
    lastQuote: null,
    equipment: [{ id: "e1", text: "Seydelmann K 204, S/N 1", warrantyUntil: null, label: "K 204 · S/N 1", print: "Куттер K 204" }],
  },
  seesCost: true,
  ...over,
});

/** Контрольный пример ТЗ: A под заказ 2 × 1 850 € с маржой 35 %, B со склада 4 × 1 700 000 с маржой 50 %, C под заказ 1 150 € за 30 000 000 вручную. */
function controlForm() {
  const f = formFromDraft(draft());
  f.overhead = "3 900 000";
  f.overheadCurrency = "UZS";
  f.lines = [
    newLine("Order", f.margin, { name: "Нож куттера", quantity: "2", unitCost: "1850", margin: "35" }),
    newLine("Stock", f.margin, { name: "Решётка", quantity: "4", unitCost: "1 700 000", margin: "50", itemId: "i1" }),
    newLine("Order", f.margin, { name: "Ремкомплект", quantity: "1", unitCost: "1150", price: "30 000 000" }),
  ];
  return f;
}

test("заготовка: номер авто, покупатель и город, оборудование — «тип модель», гарантия и условия из настроек", () => {
  const f = formFromDraft(draft());
  assert.deepEqual([f.number, f.buyerName, f.buyerCity, f.equipmentIds, f.equipmentText], ["", "ООО «Мясокомбинат»", "г. Ташкент", ["e1"], "Куттер K 204"]);
  assert.deepEqual([f.margin, f.vat, f.duty, f.roundTo, f.eur, f.warranty, f.paymentTerms], ["40", "12", "10", "1000", "13900", "12 месяцев", "50% предоплата"]);
  assert.equal(newLine("Order", "40").margin, "40");
});

test("контрольный пример через форму: цены, маржа КП, наценка, итог; цена вручную не меняется с параметрами", () => {
  const f = controlForm();
  const r = calcForm(f, true);
  assert.deepEqual(r.lines.map((l) => l.price), [45807000, 3400000, 30000000]);
  assert.deepEqual([r.subtotal, r.costTotal, r.profit, r.margin, r.markup, r.total], [135214000, 84856500, 50357500, 37.2, 59.3, 151439680]);
  assert.deepEqual(belowPlan(f, r, 40).map((x) => [x.n, x.margin]), [[1, 35], [3, 38.3]]);
  assert.deepEqual(lossLines(r), []);
  // Курс вырос: расчётные цены меняются, цена вручную — нет.
  const up = calcForm({ ...f, eur: "14500" }, true);
  assert.equal(up.lines[2].price, 30000000);
  assert.ok(up.lines[0].price > 45807000);
  // Разбивка себестоимости A: 25 715 000 + пошлина 2 571 500 + логистика 1 487 628,87.
  const parts = costParts(f, f.lines[0], r.lines[0].landedCost);
  assert.deepEqual([parts.purchase, parts.duty, Math.round(parts.logistics)], [25715000, 2571500, 1487629]);
  assert.deepEqual(problems(f, r, true), []);
});

test("тело запроса: маржа строки, цена вручную только у ручной строки, гарантия и примечание; без права — без закупки и маржи", () => {
  const f = controlForm();
  f.remark = "Цены с доставкой";
  const body = quoteBody(f, true);
  assert.deepEqual(body.lines.map((l) => [l.marginPercent, l.priceOverride, l.unitCost]), [[35, null, 1850], [50, null, 1700000], [40, 30000000, 1150]]);
  assert.deepEqual([body.number, body.marginPercent, body.orderOverhead, body.warranty, body.remark], [null, 40, 3900000, "12 месяцев", "Цены с доставкой"]);
  const blind = quoteBody(f, false);
  assert.deepEqual([blind.marginPercent, blind.dutyPercent, blind.roundTo, blind.orderOverhead], [null, null, null, null]);
  assert.ok(blind.lines.every((l) => l.unitCost === null && l.marginPercent === null));
});

test("старое КП открывается без потери: цены прежние, строка с несовпавшей ценой — «вручную», маржа строки — маржа КП", () => {
  const quote = {
    id: "q1", number: "15/12-2", date: "2026-12-15", validUntil: "2026-12-31", status: "Draft", client: { id: "c1", name: "Мясокомбинат" }, equipmentId: null,
    buyerName: "ООО «Мясокомбинат»", buyerCity: null, equipmentText: null, vatPercent: 12, marginPercent: 40, dutyPercent: 10, roundTo: 1000, eurRate: 14000,
    usdRate: null, orderOverhead: 80, overheadCurrency: "EUR", paymentTerms: null, deliveryTime: null, deliveryTerms: null, notes: "внутреннее", subtotal: 12320000,
    vatAmount: 1478400, total: 13798400, costTotal: 7280000, margin: 40.9, supplier: settings.supplier, lines: [
      { id: "l1", lineNo: 1, source: "Order", itemId: null, sku: null, article: "A-1", name: "Деталь A", quantity: 1, unit: "шт.", unitCost: 100, costCurrency: "EUR",
        marginPercent: 40, priceOverride: 3080000, landedCost: 1820000, price: 3080000, amount: 3080000, margin: 40.9, profit: 1260000 },
      { id: "l2", lineNo: 2, source: "Order", itemId: null, sku: null, article: "B-2", name: "Деталь B", quantity: 1, unit: "шт.", unitCost: 300, costCurrency: "EUR",
        marginPercent: 40, priceOverride: 9240000, landedCost: 5460000, price: 9240000, amount: 9240000, margin: 40.9, profit: 3780000 },
    ], changes: [], canEdit: true, seesCost: true, warranty: null, remark: null,
  };
  const f = formFromQuote(quote);
  const r = calcForm(f, true);
  assert.deepEqual([r.lines[0].price, r.lines[1].price, r.subtotal, r.total], [3080000, 9240000, 12320000, 13798400]);
  assert.deepEqual(f.lines.map((l) => [l.margin, l.price, l.id]), [["40", "3080000", "l1"], ["40", "9240000", "l2"]]);
  // Снимок не зависит от ключей строк: та же форма заново — без «несохранённых изменений».
  assert.equal(formSnapshot(formFromQuote(quote)), formSnapshot(f));
});

test("без права «себестоимость»: суммы по ценам сервера, цена не ниже границы, новая позиция под заказ — только с ценой", () => {
  const f = formFromDraft(draft({ seesCost: false }));
  f.lines = [
    newLine("Order", "", { id: "l1", name: "Деталь", margin: "", savedPrice: 3034000, priceFloor: 3034000 }),
    newLine("Order", "", { name: "Новая", margin: "" }),
  ];
  let r = calcForm(f, false);
  assert.deepEqual([r.lines[0].amount, r.lines[1], r.margin, r.profit, r.subtotal], [3034000, null, null, null, 3034000]);
  assert.deepEqual(problems(f, r, false).map((p) => p.text), ["Строка 2: укажите цену."]);
  f.lines[0].price = "3 000 000";
  f.lines[1].price = "500000";
  r = calcForm(f, false);
  assert.deepEqual(problems(f, r, false).map((p) => p.text), ["Строка 1: цена — не ниже 3 034 000 сум."]);
});

test("проверки: без клиента, без позиций, нет курса, нет себестоимости и цены, логистика без позиций под заказ", () => {
  const f = formFromDraft(draft({ client: null }));
  f.client = null;
  f.eur = "";
  assert.deepEqual(problems(f, calcForm(f, true), true).map((p) => p.field), ["client", "lines"]);
  f.client = { id: "c1", name: "x" };
  f.overhead = "100";
  f.lines = [newLine("Order", "40", { name: "A", unitCost: "10" }), newLine("Manual", "40", { name: "Выезд", quantity: "" })];
  const list = problems(f, calcForm(f, true), true);
  assert.deepEqual(list.map((p) => p.field), ["quantity", "cost", "eur"]);
  f.lines = [newLine("Stock", "40", { name: "A", unitCost: "10" })];
  f.eur = "13900";
  assert.match(problems(f, calcForm(f, true), true).at(-1).text, /под заказ/);
  f.lines = [newLine("Stock", "40", { name: "A", unitCost: "100000", margin: "-10" })];
  f.overhead = "";
  const loss = calcForm(f, true);
  assert.deepEqual([problems(f, loss, true), lossLines(loss)], [[], [1]]);
});

test("PDF: только цены клиенту — без себестоимости, маржи, прибыли и «цены вручную»", () => {
  const quote = {
    number: "21/12-3", date: "2026-12-21", validUntil: "2026-12-31", buyerName: "ООО «Мясокомбинат»", buyerCity: "г. Ташкент", equipmentText: "Куттер K 204",
    vatPercent: 12, subtotal: 135214000, vatAmount: 16225680, total: 151439680, paymentTerms: "50% предоплата", deliveryTime: "60 дней", deliveryTerms: null,
    warranty: "12 месяцев", remark: "Цены с доставкой", notes: "СЕКРЕТНАЯ ЗАМЕТКА", costTotal: 84856500, margin: 37.2, profit: 50357500, markup: 59.3,
    supplier: { ...settings.supplier, inn: null, legalAddress: null, bankAccount: null, bankName: null, mfo: null, officeAddress: null, phone: null, email: null,
      website: null, signerName: null, signerTitle: null, logo: null },
    lines: [{ article: "K-1", name: "Нож куттера", quantity: 2, unit: "шт.", price: 45807000, amount: 91614000, unitCost: 1850, landedCost: 29774128.87,
      marginPercent: 35, margin: 35, profit: 32065742, priceOverride: 45807000, priceFloor: 44000000 }],
  };
  const safe = quotePdfInput(quote);
  assert.deepEqual(Object.keys(safe.lines[0]).sort(), ["amount", "article", "equipment", "name", "price", "quantity", "unit"]);
  assert.equal("notes" in safe || "costTotal" in safe || "margin" in safe || "profit" in safe || "markup" in safe, false);
  // Суммы в PDF — с неразрывными пробелами: сравнение — по обычным.
  const doc = JSON.stringify(quoteDocDefinition(safe)).replace(/\\u00a0|\u00a0|\u202f/gi, " ");
  for (const secret of ["84 856 500", "29 774", "50 357 500", "СЕКРЕТНАЯ", "вручную", "аржа", "ебестоимост", "рибыль", "аценк"]) assert.ok(!doc.includes(secret), secret);
  for (const shown of ["Гарантия", "12 месяцев", "Примечание", "Цены с доставкой", "45 807 000"]) assert.ok(doc.includes(shown), shown);
});

// ---------- Несколько единиц оборудования клиента в КП ----------

const units = [
  { id: "e1", text: "Seydelmann K 204, S/N 1", warrantyUntil: null, label: "K 204 · S/N 1", print: "Куттер K 204", serial: "1" },
  { id: "e2", text: "Tipper Tie TT 1512, S/N 857", warrantyUntil: null, label: "TT 1512 · S/N 857", print: "Клипсатор TT 1512", serial: "857" },
];
const twoUnits = () => draft({ clientCard: { ...draft().clientCard, equipmentCount: 2, equipment: units } });

test("заготовка из карточки единицы: выбрана эта единица; иначе — первая у клиента", () => {
  assert.deepEqual([formFromDraft(twoUnits(), "e2").equipmentIds, formFromDraft(twoUnits(), "e2").equipmentText], [["e2"], "Клипсатор TT 1512"]);
  assert.deepEqual(formFromDraft(twoUnits(), "чужая").equipmentIds, ["e1"]);
  assert.deepEqual(formFromDraft(draft({ clientCard: null })).equipmentIds, []);
});

test("выбор единиц: «Оборудование в КП» собирается из выбранных, пока его не правили; снятая единица снимается с позиций", () => {
  const f = formFromDraft(twoUnits());
  Object.assign(f, toggleUnit(f, "e2", units));
  assert.deepEqual([f.equipmentIds, f.equipmentText], [["e1", "e2"], "Куттер K 204; Клипсатор TT 1512"]);
  f.lines = [newLine("Order", "40", { name: "Нож", equipmentId: "e1" }), newLine("Order", "40", { name: "Клипса", equipmentId: "e2" })];
  Object.assign(f, toggleUnit(f, "e1", units));
  assert.deepEqual([f.equipmentIds, f.equipmentText, f.lines.map((l) => l.equipmentId)], [["e2"], "Клипсатор TT 1512", [null, "e2"]]);
  f.equipmentText = "Линия колбасного цеха";
  Object.assign(f, toggleUnit(f, "e1", units));
  assert.deepEqual([f.equipmentIds, f.equipmentText], [["e2", "e1"], "Линия колбасного цеха"]);
  // Единица КП, которой нет в карточке клиента (перенесли), остаётся в списке для выбора.
  assert.deepEqual(mergeUnits([units[0]], [units[1], units[0]]).map((e) => e.id), ["e1", "e2"]);
  assert.deepEqual([unitTitle(units[1]), unitTitle({ id: "x", text: "K 204, S/N 5" })], ["Клипсатор TT 1512, S/N 857", "K 204, S/N 5"]);
});

test("позиции по единицам: новая — в конец группы своей единицы, без привязки — в конец; заголовки групп; привязка — в тело и в «изменено»", () => {
  const f = formFromDraft(twoUnits());
  f.equipmentIds = ["e1", "e2"];
  const add = (name, unit) => (f.lines = placeLine(f.lines, newLine("Order", "40", { name, unitCost: "10", equipmentId: unit }), f.equipmentIds));
  add("Работа", null);
  add("Клипса", "e2");
  add("Нож", "e1");
  add("Решётка", "e1");
  add("Петля", "e2");
  assert.deepEqual(f.lines.map((l) => l.name), ["Нож", "Решётка", "Клипса", "Петля", "Работа"]);
  assert.deepEqual(unitHeads(f.lines), [true, false, true, false, true]);
  assert.deepEqual(unitHeads([{ equipmentId: null }, { equipmentId: null }]), [false, false]);
  const saved = formSnapshot(f);
  f.lines = setLineUnit(f, f.lines[1].key, "e2");
  assert.deepEqual(f.lines.map((l) => [l.name, l.equipmentId]), [["Нож", "e1"], ["Клипса", "e2"], ["Петля", "e2"], ["Решётка", "e2"], ["Работа", null]]);
  assert.notEqual(formSnapshot(f), saved);
  const body = quoteBody(f, true);
  assert.deepEqual([body.equipmentId, body.equipmentIds, body.lines.map((l) => l.equipmentId)], ["e1", ["e1", "e2"], ["e1", "e2", "e2", "e2", null]]);
});

test("КП с сервера: единицы и привязка строк; прежнее КП без списка единиц — одна единица", () => {
  const base = {
    id: "q2", number: "21/12-4", date: "2026-12-21", validUntil: "2026-12-31", status: "Draft", client: { id: "c1", name: "Мясокомбинат" }, equipmentId: "e2",
    buyerName: "ООО «Мясокомбинат»", buyerCity: null, equipmentText: "Клипсатор", vatPercent: 12, marginPercent: 40, dutyPercent: 10, roundTo: 1000, eurRate: 14000,
    usdRate: null, orderOverhead: 0, overheadCurrency: "EUR", paymentTerms: null, deliveryTime: null, deliveryTerms: null, notes: null, subtotal: 0, vatAmount: 0,
    total: 0, costTotal: 0, margin: null, supplier: settings.supplier, changes: [], canEdit: true, seesCost: true,
    lines: [{ id: "l1", lineNo: 1, source: "Manual", itemId: null, sku: null, article: null, name: "Выезд", quantity: 1, unit: "усл.", unitCost: null,
      costCurrency: "UZS", marginPercent: 40, priceOverride: 500000, landedCost: null, price: 500000, amount: 500000, margin: null, equipmentId: "e1" }],
  };
  const f = formFromQuote({ ...base, units: [units[1], units[0]] });
  assert.deepEqual([f.equipmentIds, f.lines[0].equipmentId], [["e2", "e1"], "e1"]);
  assert.deepEqual(formFromQuote({ ...base, lines: [{ ...base.lines[0], equipmentId: undefined }] }).equipmentIds, ["e2"]);
  assert.equal(formFromQuote({ ...base, lines: [{ ...base.lines[0], equipmentId: undefined }] }).lines[0].equipmentId, null);
});

test("PDF: позиции для разных единиц — под строкой «Для оборудования: …»; одна группа — без заголовков", () => {
  const line = (name, equipmentId) => ({ article: null, name, quantity: 1, unit: "шт.", price: 1000, amount: 1000, equipmentId, unitCost: 5, margin: 40 });
  const quote = {
    number: "21/12-4", date: "2026-12-21", validUntil: "2026-12-31", buyerName: "ООО «Мясокомбинат»", buyerCity: null, equipmentText: "Куттер; клипсатор",
    vatPercent: 12, subtotal: 3000, vatAmount: 360, total: 3360, paymentTerms: null, deliveryTime: null, deliveryTerms: null, warranty: null, remark: null,
    supplier: { ...settings.supplier, inn: null, legalAddress: null, bankAccount: null, bankName: null, mfo: null, officeAddress: null, phone: null, email: null,
      website: null, signerName: null, signerTitle: null, logo: null },
    units,
    lines: [line("Нож", "e1"), line("Клипса", "e2"), line("Выезд", null)],
  };
  const safe = quotePdfInput(quote);
  assert.deepEqual(safe.lines.map((l) => l.equipment), ["Куттер K 204, S/N 1", "Клипсатор TT 1512, S/N 857", null]);
  assert.deepEqual(pdfUnitHeads(safe.lines), ["Для оборудования: Куттер K 204, S/N 1", "Для оборудования: Клипсатор TT 1512, S/N 857", "Прочие позиции"]);
  const doc = JSON.stringify(quoteDocDefinition(safe));
  for (const shown of ["Для оборудования: Куттер K 204, S/N 1", "Для оборудования: Клипсатор TT 1512, S/N 857", "Прочие позиции"]) assert.ok(doc.includes(shown), shown);
  // Номера позиций — подряд, без учёта строк-заголовков.
  const body = quoteDocDefinition(safe).content.find((n) => n.table?.headerRows === 1).table.body;
  assert.deepEqual(body.filter((r) => !r[0].colSpan).slice(1).map((r) => r[0].text), ["1", "2", "3"]);
  const one = quotePdfInput({ ...quote, lines: [line("Нож", "e1"), line("Решётка", "e1")] });
  assert.deepEqual(pdfUnitHeads(one.lines), [null, null]);
  assert.ok(!JSON.stringify(quoteDocDefinition(one)).includes("Для оборудования"));
});

test("числа и даты полей", () => {
  assert.deepEqual([parseNum("1 850,5"), parseNum("−10"), parseNum(""), parseNum("abc")], [1850.5, -10, null, null]);
  assert.deepEqual([groupedText(45807000), groupedText(1850.5), groupedText(-1200)], ["45 807 000", "1 850,5", "−1 200"]);
  assert.deepEqual([addDays("2026-12-21", 10), addDays("2026-12-25", 14), daysBetween("2026-12-21", "2027-01-20")], ["2026-12-31", "2027-01-08", 30]);
});

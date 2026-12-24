// «Из инвойса» (lib/quote-invoice.ts): инвойс поставщика → форма КП — node --test src/lib/quote-invoice.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { calcForm, formFromDraft, newLine, quoteBody } from "./quote-form.ts";
import {
  appendRef,
  applyInvoice,
  articleKeys,
  inQuote,
  invoiceDefaults,
  invoiceRef,
  matchUnit,
  mergeOverhead,
  supplierShort,
  totalMatches,
} from "./quote-invoice.ts";

const units = [
  { id: "rvf", text: "REX RVF 327, S/N 1201 0125", warrantyUntil: null, label: "RVF 327 · S/N 1201 0125", print: "Шприц-наполнитель REX RVF 327", serial: "1201 0125" },
  { id: "tt", text: "Tipper Tie TT 1815, S/N 100.201", warrantyUntil: null, label: "TT 1815 · S/N 100.201", print: "Клипсатор Tipper Tie TT 1815", serial: "100.201" },
];

const form = (over = {}) => {
  const f = formFromDraft({
    number: "23/12-1",
    date: "2026-12-23",
    validUntil: "2026-12-31",
    client: { id: "c1", name: "Мясокомбинат" },
    buyerName: "ООО «Мясокомбинат»",
    buyerCity: "г. Ташкент",
    equipment: [],
    settings: {
      supplier: { name: "ООО «Поставщик»", accentColor: "#2f4bdb" },
      vatPercent: 12,
      marginPercent: 40,
      dutyPercent: 10,
      roundTo: 1000,
      paymentTerms: null,
      deliveryTime: null,
      deliveryTerms: null,
      validDays: null,
      eurRate: 14000,
      usdRate: 12800,
      canEdit: false,
    },
    clientCard: null,
    seesCost: true,
  });
  return { ...f, equipmentIds: [], equipmentText: "", ...over };
};

const line = (pos, over = {}) => ({
  pos,
  group: 0,
  kind: "Item",
  article: `8PK0000${pos},A1`,
  name: "magnetic valve",
  catalogName: "электромагнитный клапан",
  quantity: 2,
  unit: "шт.",
  unitPrice: 221,
  discount: 25,
  unitCost: 165.75,
  total: 331.5,
  note: null,
  mismatch: false,
  ...over,
});

/** Offer REX: две позиции для RVF 327, одна без группы, сертификат и фрахт. */
const rex = () => ({
  format: "rex",
  supplier: "REX-Technologie GmbH & Co. KG",
  number: "AN-1000101",
  date: "2026-11-03",
  currency: "EUR",
  total: 1129.05,
  linesTotal: 1129.05,
  paymentTerms: "100% pre-payment",
  deliveryTerms: "CPT - Carriage paid to",
  groups: [{ index: 0, label: "RVF 327", serial: "12010125" }],
  lines: [
    line(1),
    line(2, { catalogName: null, name: "tube", quantity: 2, unit: "м", unitPrice: 5.4, unitCost: 4.05, total: 8.1 }),
    line(3, { group: null, article: "SK2751", name: "Wartungssatz", catalogName: null, quantity: 1, unitPrice: 223.45, discount: null, unitCost: 223.45, total: 223.45 }),
    line(4, { kind: "Certificate", article: "910020", name: "handling fee for Certificate of Origin", catalogName: null, quantity: 1, unitPrice: 115, discount: null, unitCost: 115, total: 115 }),
    line(5, { kind: "Freight", article: "910200", name: "Freight charges DHL Express", catalogName: null, quantity: 1, unitPrice: 451, discount: null, unitCost: 451, total: 451 }),
  ],
});

test("артикулы и серийные номера сравниваются без знаков: вариант исполнения REX, точки и пробелы", () => {
  assert.deepEqual(articleKeys("8OR00006,A1"), ["8OR00006A1", "8OR00006"]);
  assert.equal(matchUnit({ index: 0, label: "RVF 327", serial: "1201 0125" }, units), "rvf");
  assert.equal(matchUnit({ index: 0, label: "TT 1815 SWIPER", serial: "100201" }, units), "tt");
  assert.equal(matchUnit({ index: 0, label: "FB 100", serial: "202 0125" }, units), null);
  assert.equal(matchUnit({ index: 0, label: "FB 100", serial: null }, units), null);
  const lines = [newLine("Order", "40", { article: "8PK00001" })];
  assert.equal(inQuote(lines, line(1)), true); // «8PK00001,A1» = «8PK00001»
  assert.equal(inQuote(lines, line(2)), false);
});

test("ссылка на инвойс: поставщик без формы собственности, номер и дата; повтор не дописывается", () => {
  assert.equal(supplierShort("REX-Technologie GmbH & Co. KG"), "REX-Technologie");
  assert.equal(supplierShort("TIPPER TIE TECHNOPACK GmbH"), "TIPPER TIE TECHNOPACK");
  assert.equal(invoiceRef(rex()), "REX-Technologie № AN-1000101, 03.11.2026");
  assert.equal(invoiceRef({ supplier: null, number: "10000555", date: null }), "№ 10000555");
  assert.equal(invoiceRef({ supplier: "X", number: null, date: null }), null);
  assert.equal(appendRef("", "A № 1", "1"), "A № 1");
  assert.equal(appendRef("A № 1", "B № 2", "2"), "A № 1; B № 2");
  assert.equal(appendRef("A № 1; B № 2", "B № 2", "2"), "A № 1; B № 2");
});

test("расходы в «Сертификат и логистика»: пусто — в валюте инвойса, та же валюта — сумма, другая — по курсу КП, без курса — нельзя", () => {
  const f = form();
  assert.deepEqual(mergeOverhead(f, 566, "EUR"), { overhead: "566", overheadCurrency: "EUR" });
  assert.deepEqual(mergeOverhead({ ...f, overhead: "100,5", overheadCurrency: "EUR" }, 566, "EUR"), { overhead: "666,5", overheadCurrency: "EUR" });
  assert.deepEqual(mergeOverhead({ ...f, overhead: "3 900 000", overheadCurrency: "UZS" }, 100, "EUR"), { overhead: "5300000", overheadCurrency: "UZS" });
  assert.deepEqual(mergeOverhead({ ...f, overhead: "100", overheadCurrency: "USD" }, 128, "EUR"), { overhead: "240", overheadCurrency: "USD" }); // 128 € × 14 000 ÷ 12 800
  assert.equal(mergeOverhead({ ...f, overhead: "100", overheadCurrency: "USD", usd: "" }, 10, "EUR"), null);
});

test("итог документа сверяется с суммой строк до копейки", () => {
  assert.equal(totalMatches(rex()), true);
  assert.equal(totalMatches({ ...rex(), linesTotal: 1129.03 }), false);
  assert.equal(totalMatches({ ...rex(), total: null }), null);
});

test("выбор по умолчанию: всё, кроме позиций, что уже в КП; группа — к единице с тем же S/N; русские названия, если есть", () => {
  const f = form({ lines: [newLine("Order", "40", { article: "8PK00002" })] });
  const c = invoiceDefaults(f, rex(), units);
  assert.deepEqual([...c.take].sort(), [1, 3, 4, 5]);
  assert.deepEqual(c.units, { 0: "rvf" });
  assert.equal(c.russian, true);
  assert.equal(c.reference, true);
});

test("инвойс → КП: позиции под заказ в евро после скидки, группа единицы, расходы в логистику, ссылка; расчёт и тело запроса", () => {
  const f = form({ supplierInvoice: "TIPPER TIE TECHNOPACK № 10000555, 18.11.2026" });
  const r = applyInvoice(f, rex(), invoiceDefaults(f, rex(), units), units);
  assert.equal(r.ok, true);
  assert.equal(r.added, 3);
  assert.equal(r.overhead, 566);
  const g = r.form;
  assert.deepEqual(g.equipmentIds, ["rvf"]);
  assert.equal(g.equipmentText, "Шприц-наполнитель REX RVF 327");
  assert.deepEqual(
    g.lines.map((l) => [l.source, l.article, l.name, l.quantity, l.unit, l.unitCost, l.costCurrency, l.margin, l.equipmentId]),
    [
      ["Order", "8PK00001,A1", "электромагнитный клапан", "2", "шт.", "165,75", "EUR", "40", "rvf"],
      ["Order", "8PK00002,A1", "tube", "2", "м", "4,05", "EUR", "40", "rvf"],
      ["Order", "SK2751", "Wartungssatz", "1", "шт.", "223,45", "EUR", "40", null],
    ],
  );
  assert.deepEqual([g.overhead, g.overheadCurrency], ["566", "EUR"]);
  assert.equal(g.supplierInvoice, "TIPPER TIE TECHNOPACK № 10000555, 18.11.2026; REX-Technologie № AN-1000101, 03.11.2026");

  // Цена считается как у любой позиции под заказ: доля 566 € — пропорционально закупке, пошлина 10 %, маржа 40 %.
  const calc = calcForm(g, true);
  assert.equal(calc.lines.length, 3);
  assert.ok(calc.lines.every((x) => x.price > 0 && x.landedCost > 0));
  const body = quoteBody(g, true);
  assert.equal(body.supplierInvoice, g.supplierInvoice);
  assert.deepEqual(body.lines.map((l) => [l.unitCost, l.costCurrency, l.equipmentId]), [[165.75, "EUR", "rvf"], [4.05, "EUR", "rvf"], [223.45, "EUR", null]]);
});

test("инвойс → КП: в пустой спецификации единица, выбранная сама при выборе клиента, уступает единице инвойса; при позициях — не трогается", () => {
  const empty = form({ equipmentIds: ["tt"], equipmentText: "Клипсатор Tipper Tie TT 1815" });
  const r = applyInvoice(empty, rex(), invoiceDefaults(empty, rex(), units), units);
  assert.deepEqual([r.form.equipmentIds, r.form.equipmentText], [["rvf"], "Шприц-наполнитель REX RVF 327"]);

  const typed = form({ equipmentIds: ["tt"], equipmentText: "Линия колбасного цеха" });
  assert.deepEqual(applyInvoice(typed, rex(), invoiceDefaults(typed, rex(), units), units).form.equipmentText, "Линия колбасного цеха");

  const filled = form({ equipmentIds: ["tt"], equipmentText: "Клипсатор Tipper Tie TT 1815", lines: [newLine("Service", "40", { name: "Выезд инженера", equipmentId: "tt" })] });
  const s = applyInvoice(filled, rex(), invoiceDefaults(filled, rex(), units), units);
  assert.deepEqual(s.form.equipmentIds, ["tt", "rvf"]);
  assert.equal(s.form.lines.find((l) => l.name === "Выезд инженера").equipmentId, "tt");

  // Ни одна группа инвойса не нашла единицу — выбор остаётся как был.
  const none = applyInvoice(empty, rex(), { ...invoiceDefaults(empty, rex(), units), units: { 0: null } }, units);
  assert.deepEqual(none.form.equipmentIds, ["tt"]);
});

test("инвойс → КП: английские названия по выбору, без расходов и ссылки; позиции без отметки не добавляются", () => {
  const f = form();
  const r = applyInvoice(f, rex(), { take: new Set([1]), units: { 0: null }, russian: false, reference: false }, units);
  assert.equal(r.ok, true);
  assert.deepEqual(r.form.lines.map((l) => [l.name, l.equipmentId]), [["magnetic valve", null]]);
  assert.deepEqual([r.form.overhead, r.form.supplierInvoice, r.form.equipmentIds.length], ["", "", 0]);
});

test("инвойс → КП: валюта не EUR/USD/сум, пустой выбор и расходы без курса — понятная ошибка, форма не меняется", () => {
  const f = form();
  assert.deepEqual(applyInvoice(f, { ...rex(), currency: "CHF" }, invoiceDefaults(f, rex(), units), units), {
    ok: false,
    error: "Валюта инвойса {c} не поддерживается в КП: только EUR, USD и сум.",
    params: { c: "CHF" },
  });
  assert.equal(applyInvoice(f, rex(), { take: new Set(), units: {}, russian: true, reference: true }, units).ok, false);
  const usd = form({ overhead: "50", overheadCurrency: "USD", usd: "" });
  const r = applyInvoice(usd, rex(), invoiceDefaults(usd, rex(), units), units);
  assert.equal(r.ok, false);
  assert.deepEqual(r.params, { c: "EUR" });
});

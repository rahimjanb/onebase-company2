// КП (lib/quotes.ts): расчёт цены как на сервере, сумма прописью, форматы — node --test src/lib/quotes.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { calcQuote, longDate, plural, qtyText, shortDate, sumInWords, sumText } from "./quotes.ts";

const params = (over = {}) => ({ marginPercent: 40, dutyPercent: 10, roundTo: 1000, vatPercent: 12, eurRate: 14000, usdRate: 12800, orderOverhead: 0, overheadCurrency: "EUR", ...over });
const line = (over = {}) => ({ source: "Stock", quantity: 1, unitCost: null, costCurrency: "UZS", marginPercent: null, priceOverride: null, ...over });

test("под заказ: доля сертификата и логистики по закупке, пошлина, маржа в цене — пример владельца", () => {
  const r = calcQuote(params({ orderOverhead: 80 }), [line({ source: "Order", unitCost: 100, costCurrency: "EUR" }), line({ source: "Order", unitCost: 300, costCurrency: "EUR" })]);
  assert.deepEqual(r.lines.map((l) => [l.landedCost, l.price]), [[1848000, 3080000], [5544000, 9240000]]);
  assert.deepEqual([r.subtotal, r.vatAmount, r.total, r.margin], [12320000, 1478400, 13798400, 40]);
  assert.equal(r.error, null);
});

test("в наличии: без пошлины, цена вверх до тысячи; ровное деление не уходит на шаг вверх", () => {
  const r = calcQuote(params(), [line({ unitCost: 38953800 }), line({ unitCost: 100000, quantity: 3 })]);
  assert.equal(r.lines[0].price, 64923000);
  assert.deepEqual([r.lines[1].price, r.lines[1].amount, r.lines[1].margin], [167000, 501000, 40.1]);
});

test("маржа строки и цена вручную; работа без закупки", () => {
  const r = calcQuote(params({ marginPercent: 30 }), [
    line({ unitCost: 70000 }),
    line({ unitCost: 70000, marginPercent: 50 }),
    line({ unitCost: 70000, priceOverride: 400000 }),
    line({ source: "Manual", quantity: 8, priceOverride: 700000 }),
  ]);
  assert.deepEqual(r.lines.map((l) => l.price), [100000, 140000, 400000, 700000]);
  assert.equal(r.lines[2].margin, 82.5);
  assert.equal(r.lines[3].margin, null);
  assert.equal(r.costTotal, 210000);
});

test("итоги образца: НДС 12 % сверху", () => {
  const r = calcQuote(params(), [64923000, 400000, 357000, 18040000].map((p) => line({ priceOverride: p })));
  assert.deepEqual([r.subtotal, r.vatAmount, r.total], [83720000, 10046400, 93766400]);
});

test("ошибки: нет курса, нет закупки и цены, логистика без позиций под заказ", () => {
  const r = calcQuote(params({ eurRate: null }), [line({ source: "Order", unitCost: 10, costCurrency: "EUR" }), line()]);
  assert.match(r.errors[0], /курс EUR/);
  assert.match(r.errors[1], /закупку или цену/);
  assert.match(calcQuote(params({ orderOverhead: 80 }), [line({ unitCost: 10 })]).error, /под заказ/);
});

test("сумма прописью, как в образце", () => {
  assert.equal(sumInWords(93766400), "Девяносто три миллиона семьсот шестьдесят шесть тысяч четыреста сумов");
  assert.equal(sumInWords(1), "Один сум");
  assert.equal(sumInWords(2000), "Две тысячи сумов");
  assert.equal(sumInWords(21001), "Двадцать одна тысяча один сум");
  assert.equal(sumInWords(1_000_000_004), "Один миллиард четыре сума");
  assert.equal(sumInWords(11_000_112), "Одиннадцать миллионов сто двенадцать сумов");
  assert.equal(sumInWords(0), "Ноль сумов");
  assert.equal(plural(14, "сум", "сума", "сумов"), "сумов");
});

test("форматы: суммы с неразрывными пробелами, даты, количество", () => {
  assert.equal(sumText(93766400), "93 766 400");
  assert.equal(sumText(400000), "400 000");
  assert.equal(sumText(1500.5), "1 500,50");
  assert.equal(longDate("2026-12-15"), "15 декабря 2026 г.");
  assert.equal(shortDate("2026-12-31"), "31.12.2026");
  assert.equal(qtyText(2.5), "2,5");
});

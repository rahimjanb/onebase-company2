// КП (lib/quotes.ts): расчёт цены как на сервере, сумма прописью, форматы — node --test src/lib/quotes.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { calcQuote, longDate, marginTone, pctText, planGap, plural, priceAt, qtyText, shortDate, shortMoney, sumInWords, sumText } from "./quotes.ts";

const params = (over = {}) => ({ marginPercent: 40, dutyPercent: 10, roundTo: 1000, vatPercent: 12, eurRate: 14000, usdRate: 12800, orderOverhead: 0, overheadCurrency: "EUR", ...over });
const line = (over = {}) => ({ source: "Stock", quantity: 1, unitCost: null, costCurrency: "UZS", marginPercent: null, priceOverride: null, ...over });

test("под заказ: пошлина от закупки, доля сертификата и логистики по закупке, маржа в цене", () => {
  const r = calcQuote(params({ orderOverhead: 80 }), [line({ source: "Order", unitCost: 100, costCurrency: "EUR" }), line({ source: "Order", unitCost: 300, costCurrency: "EUR" })]);
  // 100 + 10 + 20 = 130 €, 300 + 30 + 60 = 390 €
  assert.deepEqual(r.lines.map((l) => [l.landedCost, l.price]), [[1820000, 3034000], [5460000, 9100000]]);
  assert.deepEqual([r.subtotal, r.vatAmount, r.total, r.margin], [12134000, 1456080, 13590080, 40]);
  assert.equal(r.error, null);
});

test("контрольный пример ТЗ «Новое КП»: маржа по позициям, цена вручную, итоговая маржа", () => {
  const p = { marginPercent: 40, dutyPercent: 10, roundTo: 1000, vatPercent: 12, eurRate: 13900, usdRate: null, orderOverhead: 3900000, overheadCurrency: "UZS" };
  const r = calcQuote(p, [
    line({ source: "Order", quantity: 2, unitCost: 1850, costCurrency: "EUR", marginPercent: 35 }),
    line({ source: "Stock", quantity: 4, unitCost: 1700000, marginPercent: 50 }),
    line({ source: "Order", quantity: 1, unitCost: 1150, costCurrency: "EUR", marginPercent: 40, priceOverride: 30000000 }),
  ]);
  const [a, b, c] = r.lines;
  assert.deepEqual([Math.round(a.landedCost), a.price, a.amount, Math.round(a.profit)], [29774129, 45807000, 91614000, 32065742]);
  assert.deepEqual([b.price, b.amount, b.profit], [3400000, 13600000, 6800000]);
  assert.deepEqual([Math.round(c.landedCost), c.price, c.margin, Math.round(c.profit)], [18508242, 30000000, 38.3, 11491758]);
  assert.deepEqual([r.subtotal, r.costTotal, r.profit, r.margin, r.markup], [135214000, 84856500, 50357500, 37.2, 59.3]);
  assert.deepEqual([r.vatAmount, r.total], [16225680, 151439680]);
  assert.deepEqual(planGap(r, 40), { pp: -2.8, sum: 3728100 });
  assert.deepEqual([marginTone(35, 40), marginTone(50, 40), marginTone(40, 40), marginTone(-5, 40)], ["warn", "ok", "ok", "bad"]);
});

test("маржа ниже нуля — в убыток; цена вручную ниже себестоимости; маржа вне −100…95 — ошибка", () => {
  const r = calcQuote(params({ roundTo: 0 }), [line({ unitCost: 100000, marginPercent: -25 }), line({ unitCost: 100000, quantity: 2, priceOverride: 80000 }), line({ unitCost: 10, marginPercent: 96 })]);
  assert.deepEqual([r.lines[0].price, r.lines[0].margin, r.lines[0].profit], [80000, -25, -20000]);
  assert.deepEqual([r.lines[1].margin, r.lines[1].profit], [-25, -40000]);
  assert.match(r.errors[2], /от -100 до 95/);
  assert.deepEqual([r.profit, r.margin, r.markup], [-60000, -25, -20]);
  assert.equal(priceAt(70000, 30, 1000), 100000);
  assert.equal(priceAt(100000, 40, 0), 166667);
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
  assert.match(r.errors[1], /себестоимость или цену/);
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
  assert.deepEqual([shortMoney(32065742), shortMoney(6800000), shortMoney(850000), shortMoney(-1250000000)], ["32,1 млн", "6,8 млн", "850 тыс.", "−1,3 млрд"]);
  assert.deepEqual([pctText(37.2), pctText(-2.83), pctText(40)], ["37,2", "−2,8", "40"]);
});

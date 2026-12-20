// «Обзор CRM» (lib/crm-overview.ts): доли долга, полосы этапов и статусов, инициалы, короткие суммы, выручка по месяцам, шкала:
// node --test src/lib/crm-overview.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { amountIn, compactAmount, currenciesOf, debtSplit, initials, niceScale, revenueSeries, shareLabel, stageBars, statusShares, yearsOf } from "./crm-overview.ts";

test("долг: в срок = долг − просрочено, доля просрочки — целым процентом", () => {
  assert.deepEqual(debtSplit(2_399_122_800, 1_875_010_400), { overdue: 1_875_010_400, onTime: 524_112_400, overduePct: 78, barPct: (1_875_010_400 / 2_399_122_800) * 100 });
  assert.deepEqual(debtSplit(0, 0), { overdue: 0, onTime: 0, overduePct: 0, barPct: 0 });
  // Просрочено больше долга (аванс по другому направлению) — полоса не шире 100 %.
  assert.equal(debtSplit(100, 150).barPct, 100);
});

test("валюты — EUR, USD, UZS, затем прочие; сумма в валюте", () => {
  assert.deepEqual(currenciesOf([[{ currency: "UZS", amount: 1 }], [{ currency: "EUR", amount: 2 }, { currency: "RUB", amount: 3 }]]), ["EUR", "UZS", "RUB"]);
  assert.equal(amountIn([{ currency: "EUR", amount: 2 }, { currency: "UZS", amount: 5 }], "UZS"), 5);
  assert.equal(amountIn([], "EUR"), 0);
});

test("полосы этапов — от самого большого этапа, малый этап виден, пустой — ноль", () => {
  assert.deepEqual(stageBars([{ deals: 45 }, { deals: 10 }, { deals: 3 }, { deals: 0 }]).map((v) => Math.round(v)), [100, 22, 7, 0]);
  assert.deepEqual(stageBars([{ deals: 100 }, { deals: 1 }]), [100, 3]);
  assert.deepEqual(stageBars([{ deals: 0 }, { deals: 0 }]), [0, 0]);
});

test("статусы клиентов: доли как в макете, меньше процента — «<1%»", () => {
  const rows = statusShares([{ name: "Lead", count: 610 }, { name: "Active", count: 76 }, { name: "Sleeping", count: 7 }, { name: "Lost", count: 15 }], 708);
  assert.deepEqual(rows.map((r) => r.label), ["86%", "11%", "1%", "2%"]);
  assert.equal(shareLabel(1, 708), "<1%");
  assert.equal(shareLabel(0, 708), "0%");
  assert.equal(shareLabel(5, 0), "0%");
});

test("инициалы — первые буквы двух первых слов", () => {
  assert.equal(initials("Promeat Group"), "PG");
  assert.equal(initials("Ixlos"), "I");
  assert.equal(initials("Sanoat birja MCHJ"), "SB");
  assert.equal(initials("«Мясной двор»"), "МД");
  assert.equal(initials("Al-safi"), "AS");
  assert.equal(initials("   "), "?");
});

test("короткие суммы для телефона: млрд и млн с запятой, меньше 10 млн — полностью", () => {
  const sp = "\u00a0";
  assert.equal(compactAmount(1_700_000_000), `1,7${sp}млрд`);
  assert.equal(compactAmount(2_000_000_000), `2${sp}млрд`);
  assert.equal(compactAmount(85_000_000), `85${sp}млн`);
  assert.equal(compactAmount(12_500_000), `12,5${sp}млн`);
  assert.equal(compactAmount(1_744_874), `1${sp}744${sp}874`);
  assert.equal(compactAmount(0), "0");
  assert.equal(compactAmount(1_700_000_000, { bn: "mlrd", mn: "mln" }), `1,7${sp}mlrd`);
});

test("выручка — двенадцать месяцев года в одной валюте, пустые месяцы — ноль", () => {
  const series = revenueSeries(
    [
      { month: "2026-03-01", deals: 2, amount: [{ currency: "EUR", amount: 200_000 }, { currency: "UZS", amount: 5 }] },
      { month: "2026-11-01", deals: 1, amount: [{ currency: "UZS", amount: 9 }] },
      { month: "2025-03-01", deals: 7, amount: [{ currency: "EUR", amount: 1 }] },
    ],
    2026,
    "EUR",
  );
  assert.equal(series.length, 12);
  assert.deepEqual(series[2], { month: 3, amount: 200_000, deals: 2 });
  assert.deepEqual(series[10], { month: 11, amount: 0, deals: 1 });
  assert.equal(series.reduce((s, m) => s + m.amount, 0), 200_000);
});

test("шкала выручки — круглый верх не меньше максимума и четыре деления", () => {
  assert.deepEqual(niceScale(1_744_874), { top: 2_000_000, ticks: [0, 500_000, 1_000_000, 1_500_000, 2_000_000] });
  assert.equal(niceScale(200_000).top, 200_000);
  assert.equal(niceScale(230_000).top, 250_000);
  assert.equal(niceScale(0).top, 1);
});

test("годы переключателя — из ответа, без них — выбранный", () => {
  assert.deepEqual(yearsOf({ year: 2026, years: [2024, 2025, 2026] }), [2024, 2025, 2026]);
  assert.deepEqual(yearsOf({ year: 2026 }), [2026]);
  assert.deepEqual(yearsOf({ year: 2026, years: [] }), [2026]);
});

// «Финансы: план» в интерфейсе (lib/financePlan.ts): неделя календаря, выполнение бюджета, ссылки строк календаря, доступ к вкладкам:
// node --test src/lib/financePlan.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { canOpen } from "./navigation.ts";
import { budgetGood, budgetProgress, calendarItemHref, weekLabel } from "./financePlan.ts";

test("подпись недели: внутри месяца и на стыке месяцев", () => {
  assert.equal(weekLabel("2026-12-07"), "7–13 дек");
  assert.equal(weekLabel("2026-12-28"), "28 дек – 3 янв");
  // По-узбекски месяцы — formatDate (Intl браузера их не знает).
  assert.equal(weekLabel("2026-12-07", "uz-Latn-UZ"), "7–13 dek");
});

test("выполнение бюджета: процент от плана; без плана — нет", () => {
  assert.equal(budgetProgress(1_000_000, 875_000), 87.5);
  assert.equal(budgetProgress(0, 10), null);
});

test("отклонение: доходы — больше лучше, расходы — меньше лучше", () => {
  assert.equal(budgetGood("income", 100, 120), true);
  assert.equal(budgetGood("total", 100, 90), false);
  assert.equal(budgetGood("expense", 100, 90), true);
  assert.equal(budgetGood("expense", 100, 130), false);
  assert.equal(budgetGood("expense", 0, 0), null);
});

test("строка календаря ведёт к сделке, клиенту, кредиту или списку плановых платежей", () => {
  assert.equal(calendarItemHref({ source: "deal", refId: "d1" }), "/crm/deals/d1");
  assert.equal(calendarItemHref({ source: "sale", refId: "c1" }), "/crm/clients/c1");
  assert.equal(calendarItemHref({ source: "loan", refId: "l1" }), "/finance/loans/l1");
  assert.equal(calendarItemHref({ source: "planned", refId: "p1" }), "/finance/calendar/payments");
  assert.equal(calendarItemHref({ source: "deal", refId: null }), null);
});

test("раздел «Финансы» (и вкладки плана в нём) открывается с правом finance.read", () => {
  assert.equal(canOpen("/finance", ["finance.read"]), true);
  assert.equal(canOpen("/finance", ["finance.plan"]), false);
  assert.equal(canOpen("/finance", ["crm.use"]), false);
});

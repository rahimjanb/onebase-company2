// «Товары» в интерфейсе (lib/goods.ts): запас в месяцах, дни до заказа, разница пересчёта: node --test src/lib/goods.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { coverLabel, daysUntil, diffLabel, goodsItemHref } from "./goods.ts";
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

// «Склад» в интерфейсе (lib/warehouse.ts): параметры адреса, состояние строки, подписи моделей, кто видит раздел: node --test src/lib/warehouse.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { modelsOf, modelsText, rowKey, rowMeta, rowState, warehouseQuery, warehouseTabs } from "./warehouse.ts";
import { canOpen } from "./navigation.ts";

const row = (over = {}) => ({
  itemId: "i1",
  partId: null,
  article: "8OR00006",
  name: "Кольцо",
  catalogName: null,
  original: null,
  maker: "REX",
  partType: null,
  category: "Запасные части",
  unit: "шт",
  onHand: 5,
  reserved: 1,
  available: 4,
  minQty: null,
  unitCost: null,
  models: 0,
  modelNames: [],
  ...over,
});

test("query keeps known filters and the page, drops empty and unknown ones", () => {
  const params = new URLSearchParams("q=+кольцо+&status=low&maker=m1&page=2&item=x&model=&sort=name");
  assert.deepEqual(warehouseQuery((k) => params.get(k)), { q: "кольцо", status: "low", maker: "m1", page: "2" });
  assert.deepEqual(warehouseQuery(() => null), {});
});

test("row state: catalog only, out of stock, below minimum, in stock", () => {
  assert.equal(rowState(row({ itemId: null, partId: "p1", onHand: null, available: null })), "catalog");
  assert.equal(rowState(row({ onHand: 0, available: 0, minQty: 3 })), "out");
  assert.equal(rowState(row({ onHand: -1, available: -1 })), "out");
  assert.equal(rowState(row({ minQty: 5 })), "low");
  assert.equal(rowState(row({ minQty: 4 })), "in");
  assert.equal(rowState(row()), "in");
});

test("row key separates stock items from catalog parts; meta line skips empty parts", () => {
  assert.equal(rowKey(row()), "i:i1");
  assert.equal(rowKey(row({ itemId: null, partId: "p1" })), "p:p1");
  assert.equal(rowMeta(row()), "8OR00006 · REX · Запасные части");
  assert.equal(rowMeta(row({ maker: null, category: null })), "8OR00006");
});

test("models text: first names and how many more; none — null", () => {
  assert.equal(modelsText(row()), null);
  assert.deepEqual(modelsText(row({ models: 2, modelNames: ["RVF 300", "RVF 327"] })), { text: "RVF 300, RVF 327", more: 0 });
  assert.deepEqual(modelsText(row({ models: 7, modelNames: ["FB 100", "RVF 300", "RVF 327"] })), { text: "FB 100, RVF 300, RVF 327", more: 4 });
});

test("tabs count from totals; model filter follows the chosen maker", () => {
  const totals = { all: 14, inStock: 2, low: 1, out: 1, catalogOnly: 11, value: null };
  assert.deepEqual(warehouseTabs.map((t) => [t.status, t.count(totals)]), [[null, 14], ["stock", 2], ["low", 1], ["out", 1], ["catalog", 11]]);
  const options = { categories: [], makers: [], models: [{ id: "a", name: "REX · RVF 327", makerId: "rex" }, { id: "b", name: "ULMA · TFS", makerId: "ulma" }] };
  assert.deepEqual(modelsOf(options, "rex").map((m) => m.id), ["a"]);
  assert.deepEqual(modelsOf(options, null).map((m) => m.id), ["a", "b"]);
});

test("section is open to sales, service, goods and the supply warehouse — not to finance only", () => {
  for (const p of ["crm.use", "service.use", "goods.read", "procurement.warehouse", "procurement.read", "procurement.manage", "quality.check"]) {
    assert.equal(canOpen("/warehouse", [p]), true, p);
  }
  assert.equal(canOpen("/warehouse", ["finance.read", "issues.use"]), false);
  assert.equal(canOpen("/warehouse", ["crm.use", "module.off:/warehouse"]), false);
});

// Перенос из Google-таблиц (lib/sheetsImport.ts): node --test src/lib/sheetsImport.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { canApply, changeCount, issuePlace, num, totalsTiles } from "./sheetsImport.ts";

const totals = { clients: 700, sales: 409, repairs: 23, products: 137, errors: 0, duplicates: 21, unmatched: 19 };
const section = (over) => ({ code: "clients", title: "Клиенты", sheet: "Клиенты", rows: 0, new: 0, changed: 0, same: 0, matched: 0, skipped: 0, ...over });
const result = (over) => ({
  runId: null, applied: false, kind: "Crm", fileName: "crm.xlsx", fileHash: "ab", at: "2026-12-17T00:00:00Z", actor: null, totals,
  sections: [section({ rows: 3, new: 3 })], errors: [], duplicates: [], unmatched: [], missing: [], warnings: [], notes: [], stock: [], ...over,
});

test("плитки таблицы CRM — все счётчики из ТЗ, ошибок нет — без красного", () => {
  const tiles = totalsTiles(totals, "Crm");
  assert.deepEqual(tiles.map((t) => t.key), ["clients", "sales", "repairs", "products", "errors", "duplicates", "unmatched"]);
  assert.equal(tiles.find((t) => t.key === "errors").tone, "plain");
  assert.equal(tiles.find((t) => t.key === "duplicates").tone, "warn");
  assert.equal(tiles.find((t) => t.key === "sales").value, 409);
});

test("плитки каталога — детали и ошибки", () => {
  assert.deepEqual(totalsTiles({ ...totals, errors: 2 }, "Parts").map((t) => [t.key, t.tone]), [["products", "plain"], ["errors", "bad"]]);
});

test("место строки: лист и номер, лист целиком, без листа", () => {
  assert.equal(issuePlace({ sheet: "Клиенты", row: 18, text: "" }), "Клиенты, стр. 18");
  assert.equal(issuePlace({ sheet: "СТОК", row: 0, text: "" }), "СТОК");
  assert.equal(issuePlace({ sheet: "", row: 0, text: "" }), "");
});

test("записать можно только предпросмотр с данными", () => {
  assert.equal(canApply(result()), true);
  assert.equal(canApply(result({ applied: true, runId: "1" })), false);
  assert.equal(canApply(result({ sections: [] })), false);
});

test("итог изменений по разделам", () => {
  assert.deepEqual(changeCount(result({ sections: [section({ new: 2, same: 5 }), section({ changed: 1, matched: 3, skipped: 4 })] })),
    { created: 2, changed: 1, matched: 3, same: 5, skipped: 4 });
});

test("числа с пробелами-разделителями", () => {
  assert.equal(num(1243200).replace(/\s/g, " "), "1 243 200");
  assert.equal(num(0.5), "0,5");
});

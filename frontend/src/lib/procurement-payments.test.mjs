// Платежи заявок по типам (lib/procurement-payments.ts): node --test src/lib/procurement-payments.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { basesFor, canUnmark, confirmationLabel, financeQuery, partText, partsPercent, partsProblem, partyRows, shownParties } from "./procurement-payments.ts";

const money = (n) => String(n).replace(/\B(?=(\d{3})+(?!\d))/g, " ");
const row = (over = {}) => ({
  id: "p1", party: "supplier", orderNumber: null, date: "2026-12-20", amount: 100, currency: "UZS", amountUzs: 100, paidOn: null, matched: 0,
  status: "due", confirmation: null, counterparty: null, document: null, note: null, scheduled: true, ...over,
});

test("основания: отгрузка поставщиком — только поставщику, отгрузка клиенту — только клиенту", () => {
  assert.ok(basesFor("supplier").some((b) => b.value === "SupplierShipment"));
  assert.ok(!basesFor("supplier").some((b) => b.value === "ClientShipment"));
  assert.ok(basesFor("client").some((b) => b.value === "ClientShipment"));
  assert.ok(!basesFor("client").some((b) => b.value === "SupplierShipment"));
});

test("часть условий строкой: процент или сумма, событие и сдвиг", () => {
  assert.equal(partText({ percent: 30, amount: null, base: "ClientShipment", offsetDays: 10 }, money), "30 % · отгрузка клиенту +10 дн.");
  assert.equal(partText({ percent: null, amount: 1000000, base: "OrderDate", offsetDays: 0 }, money), "1 000 000 · дата заказа");
  assert.equal(partText({ percent: 50, amount: null, base: "Receipt", offsetDays: -3 }, money), "50 % · поступление на склад -3 дн.");
});

test("проверка частей: пусто, без процента и суммы, сдвиг, сумма процентов больше 100", () => {
  const part = (over = {}) => ({ percent: 50, amount: null, offsetDays: 0, ...over });
  assert.equal(partsProblem([]), "Добавьте хотя бы одну часть оплаты.");
  assert.equal(partsProblem([part({ percent: 0 })]), "У каждой части — процент или сумма больше нуля.");
  assert.equal(partsProblem([part({ offsetDays: 400 })]), "Сдвиг части — от −365 до 365 дней.");
  assert.equal(partsProblem([part({ percent: 60 }), part({ percent: 50 })]), "Сумма процентов частей больше 100 %.");
  assert.equal(partsProblem([part(), part({ percent: null, amount: 500 })]), null);
  assert.equal(partsPercent([part({ percent: 33.335 }), part({ percent: 66.665 })]), 100);
});

test("подтверждение оплаты: выписка, отметка финансов, частичная сверка", () => {
  assert.equal(confirmationLabel("bank"), "сверено с выпиской");
  assert.equal(confirmationLabel("mark"), "отметка финансов");
  assert.equal(confirmationLabel("partial"), "сверено частично");
  assert.equal(confirmationLabel(null), null);
});

test("снять отметку нельзя у строки, полностью сверенной с выпиской", () => {
  assert.equal(canUnmark(row({ paidOn: "2026-12-10" })), true);
  assert.equal(canUnmark(row({ paidOn: "2026-12-10", matched: 100 })), false);
  assert.equal(canUnmark(row()), false);
});

test("стороны блока и строки стороны по дате", () => {
  assert.deepEqual(shownParties({ hasClient: false, rows: [row()] }), ["supplier"]);
  assert.deepEqual(shownParties({ hasClient: true, rows: [] }), ["client", "supplier"]);
  assert.deepEqual(shownParties({ hasClient: false, rows: [row({ party: "client" })] }), ["client", "supplier"]);
  const data = { rows: [row({ id: "b", date: "2026-12-30" }), row({ id: "a", date: "2026-12-01" }), row({ id: "c", party: "client" })] };
  assert.deepEqual(partyRows(data, "supplier").map((r) => r.id), ["a", "b"]);
});

test("запрос финансов: только допустимые даты, id и флаг просрочки", () => {
  const id = "0f8fad5b-d9cb-469f-a165-70867728950e";
  assert.equal(financeQuery({}), "");
  assert.equal(financeQuery({ from: "2026-01-01", to: "bad", typeId: id, clientId: "x", overdue: "1" }), `?from=2026-01-01&typeId=${id}&overdue=true`);
});

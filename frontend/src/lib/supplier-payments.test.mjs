import assert from "node:assert/strict";
import { test } from "node:test";
import { parseAmount, payProblem, remainderAfter, supplierLink, supplierPaymentStatus } from "./supplier-payments.ts";

test("статус строки: оплачена, просрочена, частично по выписке, к оплате", () => {
  assert.equal(supplierPaymentStatus({ paidOn: "2026-12-01", matched: 0, overdue: true }), "paid");
  assert.equal(supplierPaymentStatus({ paidOn: null, matched: 100, overdue: true }), "overdue");
  assert.equal(supplierPaymentStatus({ paidOn: null, matched: 100, overdue: false }), "partly");
  assert.equal(supplierPaymentStatus({ paidOn: null, matched: 0, overdue: false }), "open");
});

test("плитка ведёт в поставку, в список поставок сделки или никуда", () => {
  assert.equal(supplierLink("d1", []), null);
  assert.equal(supplierLink("d1", [{ id: "s1" }]), "/crm/shipments/s1");
  assert.equal(supplierLink("d1", [{ id: "s1" }, { id: "s2" }]), "/crm/shipments?deal=d1&stage=all");
});

test("сумма из поля: разряды через пробел, запятая", () => {
  assert.equal(parseAmount(""), null);
  assert.equal(parseAmount("11 730,5"), 11730.5);
  assert.equal(parseAmount("11 730"), 11730);
  assert.ok(Number.isNaN(parseAmount("11k")));
});

test("отметка об оплате: не больше суммы, не меньше сверенного; остаток — к оплате", () => {
  const row = { amount: 27_370, matched: 500 };
  assert.equal(payProblem("", row), null);
  assert.equal(payProblem("10 000", row), null);
  assert.match(payProblem("30000", row).message, /больше суммы платежа/);
  assert.match(payProblem("100", row).message, /сверено/);
  assert.match(payProblem("0", row).message, /больше нуля/);
  assert.equal(remainderAfter("10 000", 27_370), 17_370);
  assert.equal(remainderAfter("", 27_370), 0);
  assert.equal(remainderAfter("27370", 27_370), 0);
});

// «Сервис» в интерфейсе (lib/service.ts): номер заявки, часы, дни до ТО, доступ к разделу: node --test src/lib/service.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { canOpen } from "./navigation.ts";
import {
  cancelMoneyLabels,
  clientToPay,
  daysLeftLabel,
  eventKindLabels,
  hoursNumber,
  isClosed,
  issuable,
  momentTimeLabel,
  moneyLeft,
  newKey,
  partPurchase,
  partUnitPrice,
  partStageLabels,
  paymentMethodLabels,
  paymentStatusTone,
  priceSourceText,
  returnable,
  serviceTicketHref,
  ticketNumber,
} from "./service.ts";

test("номер и ссылка заявки", () => {
  assert.equal(ticketNumber(17), "№ 17");
  assert.equal(serviceTicketHref("abc"), "/service/abc");
});

test("часы: дробные — с запятой, ноль — пусто", () => {
  assert.equal(hoursNumber(4.5), "4,5");
  assert.equal(hoursNumber(0), null);
});

test("дни до ТО: впереди, сегодня, просрочено", () => {
  assert.deepEqual(daysLeftLabel(26), { text: "через {n} дн.", vars: { n: 26 } });
  assert.deepEqual(daysLeftLabel(0), { text: "сегодня", vars: {} });
  assert.deepEqual(daysLeftLabel(-100), { text: "просрочено на {n} дн.", vars: { n: 100 } });
  assert.deepEqual(daysLeftLabel(null), { text: "—", vars: {} });
});

test("закрытые статусы — выполнена и отменена", () => {
  assert.equal(isClosed("Done"), true);
  assert.equal(isClosed("Cancelled"), true);
  assert.equal(isClosed("WaitingParts"), false);
});

test("раздел «Сервис» открывается с правом service.use", () => {
  assert.equal(canOpen("/service", ["service.use"]), true);
  assert.equal(canOpen("/service/plan", ["service.use"]), true);
  assert.equal(canOpen("/service", ["crm.use"]), false);
});

test("оплаты по заявке: способы, статусы, решение по деньгам при отмене", () => {
  assert.deepEqual(Object.keys(paymentMethodLabels), ["Cash", "Bank"]);
  assert.equal(paymentMethodLabels.Bank, "По счёту");
  assert.deepEqual(Object.keys(paymentStatusTone), ["AtEngineer", "Posted", "Cancelled"]);
  assert.match(paymentStatusTone.AtEngineer, /warn/);
  assert.deepEqual(cancelMoneyLabels, { Advance: "Оставить авансом клиента", Refund: "Вернуть клиенту" });
});

const stockPart = (patch) => ({ id: "p", itemId: null, name: "Нож", code: null, unit: "шт", quantity: 3, price: null, amount: 0, stockItemId: "s", requestId: "r", ...patch });

test("выдать можно из резерва, не больше нужного; передать на склад — сначала", () => {
  assert.equal(issuable(stockPart({ reserved: 2 })), 2);
  assert.equal(issuable(stockPart({ reserved: 3, issuedQty: 2 })), 1);
  assert.equal(issuable(stockPart({ reserved: 3, requestId: null })), 0);
  assert.equal(issuable(stockPart({ reserved: 3, cancelled: true })), 0);
  assert.equal(issuable(stockPart({ reserved: 3, stockItemId: null })), 0);
});

test("вернуть можно выданное минус возвращённое", () => {
  assert.equal(returnable(stockPart({ issuedQty: 3, returnedQty: 1 })), 2);
  assert.equal(returnable(stockPart({})), 0);
  assert.equal(returnable(stockPart({ stockItemId: null, issuedQty: 1 })), 0);
});

test("источник цены: строки КП, иначе себестоимость; деньги сверх проданного", () => {
  assert.equal(priceSourceText({ priceSource: "Stock,Invoice", costSource: "Manual" }), "Склад, Инвойс поставщика");
  assert.equal(priceSourceText({ priceSource: null, costSource: "Invoice" }), "Инвойс поставщика");
  assert.equal(priceSourceText({ priceSource: null, costSource: null }), null);
  assert.equal(moneyLeft({ paid: 616000, sold: 280000 }), 336000);
  assert.equal(moneyLeft({ paid: 0, sold: 280000 }), 0);
});

test("подписи этапов запчастей и событий истории — на каждый код сервера", () => {
  assert.deepEqual(Object.keys(partStageLabels), ["new", "reserved", "ordered", "purchase", "issued", "returned", "cancelled"]);
  const kinds = ["Created", "Updated", "Status", "Visit", "Diagnosis", "Parts", "Supply", "Invoice", "Ordered", "Received", "Issued", "Returned", "Quote", "Payment",
    "Repaired", "Closed", "Cancelled", "Reopened"];
  assert.deepEqual(Object.keys(eventKindLabels), kinds);
});

test("ключ повторной отправки: UUID, каждый раз новый, и без crypto.randomUUID", () => {
  const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;
  const a = newKey();
  const b = newKey();
  assert.match(a, uuid);
  assert.notEqual(a, b);
  const saved = Object.getOwnPropertyDescriptor(globalThis, "crypto");
  Object.defineProperty(globalThis, "crypto", { value: {}, configurable: true });
  try {
    const c = newKey();
    assert.match(c, uuid);
    assert.notEqual(c, newKey());
  } finally {
    Object.defineProperty(globalThis, "crypto", saved);
  }
});

test("закупка и цена запчасти: склад, поставщик, КП; цена — из суммы строки, если не указана", () => {
  const base = { price: null, amount: 734_000, quantity: 2, unitCost: null, invoiceCost: null, quoteCost: null, quoteCurrency: null };
  assert.equal(partPurchase(base), null);
  assert.deepEqual(partPurchase({ ...base, quoteCost: 200_000, quoteCurrency: "UZS" }), { amount: 200_000, currency: null });
  assert.deepEqual(partPurchase({ ...base, quoteCost: 150, quoteCurrency: "EUR" }), { amount: 150, currency: "EUR" });
  assert.deepEqual(partPurchase({ ...base, invoiceCost: 180_000, quoteCost: 150, quoteCurrency: "EUR" }), { amount: 180_000, currency: null });
  assert.deepEqual(partPurchase({ ...base, unitCost: 170_000, invoiceCost: 180_000 }), { amount: 170_000, currency: null });
  assert.equal(partUnitPrice(base), 367_000);
  assert.equal(partUnitPrice({ ...base, amount: 100, quantity: 3 }), 33.33);
  assert.equal(partUnitPrice({ ...base, price: 400_000 }), 400_000);
  assert.equal(partUnitPrice({ ...base, amount: 0 }), null);
});

test("осталось оплатить: КП или продано — что больше; у отменённой — только продано; меньше нуля — переплата", () => {
  assert.equal(clientToPay({ quoteTotal: 1_438_080, sold: 0, paid: 1_200_000 }, false), 238_080);
  assert.equal(clientToPay({ quoteTotal: 1_438_080, sold: 1_500_000, paid: 1_200_000 }, false), 300_000);
  assert.equal(clientToPay({ quoteTotal: null, sold: 280_000, paid: 0 }, false), 280_000);
  assert.equal(clientToPay({ quoteTotal: 1_438_080, sold: 280_000, paid: 1_200_000 }, true), -920_000);
  assert.equal(clientToPay({ quoteTotal: 100, sold: 0, paid: 150 }, false), -50);
});

test("момент события — по Ташкенту, с часами и минутами", () => {
  assert.equal(momentTimeLabel("2026-12-20T09:05:00Z"), "20.12.2026 14:05");
  assert.equal(momentTimeLabel("2026-12-31T20:30:00Z"), "01.01.2027 01:30");
  assert.equal(momentTimeLabel(null), "—");
});

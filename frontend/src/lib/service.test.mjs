// «Сервис» в интерфейсе (lib/service.ts): номер заявки, часы, дни до ТО, доступ к разделу: node --test src/lib/service.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { canOpen } from "./navigation.ts";
import { daysLeftLabel, hoursNumber, isClosed, serviceTicketHref, ticketNumber } from "./service.ts";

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

// CRM в интерфейсе (lib/crm.ts): суммы по валютам, этапы, даты, справочники: node --test src/lib/crm.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { addDays, byStage, dateLabel, momentLabel, money, moneyList, monthLabel, monthRange, options, percent, qty, stageOrder, sum, sumByCurrency, todayIso } from "./crm.ts";
import { canOpen, homeFor } from "./navigation.ts";

const nbsp = " ";

test("сумма — с валютой и неразрывными пробелами; разные валюты не складываются", () => {
  assert.equal(money(120000, "EUR"), `120${nbsp}000${nbsp}EUR`);
  assert.equal(moneyList([]), "—");
  assert.deepEqual(sumByCurrency([{ amount: 50_000_000, currency: "UZS" }, { amount: 100, currency: "EUR" }, { amount: 20, currency: "EUR" }]), [
    { currency: "EUR", amount: 120 },
    { currency: "UZS", amount: 50_000_000 },
  ]);
});

test("сделки раскладываются по колонкам этапов, пустые этапы — пустые колонки", () => {
  const groups = byStage([{ id: "1", stage: "Lead" }, { id: "2", stage: "Lost" }, { id: "3", stage: "Lead" }]);
  assert.deepEqual(Object.keys(groups), stageOrder);
  assert.deepEqual(groups.Lead.map((d) => d.id), ["1", "3"]);
  assert.deepEqual(groups.Contract, []);
});

test("даты и месяцы — по-русски, пусто — прочерк; сегодня — по Ташкенту", () => {
  assert.equal(dateLabel("2026-12-10"), "10.12.2026");
  assert.equal(dateLabel(null), "—");
  // Создан в 03:00 по Ташкенту — по UTC это ещё вчера; показывается ташкентская дата.
  assert.equal(momentLabel("2026-12-09T22:00:00+00:00"), "10.12.2026");
  assert.equal(momentLabel(null), "—");
  assert.equal(monthLabel("2026-03-01"), "03.2026");
  assert.equal(todayIso(new Date("2026-12-10T20:00:00Z")), "2026-12-11");
});

test("в формах — активные значения справочника и уже выбранное отключённое", () => {
  const form = {
    dictionary: [
      { id: "a", kind: "segment", name: "A", isActive: true },
      { id: "b", kind: "segment", name: "B", isActive: false },
      { id: "c", kind: "region", name: "C", isActive: true },
    ],
  };
  assert.deepEqual(options(form, "segment").map((d) => d.id), ["a"]);
  assert.deepEqual(options(form, "segment", "b").map((d) => d.id), ["a", "b"]);
});

test("раздел CRM — по праву crm.use; у роли только с CRM стартовая страница — CRM", () => {
  assert.equal(canOpen("/crm", ["crm.use"]), true);
  assert.equal(canOpen("/crm", ["sales.read"]), false);
  assert.equal(homeFor(["crm.use"]), "/crm");
});

test("суммы в сумах без копеек, количество до трёх знаков, процент с одним знаком", () => {
  assert.equal(sum(1205000.4), `1${nbsp}205${nbsp}000`);
  assert.equal(qty(12.5), "12,5");
  assert.equal(qty(10000), `10${nbsp}000`);
  assert.equal(percent(80), "80 %");
  assert.equal(percent(null), "—");
});

test("срок оплаты — дата + отсрочка через границу месяца и года; границы месяца", () => {
  assert.equal(addDays("2026-12-10", 30), "2027-01-09");
  assert.equal(addDays("2026-02-28", 1), "2026-03-01");
  assert.deepEqual(monthRange("2026-02-14"), ["2026-02-01", "2026-02-28"]);
  assert.deepEqual(monthRange("2028-02-01"), ["2028-02-01", "2028-02-29"]);
  assert.deepEqual(monthRange("2026-12-31"), ["2026-12-01", "2026-12-31"]);
});

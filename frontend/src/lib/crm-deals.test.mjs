// «CRM → Сделки» (lib/crm-deals.ts): вероятность и суммы этапа, выбор этапа, перенос сделки до ответа сервера, догрузка колонки, тело правки:
// node --test src/lib/crm-deals.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { appendPage, applyMove, buildColumns, dealInput, filterQuery, hasAmount, pickStage, probabilityLabel, secondCurrency, stageAmount } from "./crm-deals.ts";

const fmt = (m) => `${m.amount} ${m.currency}`;
const deal = (id, stage, amount = 0, currency = "EUR", probability = 10) => ({ id, title: id, client: { id: "c", name: "C" }, stage, probability, amount, currency });

test("вероятность этапа: одна, разброс, без сделок — по умолчанию", () => {
  assert.equal(probabilityLabel({ minProbability: 40, maxProbability: 40 }), "40%");
  assert.equal(probabilityLabel({ minProbability: 10, maxProbability: 15 }), "10–15%");
  assert.equal(probabilityLabel({ minProbability: null, maxProbability: null }, 100), "100%");
  assert.equal(probabilityLabel(undefined), "");
});

test("сумма этапа: нет сделок — «—», сделки без сумм — «не указана», валюты отдельно и без нулей", () => {
  assert.deepEqual(stageAmount({ deals: 0, amount: [] }, fmt), { kind: "none", text: "—" });
  assert.deepEqual(stageAmount({ deals: 10, amount: [{ currency: "EUR", amount: 0 }] }, fmt), { kind: "unset", text: "" });
  assert.deepEqual(
    stageAmount({ deals: 45, amount: [{ currency: "UZS", amount: 1_700_000_000 }, { currency: "EUR", amount: 0 }, { currency: "EUR", amount: 5 }] }, fmt),
    { kind: "money", text: "5 EUR · 1700000000 UZS" },
  );
  assert.equal(hasAmount({ amount: 0 }), false);
  assert.equal(hasAmount({ amount: 110_000 }), true);
});

test("выбранный этап: из адреса, иначе первый со сделками, иначе первый", () => {
  const stages = ["Lead", "Qualification", "Negotiation"];
  assert.equal(pickStage(stages, [{ stage: "Negotiation", deals: 19 }], "Qualification"), "Qualification");
  assert.equal(pickStage(stages, [{ stage: "Lead", deals: 0 }, { stage: "Negotiation", deals: 19 }], "Нет такого"), "Negotiation");
  assert.equal(pickStage(stages, [], null), "Lead");
});

test("вторая валюта итога на телефоне", () => {
  assert.equal(secondCurrency([{ currency: "EUR", amount: 1 }]), "UZS");
  assert.equal(secondCurrency([{ currency: "UZS", amount: 1 }]), "EUR");
  assert.equal(secondCurrency([{ currency: "EUR", amount: 1 }, { currency: "USD", amount: 2 }]), "USD");
  assert.equal(secondCurrency([]), "UZS");
});

test("перенос сделки: карточка и счётчики переезжают, суммы и вероятность — по новому этапу", () => {
  const columns = buildColumns(["Lead", "Negotiation"], [], { Lead: [deal("a", "Lead", 100, "EUR", 10), deal("b", "Lead")], Negotiation: [] });
  const totals = [
    { stage: "Lead", deals: 2, amount: [{ currency: "EUR", amount: 100 }], weighted: [{ currency: "EUR", amount: 10 }], minProbability: 10, maxProbability: 10 },
    { stage: "Negotiation", deals: 0, amount: [], weighted: [], minProbability: null, maxProbability: null },
  ];
  const r = applyMove(columns, totals, "a", "Negotiation", (s) => (s === "Negotiation" ? 60 : 10));
  assert.deepEqual(r.columns.map((c) => [c.stage, c.items.map((d) => d.id), c.total]), [["Lead", ["b"], 1], ["Negotiation", ["a"], 1]]);
  assert.equal(r.columns[1].items[0].probability, 60);
  assert.deepEqual(r.totals[0].amount, []);
  assert.deepEqual(r.totals[1].amount, [{ currency: "EUR", amount: 100 }]);
  assert.deepEqual(r.totals[1].weighted, [{ currency: "EUR", amount: 60 }]);
  assert.deepEqual([r.totals[1].minProbability, r.totals[1].maxProbability], [60, 60]);
  // На тот же этап и неизвестная сделка — ничего.
  assert.equal(applyMove(columns, totals, "a", "Lead", () => 10), null);
  assert.equal(applyMove(columns, totals, "x", "Lead", () => 10), null);
});

test("колонки: всего — из итогов, догрузка без повторов", () => {
  const [col] = buildColumns(["Lead"], [{ stage: "Lead", deals: 45 }], { Lead: [deal("a", "Lead"), deal("b", "Lead")] });
  assert.deepEqual([col.total, col.page], [45, 1]);
  const next = appendPage(col, [deal("b", "Lead"), deal("c", "Lead")], 45);
  assert.deepEqual([next.items.map((d) => d.id), next.page], [["a", "b", "c"], 2]);
});

test("отборы в запрос: пустые не передаются, этап и страница — добавляются", () => {
  const params = new URLSearchParams("q=rvf&mine=true&manager=&view=table&col=Lead");
  assert.equal(filterQuery(params, { stage: "board:Lead", page: 2, pageSize: 20 }), "q=rvf&mine=true&stage=board%3ALead&page=2&pageSize=20");
});

test("правка менеджера не стирает остальные поля сделки", () => {
  const card = {
    id: "d", title: "RVF 760", client: { id: "c", name: "Ixlos" }, stage: "Negotiation", probability: 40, amount: 110000, currency: "EUR", scheme: "Direct",
    commissionPercent: 5, commission: 5500, exchangeRate: null, direction: { id: "dir", name: "Оборудование" }, manufacturer: null, manager: { id: "m1", name: "A" },
    expectedCloseDate: "2026-12-30", contractDate: null, contractNumber: "Д-1", prepaymentDate: null, shipmentDate: null, installationDate: null,
    revenueMonth: "2026-12-01", lossReason: null, lossComment: null, notes: "заметка",
  };
  const body = dealInput(card, { managerId: "m2" });
  assert.equal(body.managerId, "m2");
  assert.deepEqual([body.title, body.amount, body.probability, body.directionId, body.contractNumber, body.revenueMonth, body.notes],
    ["RVF 760", 110000, 40, "dir", "Д-1", "2026-12-01", "заметка"]);
  // Тип договора и комиссия продавца сохраняются как были.
  assert.deepEqual([body.scheme, body.commissionPercent], ["Direct", 5]);
  assert.equal(dealInput(card).managerId, "m1");
  assert.equal(dealInput(card, { managerId: null }).managerId, null);
});

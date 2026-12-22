// ДДС «AI-финансиста» (lib/cash-flow.ts): формат сумм, ячейки отчёта, выбор статей, права, параметры адреса. node --test src/lib/cash-flow.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  addMonths,
  can,
  cell,
  day,
  itemsFor,
  money,
  monthLabel,
  monthStart,
  obligationSearchFrom,
  operationSearchFrom,
  parseNumber,
  queryString,
  reportMoney,
  reportParamsFrom,
  rowEmpty,
  rowTotal,
  signed,
  todayTashkent,
} from "./cash-flow.ts";

const plain = (text) => text.replace(/[  ]/g, " ");

test("сумма — с пробелами тысяч и запятой, минус — знаком «−», пусто — прочерк", () => {
  assert.equal(plain(money(1234567.891)), "1 234 567,89");
  assert.equal(plain(money(-1500)), "−1 500");
  assert.equal(money(null), "—");
  assert.equal(plain(money(2.5, 0)), "3");
  assert.equal(plain(signed(100, "in")), "+100");
  assert.equal(plain(signed(100, "out")), "−100");
});

test("ячейка отчёта: ноль — пусто, тысячи и миллионы — с одной цифрой после запятой", () => {
  assert.equal(reportMoney(0, 1000), "");
  assert.equal(reportMoney(0.001, 1), "");
  assert.equal(plain(reportMoney(1234567, 1)), "1 234 567");
  assert.equal(plain(reportMoney(1234567, 1000)), "1 234,6");
  assert.equal(plain(reportMoney(-2500000, 1_000_000)), "−2,5");
});

test("месяцы и даты", () => {
  assert.equal(monthLabel("2026-03"), "мар 2026");
  assert.equal(monthLabel("2026-12", (s) => s.toUpperCase()), "ДЕК 2026");
  assert.equal(day("2026-03-05"), "05.03.2026");
  assert.equal(day(null), "—");
  assert.equal(monthStart("2026-03-17"), "2026-03-01");
  assert.equal(addMonths("2026-01-01", -1), "2025-12-01");
  assert.equal(addMonths("2026-11-01", 3), "2027-02-01");
  assert.equal(addMonths("2026-01-01", -24), "2024-01-01");
  assert.equal(todayTashkent(new Date("2026-12-31T20:00:00Z")), "2027-01-01");
});

test("факт и план: прошлое — факт, текущий месяц — факт плюс остаток плана, будущее — план (приглушённо)", () => {
  const row = { actual: [100, 50, 0], committed: [0, -30, -40], forecast: [0, 10, 20] };
  assert.deepEqual(cell(row, 0, 1, "all"), { value: 100, planned: false });
  assert.deepEqual(cell(row, 1, 1, "all"), { value: 30, planned: true });
  assert.deepEqual(cell(row, 2, 1, "all"), { value: -20, planned: true });
  assert.deepEqual(cell(row, 1, 1, "actual"), { value: 50, planned: false });
  assert.deepEqual(cell(row, 2, 1, "committed"), { value: -40, planned: true });
  assert.deepEqual(cell(row, 0, 1, "forecast"), { value: 0, planned: false });
  // Период целиком в будущем (текущего месяца в нём нет): план — планом.
  assert.deepEqual(cell({ actual: [0], committed: [-5], forecast: [0] }, 0, -1, "all"), { value: -5, planned: true });
});

test("пустые строки и итог строки — по выбранному слою", () => {
  const row = { actual: [0, 0], committed: [0, -10], forecast: [0, 0] };
  assert.equal(rowEmpty(row, "actual"), true);
  assert.equal(rowEmpty(row, "all"), false);
  assert.equal(rowTotal(row, "all"), -10);
  assert.equal(rowTotal({ actual: [1, 2], committed: [3], forecast: [4] }, "actual"), 3);
  assert.equal(rowTotal({ actual: [1, 2], committed: [3], forecast: [4] }, "all"), 10);
});

test("статьи для выбора: общие и своего юрлица, по направлению; перемещения — в обе стороны; выключенная — только текущая", () => {
  const items = [
    { id: "a", name: "Выручка", kind: "inflow", legalEntityId: null, active: true },
    { id: "b", name: "Аренда", kind: "outflow", legalEntityId: "e1", active: true },
    { id: "c", name: "Перевод", kind: "transfer", legalEntityId: null, active: true },
    { id: "d", name: "Старая", kind: "outflow", legalEntityId: null, active: false },
    { id: "e", name: "Чужая", kind: "outflow", legalEntityId: "e2", active: true },
  ];
  const ids = (list) => list.map((i) => i.id).join(",");
  assert.equal(ids(itemsFor(items, "e1", "out")), "b,c");
  assert.equal(ids(itemsFor(items, "e1", "in")), "a,c");
  assert.equal(ids(itemsFor(items, "e1", "out", "d")), "b,c,d");
  assert.equal(ids(itemsFor(items, null, null)), "a,c");
});

test("число из поля: пробелы и запятая допускаются, мусор — null", () => {
  assert.equal(parseNumber("1 500 000,50"), 1500000.5);
  assert.equal(parseNumber("1 500"), 1500);
  assert.equal(parseNumber("-7"), -7);
  assert.equal(parseNumber(""), null);
  assert.equal(parseNumber("12abc"), null);
  assert.equal(parseNumber("1,2,3"), null);
});

test("уровень доступа: вносить — submit и approve, подтверждать — только approve", () => {
  const entities = [{ id: "e1", name: "A", level: "submit" }, { id: "e2", name: "B", level: "approve" }, { id: "e3", name: "C", level: "view" }];
  assert.equal(can(entities, "e1", "submit"), true);
  assert.equal(can(entities, "e1", "approve"), false);
  assert.equal(can(entities, "e2", "submit"), true);
  assert.equal(can(entities, "e3", "submit"), false);
  assert.equal(can(entities, "nope", "view"), false);
});

test("параметры адреса: неверные значения отбрасываются", () => {
  const id = "01a27146-689c-7b84-bf7c-31710c2d8bac";
  assert.deepEqual(operationSearchFrom({ legalEntityId: id, itemId: "x", from: "2026-01-01", to: "2026-13", status: "confirmed", filter: "drop", direction: ["in", "out"], search: "  аренда " }), {
    legalEntityId: id,
    accountId: undefined,
    itemId: undefined,
    importId: undefined,
    from: "2026-01-01",
    to: undefined,
    direction: "in",
    status: "confirmed",
    filter: undefined,
    search: "аренда",
  });
  assert.equal(obligationSearchFrom({ status: "open" }).status, undefined);
  assert.equal(obligationSearchFrom({ status: "overdue", flow: "out" }).flow, "out");
  assert.deepEqual(reportParamsFrom({ from: "2026-03-17", months: "6" }), { legalEntityId: undefined, from: "2026-03-01", months: 6 });
  assert.equal(reportParamsFrom({ months: "100" }).months, 12);
  assert.equal(queryString({ a: "1", b: undefined, c: "", d: 0 }), "?a=1&d=0");
  assert.equal(queryString({}), "");
});

test("сообщения сервера ДДС переводятся по одному: несколько сообщений строки — через перевод строки", async () => {
  const { translate } = await import("../i18n/core.ts");
  const { default: uz } = await import("../i18n/uz/cashFlow.ts");
  const nbsp = " ";
  const cases = [
    [
      "Курс по файлу — около 1 сума за EUR: похоже, в колонке суммы в валюте указаны сумы. Проверьте сумму в валюте — от неё зависит остаток счёта.",
      "EUR uchun taxminan 1 so'm",
    ],
    [`Курс по файлу 100${nbsp}000 сильно отличается от курса 14${nbsp}000 за EUR — проверьте суммы строки.`, `EUR uchun 14${nbsp}000 kursidan`],
    [
      "98 перемещений между своими счетами без суммы в сумах (нет курса) — на чистый поток не влияют, но не видны в разделе перемещений.",
      "(kurs yo'q) 98 ta o'z hisoblari",
    ],
    ["Валюта строки EUR, а счёта «Основной» — UZS.", "Qator valyutasi EUR"],
  ];
  for (const [ru, part] of cases) assert.ok(translate(uz, ru).includes(part), ru);
  // Несколько сообщений строки предпросмотра приходят через перевод строки — каждое переводится отдельно.
  const joined = cases.map(([ru]) => ru).join("\n");
  assert.equal(translate(uz, joined), joined);
  assert.ok(joined.split("\n").every((m, i) => translate(uz, m).includes(cases[i][1])));
});

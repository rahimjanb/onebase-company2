// Окно «Новая отгрузка» (lib/crm-sale.ts): позиции, суммы, остатки, проверки, срок оплаты, тело запроса: node --test src/lib/crm-sale.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  avatarInitials,
  canSave,
  chipFor,
  draftFromDocument,
  draftFromRow,
  draftLine,
  draftSnapshot,
  dueFor,
  duplicateOf,
  headerIssues,
  legacySaleBody,
  lineFromArticle,
  lineFromItem,
  lineIssues,
  lineSum,
  numberText,
  parseNumber,
  pickable,
  positionsWord,
  saleDocumentBody,
  saleTotals,
  stockMove,
  termChips,
  tidyNumber,
  waybillFileName,
  waybillPath,
  withStock,
} from "./crm-sale.ts";

const clips = { id: "i1", sku: "C-15", name: "Клипсы 15-8", unit: "шт", onHand: 900_000, reserved: 24_000, available: 876_000, lastPrice: 580 };
const loops = { id: "i2", sku: "L-01", name: "Петли", unit: "шт", onHand: 50, reserved: 0, available: 50, lastPrice: null };
const draft = (patch = {}) => ({
  clientId: "c1", date: "2026-12-21", directionId: "d1", lines: [], dueDate: "2027-01-20", termDays: 30, documentNumber: "", managerId: null, notes: "", reason: "",
  ...patch,
});
const opts = (patch = {}) => ({ attempted: false, directionRequired: true, reasonRequired: false, ...patch });

test("числа: разряды пробелом, запятая — дробная часть, не число — null; в поле — с разрядами", () => {
  assert.equal(parseNumber("1 200 000"), 1_200_000);
  assert.equal(parseNumber("1.200.000"), 1_200_000);
  assert.equal(parseNumber("12,5"), 12.5);
  assert.equal(parseNumber(""), null);
  assert.equal(parseNumber("12 шт"), null);
  assert.equal(parseNumber("1e3"), null);
  assert.equal(numberText(1_200_000.5), "1 200 000,5");
  assert.equal(numberText(null), "");
  assert.equal(tidyNumber("120000"), "120 000");
  assert.equal(tidyNumber("abc"), "abc");
});

test("инициалы — две буквы: двух слов или первые две одного; форма собственности не считается", () => {
  assert.equal(avatarInitials("Ixlos"), "IX");
  assert.equal(avatarInitials("Promeat Group"), "PG");
  assert.equal(avatarInitials("ООО «Мясной двор»"), "МД");
  assert.equal(avatarInitials("«Ixlos» MChJ"), "IX");
  assert.equal(avatarInitials("ООО"), "ОО");
  assert.equal(avatarInitials("  "), "?");
});

test("сумма позиции — количество × цена до копеек; введённая вручную — как есть", () => {
  assert.equal(lineSum({ quantity: "120 000", price: "580", amount: "" }), 69_600_000);
  assert.equal(lineSum({ quantity: "3", price: "0,333", amount: "" }), 1);
  assert.equal(lineSum({ quantity: "", price: "580", amount: "" }), null);
  assert.equal(lineSum({ quantity: "10", price: "580", amount: "6 000" }), 6000);
});

test("остаток «сейчас → после»; при исправлении к доступному добавляется списанное этой отгрузкой", () => {
  const line = { ...lineFromItem("a", clips), quantity: "120 000" };
  assert.deepEqual(stockMove(line), { now: 876_000, after: 756_000 });
  assert.deepEqual(stockMove({ ...line, available: 0, original: 100 }), { now: 100, after: -119_900 });
  assert.equal(stockMove(lineFromArticle("b", "Доставка")), null);
});

test("товар из склада: единица, цена клиента, остатки; позиция без склада — цена из прошлых отгрузок", () => {
  const line = lineFromItem("a", clips);
  assert.deepEqual([line.itemId, line.name, line.code, line.unit, line.price, line.available], ["i1", "Клипсы 15-8", "C-15", "шт", "580", 876_000]);
  assert.equal(lineFromItem("b", loops).price, "");
  const article = lineFromArticle("c", "доставка", [{ article: "Доставка", unit: "рейс", price: 250_000, directionId: null, count: 3 }]);
  assert.deepEqual([article.itemId, article.name, article.unit, article.price], [null, "Доставка", "рейс", "250 000"]);
  assert.equal(lineFromArticle("d", "Пусконаладка").price, "");
});

test("больше остатка — ошибка сразу, на сколько больше; пустые количество и цена — только после попытки сохранить", () => {
  const line = lineFromItem("a", loops);
  assert.deepEqual(lineIssues({ ...line, quantity: "60", price: "10" }, false), { name: null, quantity: "over", over: 10, price: null, amount: null });
  assert.deepEqual(lineIssues({ ...line, quantity: "60", price: "10", original: 10 }, false).quantity, null);
  assert.deepEqual(lineIssues(line, false), { name: null, quantity: null, over: 0, price: null, amount: null });
  assert.deepEqual(lineIssues(line, true), { name: null, quantity: "empty", over: 0, price: "empty", amount: null });
  // Позиция без склада без названия — ошибка после попытки сохранить.
  const service = { ...lineFromArticle("s", "Доставка"), name: " ", quantity: "1", price: "10" };
  assert.equal(lineIssues(service, false).name, null);
  assert.equal(lineIssues(service, true).name, "empty");
  assert.equal(lineIssues({ ...line, quantity: "5", amount: "1 000" }, true).price, null);
  assert.equal(lineIssues({ ...line, quantity: "пять" }, false).quantity, "number");
  assert.equal(lineIssues({ ...line, quantity: "0" }, false).quantity, "positive");
  assert.equal(lineIssues({ ...line, quantity: "1", price: "-5" }, false).price, "negative");
  assert.equal(lineIssues({ ...line, quantity: "1", amount: "много" }, false).amount, "number");
  assert.equal(lineIssues(draftLine("x"), true).quantity, null);
});

test("итоги: позиции без строки-поиска, количество по единицам, сумма к оплате", () => {
  const lines = [
    { ...lineFromItem("a", clips), quantity: "120 000" },
    { ...lineFromItem("b", loops), quantity: "5", price: "320" },
    { ...lineFromArticle("c", "Доставка"), quantity: "1", unit: "рейс", price: "250 000" },
    draftLine("d"),
  ];
  assert.deepEqual(saleTotals(lines), {
    count: 3,
    quantities: [{ unit: "шт", quantity: 120_005 }, { unit: "рейс", quantity: 1 }],
    amount: 69_600_000 + 1600 + 250_000,
  });
  assert.equal(`${3} ${positionsWord(3)}`, "3 позиции");
  assert.equal(positionsWord(1), "позиция");
  assert.equal(positionsWord(11), "позиций");
  assert.equal(positionsWord(21), "позиция");
});

test("повтор товара — подсвечивается уже добавленная строка; товара нет на складе — выбрать нельзя", () => {
  const lines = [lineFromItem("a", clips), draftLine("b")];
  assert.equal(duplicateOf(lines, "i1"), "a");
  assert.equal(duplicateOf(lines, "i2"), null);
  assert.equal(pickable({ id: "i3", available: 0 }), false);
  assert.equal(pickable({ id: "i3", available: 0 }, { i3: 4 }), true);
});

test("остатки обновились с сервера — позиции товара получают новые", () => {
  const lines = withStock([lineFromItem("a", clips), lineFromArticle("b", "Доставка")], [{ id: "i1", onHand: 10, available: 8 }]);
  assert.deepEqual([lines[0].onHand, lines[0].available, lines[1].available], [10, 8, null]);
});

test("чипы отсрочки: 0·14·30·45·60, отсрочка клиента по договору — среди них; срок пересчитывается от даты", () => {
  assert.deepEqual(termChips(null).map((c) => c.days), [0, 14, 30, 45, 60]);
  assert.deepEqual(termChips({ termDays: 21, ownTerm: true }), [
    { days: 0, contract: false }, { days: 14, contract: false }, { days: 21, contract: true }, { days: 30, contract: false }, { days: 45, contract: false },
    { days: 60, contract: false },
  ]);
  assert.equal(termChips({ termDays: 30, ownTerm: false }).some((c) => c.contract), false);
  assert.equal(dueFor("2026-12-21", 30), "2027-01-20");
  const chips = termChips({ termDays: 45, ownTerm: true });
  assert.equal(chipFor("2026-12-21", "2027-02-04", 45, chips), 45);
  assert.equal(chipFor("2026-12-21", "2027-01-04", 45, chips), 14);
  assert.equal(chipFor("2026-12-21", "2027-01-05", 45, chips), null);
});

test("шапка: пустое — после попытки; срок раньше даты — сразу; причина — при исправлении", () => {
  const empty = draft({ clientId: null, directionId: null, dueDate: "" });
  assert.deepEqual(Object.values(headerIssues(empty, opts())).filter(Boolean), []);
  const shown = headerIssues(empty, opts({ attempted: true, reasonRequired: true }));
  assert.deepEqual([shown.client, shown.direction, shown.due, shown.reason, shown.lines], [true, true, true, true, true]);
  assert.equal(headerIssues(draft({ dueDate: "2026-12-01" }), opts()).dueEarly, true);
  assert.equal(headerIssues(draft({ directionId: null }), opts({ attempted: true, directionRequired: false })).direction, false);
});

test("сохранить нельзя, пока есть ошибки: больше остатка — сразу, пустые поля — после попытки", () => {
  const ok = draft({ lines: [{ ...lineFromItem("a", loops), quantity: "5", price: "320" }, draftLine("b")] });
  assert.equal(canSave(ok, opts({ attempted: true })), true);
  assert.equal(canSave({ ...ok, lines: [{ ...ok.lines[0], quantity: "51" }] }, opts()), false);
  const blank = draft({ lines: [lineFromItem("a", loops)] });
  assert.equal(canSave(blank, opts()), true);
  assert.equal(canSave(blank, opts({ attempted: true })), false);
  assert.equal(canSave(draft({ lines: [draftLine("a")] }), opts({ attempted: true })), false);
});

test("тело продажи: позиции без строки-поиска, товар склада без названия и единицы, общее направление", () => {
  const body = saleDocumentBody(draft({
    documentNumber: " РТ-004512 ",
    lines: [
      { ...lineFromItem("a", clips), quantity: "120 000" },
      { ...lineFromArticle("b", "Доставка"), quantity: "1", price: "250 000", amount: "200 000", unit: "рейс", directionId: "d9" },
      draftLine("c"),
    ],
  }), "k1", null);
  assert.deepEqual(body, {
    clientId: "c1", date: "2026-12-21", dueDate: "2027-01-20", directionId: "d1", managerId: null, documentNumber: "РТ-004512", notes: null,
    lines: [
      { itemId: "i1", article: null, quantity: 120_000, unit: null, price: 580, amount: null, directionId: "d1", notes: null },
      { itemId: null, article: "Доставка", quantity: 1, unit: "рейс", price: 250_000, amount: 200_000, directionId: "d1", notes: null },
    ],
    clientKey: "k1",
    reason: null,
  });
  assert.equal(saleDocumentBody(draft({ directionId: null, lines: [{ ...lineFromArticle("b", "Доставка"), directionId: "d9" }] }), "k", "r").lines[0].directionId, "d9");
});

const view = {
  id: "s1", number: "SL-000042", client: { id: "c1", name: "Ixlos" }, date: "2026-12-10", status: "Posted", amount: 70_600, canEdit: true,
  lines: [
    { id: "l1", item: { id: "i1", name: "C-15 Клипсы 15-8" }, article: "C-15 Клипсы 15-8", quantity: 100, unit: "шт", price: 580, amount: 58_000,
      direction: { id: "d1", name: "Колбасы" }, dueDate: "2027-01-09", notes: "срочно", documentNumber: "РТ-1", manager: { id: "m1", name: "Анна" } },
    { id: "l2", item: null, article: "Доставка", quantity: 1, unit: "рейс", price: 10_000, amount: 12_600, direction: { id: "d1", name: "Колбасы" },
      dueDate: "2027-01-09", notes: "срочно", documentNumber: "РТ-1", manager: { id: "m1", name: "Анна" } },
  ],
};

test("исправление продажи: шапка из позиций, сумма не по цене сохраняется, к доступному — списанное этой продажей", () => {
  const { draft: d, originals } = draftFromDocument(view, [{ ...clips, available: 20 }], (i) => `k${i}`);
  assert.deepEqual(originals, { i1: 100 });
  assert.deepEqual([d.clientId, d.date, d.directionId, d.dueDate, d.documentNumber, d.managerId, d.notes], ["c1", "2026-12-10", "d1", "2027-01-09", "РТ-1", "m1", "срочно"]);
  const [a, b] = d.lines;
  assert.deepEqual([a.name, a.code, a.quantity, a.price, a.amount, a.original, a.available, a.notes, a.directionId], ["Клипсы 15-8", "C-15", "100", "580", "", 100, 20, null, null]);
  assert.deepEqual(stockMove(a), { now: 120, after: 20 });
  assert.deepEqual([b.itemId, b.name, b.unit, b.price, b.amount], [null, "Доставка", "рейс", "10 000", "12 600"]);
  // Ничего не изменили — тело то же, что было: суммы, направление, примечание.
  const body = saleDocumentBody(d, "k", "r");
  assert.deepEqual(body.lines.map((l) => [l.amount, l.directionId, l.notes]), [[null, "d1", null], [12_600, "d1", null]]);
  assert.equal(body.notes, "срочно");
});

test("исправление продажи: разные направления и примечания у позиций остаются у позиций", () => {
  const mixed = { ...view, lines: [view.lines[0], { ...view.lines[1], direction: null, notes: "без спешки" }] };
  const { draft: d } = draftFromDocument(mixed, [], (i) => `k${i}`);
  assert.equal(d.directionId, null);
  assert.equal(d.notes, "");
  assert.deepEqual(d.lines.map((l) => [l.directionId, l.notes]), [["d1", "срочно"], [null, "без спешки"]]);
  assert.equal(d.lines[0].available, null);
});

test("строка журнала до документов продаж — одна позиция без склада, тело прежнего исправления", () => {
  const row = {
    id: "r1", client: { id: "c1", name: "Ixlos" }, direction: null, date: "2026-11-01", article: "Клипсы", quantity: 1000, unit: null, price: null, amount: 600_000,
    dueDate: "2026-12-01", paid: 0, debt: 600_000, overdue: true, documentNumber: null, manager: { id: "m1", name: "Анна" }, notes: "из таблицы", canEdit: true,
    saleDocumentId: null, saleNumber: null, itemId: null,
  };
  const d = draftFromRow(row, "k");
  assert.deepEqual([d.lines[0].name, d.lines[0].quantity, d.lines[0].price, d.lines[0].amount, d.lines[0].available], ["Клипсы", "1 000", "", "600 000", null]);
  assert.equal(canSave(d, opts({ attempted: true, directionRequired: false })), true);
  assert.deepEqual(legacySaleBody({ ...d, reason: " опечатка " }, row, "key"), {
    clientId: "c1", directionId: null, date: "2026-11-01", article: "Клипсы", quantity: 1000, unit: null, price: null, amount: 600_000, dueDate: "2026-12-01",
    documentNumber: null, managerId: "m1", notes: "из таблицы", itemId: null, clientKey: "key", reason: "опечатка",
  });
});

test("«изменено ли»: тот же вид чисел и пустая строка-поиск — не изменение", () => {
  const base = draft({ lines: [{ ...lineFromItem("a", clips), quantity: "120 000" }] });
  const same = { ...base, termDays: null, lines: [{ ...base.lines[0], quantity: "120000" }, draftLine("z")] };
  assert.equal(draftSnapshot(same), draftSnapshot(base));
  assert.notEqual(draftSnapshot({ ...base, notes: "x" }), draftSnapshot(base));
  assert.notEqual(draftSnapshot({ ...base, lines: [{ ...base.lines[0], price: "600" }] }), draftSnapshot(base));
});

test("накладная: имя файла и адрес — номер продажи в имени, недопустимые знаки — пробелами", () => {
  assert.equal(waybillFileName("SL-2026-00012"), "Накладная SL-2026-00012.xlsx");
  assert.equal(waybillFileName("SL/2026:7"), "Накладная SL 2026 7.xlsx");
  assert.equal(
    waybillPath("3f2a", "SL-2026-00012"),
    `/bff/api/crm/sale-documents/3f2a/waybill/${encodeURIComponent("Накладная SL-2026-00012.xlsx")}`,
  );
});

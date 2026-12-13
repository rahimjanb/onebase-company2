// «Пульс компании» (lib/pulse.ts): node --test src/lib/pulse.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { departmentCounts, discussQuestion, filterEvents, levelCounts, nextIndex, pluralForm, sortEvents, taskDepartmentFor, whenLabel } from "./pulse.ts";

const ev = (id, level, department, extra = {}) => ({
  id,
  key: id,
  level,
  department,
  departmentName: { sales: "Продажи", finance: "Финансы", tasks: "Задачи" }[department] ?? department,
  departmentIcon: "chart-line",
  title: `Событие ${id}`,
  metric: { value: "1 т", delta: "+5%" },
  description: "",
  reasons: [],
  occurredAt: "2026-12-06T03:00:00Z",
  isHero: false,
  fresh: true,
  streak: 1,
  urgent: false,
  score: 1,
  ...extra,
});

test("порядок «сначала важные»: уровень, срочные, новые, вес", () => {
  const list = [
    ev("a", "info", "sales", { score: 9 }),
    ev("b", "warning", "sales", { fresh: false, score: 5 }),
    ev("c", "warning", "warehouse", { score: 1 }),
    ev("d", "critical", "finance", { score: 0.5 }),
    ev("e", "critical", "sales", { urgent: true, score: 0.1 }),
  ];
  assert.deepEqual(sortEvents(list).map((e) => e.id), ["e", "d", "c", "b", "a"]);
  // «Сначала новые»: новые события, затем по времени.
  const byTime = [ev("x", "info", "sales", { occurredAt: "2026-12-06T09:00:00Z" }), ev("y", "critical", "sales", { fresh: false })];
  assert.deepEqual(sortEvents(byTime, "new").map((e) => e.id), ["x", "y"]);
});

test("фильтры и счётчики отделов и уровней", () => {
  const list = [ev("a", "critical", "sales"), ev("b", "good", "finance"), ev("c", "good", "sales"), ev("d", "info", "custom")];
  assert.deepEqual(filterEvents(list, "sales", null).map((e) => e.id), ["a", "c"]);
  assert.deepEqual(filterEvents(list, null, "good").map((e) => e.id), ["b", "c"]);
  assert.deepEqual(departmentCounts(list), [
    { code: "sales", name: "Продажи", count: 2 },
    { code: "finance", name: "Финансы", count: 1 },
    { code: "custom", name: "custom", count: 1 },
  ]);
  assert.deepEqual(levelCounts(list), { critical: 1, warning: 0, good: 2, info: 1, total: 4 });
});

test("подпись времени по Ташкенту: сегодня, вчера, дата", () => {
  const now = "2026-12-06T10:00:00Z"; // 15:00 Ташкент
  assert.deepEqual(whenLabel("2026-12-06T03:00:00Z", now), { kind: "today", time: "08:00", date: "06.12" });
  assert.deepEqual(whenLabel("2026-12-05T12:40:00Z", now), { kind: "yesterday", time: "17:40", date: "05.12" });
  // 20:00 UTC 5 декабря — уже 6 декабря в Ташкенте.
  assert.equal(whenLabel("2026-12-05T20:00:00Z", now).kind, "today");
  assert.equal(whenLabel("2026-12-01T03:00:00Z", now).kind, "date");
});

test("окончания после числа: 1 событие, 2 события, 5 и 11 событий", () => {
  assert.deepEqual([1, 2, 4, 5, 11, 12, 21, 22, 25, 101].map(pluralForm), ["one", "few", "few", "many", "many", "many", "one", "few", "many", "one"]);
});

test("карусель листается по кругу", () => {
  assert.equal(nextIndex(4, 5), 0);
  assert.equal(nextIndex(0, 5, -1), 4);
  assert.equal(nextIndex(2, 0), 0);
});

test("вопрос AI-аналитику: день, кратко и события в пределах длины", () => {
  const events = Array.from({ length: 50 }, (_, i) => ev(`e${i}`, "warning", "sales"));
  const q = discussQuestion({ label: "6 декабря", dataLabel: "5 декабря", summary: "Бекобод просел.", events }, 600);
  assert.ok(q.startsWith("Разбери «Пульс компании» за 6 декабря (данные за 5 декабря). Кратко: Бекобод просел."));
  assert.ok(q.includes("1) Внимание · Продажи: Событие e0 — 1 т (+5%)"));
  assert.ok(q.length < 800);
});

test("отдел задачи: отдел события, иначе свой, иначе первый", () => {
  const creatable = [
    { code: "supply", isMine: false },
    { code: "sales", isMine: true },
  ];
  assert.equal(taskDepartmentFor({ taskDepartment: "supply" }, creatable), "supply");
  assert.equal(taskDepartmentFor({ taskDepartment: "finance" }, creatable), "sales");
  assert.equal(taskDepartmentFor(null, [{ code: "supply", isMine: false }]), "supply");
  assert.equal(taskDepartmentFor(null, []), null);
});

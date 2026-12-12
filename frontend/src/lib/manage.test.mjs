// «Управление» в интерфейсе (lib/manage.ts): подписи и цвета вопросов, месяц KPI из адреса и соседние месяцы, цвет выполнения плана:
// node --test src/lib/manage.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  isActive,
  issueHref,
  issueNumber,
  issueStatuses,
  issueUrgencies,
  monthParam,
  percentTone,
  shiftMonth,
  statusFilters,
  statusLabels,
  statusTone,
  urgencyLabels,
  urgencyTone,
} from "./manage.ts";

test("у каждой срочности и состояния есть подпись и цвет", () => {
  for (const u of issueUrgencies) {
    assert.ok(urgencyLabels[u], u);
    assert.ok(urgencyTone[u], u);
  }
  for (const s of issueStatuses) {
    assert.ok(statusLabels[s], s);
    assert.ok(statusTone[s], s);
  }
  // Отборы состояния — те, что понимает сервер (active — по умолчанию, без параметра).
  assert.deepEqual(statusFilters.map((f) => f.value), ["open", "inprogress", "decided", "dropped", "closed", "all"]);
  assert.equal(isActive("Open"), true);
  assert.equal(isActive("InProgress"), true);
  assert.equal(isActive("Decided"), false);
  assert.equal(isActive("Dropped"), false);
});

test("месяц KPI из адреса", () => {
  assert.equal(monthParam("2026-11"), "2026-11-01");
  assert.equal(monthParam("2026-11-17"), "2026-11-01");
  assert.equal(monthParam("2026-13"), null);
  assert.equal(monthParam("ноябрь"), null);
  assert.equal(monthParam(undefined), null);
});

test("соседние месяцы через границу года", () => {
  assert.equal(shiftMonth("2026-01-01", -1), "2025-12-01");
  assert.equal(shiftMonth("2026-12-01", 1), "2027-01-01");
  assert.equal(shiftMonth("2026-06-01", 0), "2026-06-01");
});

test("цвет выполнения плана", () => {
  assert.equal(percentTone(null), "text-ink-3");
  assert.equal(percentTone(100), "text-ok");
  assert.equal(percentTone(85), "text-warn");
  assert.equal(percentTone(10), "text-bad");
});

test("ссылка и номер вопроса", () => {
  assert.equal(issueHref("a"), "/manage/issues/a");
  assert.equal(issueNumber(7), "№ 7");
});

// Процессы заявок по типам (lib/procurement-process.ts): node --test src/lib/procurement-process.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { activeAssignees, currentStep, dueText, levelText, missingRequired, needsComment, processActions, sortMySteps, versionNote, visibleSteps } from "./procurement-process.ts";

const can = (over = {}) => ({
  complete: false, partOnly: false, question: null, decide: false, return: false, returnTo: [], skip: false, delegate: false, assign: false, cancel: false,
  resume: false, missingDocuments: [], ...over,
});
const step = (over = {}) => ({
  id: "s1", seq: 1, nodeKey: "approve", kind: "approval", name: "Согласование", status: "Active", outcome: null, enteredAt: "2026-12-20T05:00:00Z",
  dueAt: null, overdue: false, waitUntil: null, finishedAt: null, finishedByName: null, comment: null, level: 0, levels: 1, rule: null, assignees: [], ...over,
});
const instance = (over = {}) => ({
  id: "i1", definitionId: "d1", definitionName: "Процесс", versionId: "v1", versionNumber: 2, publishedNumber: 2, status: "Running", error: null,
  startedAt: "2026-12-20T05:00:00Z", finishedAt: null, currentStepId: "s1", steps: [step()], decisions: [], events: [], responsible: [], can: can(), graph: {},
  version: 7, ...over,
});

test("кнопки этапа: согласующий — согласовать, отказать, вернуть; без выхода «возврат» — без возврата", () => {
  assert.deepEqual(processActions(instance({ can: can({ decide: true, return: true, cancel: true }) })), ["approve", "reject", "returnBack", "cancel"]);
  assert.deepEqual(processActions(instance({ can: can({ decide: true }) })), ["approve", "reject"]);
  assert.deepEqual(processActions(instance()), []);
});

test("кнопки этапа: проверка — «Да»/«Нет», задача — «Выполнить», ожидание — «Проверить сейчас»", () => {
  const check = instance({ steps: [step({ kind: "check" })], can: can({ complete: true, question: "Нужен монтаж?", skip: true, delegate: true }) });
  assert.deepEqual(processActions(check), ["yes", "no", "skip", "delegate"]);
  const task = instance({ steps: [step({ kind: "task" })], can: can({ complete: true, returnTo: [{ key: "ask", name: "Проверка" }], assign: true }) });
  assert.deepEqual(processActions(task), ["complete", "returnTo", "assign"]);
  assert.deepEqual(processActions(instance({ steps: [step({ kind: "payment" })] })), ["check"]);
  // Документ: сервер разрешает «выполнить» (проверить и пройти) — вторая кнопка «проверить» не нужна.
  assert.deepEqual(processActions(instance({ steps: [step({ kind: "document" })], can: can({ complete: true }) })), ["complete"]);
});

test("кнопки: процесс с ошибкой — только «Возобновить» (тому, кто назначает), завершённый — ничего", () => {
  assert.deepEqual(processActions(instance({ status: "Error", can: can({ resume: true, cancel: true }) })), ["resume"]);
  assert.deepEqual(processActions(instance({ status: "Error" })), []);
  assert.deepEqual(processActions(instance({ status: "Completed", currentStepId: null, can: can({ cancel: true }) })), []);
});

test("комментарий обязателен для отказа, возврата и отмены", () => {
  assert.deepEqual(["approve", "reject", "returnBack", "returnTo", "cancel", "complete", "skip"].filter(needsComment), ["reject", "returnBack", "returnTo", "cancel"]);
});

test("текущий этап, видимые этапы без автоматических, исполнители текущего уровня", () => {
  const steps = [
    step({ id: "a", seq: 1, kind: "start", status: "Done" }),
    step({ id: "b", seq: 2, kind: "action", status: "Done" }),
    step({ id: "c", seq: 3, kind: "task", status: "Done" }),
    step({ id: "d", seq: 4, kind: "approval", status: "Active", level: 1, levels: 2,
      assignees: [
        { id: "x1", userId: "u1", name: "Руководитель", status: "Done", level: 0 },
        { id: "x2", userId: "u2", name: "Директор", status: "Active", level: 1 },
        { id: "x3", userId: "u3", name: "Снят", status: "Removed", level: 1 },
      ] }),
  ];
  const p = instance({ steps, currentStepId: "d" });
  assert.equal(currentStep(p).id, "d");
  assert.deepEqual(visibleSteps(p).map((s) => s.id), ["c", "d"]);
  assert.deepEqual(activeAssignees(steps[3]).map((a) => a.name), ["Директор"]);
  assert.equal(levelText(steps[3]), "уровень 2 из 2");
  assert.equal(levelText(step({ levels: 1 })), null);
  assert.equal(currentStep(instance({ currentStepId: null })), null);
});

test("срок этапа: до … или просрочен с … (по Ташкенту); у пройденного — нет", () => {
  const now = Date.parse("2026-12-22T10:00:00Z");
  assert.deepEqual(dueText(step({ dueAt: "2026-12-24T09:00:00Z" }), now), { text: "до 24.12.2026 14:00", key: "до {date}", date: "24.12.2026 14:00", overdue: false });
  assert.deepEqual(dueText(step({ dueAt: "2026-12-21T09:00:00Z" }), now), { text: "просрочен с 21.12.2026 14:00", key: "просрочен с {date}", date: "21.12.2026 14:00", overdue: true });
  assert.equal(dueText(step({ dueAt: "2026-12-21T09:00:00Z", status: "Done" }), now), null);
  assert.equal(dueText(step(), now), null);
});

test("версия процесса: заявка идёт по старой — подсказка, по текущей — нет", () => {
  assert.equal(versionNote({ versionNumber: 1, publishedNumber: 3 }), "Заявка идёт по версии 1 процесса (сейчас опубликована 3)");
  assert.equal(versionNote({ versionNumber: 3, publishedNumber: 3 }), null);
  assert.equal(versionNote({ versionNumber: 3, publishedNumber: null }), null);
});

test("обязательные поля типа: чего не хватает — подписями, по порядку настроек", () => {
  const draft = { clientId: null, equipmentId: null, supplierId: "s", desiredDate: "", reason: " ", prices: [100, null], files: 0 };
  const type = { requiredFields: ["client", "supplier", "reason", "estimated_price", "attachment", "desired_date", "unknown"] };
  assert.deepEqual(missingRequired(type, draft), ["Клиент", "Обоснование", "Ориентировочная цена позиций", "Файл или фото", "Желаемая дата"]);
  const full = { clientId: "c", equipmentId: "e", supplierId: "s", desiredDate: "2026-12-30", reason: "ремонт", prices: [100, 5], files: 1 };
  assert.deepEqual(missingRequired({ requiredFields: ["client", "equipment", "supplier", "reason", "estimated_price", "attachment", "desired_date"] }, full), []);
  assert.deepEqual(missingRequired({ requiredFields: ["estimated_price"] }, { ...full, prices: [] }), ["Ориентировочная цена позиций"]);
});

test("«Мои этапы»: просроченные первыми, затем по сроку, без срока — в конце", () => {
  const rows = [
    { id: 1, overdue: false, dueAt: null, enteredAt: "2026-12-01T00:00:00Z" },
    { id: 2, overdue: false, dueAt: "2026-12-25T00:00:00Z", enteredAt: "2026-12-02T00:00:00Z" },
    { id: 3, overdue: true, dueAt: "2026-12-20T00:00:00Z", enteredAt: "2026-12-03T00:00:00Z" },
    { id: 4, overdue: false, dueAt: "2026-12-23T00:00:00Z", enteredAt: "2026-12-04T00:00:00Z" },
  ];
  assert.deepEqual(sortMySteps(rows).map((r) => r.id), [3, 4, 2, 1]);
});

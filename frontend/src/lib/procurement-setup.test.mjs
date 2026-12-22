// Настройки закупок и конструктор процесса (lib/procurement-setup.ts): node --test src/lib/procurement-setup.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  addNode,
  asGraph,
  assigneeText,
  conditionSize,
  connect,
  dueSummary,
  exitsFor,
  freeSpot,
  indexProblems,
  kindTitleKey,
  moveNodes,
  newAssignee,
  nextKey,
  openExits,
  percentTotal,
  removeNode,
  startViewport,
  stepList,
} from "./procurement-setup.ts";

const kinds = [
  { kind: "start", title: "Начало", description: "", exits: ["next"], blocking: false },
  { kind: "task", title: "Рабочий этап", description: "", exits: ["next"], blocking: true },
  { kind: "check", title: "Проверка", description: "", exits: ["yes", "no"], blocking: true },
  { kind: "approval", title: "Согласование", description: "", exits: ["approved", "rejected"], blocking: true },
  { kind: "end", title: "Завершение", description: "", exits: [], blocking: true },
  { kind: "cancel", title: "Отмена процесса", description: "", exits: [], blocking: true },
];

const graph = () => ({
  nodes: [
    { key: "start", kind: "start", name: "Начало", x: 0, y: 0 },
    { key: "approve", kind: "approval", name: "Согласование", x: 0, y: 100, approval: { source: "rules" } },
    { key: "buy", kind: "task", name: "Закупить", x: 0, y: 200, assignees: [] },
    { key: "end", kind: "end", name: "Готово", x: 0, y: 300 },
    { key: "cancel", kind: "cancel", name: "Отказ", x: 200, y: 200 },
  ],
  edges: [
    { key: "e1", from: "start", to: "approve", kind: "next" },
    { key: "e2", from: "approve", to: "cancel", kind: "rejected" },
    { key: "e3", from: "approve", to: "buy", kind: "approved" },
    { key: "e4", from: "buy", to: "end", kind: "next" },
  ],
});

const catalog = {
  workflow: {
    module: "procurement",
    fields: [
      { code: "request.amount", title: "Сумма закупки", type: "money" },
      { code: "order.responsible", title: "Ответственный за заказ", type: "user" },
    ],
    events: [],
    actions: [],
    slots: [{ code: "director", title: "Директор" }],
  },
  users: [{ value: "u1", title: "Иванов" }],
  roles: [{ value: "r1", title: "Снабжение" }],
  permissions: [{ value: "procurement.assign", title: "Назначать ответственных" }],
};

test("выходы: у согласования есть ещё «На доработку», у завершения — нет", () => {
  assert.deepEqual(exitsFor("approval", kinds), ["approved", "rejected", "returned"]);
  assert.deepEqual(exitsFor("check", kinds), ["yes", "no"]);
  assert.deepEqual(exitsFor("end", kinds), []);
  assert.deepEqual(exitsFor("unknown", kinds), []);
});

test("ключ: свободный номер, только допустимые символы", () => {
  assert.equal(nextKey("task", ["task_1", "task_2"]), "task_3");
  assert.equal(nextKey("task", ["task_2"]), "task_1");
  assert.equal(nextKey("Этап!", []), "step_1");
  assert.match(nextKey("a".repeat(50), []), /^[a-z0-9_-]{1,40}$/);
});

test("новый этап: ключ по виду, настройки по умолчанию, место округлено", () => {
  const { graph: g, key } = addNode(graph(), "check", "Проверка", 10.6, 20.2);
  assert.equal(key, "check_1");
  const node = g.nodes.find((n) => n.key === key);
  assert.deepEqual(node, { key: "check_1", kind: "check", name: "Проверка", x: 11, y: 20, assignees: [], question: "" });
  assert.deepEqual(addNode(graph(), "payment", "Оплата", 0, 0).graph.nodes.at(-1).payment, { party: "supplier", await: "none" });
});

test("связь заменяет прежнюю с того же выхода; в себя и в начало — нельзя", () => {
  const replaced = connect(graph(), kinds, "approve", "rejected", "end");
  assert.equal(replaced.error, null);
  const rejected = replaced.graph.edges.filter((e) => e.from === "approve" && e.kind === "rejected");
  assert.equal(rejected.length, 1);
  assert.equal(rejected[0].to, "end");
  assert.ok(!replaced.graph.edges.some((e) => e.key === "e2"));
  assert.equal(new Set(replaced.graph.edges.map((e) => e.key)).size, replaced.graph.edges.length);

  assert.match(connect(graph(), kinds, "buy", "next", "buy").error, /сам с собой/);
  assert.match(connect(graph(), kinds, "buy", "next", "start").error, /В начало/);
  assert.match(connect(graph(), kinds, "buy", "yes", "end").error, /нет такого выхода/);
  const returned = connect(graph(), kinds, "approve", "returned", "buy");
  assert.equal(returned.error, null);
});

test("свободные выходы: «На доработку» не обязателен", () => {
  assert.deepEqual(openExits(graph(), kinds, "approve"), []);
  const g = graph();
  g.edges = g.edges.filter((e) => e.key !== "e2");
  assert.deepEqual(openExits(g, kinds, "approve"), ["rejected"]);
});

test("удаление этапа убирает его связи и возвраты на него", () => {
  const g = graph();
  g.nodes[1] = { ...g.nodes[1], returnTo: ["buy"] };
  const after = removeNode(g, "buy");
  assert.ok(!after.nodes.some((n) => n.key === "buy"));
  assert.ok(!after.edges.some((e) => e.from === "buy" || e.to === "buy"));
  assert.deepEqual(after.nodes.find((n) => n.key === "approve").returnTo, []);
});

test("перемещение округляет и не трогает остальные этапы", () => {
  const g = moveNodes(graph(), { buy: { x: 15.4, y: 99.6 } });
  assert.deepEqual([g.nodes[2].x, g.nodes[2].y], [15, 100]);
  assert.deepEqual([g.nodes[0].x, g.nodes[0].y], [0, 0]);
});

test("ошибки проверки — по этапам, по связям и общие", () => {
  const index = indexProblems([
    { node: "buy", edge: null, message: "назначьте исполнителей" },
    { node: "buy", message: "срок" },
    { node: null, edge: "e4", message: "связь" },
    { node: null, edge: null, message: "Нет завершения процесса." },
  ]);
  assert.deepEqual(index.nodes.get("buy"), ["назначьте исполнителей", "срок"]);
  assert.deepEqual(index.edges.get("e4"), ["связь"]);
  assert.deepEqual(index.general, ["Нет завершения процесса."]);
});

test("список этапов: от начала, ветка «согласовано» раньше «отклонено», недостижимые — в конце без номера", () => {
  const g = graph();
  g.nodes.push({ key: "lost", kind: "task", name: "Забытый", x: 0, y: 0 });
  g.nodes[1] = { ...g.nodes[1], returnTo: ["buy"] };
  const list = stepList(g);
  assert.deepEqual(list.map((s) => s.node.key), ["start", "approve", "buy", "cancel", "end", "lost"]);
  assert.deepEqual(list.map((s) => s.number), [1, 2, 3, 4, 5, null]);
  assert.deepEqual(list[1].exits.map((e) => [e.kind, e.toName, e.toNumber]), [["approved", "Закупить", 3], ["rejected", "Отказ", 4]]);
  assert.deepEqual(list[1].returnTo, ["Закупить"]);
  assert.deepEqual(stepList({ nodes: [{ key: "a", kind: "task", x: 0, y: 0 }], edges: [] }).map((s) => s.number), [null]);
});

test("исполнитель: подпись и имя из каталога, неизвестный сотрудник — понятная пометка", () => {
  assert.deepEqual(assigneeText({ kind: "user", userId: "u1", role: "main" }, catalog), { key: "{name}", name: "Иванов" });
  assert.deepEqual(assigneeText({ kind: "user", userId: "gone", role: "main" }, catalog).name, "сотрудник отключён или не выбран");
  assert.deepEqual(assigneeText({ kind: "role", roleId: "r1", role: "co" }, catalog), { key: "роль «{name}»", name: "Снабжение" });
  assert.deepEqual(assigneeText({ kind: "slot", slot: "director", role: "main" }, catalog), { key: "{name}", name: "Директор" });
  assert.deepEqual(assigneeText({ kind: "field", field: "order.responsible", role: "main" }, catalog).name, "Ответственный за заказ");
  assert.equal(assigneeText({ kind: "department_head", role: "main" }, catalog).key, "Руководитель отдела заявки");
});

test("новый исполнитель берёт первое значение каталога; поле — только сотрудник", () => {
  assert.deepEqual(newAssignee("user", catalog), { kind: "user", userId: "u1", role: "main" });
  assert.deepEqual(newAssignee("field", catalog, "backup"), { kind: "field", field: "order.responsible", role: "backup" });
  assert.deepEqual(newAssignee("initiator", catalog), { kind: "initiator", role: "main" });
});

test("срок этапа коротко", () => {
  assert.equal(dueSummary({}), null);
  assert.deepEqual(dueSummary({ dueDays: 2, businessDays: true }), { key: "{d} раб. дн.", vars: { d: 2 } });
  assert.deepEqual(dueSummary({ dueDays: 1, dueHours: 4 }), { key: "{d} дн. {h} ч", vars: { d: 1, h: 4 } });
  assert.deepEqual(dueSummary({ dueHours: 6 }), { key: "{h} ч", vars: { h: 6 } });
});

test("условие: число сравнений во вложенных группах", () => {
  assert.equal(conditionSize(null), 0);
  assert.equal(conditionSize({ all: [] }), 0);
  assert.equal(conditionSize({ all: [{ field: "a", op: "gt", value: 1 }, { any: [{ field: "b", op: "is_true" }, { field: "c", op: "empty" }] }] }), 3);
});

test("сумма процентов частей оплаты; схема из ответа сервера", () => {
  assert.equal(percentTotal([{ percent: 33.33 }, { percent: 33.33 }, { percent: 33.34 }, { amount: 100, percent: null }]), 100);
  assert.deepEqual(asGraph(null), { nodes: [], edges: [] });
  assert.deepEqual(asGraph({ nodes: [{ key: "a" }] }), { nodes: [{ key: "a" }], edges: [] });
});

test("название вида этапа: «Ожидание» со своим контекстом, остальные — из каталога", () => {
  const kinds = [
    { kind: "task", title: "Рабочий этап", description: "", exits: ["next"], blocking: true },
    { kind: "wait", title: "Ожидание", description: "", exits: ["next"], blocking: true },
  ];
  assert.equal(kindTitleKey("task", kinds), "Рабочий этап");
  assert.equal(kindTitleKey("wait", kinds), "этап::Ожидание");
  assert.equal(kindTitleKey("unknown", kinds), "unknown");
});

test("начальный вид схемы: короткая — целиком, длинная — с начала в читаемом масштабе", () => {
  const box = { width: 1000, height: 600 };
  const short = startViewport({ x: 0, y: 0, width: 520, height: 400 }, box);
  assert.equal(short.zoom, 1);
  assert.equal(short.x, 240);
  assert.equal(short.y, 100);
  const long = startViewport({ x: -20, y: 10, width: 820, height: 1600 }, box);
  assert.equal(long.zoom, 0.85);
  assert.equal(long.y, 40 - 10 * 0.85);
  assert.ok(long.x > 0, "узкая длинная схема — по центру");
  const wide = startViewport({ x: 0, y: 0, width: 3000, height: 2000 }, box);
  assert.equal(wide.zoom, 0.6);
  assert.equal(wide.x, 40);
});

test("новый этап — на свободное место правее занятых", () => {
  const graph = { nodes: [{ key: "a", kind: "task", x: 0, y: 0 }, { key: "b", kind: "task", x: 260, y: 40 }], edges: [] };
  assert.deepEqual(freeSpot(graph, {}, 500, 500), { x: 500, y: 500 }, "место свободно — как есть");
  assert.deepEqual(freeSpot(graph, {}, 10, 20), { x: 260 + 220 + 24, y: 20 }, "сдвиг за оба этапа");
  assert.deepEqual(freeSpot(graph, { a: { width: 100, height: 50 } }, 10, 20).x, 260 + 220 + 24, "измеренный размер учитывается");
  assert.deepEqual(freeSpot(graph, { a: { width: 100, height: 50 }, b: { width: 100, height: 50 } }, 10, 200), { x: 10, y: 200 });
});

test("уведомления: сдвиг только у событий сроков, подсказка и значение по умолчанию", async () => {
  const { hasOffset, offsetHint } = await import("./procurement-setup.ts");
  assert.equal(hasOffset("payment.due_soon"), true);
  assert.equal(hasOffset("request.created"), false);
  assert.equal(offsetHint("payment.due_soon").fallback, 3);
  assert.equal(offsetHint("payment.overdue").fallback, 0);
  assert.equal(offsetHint("approval.waiting"), null);
});

test("правило: пустое условие — без условия", async () => {
  const { emptyCondition } = await import("./procurement-setup.ts");
  assert.equal(emptyCondition(null), true);
  assert.equal(emptyCondition({ all: [] }), true);
  assert.equal(emptyCondition({ all: [{ any: [] }] }), true);
  assert.equal(emptyCondition({ all: [{ field: "request.amount", op: "gt", value: 5 }] }), false);
});

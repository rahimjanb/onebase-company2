// «Обзор» → «Кадры: нехватка и замены» (lib/dashboard-staffing.ts): node --test src/lib/dashboard-staffing.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { barOf, descend, monthLong, monthShort, replacementRows, shortageOf, staffingOf } from "./dashboard-staffing.ts";

let seq = 0;
/** Узел как в ответе /api/hr/org: own — свои ставки, total — свои + подчинённые (считаем как сервер). */
function node(kind, title, own = [0, 0, 0], children = [], extra = {}) {
  const [positions, filled, vacancies] = own;
  const total = children.reduce(
    (s, c) => ({ positions: s.positions + c.total.positions, filled: s.filled + c.total.filled, vacancies: s.vacancies + c.total.vacancies }),
    { positions, filled, vacancies },
  );
  return {
    id: `n${++seq}`, parentId: null, kind, title, tag: null, personName: null, meta: null, tone: "accent", own: { positions, filled, vacancies }, total,
    regions: 0, regionsWithoutSvr: 0, pms: 0, sortOrder: 0, departmentId: null, departmentName: null, employeeId: null, updatedAt: null, children, ...extra,
  };
}
const region = (title, own, person = null) => node("region", title, own, [], { personName: person });

function tree() {
  seq = 0;
  const pm1 = node("pm", "PM 1", [1, 1, 0], [
    region("Ташкент город", [27, 14, 4], "Мухлиса"),
    region("Чирчик", [8, 0, 6]),
    region("Кибрай", [1, 1, 0]),
  ], { personName: "Аваз", meta: "Ташкент · Ташобласть" });
  const pm3 = node("pm", "PM 3", [1, 1, 0], [region("Термез", [13, 9, 2]), region("Карши", [8, 6, 0], "Ахрор")], { meta: "Юг" });
  const nets = node("group", "Сети и операции", [0, 0, 0], [
    node("role", "КАМ — сети", [1, 1, 0], [node("role", "Мерчендайзеры", [4, 0, 4])]),
    node("role", "Логист-байер", [1, 1, 0], [], { personName: "Озод" }),
  ]);
  const rop = node("head", "РОП · руководитель отдела продаж", [1, 1, 0], [pm1, pm3, nets], { personName: "Testov Test" });
  const sales = node("director", "Коммерческий директор", [0, 0, 0], [rop, node("role", "Аналитик-сверщик", [1, 1, 0], [], { personName: "Санъат" })], {
    personName: "Улугбек", departmentName: "Продажи",
  });
  const finance = node("director", "Финансовый директор", [0, 0, 0], [], { personName: "Аятулла", departmentName: "Финансы" });
  const hr = node("director", "HR-директор", [0, 0, 0], [], { personName: "Муниса", departmentName: "HR" });
  const root = [finance, sales, hr];
  const totals = root.reduce((s, r) => ({ positions: s.positions + r.total.positions, filled: s.filled + r.total.filled, vacancies: s.vacancies + r.total.vacancies }),
    { positions: 0, filled: 0, vacancies: 0 });
  return { root, totals, regions: 5, regionsWithoutSvr: 2, updatedAt: null, canEdit: true };
}

test("итоги: нехватка, в подборе, без вакансии, регионы без СВР, незаполненные отделы", () => {
  const s = staffingOf(tree());
  assert.deepEqual([s.positions, s.filled, s.shortage, s.vacancies, s.withoutVacancy, s.vacanciesOver], [67, 36, 31, 16, 15, false]);
  assert.deepEqual(s.regionsWithoutSvr.map((r) => r.name), ["Чирчик", "Кибрай", "Термез"]);
  assert.deepEqual(s.unfilled.map((u) => u.name), ["Финансы", "HR"]);
  assert.equal(s.noStructure, false);
});

test("отдел: нехватка делится на уровне РОП, строки — PM и пул мерчендайзеров, сумма строк = нехватке отдела", () => {
  const [sales] = staffingOf(tree()).departments;
  assert.equal(sales.name, "Продажи");
  assert.equal(sales.head, "РОП Testov Test");
  assert.deepEqual([sales.positions, sales.filled, sales.shortage], [67, 36, 31]);
  assert.deepEqual(sales.units.map((u) => [u.name, u.shortage, u.recruiting, u.notOpened]), [
    ["PM 1 — Ташкент · Ташобласть", 21, 10, 11],
    ["PM 3 — Юг", 6, 2, 4],
    ["Мерчендайзеры", 4, 4, 0],
  ]);
  assert.equal(sales.units.reduce((s, u) => s + u.shortage, 0), sales.shortage);
  // PM без ФИО — «ФИО не указано»; пул ставок — подпись того, чей он.
  assert.deepEqual([sales.units[1].person, sales.units[1].personMissing], [null, true]);
  assert.deepEqual([sales.units[2].person, sales.units[2].personMissing], ["КАМ — сети", false]);
  assert.equal(sales.more, 0);
});

test("свои пустые ставки уровня — отдельной строкой; больше 6 строк — «ещё N»", () => {
  const t = tree();
  const rop = t.root[1].children[0];
  rop.own = { positions: 2, filled: 1, vacancies: 0 };
  rop.total = { ...rop.total, positions: rop.total.positions + 1 };
  t.root[1].total = { ...t.root[1].total, positions: t.root[1].total.positions + 1 };
  t.totals = { ...t.totals, positions: t.totals.positions + 1 };
  const [sales] = staffingOf(t).departments;
  assert.ok(sales.units.some((u) => u.name.startsWith("РОП") && u.shortage === 1));
  assert.equal(sales.units.reduce((s, u) => s + u.shortage, 0), sales.shortage);

  const many = Array.from({ length: 8 }, (_, i) => region(`Р${i}`, [i + 1, 0, 0], "СВР"));
  const wide = node("director", "Директор", [0, 0, 0], many, { departmentName: "Склад" });
  const d = staffingOf({ root: [wide], totals: wide.total, regions: 8, regionsWithoutSvr: 0, updatedAt: null, canEdit: false }).departments[0];
  assert.deepEqual([d.units.length, d.more, d.units[0].shortage], [6, 2, 8]);
});

test("вакансий больше, чем пустых ставок — «без вакансии» 0; нет ставок нигде — блок одной плашкой", () => {
  const r = region("Нукус", [5, 4, 3], "Жавлон");
  const d = node("director", "Директор", [0, 0, 0], [r], { departmentName: "Продажи" });
  const s = staffingOf({ root: [d], totals: d.total, regions: 1, regionsWithoutSvr: 0, updatedAt: null, canEdit: true });
  assert.deepEqual([s.shortage, s.withoutVacancy, s.vacanciesOver], [1, 0, true]);
  const empty = node("director", "Финансовый директор", [0, 0, 0], [], { departmentName: "Финансы" });
  assert.equal(staffingOf({ root: [empty], totals: empty.total, regions: 0, regionsWithoutSvr: 0, updatedAt: null, canEdit: true }).noStructure, true);
});

test("спуск, полоса, нехватка не бывает отрицательной", () => {
  const t = tree();
  assert.equal(descend(t.root[1]).node.title, "РОП · руководитель отдела продаж");
  assert.equal(shortageOf({ positions: 3, filled: 5, vacancies: 0 }), 0);
  const [sales] = staffingOf(t).departments;
  const bar = barOf(sales.units[0], 21);
  assert.deepEqual([Math.round(bar.recruiting), Math.round(bar.notOpened)], [48, 52]);
  assert.deepEqual(barOf(sales.units[2], 21).notOpened, 0);
});

test("на замену: без оставленных, худшие сверху, проценты по месяцам, заявка", () => {
  const month = (m, e) => ({ year: 2026, month: m, planKg: 100, factKg: e * 100, execution: e, visits: 0, orders: 0, revenue: 0 });
  const cand = (id, name, ex, extra = {}) => ({
    agentId: id, name, regionId: null, regionName: "Бекобод", supervisor: null, directionName: "PM 1", manager: null,
    months: ex.map((e, i) => month(9 + i, e)), avgExecution: ex.reduce((a, b) => a + b, 0) / ex.length, status: "new", decisions: [], assignees: [],
    orgNodeId: null, orgNodeTitle: null, request: null, ...extra,
  });
  const rows = replacementRows({
    available: true, reason: null, months: ["2026-09", "2026-10", "2026-11"], threshold: 0.3, canConfirm: true, canRequest: true,
    candidates: [
      cand(1, "Шерзод Каримов", [0.22, 0.18, 0.25]),
      cand(2, "Тест Тестов", [0.09, 0.14, 0.26], { status: "requested", request: { id: "r", number: 4, status: "Submitted", source: "system", vacancyId: null, vacancyNumber: null, vacancyStatus: null } }),
      cand(3, "Оставленный", [0.1, 0.1, 0.1], { status: "kept" }),
    ],
  });
  assert.deepEqual(rows.map((r) => r.name), ["Тест Тестов", "Шерзод Каримов"]);
  assert.deepEqual(rows[1].months, [{ key: "2026-09", pct: 22 }, { key: "2026-10", pct: 18 }, { key: "2026-11", pct: 25 }]);
  assert.deepEqual([rows[0].initials, rows[0].requested, rows[1].requested], ["ТТ", true, false]);
  assert.deepEqual([monthShort("2026-09"), monthLong("2026-11"), monthLong("2026-12")], ["Сен", "ноябрь", "декабрь"]);
});

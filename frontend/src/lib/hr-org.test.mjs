// HR → «Оргструктура» (lib/hr-org.ts): node --test src/lib/hr-org.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  ancestors,
  dativeRole,
  deepChild,
  defaultDirector,
  defaultOpenPm,
  fillPct,
  fillTone,
  initials,
  metaLine,
  needsPerson,
  nodeLabel,
  nodeLink,
  openVacancyLabel,
  pmSubtitle,
  regionsWithoutSvr,
  subordinatesLabel,
  unopened,
  vacancyBreakdown,
  withoutVacancies,
  orgRows,
  pathTo,
  searchOrg,
  visibleIds,
} from "./hr-org.ts";

let seq = 0;
function node(kind, title, own, children = [], extra = {}) {
  const total = children.reduce(
    (s, c) => ({ positions: s.positions + c.total.positions, filled: s.filled + c.total.filled, vacancies: s.vacancies + c.total.vacancies }),
    { ...own },
  );
  const sum = (f) => children.reduce((s, c) => s + c[f], 0);
  return {
    id: `n${++seq}`,
    parentId: null,
    kind,
    title,
    tag: null,
    personName: null,
    meta: null,
    tone: "accent",
    own,
    total,
    regions: (kind === "region" ? 1 : 0) + sum("regions"),
    regionsWithoutSvr: (kind === "region" && !extra.personName ? 1 : 0) + sum("regionsWithoutSvr"),
    pms: (kind === "pm" ? 1 : 0) + sum("pms"),
    sortOrder: 0,
    departmentId: null,
    departmentName: null,
    employeeId: null,
    updatedAt: null,
    children,
    ...extra,
  };
}
const s = (positions, filled, vacancies) => ({ positions, filled, vacancies });

function sample() {
  const tashkent = node("region", "Ташкент город", s(27, 14, 4), [], { personName: "Мухлиса Мирзахматова" });
  const chirchik = node("region", "Чирчик", s(8, 0, 6));
  const kokand = node("region", "Коканд", s(11, 7, 1), [], { personName: "Илёсхон Собиров" });
  const pm1 = node("pm", "PM 1", s(1, 1, 0), [tashkent, chirchik], { tag: "PM1", personName: "Аваз", meta: "Ташкент · Ташобласть · Сырдарья" });
  const pm2 = node("pm", "PM 2", s(1, 1, 0), [kokand], { tag: "PM2", personName: "Бунёд", meta: "Долина" });
  const merch = node("role", "Мерчендайзеры", s(4, 0, 4));
  const kam = node("role", "КАМ — сети", s(1, 1, 0), [merch], { meta: "Корзинка, Макро, Хавас" });
  const ops = node("group", "Сети и операции", s(0, 0, 0), [kam], { meta: "Прямое подчинение РОП" });
  const rop = node("head", "РОП · руководитель отдела продаж", s(1, 1, 0), [pm1, pm2, ops], { personName: "Testov Test", meta: "сети, логистика, RITM" });
  const analyst = node("role", "Аналитик-сверщик", s(1, 1, 0), [], { personName: "Санъат" });
  const commercial = node("director", "Коммерческий директор", s(0, 0, 0), [rop, analyst], { personName: "Улугбек" });
  const finance = node("director", "Финансовый директор", s(0, 0, 0), [], { personName: "Аятулла" });
  return { root: [finance, commercial], finance, commercial, rop, pm1, pm2, tashkent, chirchik, kokand, ops, kam, merch, analyst };
}

test("цвет полоски: 85% и выше — зелёный, 50–84% — оранжевый, ниже 50% — красный, без ставок — без цвета", () => {
  assert.equal(fillTone(s(27, 23, 0)), "ok");
  assert.equal(fillTone(s(20, 17, 0)), "ok");
  assert.equal(fillTone(s(27, 14, 4)), "warn");
  assert.equal(fillTone(s(2, 1, 0)), "warn");
  assert.equal(fillTone(s(69, 26, 22)), "bad");
  assert.equal(fillTone(s(8, 0, 6)), "bad");
  assert.equal(fillTone(s(0, 0, 0)), "none");
  assert.equal(fillPct(s(228, 145, 31)), 64);
  assert.equal(fillPct(s(0, 0, 0)), null);
});

test("кому подчиняются — дательный падеж роли, аббревиатуры как есть", () => {
  assert.equal(dativeRole("Коммерческий директор"), "коммерческому директору");
  assert.equal(dativeRole("РОП · руководитель отдела продаж"), "РОП");
  assert.equal(dativeRole("РОП экспорта"), "РОП экспорта");
  assert.equal(dativeRole("HR-директор"), "HR-директору");
  assert.equal(dativeRole("Директор маркетинга"), "директору маркетинга");
  assert.equal(dativeRole("Финансовый директор"), "финансовому директору");
  assert.equal(dativeRole("КАМ — сети"), "КАМ");
  assert.equal(dativeRole("PM 1"), "PM 1");
  assert.equal(dativeRole("Руководитель склада"), "руководителю склада");
});

test("ветка по умолчанию — директор с наибольшим числом ставок; уровнем ниже раскрывается РОП; на телефоне — PM с наибольшим числом вакансий", () => {
  const x = sample();
  assert.equal(defaultDirector(x.root), x.commercial);
  assert.equal(deepChild(x.commercial), x.rop);
  assert.equal(deepChild(x.finance), null);
  assert.equal(defaultOpenPm(x.rop), x.pm1.id);
});

test("подпись РОП: число PM и регионов считается, обязанности — из расписания", () => {
  const x = sample();
  assert.equal(metaLine(x.rop), "2 PM · 3 региона · сети, логистика, RITM");
  assert.equal(metaLine(x.pm1), "Ташкент · Ташобласть · Сырдарья");
});

test("поиск по ФИО, региону, метке PM и территории; путь раскрывает всех руководителей", () => {
  const x = sample();
  assert.deepEqual(searchOrg(x.root, "мухлиса").map((n) => n.id), [x.tashkent.id]);
  assert.deepEqual(searchOrg(x.root, "  ЧИРЧИК ").map((n) => n.id), [x.chirchik.id]);
  assert.deepEqual(searchOrg(x.root, "pm2").map((n) => n.id), [x.pm2.id]);
  assert.deepEqual(searchOrg(x.root, "Долина").map((n) => n.id), [x.pm2.id]);
  assert.deepEqual(searchOrg(x.root, "Илесхон").map((n) => n.id), [x.kokand.id]);
  assert.deepEqual(searchOrg(x.root, "ч"), []);
  assert.deepEqual(pathTo(x.root, x.chirchik.id), [x.commercial.id, x.rop.id, x.pm1.id, x.chirchik.id]);
  assert.equal(pathTo(x.root, "нет"), null);
});

test("фильтры оставляют подходящие узлы и их руководителей", () => {
  const x = sample();
  assert.equal(visibleIds(x.root, "all"), null);
  const nosvr = visibleIds(x.root, "nosvr");
  assert.deepEqual([...nosvr].sort(), [x.commercial.id, x.rop.id, x.pm1.id, x.chirchik.id].sort());
  const vac = visibleIds(x.root, "vacancies");
  for (const n of [x.commercial, x.rop, x.pm1, x.tashkent, x.chirchik, x.pm2, x.kokand, x.ops, x.kam, x.merch]) assert.ok(vac.has(n.id), n.title);
  assert.ok(!vac.has(x.analyst.id));
  assert.ok(!vac.has(x.finance.id));
  const ops = visibleIds(x.root, "ops");
  assert.deepEqual([...ops].sort(), [x.commercial.id, x.rop.id, x.ops.id, x.kam.id, x.merch.id].sort());
});

test("«Список»: дерево с отступами; сортировка по колонке — плоско", () => {
  const x = sample();
  const rows = orgRows(x.root, null);
  assert.deepEqual(rows.slice(0, 4).map((r) => [r.node.title, r.depth]), [
    ["Финансовый директор", 0],
    ["Коммерческий директор", 0],
    ["РОП · руководитель отдела продаж", 1],
    ["PM 1", 2],
  ]);
  assert.equal(rows.find((r) => r.node === x.chirchik).path, "Коммерческий директор › РОП · руководитель отдела продаж › PM1");
  const byVac = orgRows(x.root, visibleIds(x.root, "nosvr"), "vacancies", true);
  assert.deepEqual(byVac.map((r) => r.node.title), ["Коммерческий директор", "РОП · руководитель отдела продаж", "PM 1", "Чирчик"]);
  const byPct = orgRows(x.root, null, "pct").map((r) => r.node.title);
  assert.equal(byPct[0], "Финансовый директор");
  assert.equal(byPct[1], "Чирчик");
});

test("кому нужен человек: директор, РОП, PM, одиночная ставка — да; группа и пул мерчендайзеров — нет; инициалы", () => {
  const x = sample();
  assert.ok(needsPerson(x.pm1));
  assert.ok(needsPerson(x.kam));
  assert.ok(!needsPerson(x.merch));
  assert.ok(!needsPerson(x.ops));
  assert.equal(initials("Testov Test"), "TT");
  assert.equal(initials("Санъат"), "С");
  assert.equal(initials("Улугбек (Азам), Фарход (Алам)"), "УФ");
  assert.equal(initials(null), "");
});

test("агенты на замену: оставленные не в работе, заявка и задача, отметки по регионам", async () => {
  const { activeReplacements, activeRequest, openTask, replacementsByNode } = await import("./hr-org.ts");
  const d = (action, extra = {}) => ({ id: action, action, reason: null, taskId: null, taskTitle: null, taskStatus: null, actor: null, at: "2026-12-08T10:00:00Z", year: 2026, month: 11, ...extra });
  const c = (agentId, status, orgNodeId, decisions = [], request = null) => ({ agentId, name: `ТП ${agentId}`, regionId: null, regionName: "Нукус", supervisor: null, directionName: null, manager: null, months: [], avgExecution: 0.1, status, decisions, assignees: [], orgNodeId, orgNodeTitle: null, request });
  const req = { id: "r", number: 7, status: "Approved", source: "system", vacancyId: "v", vacancyNumber: 3, vacancyStatus: "Open" };
  const recruiting = c(1, "recruiting", "n1", [d("task", { taskId: "t", taskStatus: "Done" })], req);
  const kept = c(2, "kept", "n1", [d("kept", { reason: "даём время" })]);
  const fresh = c(3, "new", "n2");
  const lost = c(4, "new", null);
  const tasked = c(5, "task", "n2", [d("task", { taskId: "t2", taskStatus: "New" })]);
  const list = [recruiting, kept, fresh, lost, tasked];
  assert.deepEqual(activeReplacements(list).map((x) => x.agentId), [1, 3, 4, 5]);
  assert.equal(activeRequest(recruiting)?.vacancyNumber, 3);
  assert.equal(activeRequest(fresh), null);
  assert.equal(openTask(recruiting), null);
  assert.equal(openTask(tasked)?.taskId, "t2");
  const byNode = replacementsByNode(list);
  assert.deepEqual([...byNode.keys()].sort(), ["n1", "n2"]);
  assert.deepEqual(byNode.get("n1").map((x) => x.agentId), [1]);
  assert.deepEqual(byNode.get("n2").map((x) => x.agentId), [3, 5]);
});

test("масштаб: шаги «−» и «+» в пределах 50–160%", async () => {
  const { zoomStep } = await import("./hr-org.ts");
  assert.equal(zoomStep(1, 1), 1.1);
  assert.equal(zoomStep(1, -1), 0.9);
  assert.equal(zoomStep(0.5, -1), 0.5);
  assert.equal(zoomStep(1.6, 1), 1.6);
  assert.equal(zoomStep(0.95, 1), 1);
  assert.equal(zoomStep(0.95, -1), 0.9);
});

test("панель: «Где нужны люди» спускается к PM РОП, мерчендайзеры — с подписью КАМ, по убыванию вакансий", () => {
  const { commercial, rop, pm1, pm2, kam, merch, tashkent, chirchik, kokand } = sample();
  const rows = vacancyBreakdown(commercial);
  assert.deepEqual(
    rows.map((r) => [r.node.title, r.via?.title ?? null, r.vacancies]),
    [
      ["PM 1", null, 10],
      ["Мерчендайзеры", "КАМ — сети", 4],
      ["PM 2", null, 1],
    ],
  );
  assert.equal(rows.reduce((s, r) => s + r.vacancies, 0), commercial.total.vacancies);
  assert.deepEqual(vacancyBreakdown(rop).map((r) => r.node), [pm1, merch, pm2]);
  assert.deepEqual(vacancyBreakdown(pm1).map((r) => [r.node, r.vacancies]), [[chirchik, 6], [tashkent, 4]]);
  assert.deepEqual(vacancyBreakdown(pm2).map((r) => r.node), [kokand]);
  assert.deepEqual(vacancyBreakdown(kam).map((r) => [r.node, r.via]), [[merch, null]]);
});

test("панель: свои вакансии уровня — отдельной строкой; без вакансий — пусто", () => {
  const region = node("region", "Карши", s(8, 6, 0), [], { personName: "Ахрор Назаров" });
  const pm = node("pm", "PM 5", s(1, 0, 1), [region], { personName: null, meta: "Восток" });
  assert.deepEqual(vacancyBreakdown(pm).map((r) => [r.node, r.own, r.vacancies]), [[pm, true, 1]]);
  assert.deepEqual(vacancyBreakdown(region), []);
  assert.deepEqual(withoutVacancies(pm), [region]);
});

test("панель: подписи PM, регионы без СВР, ставки без вакансии, руководители региона", () => {
  const { root, pm1, pm2, rop, commercial, chirchik } = sample();
  assert.equal(nodeLabel(pm1), "PM 1 — Аваз");
  assert.equal(pmSubtitle(pm1), "Ташкент · Ташобласть · Сырдарья");
  assert.equal(nodeLabel(pm2), "PM 2 — Долина");
  assert.equal(pmSubtitle(pm2), "Бунёд");
  const south = node("pm", "PM 3", s(1, 1, 0), [], { meta: "Юг" });
  assert.equal(nodeLabel(south), "PM 3 — Юг");
  assert.equal(pmSubtitle(south), null);
  assert.equal(nodeLabel(chirchik), "Чирчик");
  assert.deepEqual(regionsWithoutSvr(rop), [chirchik]);
  assert.equal(unopened(chirchik.own), 2);
  assert.equal(unopened(s(4, 4, 0)), 0);
  assert.equal(unopened(s(3, 1, 5)), 0);
  assert.deepEqual(ancestors(root, chirchik.id), [pm1, rop, commercial]);
  assert.deepEqual(ancestors(root, commercial.id), []);
  assert.equal(subordinatesLabel(1), "1 подчинённый");
  assert.equal(subordinatesLabel(3), "3 подчинённых");
  assert.equal(openVacancyLabel(0), "Открыть вакансию");
  assert.equal(openVacancyLabel(1), "Открыть вакансию");
  assert.equal(openVacancyLabel(2), "Открыть 2 вакансии");
  assert.equal(openVacancyLabel(5), "Открыть 5 вакансий");
  assert.equal(nodeLink("https://example.com", "a b"), "https://example.com/hr/org?node=a%20b");
});

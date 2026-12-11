// «Вакансии оргструктуры» (lib/org-vacancies.ts): node --test src/lib/org-vacancies.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { clampHeadcount, filterVacancies, groupVacancies, pathLine, rowsForNode, searchVacancies, vacancyCounts } from "./org-vacancies.ts";

const row = (nodeId, title, ancestorIds, path, vacancies, covered, extra = {}) => ({
  nodeId,
  kind: "region",
  title,
  tag: null,
  path,
  personName: null,
  positions: 10,
  filled: 5,
  vacancies,
  covered,
  free: Math.max(0, vacancies - covered),
  departmentId: "sales",
  department: "Продажи",
  position: `Торговый представитель (ТП) — ${title}`,
  city: title,
  requests: covered > 0 ? [{ id: `r-${nodeId}`, number: 1, kind: "New", status: "Submitted", headcount: covered }] : [],
  canRequest: true,
  ancestorIds,
  ...extra,
});

const chain = ["Коммерческий директор", "РОП · руководитель отдела продаж"];
const rows = [
  row("tash", "Ташкент город", ["cd", "rop", "pm1"], [...chain, "PM 1"], 4, 1, { personName: "Мухлиса Мирзахматова" }),
  row("chir", "Чирчик", ["cd", "rop", "pm1"], [...chain, "PM 1"], 6, 0),
  row("kok", "Коканд", ["cd", "rop", "pm2"], [...chain, "PM 2"], 1, 1),
  row("merch", "Мерчендайзеры", ["cd", "rop", "net", "kam"], [...chain, "Сети и операции", "КАМ — сети"], 4, 0, { kind: "role" }),
];

test("фильтры: без заявки — есть свободные ставки, в работе — есть заявки", () => {
  assert.deepEqual(filterVacancies(rows, "free").map((r) => r.nodeId), ["tash", "chir", "merch"]);
  assert.deepEqual(filterVacancies(rows, "work").map((r) => r.nodeId), ["tash", "kok"]);
  assert.deepEqual(vacancyCounts(rows), { free: 3, work: 2, all: 4 });
});

test("поиск — по узлу, руководителям и человеку на ставке, без учёта регистра и ё", () => {
  assert.deepEqual(searchVacancies(rows, "pm 2").map((r) => r.nodeId), ["kok"]);
  assert.deepEqual(searchVacancies(rows, "мухлиса").map((r) => r.nodeId), ["tash"]);
  assert.deepEqual(searchVacancies(rows, "сети").map((r) => r.nodeId), ["merch"]);
  assert.equal(searchVacancies(rows, "  ").length, 4);
});

test("переход из оргструктуры: узел и вся его ветка", () => {
  assert.deepEqual(rowsForNode(rows, "pm1").map((r) => r.nodeId), ["tash", "chir"]);
  assert.deepEqual(rowsForNode(rows, "kok").map((r) => r.nodeId), ["kok"]);
  assert.deepEqual(rowsForNode(rows, "rop").length, 4);
  assert.equal(rowsForNode(rows, null).length, 4);
  assert.equal(rowsForNode(rows, "unknown").length, 0);
});

test("группы — по непосредственному руководителю, в порядке расписания", () => {
  assert.deepEqual(
    groupVacancies(rows).map((g) => [g.title, g.rows.length]),
    [
      ["PM 1", 2],
      ["PM 2", 1],
      ["КАМ — сети", 1],
    ],
  );
  assert.equal(groupVacancies([row("x", "Директор", [], [], 1, 0)])[0].title, "Управляющая команда");
  assert.equal(pathLine(rows[0]), "Коммерческий директор › РОП · руководитель отдела продаж › PM 1");
});

test("сколько человек — от 1 до свободных ставок", () => {
  assert.equal(clampHeadcount("3", 4), 3);
  assert.equal(clampHeadcount("9", 4), 4);
  assert.equal(clampHeadcount("0", 4), 1);
  assert.equal(clampHeadcount("abc", 4), 1);
  assert.equal(clampHeadcount(2, 0), 1);
});

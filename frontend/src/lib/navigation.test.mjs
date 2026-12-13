// Доступ к отделам и разделам меню (lib/navigation.ts): node --test src/lib/navigation.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { canOpen, departmentCodes, departmentHref, departmentOpen, screenPermissions } from "./navigation.ts";

const open = (me) => departmentCodes.filter((code) => departmentOpen(code, screenPermissions(me), me.departments));

test("руководство (все отделы из /api/auth/me) видит все отделы", () => {
  const director = { permissions: ["users.manage", "work.tasks", "sales.read", "procurement.read", "finance.read"], departments: [...departmentCodes] };
  assert.deepEqual(open(director), [...departmentCodes]);
});

test("менеджер продаж: только «Продажи» — свой отдел, кнопка ведёт в CRM; чужие отделы не видны", () => {
  const seller = { permissions: ["crm.use", "goods.read", "work.tasks", "ai.agents.run", "files.read"], departments: ["sales"] };
  assert.deepEqual(open(seller), ["sales"]);
  assert.equal(departmentHref("sales", screenPermissions(seller)), "/crm");
  // Менеджер по оборудованию принимает сервисные заявки клиентов — ему открыт и раздел отдела «Сервис».
  assert.deepEqual(open({ ...seller, permissions: [...seller.permissions, "service.use"] }), ["sales", "service"]);
});

test("сервисный инженер: отдел «Сервис» ведёт в заявки сервиса", () => {
  const engineer = { permissions: ["service.use", "service.engineer", "goods.read", "work.tasks"], departments: ["service"] };
  assert.deepEqual(open(engineer), ["service"]);
  assert.equal(departmentHref("service", screenPermissions(engineer)), "/service");
});

test("свой раздел без задач отдела: кладовщик — «Снабжение», бухгалтер — «Финансы»", () => {
  assert.deepEqual(open({ permissions: ["procurement.warehouse"] }), ["supply"]);
  assert.deepEqual(open({ permissions: ["finance.read"], departments: [] }), ["finance"]);
  // Производства в этой версии нет: карточки отдела «Производство» нет.
  assert.equal(departmentCodes.includes("production"), false);
});

test("отдел без своего раздела — по задачам отдела: маркетинг, финансы", () => {
  const marketer = { permissions: ["work.tasks", "ai.agents.run"], departments: ["marketing"] };
  assert.deepEqual(open(marketer), ["marketing"]);
  assert.equal(departmentHref("marketing", screenPermissions(marketer)), "/tasks/marketing");
});

test("«Продажи» OneBase — только с правом «Продажи»", () => {
  assert.equal(canOpen("/sales", ["work.tasks"]), false);
  assert.equal(canOpen("/sales", ["sales.read"]), true);
});

test("«Отделы» в меню — только если открывается хотя бы один отдел", () => {
  assert.equal(canOpen("/departments", screenPermissions({ permissions: ["files.read", "ai.agents.run"], departments: [] })), false);
  assert.equal(canOpen("/departments", screenPermissions({ permissions: ["files.read", "procurement.warehouse"] })), true);
  assert.equal(canOpen("/departments", screenPermissions({ permissions: ["work.tasks"], departments: ["finance"] })), true);
});

test("выключенный модуль (offPages из /api/auth/me): страница закрыта и без отдельного права, остальное — как было", () => {
  const me = { permissions: ["work.tasks", "ai.agents.run", "crm.use", "sales.read"], departments: ["sales"], offPages: ["/sales"] };
  const permissions = screenPermissions(me);
  assert.equal(canOpen("/sales", permissions), false);
  assert.equal(canOpen("/", permissions), true);
  assert.equal(canOpen("/crm", permissions), true);
  assert.equal(departmentHref("sales", permissions), "/crm");
  assert.equal(departmentHref("sales", screenPermissions({ ...me, permissions: ["work.tasks", "sales.read"] })), "/tasks/sales");
  assert.equal(canOpen("/sales", screenPermissions({ ...me, offPages: [] })), true);
});

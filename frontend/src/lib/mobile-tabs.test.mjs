// Нижняя панель на телефоне (lib/mobile-tabs.ts): node --test src/lib/mobile-tabs.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { roleTab } from "./mobile-tabs.ts";

// Права ролей — как в справочнике ролей (Снабжение, Кладовщик, Продажи).
const supply = ["files.read", "ai.agents.run", "sales.read", "work.tasks", "procurement.request", "procurement.read", "procurement.manage"];
const keeper = ["files.read", "ai.agents.run", "work.tasks", "procurement.request", "procurement.warehouse"];

test("есть продажи — остаются «Продажи»", () => {
  assert.equal(roleTab(["sales.read", "procurement.manage"]), null);
  assert.equal(roleTab(supply), null); // у роли «Снабжение» в справочнике есть и продажи
});

test("без продаж: снабженец — «Снабжение»", () => {
  assert.equal(roleTab(supply.filter((p) => p !== "sales.read")), "procurement");
});

test("без своей роли — как раньше; старое право технолога вкладку не даёт", () => {
  assert.equal(roleTab(keeper), null);
  assert.equal(roleTab(["production.recipes"]), null);
  assert.equal(roleTab([]), null);
});

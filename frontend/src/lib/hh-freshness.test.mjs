// «HeadHunter AI Search» — свежесть резюме и статус поиска работы (lib/hh-freshness.ts): node --test src/lib/hh-freshness.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { freshnessBadge, jobStatusBadge, jobStatusLabel } from "./hh-freshness.ts";

test("значок свежести: обновлено, устарело, не ищет, дата неизвестна", () => {
  assert.deepEqual(freshnessBadge("fresh", 12, "active_search"), { text: "обновлено {n} дн. назад", vars: { n: 12 }, tone: "ok" });
  assert.deepEqual(freshnessBadge("fresh", 0, null), { text: "обновлено сегодня", tone: "ok" });
  assert.deepEqual(freshnessBadge("stale", 150, "active_search"), { text: "резюме устарело: {n} дн.", vars: { n: 150 }, tone: "bad" });
  assert.equal(freshnessBadge("not_looking", 3, "not_looking_for_job").text, "Не ищет работу");
  assert.equal(freshnessBadge("not_looking", 3, "accepted_job_offer").text, "Вышел на новое место");
  assert.deepEqual(freshnessBadge("not_looking", 3, "has_job_offer").vars, { s: "Предложили работу, решает" });
  assert.equal(freshnessBadge("no_date", null, null).tone, "warn");
  assert.equal(freshnessBadge(null, null, null), null);
});

test("значок статуса — только у свежего резюме и если HH статус сообщил", () => {
  assert.deepEqual(jobStatusBadge("fresh", "active_search"), { text: "Активно ищет работу", tone: "ok" });
  assert.equal(jobStatusBadge("fresh", "looking_for_offers").tone, "neutral");
  assert.equal(jobStatusBadge("stale", "active_search"), null);
  assert.equal(jobStatusBadge("fresh", null), null);
  assert.equal(jobStatusLabel("unknown_code"), "unknown_code");
  assert.equal(jobStatusLabel(null), null);
});

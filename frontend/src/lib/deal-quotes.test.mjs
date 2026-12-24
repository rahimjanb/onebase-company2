// КП в сделке (lib/deal-quotes.ts): лента истории сделки и текст событий КП — node --test src/lib/deal-quotes.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { dealTimeline, eventDay, eventMove, eventReason, eventTime, eventTitle, eventTone } from "./deal-quotes.ts";

const activity = (id, date) => ({
  id, kind: "Call", date, summary: "Звонок", nextStep: null, nextStepDue: null, nextStepDoneAt: null, overdue: false, author: null,
  client: { id: "c", name: "Клиент" }, deal: null, canEdit: true, canClose: false,
});
const event = (kind, at, reason = null, number = "23/12-1") => ({ quoteId: `q-${number}`, number, at, kind, reason, actor: null });

test("день и время события — по Ташкенту: 20:30 UTC — уже следующий день", () => {
  assert.equal(eventDay("2026-12-22T20:30:00+00:00"), "2026-12-23");
  assert.equal(eventTime("2026-12-22T20:30:00+00:00"), "01:30");
  assert.equal(eventTime("2026-12-23T05:07:00Z"), "10:07");
});

test("история сделки: новые выше; в один день события КП (со временем) — над записями о контактах", () => {
  const items = dealTimeline(
    [activity("a1", "2026-12-23"), activity("a2", "2026-12-21"), activity("a3", "2026-12-23")],
    [event("sent", "2026-12-23T06:00:00Z"), event("created", "2026-12-22T19:30:00Z"), event("accepted", "2026-12-23T09:15:00Z")],
  );
  assert.deepEqual(
    items.map((x) => (x.type === "activity" ? x.activity.id : x.event.kind)),
    ["accepted", "sent", "created", "a1", "a3", "a2"], // created в 19:30 UTC — 00:30 23-го по Ташкенту
  );
  assert.equal(new Set(items.map((x) => x.key)).size, items.length);
  assert.deepEqual(dealTimeline([], []), []);
});

test("заголовок события: номер КП, копия — с номером исходного", () => {
  assert.deepEqual(eventTitle(event("sent", "2026-12-23T06:00:00Z")), { key: "КП № {n} выставлено клиенту", params: { n: "23/12-1" } });
  assert.deepEqual(eventTitle(event("created", "2026-12-23T06:00:00Z", "20/12-3")), { key: "КП № {n} создано копией КП № {m}", params: { n: "23/12-1", m: "20/12-3" } });
  assert.equal(eventTitle(event("created", "2026-12-23T06:00:00Z")).key, "КП № {n} создано");
  assert.equal(eventTitle(event("unlinked", "2026-12-23T06:00:00Z")).key, "КП № {n} отвязано от сделки");
});

test("причина под событием: отказ, отмена, возврат, исправление и перенос — да; повтор заголовка — нет", () => {
  assert.equal(eventReason(event("rejected", "x", "Дорого")), "Дорого");
  assert.equal(eventReason(event("cancelled", "x", "Новая редакция")), "Новая редакция");
  assert.equal(eventReason(event("draft", "x", "Исправить курс")), "Исправить курс");
  assert.equal(eventReason(event("updated", "x", "Скидка 5 %")), "Скидка 5 %");
  assert.equal(eventReason(event("sent", "x", "Выставлено клиенту")), null);
  assert.equal(eventReason(event("sent", "x", "Отправлено по почте директору")), "Отправлено по почте директору");
  assert.equal(eventReason(event("accepted", "x", "Клиент принял КП")), null);
  assert.equal(eventReason(event("linked", "x", "Привязано к сделке «Куттер»")), null);
  assert.equal(eventReason(event("unlinked", "x", "Отвязано от сделки «Куттер»")), null);
  assert.equal(eventReason(event("unlinked", "x", "Перенесено из сделки «Куттер» в сделку «Клипсатор»")), "Перенесено из сделки «Куттер» в сделку «Клипсатор»");
  assert.equal(eventReason(event("linked", "x", "Перенесено из сделки «Клипсатор» в сделку «Куттер»")), "Перенесено из сделки «Клипсатор» в сделку «Куттер»");
  assert.equal(eventReason(event("rejected", "x", "  ")), null);
  // Перенос — на языке интерфейса: откуда и куда.
  assert.deepEqual(eventMove(event("linked", "x", "Перенесено из сделки «Клипсатор» в сделку «Куттер K 204»")), { a: "Клипсатор", b: "Куттер K 204" });
  assert.equal(eventMove(event("unlinked", "x", "Отвязано от сделки «Куттер»")), null);
  assert.equal(eventMove(event("rejected", "x", "Перенесено из сделки «A» в сделку «B»")), null);
});

test("оттенок: принято — хорошо, отказ и отмена — плохо", () => {
  assert.deepEqual(["accepted", "rejected", "cancelled", "sent", "linked"].map(eventTone), ["ok", "bad", "bad", "plain", "plain"]);
});

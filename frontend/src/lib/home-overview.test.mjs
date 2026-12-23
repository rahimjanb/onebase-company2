// Главная «Обзор» (lib/home-overview.ts): время суток и строка даты, короткие суммы, сравнение с прошлым месяцем, недели и дни, «Требует
// внимания» на телефоне, план менеджера, разрыв, раздел «Операций»: node --test src/lib/home-overview.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  addDays,
  barWidth,
  changeChip,
  chartUnit,
  chartValue,
  currencyAmounts,
  dateChip,
  dateLine,
  dayChip,
  dayPart,
  daysBetween,
  dueTone,
  fullAmount,
  gapWeek,
  minutesAgo,
  openSection,
  planTone,
  share,
  previousMonthIndex,
  shortAmount,
  syncLabel,
  tashkent,
  visibleAlerts,
  weekBars,
  weekEnd,
  weekLabel,
} from "./home-overview.ts";

const nb = (s) => s.replace(/ /g, " ");

test("время суток: утро с 5, день с 12, вечер с 18, ночь с 23", () => {
  assert.deepEqual([4, 5, 11, 12, 17, 18, 22, 23, 0].map(dayPart), ["night", "morning", "morning", "day", "day", "evening", "evening", "night", "night"]);
});

test("время и дата — по Ташкенту (UTC+5)", () => {
  const at = new Date("2026-12-19T23:12:00Z"); // в Ташкенте 20.12, 04:12
  assert.deepEqual(tashkent(at), { hour: 4, minute: 12, iso: "2026-12-20" });
  assert.equal(dateLine(at, "ru-RU"), "воскресенье · 20 декабря · 04:12");
  // По-узбекски названия собирает formatDate — одинаково на сервере и в браузере (Intl браузера узбекских названий не знает).
  assert.equal(dateLine(at, "uz-Latn-UZ"), "yakshanba · 20-dekabr · 04:12");
  assert.equal(dateLine(at, "uz-Cyrl-UZ"), "якшанба · 20-декабрь · 04:12");
});

test("короткие суммы: десктоп — один знак, телефон — всегда коротко", () => {
  assert.equal(nb(shortAmount(412_300_000)), "412,3 млн");
  assert.equal(nb(shortAmount(2_400_000_000)), "2,4 млрд");
  assert.equal(nb(shortAmount(850_000)), "850 000");
  assert.equal(nb(shortAmount(2_400_000_000, true)), "2,40 млрд");
  assert.equal(nb(shortAmount(850_000, true)), "850 тыс.");
  assert.equal(nb(shortAmount(-90_000_000)), "−90,0 млн");
  assert.equal(nb(fullAmount(1_400_000.4)), "1 400 000");
});

test("валюты не складываются: нулевые скрыты, порядок EUR, USD, UZS", () => {
  assert.deepEqual(
    currencyAmounts([{ currency: "UZS", amount: 5 }, { currency: "EUR", amount: 1 }, { currency: "USD", amount: 0 }]).map((m) => m.currency),
    ["EUR", "UZS"],
  );
});

test("сравнение с прошлым месяцем: рост долга — плохо, рост продаж — хорошо, без данных — нет плашки", () => {
  assert.deepEqual(changeChip(6.3, false), { arrow: "up", tone: "bad", value: "6,3%" });
  assert.deepEqual(changeChip(-12.4, true), { arrow: "down", tone: "bad", value: "12%" });
  assert.deepEqual(changeChip(40, true), { arrow: "up", tone: "good", value: "40%" });
  assert.equal(changeChip(0, true).tone, "neutral");
  assert.equal(changeChip(null, true), null);
});

test("недели и дни: подписи через границу месяца, конец недели, плашки", () => {
  assert.equal(weekLabel("2026-12-21", "2026-12-27", "ru-RU"), "21–27 дек.");
  assert.equal(weekLabel("2026-12-28", "2027-01-03", "ru-RU"), "28 дек. – 3 янв.");
  assert.equal(weekEnd("2026-12-20"), "2026-12-20"); // воскресенье
  assert.equal(weekEnd("2026-12-21"), "2026-12-27");
  assert.equal(addDays("2026-12-31", 1), "2027-01-01");
  assert.equal(daysBetween("2026-11-20", "2026-12-10"), 20);
  assert.deepEqual(dayChip("2026-12-21", "ru-RU"), { weekday: "пн", day: 21 });
  assert.deepEqual(dayChip("2026-12-21", "uz-Latn-UZ"), { weekday: "Du", day: 21 });
  assert.equal(weekLabel("2026-12-21", "2026-12-27", "uz-Latn-UZ"), "21–27-dek");
  assert.equal(weekLabel("2026-12-28", "2027-01-03", "uz-Latn-UZ"), "28-dek – 3-yan");
  assert.equal(dateChip("2026-12-21", "uz-Latn-UZ"), "21-dek");
  assert.equal(dateChip("2026-12-21", "ru-RU"), "21 дек.");
  assert.deepEqual(["2026-12-19", "2026-12-20", "2026-12-22"].map((d) => dueTone(d, "2026-12-20")), ["overdue", "today", "soon"]);
  assert.equal(minutesAgo("2026-12-20T04:00:00Z", new Date("2026-12-20T04:07:30Z")), 7);
  assert.equal(minutesAgo("2026-12-20T04:10:00Z", new Date("2026-12-20T04:07:30Z")), 0);
});

test("«Требует внимания» на телефоне: первые пять, остальное — «Ещё N»", () => {
  const items = [1, 2, 3, 4, 5, 6, 7];
  assert.deepEqual(visibleAlerts(items, false), { shown: [1, 2, 3, 4, 5], hidden: 2 });
  assert.deepEqual(visibleAlerts(items, true), { shown: items, hidden: 0 });
  assert.deepEqual(visibleAlerts([1, 2], false), { shown: [1, 2], hidden: 0 });
});

test("полосы, доли и план менеджера", () => {
  assert.equal(barWidth(0, 10), 0);
  assert.equal(barWidth(1, 1000), 4);
  assert.equal(barWidth(5, 10), 50);
  assert.equal(share(78, 100), 78);
  assert.equal(share(5, 0), 0);
  assert.deepEqual([120, 100, 99, 50, 49, null].map(planTone), ["ok", "ok", "accent", "accent", "bad", "none"]);
});

test("разрыв — только когда остаток известен из 1С; столбцы недель — от наибольшего", () => {
  const weeks = [
    { start: "2026-12-21", end: "2026-12-27", in: 100, out: 50, closing: 10 },
    { start: "2026-12-28", end: "2027-01-03", in: 0, out: 200, closing: -5 },
  ];
  assert.equal(gapWeek({ connected: true, weeks }), 1);
  assert.equal(gapWeek({ connected: false, weeks }), -1);
  assert.deepEqual(weekBars(weeks), [{ in: 50, out: 25 }, { in: 0, out: 100 }]);
});

test("открытый раздел «Операций» — только из доступных", () => {
  assert.equal(openSection("goods", ["trade", "goods"]), "goods");
  assert.equal(openSection("service", ["trade", "goods"]), null);
  assert.equal(openSection(null, ["trade"]), null);
});

test("месяц для подписей и время синхронизации 1С", () => {
  assert.equal(previousMonthIndex("2026-01-01"), 11);
  assert.equal(previousMonthIndex("2026-12-01"), 10);
  const now = new Date("2026-12-20T09:00:00Z");
  assert.equal(syncLabel("2026-12-20T09:05:00Z", now), "14:05");
  assert.equal(syncLabel("2026-12-18T09:05:00Z", now), "18.12 14:05");
});

test("подписи графика выручки: общая единица и значения над столбцами", () => {
  assert.deepEqual(chartUnit(412_300_000), { divisor: 1e6, unit: "mn" });
  assert.deepEqual(chartUnit(180_000), { divisor: 1e3, unit: "k" });
  assert.deepEqual(chartUnit(2_400_000_000), { divisor: 1e9, unit: "bn" });
  assert.equal(chartValue(12_400_000, 1e6), "12");
  assert.equal(chartValue(800_000, 1e6), "0,8");
  assert.equal(chartValue(0, 1e6), "");
});

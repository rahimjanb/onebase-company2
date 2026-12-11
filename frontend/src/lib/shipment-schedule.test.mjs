// «Первичка → График отгрузок» (lib/sales/shipments.ts): node --test src/lib/shipment-schedule.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { actLines, cleanSlots, dayMonthOf, slotOf, slotParts, toggleSlot, toggleWeekday, tons, tripTsv, weekdayOf } from "./sales/shipments.ts";

test("день цикла: неделя × 6 + день недели, Пн–Сб", () => {
  assert.equal(slotOf(0, 0), 0);
  assert.equal(slotOf(0, 2), 2); // Ср 1-й недели
  assert.equal(slotOf(2, 3), 15); // Чт 3-й недели
  assert.equal(slotOf(3, 5), 23);
  assert.deepEqual(cleanSlots([23, 5, 5, 0, 24, -1, 2.5]), [0, 5, 23]);
});

test("клик по дню и по дню недели в сетке цикла", () => {
  assert.deepEqual(toggleSlot([2, 5], 8), [2, 5, 8]);
  assert.deepEqual(toggleSlot([2, 5, 8], 5), [2, 8]);
  // Среда стоит не во всех неделях — включается во всех; во всех — выключается.
  assert.deepEqual(toggleWeekday([2, 5], 2), [2, 5, 8, 14, 20]);
  assert.deepEqual(toggleWeekday([2, 5, 8, 14, 20], 2), [5]);
});

test("дни машин словами: каждую неделю — день, не каждую — с неделями цикла", () => {
  // Дилер Хоразм: Ср и Сб каждую неделю.
  assert.deepEqual(slotParts([2, 5, 8, 11, 14, 17, 20, 23]), [{ weekday: 2, weeks: null }, { weekday: 5, weeks: null }]);
  // Муса Нукус: Чт 1-й и 3-й недели.
  assert.deepEqual(slotParts([15, 3]), [{ weekday: 3, weeks: [1, 3] }]);
  assert.deepEqual(slotParts([]), []);
});

test("тонны с одним знаком, пусто — точка; день недели и дата", () => {
  assert.equal(tons(4050), "4,1");
  assert.equal(tons(32400), "32,4");
  assert.equal(tons(-34.1), "-0,0"); // возврат: знак сохраняется, как в «Полевом контроле»
  assert.equal(tons(-1250), "-1,3");
  assert.equal(tons(0), "·");
  assert.equal(tons(null), "·");
  assert.equal(tons(1234567), "1 234,6");
  assert.equal(weekdayOf("2026-12-05"), 5); // суббота
  assert.equal(weekdayOf("2026-12-06"), 6); // воскресенье
  assert.equal(weekdayOf("2026-11-23"), 0);
  assert.equal(dayMonthOf("2026-12-05"), "05.12");
  assert.equal(dayMonthOf(null), "—");
});

test("состав рейса для Excel и строки акта", () => {
  const lines = [
    { productId: 10, code: "K-304", name: "Кеко декор", boxes: 12, quantity: 408, unit: "шт", kg: 120.5, sum: 1873350, isReturn: false },
    { productId: 11, code: "B-002", name: "Бамбук", boxes: 2, quantity: 6, unit: "кг", kg: -6, sum: -90000, isReturn: true },
    { productId: null, code: null, name: "Без товара", boxes: null, quantity: null, unit: null, kg: 1, sum: null, isReturn: false },
  ];
  assert.equal(
    tripTsv(["Код", "Товар", "Коробки", "Кол-во", "Ед.", "Кг", "Сумма"], lines, "возврат"),
    "Код\tТовар\tКоробки\tКол-во\tЕд.\tКг\tСумма\nK-304\tКеко декор\t12\t408\tшт\t120,5\t1873350\nB-002\tБамбук · возврат\t2\t6\tкг\t-6\t-90000\n\tБез товара\t\t\t\t1\t",
  );
  assert.deepEqual(actLines(lines), [{ productId: 10, boxes: 12 }]);
});

test("сегодня в выбранном месяце, следующий рейс и срывы", async () => {
  const { todayIn, nextTrip, failedCount } = await import("./sales/shipments.ts");
  assert.equal(todayIn("2026-12-04", 2026, 12), 4);
  assert.equal(todayIn("2026-12-04", 2027, 1), 0); // следующий месяц — всё впереди
  assert.equal(todayIn("2026-12-04", 2026, 11), null); // прошлый — впереди ничего
  const cells = [
    { day: 2, kg: 7400, kind: "fact" },
    { day: 1, kg: 2500, kind: "missed" },
    { day: 4, kg: 2500, kind: "plan" },
    { day: 8, kg: 2500, kind: "plan" },
  ];
  assert.deepEqual(nextTrip(cells, 4), { day: 4, kg: 2500, isToday: true });
  assert.deepEqual(nextTrip(cells, 5), { day: 8, kg: 2500, isToday: false });
  assert.equal(nextTrip(cells, null), null);
  assert.equal(nextTrip(cells, 9), null);
  assert.equal(failedCount(cells), 1);
});

test("рейсы дня по убыванию веса с долей от крупного; мелкие — только если показаны", async () => {
  const { dayTrips } = await import("./sales/shipments.ts");
  const dealers = [
    { id: "a", name: "Сохиб", small: false, cells: [{ day: 4, kg: 9100, kind: "plan" }] },
    { id: "b", name: "Мурод", small: false, cells: [{ day: 4, kg: 700, kind: "plan" }, { day: 3, kg: 1000, kind: "fact" }] },
    { id: "c", name: "Кибрай", small: true, cells: [{ day: 4, kg: 300, kind: "plan" }] },
  ];
  const day = dayTrips(dealers, 4, false);
  assert.deepEqual(day.map((x) => [x.name, x.kg]), [["Сохиб", 9100], ["Мурод", 700]]);
  assert.equal(day[0].share, 1);
  assert.equal(Math.round(day[1].share * 100), 8);
  assert.equal(dayTrips(dealers, 4, true).length, 3);
});

test("граница недели после субботы, тонны для метрик и календарь для Excel", async () => {
  const { weekEnds, tonsValue, calendarTsv } = await import("./sales/shipments.ts");
  assert.deepEqual(weekEnds([{ weekday: 4 }, { weekday: 5 }, { weekday: 0 }, { weekday: 5 }]), [false, true, false, false]);
  assert.equal(tonsValue(45300), "45,3");
  assert.equal(tonsValue(0), "0");
  assert.equal(tonsValue(402100), "402,1");
  const tsv = calendarTsv(
    { dealer: "Дилер", fact: "Факт", schedule: "График", plan: "План", total: "Итого за день" },
    [{ day: 2, factKgLarge: 7400, planKgLarge: 0 }, { day: 5, factKgLarge: 0, planKgLarge: 6000 }],
    [
      { id: "a", name: "Бобур", small: false, cells: [{ day: 2, kg: 7400, kind: "fact" }, { day: 5, kg: 6000, kind: "plan" }], calendarFactKg: 7400, calendarPlanKg: 6000, planKg: 77415 },
      { id: "b", name: "Кибрай", small: true, cells: [{ day: 5, kg: 300, kind: "plan" }], calendarFactKg: 0, calendarPlanKg: 300, planKg: 2688 },
    ],
    { calendarFactKgLarge: 7400, calendarPlanKgLarge: 6000, planKg: 0 },
  );
  assert.equal(tsv, "Дилер\t2\t5\tФакт\tГрафик\tПлан\nБобур\t7,4\t6\t7,4\t6\t77,4\nИтого за день\t7,4\t6\t7,4\t6\t");
});

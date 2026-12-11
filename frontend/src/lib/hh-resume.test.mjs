// Резюме HH одной страницей (lib/hh-resume.ts): node --test src/lib/hh-resume.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { experienceLong, languageParts, monthYearLong, monthsBetween, placeLine, rawName } from "./hh-resume.ts";

test("стаж полностью, как на hh.uz: 8 лет 2 месяца, 1 год, 3 месяца; нет стажа — null", () => {
  assert.equal(experienceLong(98), "8 лет 2 месяца");
  assert.equal(experienceLong(12), "1 год");
  assert.equal(experienceLong(25), "2 года 1 месяц");
  assert.equal(experienceLong(3), "3 месяца");
  assert.equal(experienceLong(5), "5 месяцев");
  assert.equal(experienceLong(132), "11 лет");
  assert.equal(experienceLong(0), null);
  assert.equal(experienceLong(null), null);
});

test("перевод получает русскую форму с {n}", () => {
  const seen = [];
  const t = (text, vars) => (seen.push(text), text.replace("{n}", String(vars.n)).replace(/год|года|лет/, "yil").replace(/месяц\S*/, "oy"));
  assert.equal(experienceLong(98, t), "8 yil 2 oy");
  assert.deepEqual(seen, ["{n} лет", "{n} месяца"]);
});

test("месяцы работы включительно; конец не указан — по сегодня", () => {
  assert.equal(monthsBetween("2018-11-01", "2019-01-01"), 3);
  assert.equal(monthsBetween("2018-11-01", null, new Date(2027, 0, 15)), 99);
  assert.equal(monthsBetween(null, null), null);
  assert.equal(monthsBetween("2020-05-01", "2019-01-01"), null);
});

test("месяц и год с заглавной, без сдвига часового пояса", () => {
  assert.equal(monthYearLong("2018-11-01"), "Ноябрь 2018");
  assert.equal(monthYearLong("2026-01-01"), "Январь 2026");
  assert.equal(monthYearLong("2022-08-01", "uz-Latn-UZ"), "Avgust 2022");
  assert.equal(monthYearLong("2022-08-01", "uz-Cyrl-UZ"), "Август 2022");
  assert.equal(monthYearLong(null), null);
});

test("строка под именем: город, переезд, командировки", () => {
  assert.equal(placeLine(["Ташкент", "Не готов к переезду", "Готов к редким командировкам"]), "Ташкент, не готов к переезду, готов к редким командировкам");
  assert.equal(placeLine([null, "Хочу переехать", ""]), "Хочу переехать");
  assert.equal(placeLine(["Ташкент", "IT-офис"]), "Ташкент, IT-офис");
  assert.equal(placeLine([]), "");
});

test("язык и уровень; поле-справочник из ответа HH", () => {
  assert.deepEqual(languageParts("Русский — Родной"), { name: "Русский", level: "Родной" });
  assert.deepEqual(languageParts("Узбекский"), { name: "Узбекский", level: null });
  assert.equal(rawName({ travel_time: { id: "any", name: "Не имеет значения" } }, "travel_time"), "Не имеет значения");
  assert.equal(rawName({ travel_time: null }, "travel_time"), null);
  assert.equal(rawName(null, "travel_time"), null);
});

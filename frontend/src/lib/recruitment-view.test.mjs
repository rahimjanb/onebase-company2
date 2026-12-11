// HR → «Подбор» (lib/recruitment-view.ts): node --test src/lib/recruitment-view.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  avatarTone, hhImportLines, hiredProgress, initials, matchesQuery, matchesSource, matchesStatus, navBadge, navCaption, parseSource, parseStatus, salaryFull, salaryShort,
  shortName, sortVacancies, statusCounts,
} from "./recruitment-view.ts";

const counters = { openVacancies: 4, candidatesInWork: 48, telegramNew: 5, activePublications: 0, interviewsToday: 120, openExceptions: 4, hhConnected: false };

test("подписи кнопок: число, ноль — «нет …» цветом subtle, пока грузится — null", () => {
  assert.deepEqual(navCaption("vacancies", counters), { key: "{n} открыто", vars: { n: 4 } });
  assert.deepEqual(navCaption("candidates", counters), { key: "{n} в работе", vars: { n: 48 } });
  assert.deepEqual(navCaption("publications", counters), { key: "нет активных", tone: "zero" });
  assert.deepEqual(navCaption("analytics", null), { key: "воронка" });
  assert.deepEqual(navCaption("screening", null), { key: "рейтинг AI" });
  assert.deepEqual(navCaption("settings", null), { key: "этапы" });
  assert.equal(navCaption("telegram", null), null);
});

test("значок на плитке телефона — только Telegram и собеседования, больше 99 — «99+»", () => {
  assert.equal(navBadge("telegram", counters), "5");
  assert.equal(navBadge("interviews", counters), "99+");
  assert.equal(navBadge("vacancies", counters), null);
  assert.equal(navBadge("telegram", { ...counters, telegramNew: 0 }), null);
  assert.equal(navBadge("telegram", null), null);
});

const v = (title, status, updatedAt, city = "Ташкент", departmentId = "sales") => ({ title, status, updatedAt, city, departmentId });
const rows = [
  v("Технолог", "Closed", "2026-11-10T10:00:00Z", "Ташкент", "prod"),
  v("Бухгалтер", "Paused", "2026-11-09T10:00:00Z", "Ташкент", "fin"),
  v("Кассир", "Open", "2026-11-01T10:00:00Z", "Ташкент, Юнусабад"),
  v("Кладовщик", "Draft", "2026-11-11T10:00:00Z", "Самарканд"),
  v("Продавец-консультант", "Open", "2026-11-08T10:00:00Z", "Ташкент, Чиланзар"),
];

test("порядок: активные → пауза → черновики → закрытые, внутри — недавно изменённые", () => {
  assert.deepEqual(sortVacancies(rows).map((r) => r.title), ["Продавец-консультант", "Кассир", "Бухгалтер", "Кладовщик", "Технолог"]);
});

test("фильтр: поиск по должности и городу без регистра, отдел, статус из адреса; счётчики статусов", () => {
  assert.deepEqual(rows.filter((r) => matchesQuery(r, "юнусабад", "")).map((r) => r.title), ["Кассир"]);
  assert.deepEqual(rows.filter((r) => matchesQuery(r, "  КАС ", "")).map((r) => r.title), ["Кассир"]);
  assert.deepEqual(rows.filter((r) => matchesQuery(r, "", "fin")).map((r) => r.title), ["Бухгалтер"]);
  assert.equal(parseStatus("pause"), "pause");
  assert.equal(parseStatus("Open"), "all");
  assert.equal(parseStatus(null), "all");
  assert.deepEqual(rows.filter((r) => matchesStatus(r, "active")).map((r) => r.title), ["Кассир", "Продавец-консультант"]);
  assert.deepEqual(statusCounts(rows), { all: 5, active: 2, pause: 1, closed: 1, archive: 0, draft: 1 });
});

test("источник и архив: OneBase / HeadHunter из адреса; архивные — только в «Архивные», в конце списка", () => {
  const hh = { ...v("Водитель", "Closed", "2026-12-01T10:00:00Z"), source: "HeadHunter", archivedAt: "2026-12-02T10:00:00Z" };
  const hhOpen = { ...v("Бухгалтер HH", "Open", "2026-12-01T10:00:00Z"), source: "HeadHunter", archivedAt: null };
  const all = [...rows, hh, hhOpen];
  assert.equal(parseSource("hh"), "hh");
  assert.equal(parseSource("HeadHunter"), "all");
  assert.deepEqual(all.filter((r) => matchesSource(r, "hh")).map((r) => r.title), ["Водитель", "Бухгалтер HH"]);
  assert.equal(all.filter((r) => matchesSource(r, "onebase")).length, 5);
  assert.equal(parseStatus("archive"), "archive");
  assert.deepEqual(all.filter((r) => matchesStatus(r, "archive")).map((r) => r.title), ["Водитель"]);
  assert.ok(!all.filter((r) => matchesStatus(r, "all")).includes(hh));
  assert.ok(!all.filter((r) => matchesStatus(r, "closed")).includes(hh));
  assert.deepEqual(statusCounts(all), { all: 6, active: 3, pause: 1, closed: 1, archive: 1, draft: 1 });
  assert.equal(sortVacancies(all).at(-1).title, "Водитель");
});

test("зарплата: полностью для таблицы, коротко для телефона", () => {
  assert.deepEqual(salaryFull(6_000_000, 8_000_000), { key: "6 000 000 – 8 000 000" });
  assert.deepEqual(salaryFull(6_000_000, null), { key: "от {sum}", vars: { sum: "6 000 000" } });
  assert.deepEqual(salaryFull(null, 8_000_000), { key: "до {sum}", vars: { sum: "8 000 000" } });
  assert.deepEqual(salaryFull(null, null), { key: "—" });
  assert.deepEqual(salaryShort(6_000_000, 8_000_000), { key: "{v} млн", vars: { v: "6–8" } });
  assert.deepEqual(salaryShort(4_500_000, 5_500_000), { key: "{v} млн", vars: { v: "4,5–5,5" } });
  assert.deepEqual(salaryShort(100_000, 200_000), { key: "{v} тыс", vars: { v: "100–200" } });
  assert.deepEqual(salaryShort(500_000, 1_500_000), { key: "{v} млн", vars: { v: "0,5–1,5" } });
  assert.deepEqual(salaryShort(6_000_000, null), { key: "от {v} млн", vars: { v: "6" } });
  assert.deepEqual(salaryShort(null, 8_000_000), { key: "до {v} млн", vars: { v: "8" } });
  assert.deepEqual(salaryShort(null, null), { key: "—" });
});

test("рекрутер: инициалы, короткое имя, постоянный цвет; «Принято» — доля плана", () => {
  assert.equal(initials("Дилноза Юсупова"), "ДЮ");
  assert.equal(initials("Admin Admin"), "AA");
  assert.equal(initials("Мадина"), "МА");
  assert.equal(initials(null), "?");
  assert.equal(shortName("Дилноза Юсупова"), "Дилноза Ю.");
  assert.equal(shortName("Мадина"), "Мадина");
  assert.equal(avatarTone("Дилноза Юсупова"), avatarTone("Дилноза Юсупова"));
  assert.deepEqual(hiredProgress(2, 5), { pct: 40, done: false });
  assert.deepEqual(hiredProgress(1, 1), { pct: 100, done: true });
  assert.deepEqual(hiredProgress(3, 2), { pct: 100, done: true });
  assert.deepEqual(hiredProgress(0, 0), { pct: 0, done: false });
});

test("итог «Обновить из HH»: новые, закрытые, связанные, пропущенные и ошибки", () => {
  const base = { found: 0, imported: 0, importedArchived: 0, linked: 0, existing: 0, updated: 0, statusChanged: 0, skipped: 0, errors: 0, managers: 1, lastError: null, skippedTitles: [] };
  assert.deepEqual(hhImportLines(base), { tone: "ok", lines: [{ text: "На HH нет вакансий, доступных подключённому аккаунту." }] });
  // Повторное нажатие: всё уже есть — одна строка.
  assert.deepEqual(hhImportLines({ ...base, found: 12, existing: 12 }).lines, [{ text: "Вакансий на HH: {n} — все уже в OneBase, новых нет.", vars: { n: 12 } }]);
  const full = hhImportLines({ ...base, found: 20, imported: 9, importedArchived: 6, linked: 1, existing: 8, updated: 1, statusChanged: 1, skipped: 2,
    skippedTitles: ["Грузчик, Ташкент", "Грузчик, Ташкент"] });
  assert.equal(full.tone, "warn");
  assert.deepEqual(full.lines.map((l) => l.vars), [
    { n: 20 }, { n: 9, closed: 6 }, { n: 1 }, { n: 8 }, { n: 2 }, { n: 2, titles: "Грузчик, Ташкент" },
  ]);
  const failed = hhImportLines({ ...base, found: 3, imported: 3, errors: 1, lastError: "HH ответил 503." });
  assert.equal(failed.tone, "bad");
  assert.deepEqual(failed.lines.at(-1)?.vars, { n: 1, error: "HH ответил 503." });
  assert.equal(failed.lines[1].text, "Новых: {n}.");
});


// Резюме HH в карточке кандидата — одной страницей, как на hh.uz: подписи стажа, периодов работы, строка о городе и готовности к переезду.
// Модуль без «@/»-импортов — его проверяет node --test src/lib/hh-resume.test.mjs.
import { formatDate, type T } from "../i18n/core.ts";

const same: T = (text, vars) => (vars ? text.replace(/\{(\w+)\}/g, (m, k: string) => (k in vars ? String(vars[k]) : m)) : text);
const ruPlural = new Intl.PluralRules("ru-RU");

/** Форма слова по русскому числу (1 год, 2 года, 5 лет); ключ перевода — русская форма с {n}. */
const pick = (n: number, one: string, few: string, many: string) => {
  const k = ruPlural.select(n);
  return k === "one" ? one : k === "few" ? few : many;
};

/** «8 лет 2 месяца» — стаж полностью, как в заголовке «Опыт работы» на hh.uz; нет стажа — null. */
export function experienceLong(months: number | null | undefined, t: T = same): string | null {
  if (months == null || months <= 0) return null;
  const y = Math.floor(months / 12);
  const m = months % 12;
  const parts: string[] = [];
  if (y > 0) parts.push(t(pick(y, "{n} год", "{n} года", "{n} лет"), { n: y }));
  if (m > 0) parts.push(t(pick(m, "{n} месяц", "{n} месяца", "{n} месяцев"), { n: m }));
  return parts.join(" ");
}

/** Месяцы работы включительно: с ноября 2018 по январь 2027 — 99. Даты HH — «2018-11-01»; конец не указан — по сегодня. */
export function monthsBetween(start: string | null, end: string | null, today: Date = new Date()): number | null {
  const s = ym(start);
  if (!s) return null;
  const e = ym(end) ?? { y: today.getFullYear(), m: today.getMonth() + 1 };
  const n = (e.y - s.y) * 12 + e.m - s.m + 1;
  return n > 0 ? n : null;
}

/** «Ноябрь 2018» на языке интерфейса (locale — из useLocale). Дату не сдвигает часовой пояс: берутся год и месяц из строки. */
export function monthYearLong(date: string | null, locale = "ru-RU"): string | null {
  const d = ym(date);
  if (!d) return null;
  // formatDate: в Chrome узбекских названий месяцев нет («M08») — они берутся из словаря OneBase.
  const month = formatDate(new Date(d.y, d.m - 1, 1), locale, { month: "long" });
  return `${month.charAt(0).toLocaleUpperCase(locale)}${month.slice(1)} ${d.y}`;
}

/** Строка под именем: «Ташкент, не готов к переезду, готов к редким командировкам» — части с маленькой буквы, кроме первой. */
export function placeLine(parts: (string | null | undefined)[]): string {
  return parts
    .filter((x): x is string => !!x && x.trim().length > 0)
    .map((x, i) => (i === 0 ? x.trim() : lowerFirst(x.trim())))
    .join(", ");
}

/** «Русский — Родной» (так язык приходит из разбора резюме) → название и уровень. */
export function languageParts(text: string): { name: string; level: string | null } {
  const i = text.indexOf(" — ");
  return i < 0 ? { name: text, level: null } : { name: text.slice(0, i), level: text.slice(i + 3) };
}

/** Поле-справочник из ответа HH ({ id, name }) — например, travel_time; нет поля — null. Ответ уже без защищённых признаков. */
export function rawName(raw: unknown, key: string): string | null {
  if (!raw || typeof raw !== "object") return null;
  const v = (raw as Record<string, unknown>)[key];
  if (!v || typeof v !== "object") return null;
  const name = (v as Record<string, unknown>).name;
  return typeof name === "string" && name.trim().length > 0 ? name : null;
}

const lowerFirst = (s: string) => {
  // Аббревиатуры («IT», «HoReCa») не трогаем — только слово с заглавной и строчной дальше.
  if (s.length > 1 && s[1] === s[1].toLocaleUpperCase() && s[1] !== s[1].toLocaleLowerCase()) return s;
  return s.charAt(0).toLocaleLowerCase() + s.slice(1);
};

const ym = (date: string | null | undefined) => {
  const m = date ? /^(\d{4})-(\d{2})/.exec(date) : null;
  return m ? { y: Number(m[1]), m: Number(m[2]) } : null;
};

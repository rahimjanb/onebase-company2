// Главная «Обзор» (components/home-overview): типы ответов api/home/* и чистые расчёты страницы — приветствие по времени суток, строка
// даты, короткие суммы, сравнение с прошлым месяцем, подписи недель и дней, «Требует внимания». Проверяются в home-overview.test.mjs.
import { formatDate } from "../i18n/core.ts";
import type { Money } from "./crm.ts";

export const TASHKENT = "Asia/Tashkent";

// ---------- Ответы API ----------

export type AlertLevel = "critical" | "warning";

/** Пункт «Требует внимания»: число, сумма (сум) и ссылка с отбором; people, name, days, from/to — подробности подписи. */
export type HomeAlert = {
  key: string;
  level: AlertLevel;
  count: number;
  amount: number | null;
  href: string;
  people?: number | null;
  name?: string | null;
  days?: number | null;
  from?: string | null;
  to?: string | null;
};
export type HomeAttention = { checkedAt: string; sources: number; items: HomeAlert[]; failed: string[] };

export type HomeDebt = { total: number; overdue: number; clients: number; overdueClients: number; previous: number; change: number | null };
export type HomeFunnel = { deals: number; amount: Money[]; weighted: Money[] };
export type HomeClosing = { month: string; expected: number; expectedAmount: Money[]; won: number; wonAmount: Money[]; previousWon: number };
export type HomeConsumables = { month: string; amount: number; orders: number; average: number | null; previous: number; change: number | null };
export type HomeCrm = { debt: HomeDebt; funnel: HomeFunnel; closing: HomeClosing; consumables: HomeConsumables };

export type HomeWeek = { start: string; end: string; in: number; out: number; closing: number };
export type HomeDue = { date: string; name: string | null; amount: number; currency: string; amountUzs: number | null; overdue: boolean; days: number; count: number };
export type HomeMoney = {
  connected: boolean;
  opening: number;
  syncedAt: string | null;
  weeks: HomeWeek[];
  minimum: number;
  minimumWeek: number;
  clientsExpected: number | null;
  clientsOverdue: number | null;
  clients: HomeDue[] | null;
  loansDue: number;
  loans: HomeDue[];
  missingRates: string[];
};

export type ShipmentTotals = { ordered: number; transit: number; customs: number; cleared: number; late: number; deliveredThisMonth: number };
export type LotTotals = { open: number; inTransitKg: number; stockKg: number; soldKgThisMonth: number; debt: number; overdue: number };
export type HomeTrade = { shipments: ShipmentTotals; late: { id: string; title: string; client: string | null; days: number }[]; lots: LotTotals };

export type GoodsTotals = { items: number; value: number; toOrder: number; soon: number; stale: number; staleValue: number; belowMin: number };
export type HomeGoods = { hasData: boolean; balancesMonth: string | null; totals: GoodsTotals };

export type ServiceTotals = { open: number; urgent: number; overdue: number; unassigned: number };
export type HomeService = { tickets: ServiceTotals; planOverdue: number; planSoon: number };

// ---------- Время ----------

export type DayPart = "morning" | "day" | "evening" | "night";

/** Время суток по часу (Ташкент): утро 5–11, день 12–17, вечер 18–22, ночь 23–4. */
export function dayPart(hour: number): DayPart {
  if (hour >= 5 && hour < 12) return "morning";
  if (hour >= 12 && hour < 18) return "day";
  if (hour >= 18 && hour < 23) return "evening";
  return "night";
}

export const greetings: Record<DayPart, string> = { morning: "Доброе утро", day: "Добрый день", evening: "Добрый вечер", night: "Доброй ночи" };

/** Час, минута и дата (YYYY-MM-DD) по Ташкенту. */
export function tashkent(now: Date): { hour: number; minute: number; iso: string } {
  const parts = new Intl.DateTimeFormat("en-CA", {
    timeZone: TASHKENT,
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    hourCycle: "h23",
  }).formatToParts(now);
  const get = (type: string) => parts.find((p) => p.type === type)?.value ?? "00";
  return { hour: Number(get("hour")) % 24, minute: Number(get("minute")), iso: `${get("year")}-${get("month")}-${get("day")}` };
}

// Названия дней и месяцев — formatDate (i18n/core): по-узбекски собирает их сам. Intl браузера узбекских названий не знает («Wed · M12 23»),
// а сервер знает («chorshanba · 23-dekabr») — страница рисовалась бы по-разному на сервере и в браузере (ошибка гидратации).

/** Строка даты над приветствием: «воскресенье · 20 декабря · 04:12», «yakshanba · 20-dekabr · 04:12» (заглавными её делает стиль). */
export function dateLine(now: Date, locale: string): string {
  const weekday = formatDate(now, locale, { weekday: "long", timeZone: TASHKENT });
  const day = formatDate(now, locale, { day: "numeric", month: "long", timeZone: TASHKENT });
  const { hour, minute } = tashkent(now);
  return `${weekday} · ${day} · ${String(hour).padStart(2, "0")}:${String(minute).padStart(2, "0")}`;
}

const utc = (iso: string) => {
  const [y, m, d] = iso.slice(0, 10).split("-").map(Number);
  return new Date(Date.UTC(y, m - 1, d));
};

/** Сдвиг даты ISO на n дней. */
export const addDays = (iso: string, n: number) => new Date(utc(iso).getTime() + n * 86_400_000).toISOString().slice(0, 10);

/** Воскресенье недели даты (неделя — с понедельника). */
export function weekEnd(iso: string): string {
  const day = utc(iso).getUTCDay();
  return addDays(iso, day === 0 ? 0 : 7 - day);
}

/** Дней между датами ISO (b − a). */
export const daysBetween = (a: string, b: string) => Math.round((utc(b).getTime() - utc(a).getTime()) / 86_400_000);

/** Неделя графика: «21–27 дек.», через границу месяца — «29 дек. – 4 янв.»; по-узбекски — «21–27-dek». */
export function weekLabel(start: string, end: string, locale: string): string {
  const short = (iso: string) => formatDate(utc(iso), locale, { day: "numeric", month: "short", timeZone: "UTC" });
  if (start.slice(0, 7) === end.slice(0, 7)) return `${utc(start).getUTCDate()}–${short(end)}`;
  return `${short(start)} – ${short(end)}`;
}

/** Плашка дня: «пн» и число (заглавными — стилем). */
export function dayChip(iso: string, locale: string): { weekday: string; day: number } {
  const weekday = formatDate(utc(iso), locale, { weekday: "short", timeZone: "UTC" }).replace(/\.$/, "");
  return { weekday, day: utc(iso).getUTCDate() };
}

/** Плашка даты платежа: «21 дек.». */
export const dateChip = (iso: string, locale: string) => formatDate(utc(iso), locale, { day: "numeric", month: "short", timeZone: "UTC" });

/** Месяц для подписей: «к ноябрю» (дательный падеж) и «в декабре» (предложный); переводятся словарём как готовые слова. */
export const monthsDative = ["январю", "февралю", "марту", "апрелю", "маю", "июню", "июлю", "августу", "сентябрю", "октябрю", "ноябрю", "декабрю"];
export const monthsIn = ["январе", "феврале", "марте", "апреле", "мае", "июне", "июле", "августе", "сентябре", "октябре", "ноябре", "декабре"];

/** Номер месяца (0–11) даты ISO и предыдущего месяца. */
export const monthIndex = (iso: string) => Number(iso.slice(5, 7)) - 1;
export const previousMonthIndex = (iso: string) => (monthIndex(iso) + 11) % 12;

/** Время синхронизации 1С: «14:05» сегодня, иначе «18.12 14:05» — по Ташкенту. */
export function syncLabel(at: string, now: Date): string {
  const when = tashkent(new Date(at));
  const time = `${String(when.hour).padStart(2, "0")}:${String(when.minute).padStart(2, "0")}`;
  if (when.iso === tashkent(now).iso) return time;
  return `${when.iso.slice(8, 10)}.${when.iso.slice(5, 7)} ${time}`;
}

/** Сколько минут назад (не меньше 0). */
export const minutesAgo = (at: string, now: Date) => Math.max(0, Math.floor((now.getTime() - new Date(at).getTime()) / 60_000));

/** Срок задачи: просрочен, сегодня или впереди. */
export function dueTone(due: string, today: string): "overdue" | "today" | "soon" {
  if (due < today) return "overdue";
  return due === today ? "today" : "soon";
}

// ---------- Суммы ----------

export type Units = { bn: string; mn: string; k: string };
const RU_UNITS: Units = { bn: "млрд", mn: "млн", k: "тыс." };

const fixed = (value: number, digits: number) =>
  new Intl.NumberFormat("ru-RU", { minimumFractionDigits: digits, maximumFractionDigits: digits }).format(value).replace(/[   ]/g, " ").replace("-", "−");

/** Сумма полностью, пробел — разделитель тысяч: «412 300 000». */
export const fullAmount = (value: number) => fixed(Math.round(value), 0);

/**
 * Короткая сумма. Десктоп: от миллиона — «412,3 млн», от миллиарда — «2,4 млрд», меньше — полностью. Телефон — всегда коротко: «2,40 млрд»,
 * «412,3 млн», «850 тыс.», меньше тысячи — полностью.
 */
export function shortAmount(value: number, mobile = false, units: Units = RU_UNITS): string {
  const abs = Math.abs(value);
  if (abs >= 1e9) return `${fixed(value / 1e9, mobile ? 2 : 1)} ${units.bn}`;
  if (abs >= 1e6) return `${fixed(value / 1e6, 1)} ${units.mn}`;
  if (mobile && abs >= 1e4) return `${fixed(value / 1e3, 0)} ${units.k}`;
  return fullAmount(value);
}

/** Суммы по валютам — каждая своей строкой, валюты не складываются; порядок EUR, USD, UZS. */
export function currencyAmounts(list: Money[]): Money[] {
  const order = ["EUR", "USD", "UZS"];
  const rank = (c: string) => (order.indexOf(c) < 0 ? order.length : order.indexOf(c));
  return list.filter((m) => m.amount !== 0).sort((a, b) => rank(a.currency) - rank(b.currency) || a.currency.localeCompare(b.currency));
}

/** Изменение к прошлому месяцу: стрелка, цвет (рост долга — плохо, рост продаж — хорошо), «6%» или «6,3%»; нет данных — null. */
export function changeChip(change: number | null | undefined, upIsGood: boolean): { arrow: "up" | "down" | "flat"; tone: "good" | "bad" | "neutral"; value: string } | null {
  if (change == null || !Number.isFinite(change)) return null;
  const arrow = change > 0 ? "up" : change < 0 ? "down" : "flat";
  const tone = arrow === "flat" ? "neutral" : (arrow === "up") === upIsGood ? "good" : "bad";
  const abs = Math.abs(change);
  const value = new Intl.NumberFormat("ru-RU", { maximumFractionDigits: abs < 10 ? 1 : 0 }).format(abs);
  return { arrow, tone, value: `${value}%` };
}

/** Единица подписей графика по наибольшему значению: млрд, млн, тыс. или без деления. */
export function chartUnit(max: number): { divisor: number; unit: "bn" | "mn" | "k" | null } {
  if (max >= 1e9) return { divisor: 1e9, unit: "bn" };
  if (max >= 1e6) return { divisor: 1e6, unit: "mn" };
  if (max >= 1e4) return { divisor: 1e3, unit: "k" };
  return { divisor: 1, unit: null };
}

/** Подпись над столбцом в единице графика: «12,4», «0,8», «180»; ноль — пусто. */
export function chartValue(value: number, divisor: number): string {
  if (!value) return "";
  const v = value / divisor;
  return new Intl.NumberFormat("ru-RU", { maximumFractionDigits: Math.abs(v) < 10 ? 1 : 0 }).format(v).replace(/[\u202f\u00a0 ]/g, "\u00a0");
}

/** Доля в процентах, целым числом; от нуля — 0. */
export const share = (part: number, total: number) => (total > 0 ? Math.round((part / total) * 100) : 0);

/** Ширина полосы (0–100) от максимума; ненулевое значение — не меньше min, чтобы было видно. */
export function barWidth(value: number, max: number, min = 4): number {
  if (!(max > 0) || !(value > 0)) return 0;
  return Math.max(min, Math.min(100, (value / max) * 100));
}

/** Выполнение плана менеджером: от 100 % — хорошо, ниже 50 % — плохо, иначе — основной цвет; плана нет — нет оценки. */
export function planTone(percent: number | null | undefined): "ok" | "bad" | "accent" | "none" {
  if (percent == null) return "none";
  if (percent >= 100) return "ok";
  return percent < 50 ? "bad" : "accent";
}

// ---------- «Требует внимания» ----------

/** Подписи пунктов: название и источник (раздел · страница). Ключи — с сервера (CrmService.Home). */
export const alertCopy: Record<string, { title: string; source: string }> = {
  "finance.gap": { title: "Кассовый разрыв", source: "Финансы · Платёжный календарь" },
  "finance.loans": { title: "Просроченные платежи по кредитам", source: "Финансы · Кредиты" },
  "crm.debts": { title: "Просроченные платежи клиентов", source: "CRM · Долги" },
  "crm.steps": { title: "Просроченные шаги менеджеров", source: "CRM · Шаги" },
  "crm.close": { title: "Прошла дата закрытия сделки", source: "CRM · Сделки" },
  "trade.late": { title: "Поставки ВЭД опаздывают", source: "ВЭД · Поставки" },
  "service.overdue": { title: "Просроченные заявки сервиса", source: "Сервис · Заявки" },
  "service.unassigned": { title: "Заявки без инженера", source: "Сервис · Заявки" },
  "service.plan": { title: "Просроченное плановое ТО", source: "Сервис · Плановое ТО" },
  "goods.belowMin": { title: "Товары ниже минимума", source: "Склад · 1С" },
  "goods.toOrder": { title: "Пора заказать", source: "Склад · 1С" },
  "issues.overdue": { title: "Просроченные вопросы руководства", source: "Управление · Вопросы" },
};

/** Разделы, которые не ответили (Failed с сервера), — названия для подписи. */
export const sectionNames: Record<string, string> = {
  finance: "Финансы",
  crm: "CRM",
  trade: "ВЭД",
  service: "Сервис",
  goods: "Склад",
  issues: "Вопросы",
};

/** Сколько пунктов видно: на телефоне — первые пять, остальное — по «Ещё N пунктов». */
export function visibleAlerts<T>(items: T[], expanded: boolean, limit = 5): { shown: T[]; hidden: number } {
  if (expanded || items.length <= limit) return { shown: items, hidden: 0 };
  return { shown: items.slice(0, limit), hidden: items.length - limit };
}

// ---------- Деньги ----------

/** Неделя с разрывом — остаток меньше нуля (только когда остаток денег известен из 1С). */
export const gapWeek = (money: Pick<HomeMoney, "connected" | "weeks">) => (money.connected ? money.weeks.findIndex((w) => w.closing < 0) : -1);

/** Высота столбцов недели: от наибольшего поступления или выплаты за четыре недели. */
export function weekBars(weeks: HomeWeek[]): { in: number; out: number }[] {
  const max = Math.max(0, ...weeks.flatMap((w) => [w.in, w.out]));
  return weeks.map((w) => ({ in: barWidth(w.in, max, 3), out: barWidth(w.out, max, 3) }));
}

// ---------- Операции на телефоне ----------

export const OPS_KEY = "onebase.home.ops";
export type OpsSection = "trade" | "lots" | "goods" | "service";

/** Открытый раздел «Операций» на телефоне — один; сохранённое значение проверяется по списку доступных. */
export function openSection(saved: string | null, available: OpsSection[]): OpsSection | null {
  return saved && (available as string[]).includes(saved) ? (saved as OpsSection) : null;
}

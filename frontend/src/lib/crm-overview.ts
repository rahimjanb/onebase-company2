// «Обзор CRM» (components/crm/CrmOverview.tsx): расчёты для карточек — доли долга, полосы этапов и статусов, короткие суммы, шкала выручки.
// Всё из ответа /api/crm/dashboard; функции чистые — проверяются в crm-overview.test.mjs.
import type { Count, Money, MonthSum, StageSum } from "./crm.ts";

const ORDER = ["EUR", "USD", "UZS"];

/** Валюты списков: EUR, USD, UZS, затем остальные по алфавиту. */
export function currenciesOf(lists: Money[][]): string[] {
  const set = new Set(lists.flat().map((m) => m.currency));
  const rank = (c: string) => (ORDER.includes(c) ? ORDER.indexOf(c) : ORDER.length);
  return [...set].sort((a, b) => rank(a) - rank(b) || a.localeCompare(b));
}

/** Сумма в валюте (нет — 0). */
export const amountIn = (list: Money[], currency: string) => list.filter((m) => m.currency === currency).reduce((s, m) => s + m.amount, 0);

/** Долг клиентов: просрочено и в срок (долг − просрочено), доля просрочки — целым процентом для подписи и точной — для полосы. */
export function debtSplit(debt: number, overdue: number) {
  const late = Math.max(0, Math.min(overdue, debt));
  const share = debt > 0 ? (late / debt) * 100 : 0;
  return { overdue: late, onTime: Math.max(0, debt - late), overduePct: Math.round(share), barPct: share };
}

/** Полосы этапов: доля от самого большого этапа (в процентах); ненулевой этап — не уже 3 %, чтобы его было видно. */
export function stageBars(stages: Pick<StageSum, "deals">[]): number[] {
  const max = Math.max(0, ...stages.map((s) => s.deals));
  return stages.map((s) => (max === 0 || s.deals === 0 ? 0 : Math.max(3, (s.deals / max) * 100)));
}

/** Доля в подписи: нет — «0%», округляется до нуля — «<1%», иначе целым процентом (0,99 % — «1%»). */
export function shareLabel(count: number, total: number): string {
  if (total <= 0 || count <= 0) return "0%";
  const pct = Math.round((count / total) * 100);
  return pct === 0 ? "<1%" : `${pct}%`;
}

/** Статусы клиентов для полосы и легенды: количество, доля и подпись доли. */
export function statusShares(items: Count[], total: number) {
  return items.map((c) => ({ name: c.name, count: c.count, pct: total > 0 ? (c.count / total) * 100 : 0, label: shareLabel(c.count, total) }));
}

/** Инициалы для аватара: первые буквы двух первых слов («Promeat Group» → «PG», «Ixlos» → «I»). */
export function initials(name: string): string {
  const words = name.split(/[\s\-–—«»"'()]+/).map((w) => w.match(/[\p{L}\p{N}]/u)?.[0] ?? "").filter(Boolean);
  return words.slice(0, 2).join("").toUpperCase() || "?";
}

const grouped = (value: number, digits = 0) =>
  new Intl.NumberFormat("ru-RU", { maximumFractionDigits: digits, minimumFractionDigits: 0 }).format(value).replace(/[\u202f\u00a0 ]/g, "\u00a0");

/**
 * Короткая сумма для телефона: от миллиарда — «1,7 млрд», от 10 миллионов — «85 млн», меньше — полностью («1 744 874»). units — подписи на
 * языке интерфейса.
 */
export function compactAmount(amount: number, units: { bn: string; mn: string } = { bn: "млрд", mn: "млн" }): string {
  const abs = Math.abs(amount);
  if (abs >= 1e9) return `${grouped(amount / 1e9, 1)}\u00a0${units.bn}`;
  if (abs >= 1e7) return `${grouped(amount / 1e6, abs >= 1e8 ? 0 : 1)}\u00a0${units.mn}`;
  return grouped(amount);
}

/** Выручка за год в валюте — двенадцать месяцев (январь — 1), пустые месяцы с нулём. */
export function revenueSeries(revenue: MonthSum[], year: number, currency: string) {
  return Array.from({ length: 12 }, (_, i) => {
    const key = `${year}-${String(i + 1).padStart(2, "0")}`;
    const rows = revenue.filter((m) => m.month.slice(0, 7) === key);
    return { month: i + 1, amount: rows.reduce((s, m) => s + amountIn(m.amount, currency), 0), deals: rows.reduce((s, m) => s + m.deals, 0) };
  });
}

/** Шкала оси Y: верх — «круглое» число не меньше максимума (1, 2, 2,5, 5 × 10ⁿ), четыре деления от нуля. */
export function niceScale(max: number): { top: number; ticks: number[] } {
  if (!(max > 0)) return { top: 1, ticks: [0, 0.25, 0.5, 0.75, 1] };
  const magnitude = 10 ** Math.floor(Math.log10(max));
  const top = [1, 2, 2.5, 5, 10].map((k) => k * magnitude).find((v) => v >= max) ?? 10 * magnitude;
  return { top, ticks: [0, 1, 2, 3, 4].map((i) => (top * i) / 4) };
}

/** Годы переключателя: из ответа API (годы с данными), без них — только выбранный. */
export const yearsOf = (data: { year: number; years?: number[] }) => (data.years && data.years.length > 0 ? data.years : [data.year]);

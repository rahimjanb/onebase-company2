// Общие классы страницы «Сделки» (палитра CRM: CrmPalette.module.css + deals.module.css).
import { money, type DealStage, type Money } from "@/lib/crm";
import { compactAmount } from "@/lib/crm-overview";

export const focusRing = "outline-none focus-visible:ring-2 focus-visible:ring-accent focus-visible:ring-offset-2 focus-visible:ring-offset-[var(--ov-bg)]";
export const control = "h-9 rounded-[10px] border border-line bg-surface text-sm text-ink";
export const primaryButton = `inline-flex h-9 items-center gap-1.5 rounded-[10px] bg-accent px-3.5 text-sm font-semibold text-white hover:bg-[var(--ov-accent-hover)] ${focusRing}`;
export const secondaryButton = `inline-flex h-9 items-center gap-2 rounded-[10px] border border-line bg-surface px-3.5 text-sm font-medium text-ink hover:bg-muted ${focusRing}`;
export const badge = "inline-flex shrink-0 items-center rounded-md bg-[var(--dl-badge)] px-1.5 py-0.5 text-[11px] font-semibold tabular-nums text-ink-2";

/** Цвет этапа (точка и полоса); пустой этап на полосе — серый. */
export const stageColor = (stage: DealStage, empty = false) => (empty ? "var(--dl-stage-empty)" : `var(--dl-stage-${stage}, var(--color-accent))`);

/** Полная сумма с валютой: «1 526 474 EUR». */
export const fullMoney = (m: Money) => money(m.amount, m.currency);

/** Короткая сумма для телефона: «1,7 млрд UZS», «85 млн UZS», меньше 10 млн — полностью. */
export const shortMoney = (m: Money, units: { bn: string; mn: string }) => `${compactAmount(m.amount, units)} ${m.currency}`;

/**
 * Сумма на полосе этапов (секции узкие): как на телефоне, но и от миллиона — «1,5 млн EUR» (а не «1 526 474 EUR»), чтобы помещалась
 * в секцию; полная сумма — в подсказке.
 */
export function stripMoney(m: Money, units: { bn: string; mn: string }) {
  const abs = Math.abs(m.amount);
  if (abs < 1e6 || abs >= 1e7) return shortMoney(m, units);
  const mn = new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 1 }).format(m.amount / 1e6);
  return `${mn}\u00a0${units.mn}\u00a0${m.currency}`;
}

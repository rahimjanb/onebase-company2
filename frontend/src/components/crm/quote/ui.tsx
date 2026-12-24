"use client";

// «Новое КП»: общие части страницы — карточка с заголовком, поле с подписью и подсказкой, чип источника, сегменты, суммы.
// Токены — quote.module.css (--kp-*), без теней; карточки r12, поля 40px (в таблице 36px), r8.

import { createContext, useContext, useId, useState } from "react";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import { quoteSourceLabels, type CalcResult, type LineSource, type QuoteDealOption, type QuoteEquipment } from "@/lib/quotes";
import { groupedText, parseNum, type LineForm, type Problem, type QuoteForm } from "@/lib/quote-form";
import s from "./quote.module.css";

export const focusRing = "outline-none focus-visible:ring-2 focus-visible:ring-[var(--kp-accent)] focus-visible:ring-offset-2 focus-visible:ring-offset-[var(--kp-card)]";
export const field = s.field;
export const fieldSm = `${s.field} ${s.fieldSm}`;
export const primaryButton = `inline-flex h-10 items-center justify-center gap-2 rounded-lg bg-[var(--kp-accent)] px-4 text-sm font-semibold text-white hover:bg-[var(--kp-accent-hover)] disabled:opacity-50 ${focusRing}`;
export const secondaryButton = `inline-flex h-10 items-center justify-center gap-2 rounded-lg border border-[var(--kp-border)] bg-[var(--kp-card)] px-3.5 text-sm font-medium text-[var(--kp-ink)] hover:bg-[var(--kp-head)] disabled:opacity-50 ${focusRing}`;
export const ghostButton = `inline-flex items-center gap-1.5 rounded-md text-sm font-medium text-[var(--kp-accent-ink)] hover:underline disabled:opacity-50 ${focusRing}`;

/** Сумма с разрядами (неразрывные пробелы), «−» для отрицательных. */
export function money(value: number | null | undefined, digits = 0): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return "—";
  const r = Math.round(Math.abs(value) * 10 ** digits) / 10 ** digits;
  const [whole, frac] = r.toFixed(digits).split(".");
  return `${value < 0 && r !== 0 ? "−" : ""}${whole.replace(/\B(?=(\d{3})+(?!\d))/g, " ")}${frac ? `,${frac}` : ""}`;
}

/** Процент: «37,2», «−2,8». */
export const pct = (value: number) => {
  const r = Math.round(value * 10) / 10;
  return `${r < 0 ? "−" : ""}${String(Math.abs(r)).replace(".", ",")}`;
};

// ---------- Состояние редактора ----------

export type QuoteMode = "edit" | "fix" | "view";

export type QuoteCtx = {
  form: QuoteForm;
  calc: CalcResult;
  plan: number;
  seesCost: boolean;
  /** Можно править: черновик (автосохранение) или исправление выставленного (с причиной). */
  editable: boolean;
  /** КП из сервисной заявки: позиции и количество запчастей — только в заявке. */
  locked: boolean;
  /** Показать ошибки полей (после попытки сохранить или при уходе со страницы). */
  showErrors: boolean;
  problems: Problem[];
  set: (patch: Partial<QuoteForm>) => void;
  setLine: (key: string, patch: Partial<LineForm>) => void;
  flash: string | null;
  /** Оборудование клиента и единицы КП — для выбора и названий единиц. */
  equipment: QuoteEquipment[];
  /** Сделки клиента для поля «Сделка» (открытые — выше). */
  deals: QuoteDealOption[];
  /** Можно ли менять сделку КП: у нового — да, у сохранённого — кто может менять КП клиента (и в просмотре выставленного). */
  canLinkDeal: boolean;
  dealBusy: boolean;
  /** Выбрать сделку: у нового КП — в форму (уйдёт с созданием), у сохранённого — сразу на сервер, с записью в журнал. */
  chooseDeal: (id: string | null) => void;
};

export const Ctx = createContext<QuoteCtx | null>(null);

export function useQuote(): QuoteCtx {
  const ctx = useContext(Ctx);
  if (!ctx) throw new Error("useQuote — вне редактора КП");
  return ctx;
}

/** Ошибка поля формы или строки (видна после попытки сохранить). */
export function useProblem(fieldName: string, line?: string): string | null {
  const { problems, showErrors } = useQuote();
  if (!showErrors) return null;
  return problems.find((p) => p.field === fieldName && p.line === line)?.text ?? null;
}

// ---------- Карточка, поле, чипы ----------

/** Карточка: значок 28px, заголовок 15/600, справа — действие; на телефоне перед заголовком — номер шага. */
export function Card({
  icon,
  title,
  step,
  action,
  children,
  className = "",
  bodyClass = "p-4 md:p-5",
  id,
}: {
  icon?: React.ReactNode;
  title: string;
  step?: number;
  action?: React.ReactNode;
  children: React.ReactNode;
  className?: string;
  bodyClass?: string;
  id?: string;
}) {
  const headingId = useId();
  return (
    <section id={id} aria-labelledby={headingId} className={`min-w-0 rounded-xl border border-[var(--kp-border)] bg-[var(--kp-card)] max-md:rounded-2xl ${className}`}>
      <header className="flex min-h-[60px] items-center gap-3 border-b border-[var(--kp-divider)] px-4 py-3 md:px-5">
        {step !== undefined && (
          <span className="grid size-7 shrink-0 place-items-center rounded-full bg-[var(--kp-accent)] text-[13px] font-semibold text-white md:hidden" aria-hidden>
            {step}
          </span>
        )}
        {icon && (
          <span className={`grid size-7 shrink-0 place-items-center rounded-lg bg-[var(--kp-plate)] text-[var(--kp-ink2)] ${step !== undefined ? "max-md:hidden" : ""}`} aria-hidden>
            {icon}
          </span>
        )}
        <h2 id={headingId} className="min-w-0 flex-1 truncate text-[15px] font-semibold text-[var(--kp-ink)]">
          {title}
        </h2>
        {action}
      </header>
      <div className={bodyClass}>{children}</div>
    </section>
  );
}

/** Поле: подпись 12.5/500, подсказка 11.5; ошибка — красным под полем (вместо подсказки). */
export function Field({
  label,
  hint,
  error,
  children,
  className = "",
  htmlFor,
}: {
  label: string;
  hint?: React.ReactNode;
  error?: string | null;
  children: React.ReactNode;
  className?: string;
  htmlFor?: string;
}) {
  return (
    <div className={`min-w-0 ${className}`}>
      <label htmlFor={htmlFor} className="mb-1.5 block text-[12.5px] font-medium text-[var(--kp-ink2)]">
        {label}
      </label>
      {children}
      {error ? (
        <p className="mt-1 text-[11.5px] leading-snug text-[var(--kp-bad-ink)]">{error}</p>
      ) : hint ? (
        <p className="mt-1 text-[11.5px] leading-snug text-[var(--kp-ink3)]">{hint}</p>
      ) : null}
    </div>
  );
}

const sourceTone: Record<LineSource, string> = {
  Order: "bg-[var(--kp-chip-order)] text-[var(--kp-chip-order-ink)]",
  Stock: "bg-[var(--kp-chip-stock)] text-[var(--kp-chip-stock-ink)]",
  Manual: "bg-[var(--kp-chip-service)] text-[var(--kp-chip-service-ink)]",
};

/** Чип источника: под заказ — жёлтый, со склада — зелёный, услуга — синий. */
export function SourceChip({ source, className = "" }: { source: LineSource; className?: string }) {
  const t = useT();
  return (
    <span className={`inline-flex h-6 shrink-0 items-center whitespace-nowrap rounded-md px-2 text-[12px] font-medium ${sourceTone[source]} ${className}`}>
      {t(quoteSourceLabels[source])}
    </span>
  );
}

/** Сегменты (округление, срок действия): кнопки-чипы, выбранный — акцентом. */
export function Chips<T extends string | number>({
  items,
  value,
  onChange,
  label,
  disabled,
}: {
  items: { value: T; label: string }[];
  value: T | null;
  onChange: (value: T) => void;
  label: string;
  disabled?: boolean;
}) {
  return (
    <div role="group" aria-label={label} className="flex flex-wrap gap-1.5">
      {items.map((item) => {
        const active = item.value === value;
        return (
          <button
            key={String(item.value)}
            type="button"
            disabled={disabled}
            aria-pressed={active}
            onClick={() => onChange(item.value)}
            className={`h-8 rounded-lg border px-3 text-[13px] font-medium transition-colors disabled:opacity-60 ${focusRing} ${
              active
                ? "border-[var(--kp-accent)] bg-[var(--kp-accent-soft)] text-[var(--kp-accent-ink)]"
                : "border-[var(--kp-border)] bg-[var(--kp-card)] text-[var(--kp-ink2)] hover:bg-[var(--kp-head)]"
            }`}>
            {item.label}
          </button>
        );
      })}
    </div>
  );
}

/** Поле с единицей справа («%», «сум», «€»). */
/**
 * Поле суммы: вне фокуса — с разрядами («13 900», «3 900 000»), в фокусе — как ввели. Меняется только показ: значение формы
 * остаётся строкой ввода, поэтому КП не становится «изменённым» от одного фокуса.
 */
export function NumInput({ value, onFocus, onBlur, ...rest }: Omit<React.InputHTMLAttributes<HTMLInputElement>, "value"> & { value: string }) {
  const [focused, setFocused] = useState(false);
  const n = parseNum(value);
  return (
    <input {...rest} value={focused || n === null ? value : groupedText(n)} inputMode="decimal"
      onFocus={(e) => { setFocused(true); onFocus?.(e); }}
      onBlur={(e) => { setFocused(false); onBlur?.(e); }} />
  );
}

export function Suffixed({ suffix, children }: { suffix: string; children: React.ReactNode }) {
  return (
    <div className="relative">
      {children}
      <span className="pointer-events-none absolute inset-y-0 right-3 flex items-center text-[13px] text-[var(--kp-ink3)]" aria-hidden>
        {suffix}
      </span>
    </div>
  );
}

/**
 * Шторка страницы КП: общий Sheet рисуется в корне приложения (портал) — вне корня страницы, поэтому содержимое и подвал оборачиваются
 * в .kp (токены --kp-*).
 */
export function KpSheet({
  open,
  onClose,
  title,
  subtitle,
  footer,
  children,
  size,
}: {
  open: boolean;
  onClose: () => void;
  title: string;
  subtitle?: string;
  footer?: React.ReactNode;
  children: React.ReactNode;
  size?: "md" | "xl";
}) {
  return (
    <Sheet open={open} onClose={onClose} title={title} subtitle={subtitle} size={size} footer={footer ? <div className={s.kp}>{footer}</div> : undefined}>
      <div className={s.kp}>{children}</div>
    </Sheet>
  );
}

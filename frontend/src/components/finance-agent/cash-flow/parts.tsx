"use client";

import { field } from "@/components/ai/form";
import { useT } from "@/i18n/client";
import {
  itemsFor,
  money,
  sectionLabel,
  type CashFlowOptions,
  type Direction,
  type ItemOption,
  type Section,
} from "@/lib/cash-flow";

/** Общие мелочи экранов ДДС: метка, поле с подписью, выбор юрлица, статьи и проекта, ошибки. */

export function Badge({ tone, children, title }: { tone: string; children: React.ReactNode; title?: string }) {
  return (
    <span className={`inline-flex items-center whitespace-nowrap rounded-md px-2 py-0.5 text-xs font-medium ${tone}`} title={title}>
      {children}
    </span>
  );
}

export function Labeled({ label, hint, children, className = "" }: { label: string; hint?: string; children: React.ReactNode; className?: string }) {
  return (
    <label className={`grid gap-1 text-sm ${className}`}>
      <span className="text-ink-2">{label}</span>
      {children}
      {hint && <span className="text-xs text-ink-3">{hint}</span>}
    </label>
  );
}

export function ErrorText({ error }: { error: string | null }) {
  return error ? <p className="text-sm text-bad">{error}</p> : null;
}

export function errorText(e: unknown): string {
  return e instanceof Error ? e.message : String(e);
}

/** Сумма в сумах со знаком (поступление — зелёным, платёж — обычным), ноль — «—». */
export function Uzs({ value, className = "" }: { value: number; className?: string }) {
  return <span className={`tabular-nums ${value > 0 ? "text-ok" : ""} ${className}`}>{Math.abs(value) < 0.005 ? "—" : money(value, 0)}</span>;
}

export function EntitySelect({
  options,
  value,
  onChange,
  all,
  disabled,
}: {
  options: CashFlowOptions;
  value: string;
  onChange: (value: string) => void;
  /** Подпись пункта «все юрлица»; без неё — выбор обязателен. */
  all?: string;
  disabled?: boolean;
}) {
  const t = useT();
  return (
    <select className={field} value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
      {all !== undefined ? <option value="">{all}</option> : value === "" && <option value="">{t("Выберите юрлицо…")}</option>}
      {options.legalEntities.map((e) => (
        <option key={e.id} value={e.id}>{e.name}</option>
      ))}
    </select>
  );
}

/** Статьи по разделам: только подходящие юрлицу и направлению (и выбранная — даже если выключена). */
export function ItemSelect({
  items,
  legalEntityId,
  direction,
  value,
  onChange,
  empty,
  disabled,
}: {
  items: ItemOption[];
  legalEntityId: string | null;
  direction: Direction | null;
  value: string;
  onChange: (value: string) => void;
  empty: string;
  disabled?: boolean;
}) {
  const t = useT();
  const list = itemsFor(items, legalEntityId, direction, value || null);
  const sections = (Object.keys(sectionLabel) as Section[]).map((s) => ({ section: s, items: list.filter((i) => i.section === s) })).filter((g) => g.items.length > 0);
  return (
    <select className={field} value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
      <option value="">{empty}</option>
      {sections.map((g) => (
        <optgroup key={g.section} label={t(sectionLabel[g.section])}>
          {g.items.map((i) => (
            <option key={i.id} value={i.id}>{i.name}{i.active ? "" : ` (${t("выключена")})`}</option>
          ))}
        </optgroup>
      ))}
    </select>
  );
}

export function ProjectSelect({ options, value, onChange }: { options: CashFlowOptions; value: string; onChange: (value: string) => void }) {
  const t = useT();
  return (
    <select className={field} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">{t("Без проекта")}</option>
      {options.projects.map((p) => (
        <option key={p.id} value={p.id}>{p.name}</option>
      ))}
    </select>
  );
}

/** Сводная цифра наверху экрана. */
export function Stat({ label, value, tone = "", hint }: { label: string; value: string; tone?: string; hint?: string }) {
  return (
    <div className="min-w-0 rounded-xl border border-line bg-surface p-3 sm:p-4">
      <div className="truncate text-xs text-ink-3">{label}</div>
      <div className={`mt-1 truncate text-base font-semibold tabular-nums sm:text-lg ${tone}`}>{value}</div>
      {hint && <div className="mt-0.5 truncate text-xs text-ink-3">{hint}</div>}
    </div>
  );
}

/** Вкладки-фильтры (горизонтальная лента; на телефоне прокручивается внутри себя). */
export function Pills<T extends string>({ value, onChange, items }: { value: T; onChange: (value: T) => void; items: { key: T; label: string; count?: number }[] }) {
  return (
    <div className="-mx-1 flex gap-1 overflow-x-auto px-1 pb-1">
      {items.map((i) => (
        <button
          key={i.key}
          type="button"
          onClick={() => onChange(i.key)}
          className={`shrink-0 whitespace-nowrap rounded-full border px-3 py-1 text-sm ${value === i.key ? "border-accent bg-accent/10 font-medium text-accent" : "border-line text-ink-2 hover:bg-muted"}`}
        >
          {i.label}
          {i.count !== undefined && i.count > 0 && <span className="ml-1 tabular-nums text-ink-3">{i.count}</span>}
        </button>
      ))}
    </div>
  );
}

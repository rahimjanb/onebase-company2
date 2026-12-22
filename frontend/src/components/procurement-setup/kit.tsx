"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useCallback, useEffect, useState } from "react";
import { bff } from "@/lib/bff";
import { useT } from "@/i18n/client";

/** Вкладки «Настройки → Закупки». Уведомления и автоматизация — следующий этап плана, их здесь пока нет. */
export const setupTabs = [
  { href: "/settings/procurement", label: "Типы и процессы" },
  { href: "/settings/procurement/approvals", label: "Согласование" },
  { href: "/settings/procurement/terms", label: "Условия оплаты" },
  { href: "/settings/procurement/clients", label: "Клиенты" },
  { href: "/settings/procurement/suppliers", label: "Поставщики" },
  { href: "/settings/procurement/documents", label: "Документы" },
  { href: "/settings/procurement/calendar", label: "Календарь" },
  { href: "/settings/procurement/notifications", label: "Уведомления" },
  { href: "/settings/procurement/automation", label: "Автоматизация" },
  { href: "/settings/procurement/responsible", label: "Ответственные" },
  { href: "/settings/procurement/journal", label: "История" },
];

export function SetupNav() {
  const t = useT();
  const pathname = usePathname();
  return (
    <nav aria-label={t("Разделы настроек закупок")} className="-mx-4 mb-6 overflow-x-auto border-b border-line px-4 sm:mx-0 sm:px-0">
      <div className="flex min-w-max gap-1">
        {setupTabs.map((tab) => {
          const active =
            tab.href === "/settings/procurement" ? pathname === tab.href || pathname.startsWith("/settings/procurement/types") : pathname.startsWith(tab.href);
          return (
            <Link
              key={tab.href}
              href={tab.href}
              aria-current={active ? "page" : undefined}
              className={`-mb-px whitespace-nowrap border-b-2 px-3 py-2.5 text-sm font-medium ${active ? "border-accent text-ink" : "border-transparent text-ink-2 hover:text-ink"}`}
            >
              {t(tab.label)}
            </Link>
          );
        })}
      </div>
    </nav>
  );
}

export const input =
  "h-10 w-full rounded-lg border border-line bg-surface px-3 text-sm text-ink placeholder:text-ink-3 focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/20 disabled:opacity-60";
export const textarea =
  "w-full rounded-lg border border-line bg-surface px-3 py-2 text-sm text-ink placeholder:text-ink-3 focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/20 disabled:opacity-60";
export const small =
  "inline-flex h-8 items-center gap-1.5 rounded-lg border border-line bg-surface px-2.5 text-xs font-medium text-ink hover:bg-muted disabled:opacity-50";
export const iconButton = "grid size-8 shrink-0 place-items-center rounded-lg text-ink-3 hover:bg-muted hover:text-ink disabled:opacity-40";

/** Поле с подписью и подсказкой под ним. */
export function Labeled({ label, hint, children, className = "" }: { label: string; hint?: string; children: React.ReactNode; className?: string }) {
  const t = useT();
  return (
    <label className={`block ${className}`}>
      <span className="mb-1 block text-xs font-medium text-ink-2">{t(label)}</span>
      {children}
      {hint && <span className="mt-1 block text-xs text-ink-3">{t(hint)}</span>}
    </label>
  );
}

/** Галочка с подписью и пояснением. */
export function Check({
  checked,
  onChange,
  label,
  hint,
  disabled = false,
}: {
  checked: boolean;
  onChange: (value: boolean) => void;
  label: string;
  hint?: string;
  disabled?: boolean;
}) {
  const t = useT();
  return (
    <label className={`flex items-start gap-2.5 text-sm ${disabled ? "opacity-60" : "cursor-pointer"}`}>
      <input type="checkbox" className="mt-0.5 size-4 shrink-0 accent-[var(--color-accent)]" checked={checked} disabled={disabled} onChange={(e) => onChange(e.target.checked)} />
      <span>
        <span className="text-ink">{t(label)}</span>
        {hint && <span className="block text-xs text-ink-3">{t(hint)}</span>}
      </span>
    </label>
  );
}

/** Выбор из списка; пустое значение — null. Подписи вариантов переводятся по словарю (это подписи каталога сервера). */
export function Pick({
  value,
  onChange,
  options,
  empty,
  label,
  disabled = false,
  className = "",
  translate = true,
}: {
  value: string | null | undefined;
  onChange: (value: string | null) => void;
  options: { value: string; title: string }[];
  /** Подпись пустого варианта; без неё пустого варианта нет. */
  empty?: string;
  label: string;
  disabled?: boolean;
  className?: string;
  /** false — подписи — данные (имена сотрудников, клиентов), их не переводим. */
  translate?: boolean;
}) {
  const t = useT();
  return (
    <select
      aria-label={t(label)}
      value={value ?? ""}
      disabled={disabled}
      onChange={(e) => onChange(e.target.value === "" ? null : e.target.value)}
      className={`${input} ${className}`}
    >
      {empty !== undefined && <option value="">{t(empty)}</option>}
      {value && !options.some((o) => o.value === value) && <option value={value}>{t("(нет в списке)")}</option>}
      {options.map((o) => (
        <option key={o.value} value={o.value}>
          {translate ? t(o.title) : o.title}
        </option>
      ))}
    </select>
  );
}

/** Число или пусто. */
export function NumberInput({
  value,
  onChange,
  label,
  min,
  max,
  step,
  placeholder,
  disabled = false,
  className = "",
}: {
  value: number | null | undefined;
  onChange: (value: number | null) => void;
  label: string;
  min?: number;
  max?: number;
  step?: number | "any";
  placeholder?: string;
  disabled?: boolean;
  className?: string;
}) {
  const t = useT();
  return (
    <input
      type="number"
      inputMode="decimal"
      aria-label={t(label)}
      className={`${input} ${className}`}
      value={value ?? ""}
      min={min}
      max={max}
      step={step}
      placeholder={placeholder ? t(placeholder) : undefined}
      disabled={disabled}
      onChange={(e) => onChange(e.target.value === "" ? null : Number(e.target.value))}
    />
  );
}

/** Запрос с «занято» и текстом ошибки: run(() => bff(...)) — true, если получилось. */
export function useBusy() {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const run = useCallback(async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
      return true;
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      return false;
    } finally {
      setBusy(false);
    }
  }, []);
  return { busy, error, setError, run };
}

/** Метка «только просмотр»: настройки видны всем, кто настраивает закупки, менять — со своим правом. */
export function ReadOnlyNote({ right }: { right: string }) {
  const t = useT();
  return (
    <p className="mb-4 rounded-lg border border-line bg-muted px-3 py-2 text-sm text-ink-2">
      {t("Только просмотр: менять может сотрудник с правом «{right}».", { right: t(right) })}
    </p>
  );
}

/** Имена клиентов и поставщиков по id (в правилах и условиях хранится только id); add — запомнить выбранное в поиске. */
export function useNames(clients: (string | null)[], suppliers: (string | null)[]) {
  const [names, setNames] = useState<Record<string, string>>({});
  const key = `${clients.filter(Boolean).sort().join(",")}|${suppliers.filter(Boolean).sort().join(",")}`;
  useEffect(() => {
    const [c, s] = key.split("|").map((x) => (x ? x.split(",") : []));
    if (c.length === 0 && s.length === 0) return;
    let alive = true;
    bff<{ clients: Record<string, string>; suppliers: Record<string, string> }>("procurement/setup/names", {
      method: "POST",
      body: JSON.stringify({ clients: c, suppliers: s }),
    })
      .then((r) => alive && setNames((prev) => ({ ...prev, ...r.clients, ...r.suppliers })))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [key]);
  const add = useCallback((id: string, name: string) => setNames((prev) => ({ ...prev, [id]: name })), []);
  return { names, add };
}

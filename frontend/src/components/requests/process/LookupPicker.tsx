"use client";

import { useEffect, useId, useRef, useState } from "react";
import { Loader2, Search, X } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import type { Lookup } from "@/lib/procurement-process";

const field =
  "h-10 w-full rounded-[10px] border border-line bg-surface pl-9 pr-9 text-sm text-ink placeholder:text-ink-3 focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/25";

/**
 * Выбор из справочника с поиском на сервере (клиенты, поставщики, сотрудники): ввод — запрос с задержкой, список — до 20 строк с
 * подсказкой (телефон, ИНН, должность). Выбранное — строкой с «×». path — адрес справочника без /bff/api (например,
 * procurement/process/lookup/clients); searchable=false — список целиком без поиска (оборудование клиента).
 */
export function LookupPicker({
  path,
  value,
  onChange,
  placeholder,
  label,
  required = false,
  searchable = true,
  disabled = false,
  hideLabel = false,
}: {
  path: string;
  value: Lookup | null;
  onChange: (value: Lookup | null) => void;
  placeholder: string;
  label: string;
  required?: boolean;
  searchable?: boolean;
  disabled?: boolean;
  /** Подпись только для экранного диктора — когда над полем уже есть заголовок (панель фильтров). */
  hideLabel?: boolean;
}) {
  const t = useT();
  const id = useId();
  const [query, setQuery] = useState("");
  const [open, setOpen] = useState(false);
  const [rows, setRows] = useState<Lookup[] | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const box = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    let alive = true;
    const timer = window.setTimeout(
      async () => {
        setLoading(true);
        setError(null);
        try {
          const sep = path.includes("?") ? "&" : "?";
          const found = await bff<Lookup[]>(searchable && query.trim() ? `${path}${sep}q=${encodeURIComponent(query.trim())}` : path);
          if (alive) setRows(found);
        } catch (e) {
          if (alive) setError(e instanceof Error ? e.message : String(e));
        } finally {
          if (alive) setLoading(false);
        }
      },
      searchable ? 300 : 0,
    );
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
  }, [open, query, path, searchable]);

  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => {
      if (box.current && !box.current.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener("mousedown", close);
    return () => document.removeEventListener("mousedown", close);
  }, [open]);

  if (value) {
    return (
      <div className="grid gap-1">
        <span className={hideLabel ? "sr-only" : "text-xs font-medium text-ink-2"}>
          {label}
          {required && <span className="text-bad"> *</span>}
        </span>
        <div className="flex h-10 items-center gap-2 rounded-[10px] border border-line bg-muted/40 px-3 text-sm text-ink">
          <span className="min-w-0 flex-1 truncate">
            {value.name}
            {value.hint && <span className="text-ink-3"> · {value.hint}</span>}
          </span>
          {!disabled && (
            <button type="button" onClick={() => onChange(null)} className="grid size-7 shrink-0 place-items-center rounded-full text-ink-3 hover:bg-muted hover:text-ink" aria-label={t("Убрать «{name}»", { name: value.name })}>
              <X className="size-3.5" aria-hidden />
            </button>
          )}
        </div>
      </div>
    );
  }

  return (
    <div ref={box} className="relative grid gap-1">
      <label htmlFor={id} className={hideLabel ? "sr-only" : "text-xs font-medium text-ink-2"}>
        {label}
        {required && <span className="text-bad"> *</span>}
      </label>
      <div className="relative">
        <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
        <input
          id={id}
          type="search"
          value={query}
          disabled={disabled}
          readOnly={!searchable}
          onFocus={() => setOpen(true)}
          onClick={() => setOpen(true)}
          onChange={(e) => {
            setQuery(e.target.value);
            setOpen(true);
          }}
          onKeyDown={(e) => {
            if (e.key === "Escape") setOpen(false);
          }}
          placeholder={placeholder}
          className={field}
          role="combobox"
          aria-expanded={open}
          aria-controls={`${id}-list`}
          autoComplete="off"
        />
        {loading && <Loader2 className="absolute right-3 top-1/2 size-4 -translate-y-1/2 animate-spin text-ink-3" aria-hidden />}
      </div>
      {open && (
        <ul id={`${id}-list`} role="listbox" className="absolute left-0 right-0 top-full z-30 mt-1 max-h-64 overflow-y-auto rounded-xl border border-line bg-surface-solid p-1 shadow-lg">
          {error ? (
            <li className="px-3 py-2 text-sm text-bad">{error}</li>
          ) : rows === null ? (
            <li className="px-3 py-2 text-sm text-ink-3">{t("Загрузка…")}</li>
          ) : rows.length === 0 ? (
            <li className="px-3 py-2 text-sm text-ink-3">{t("Ничего не найдено")}</li>
          ) : (
            rows.map((r) => (
              <li key={r.id} role="option" aria-selected={false}>
                <button
                  type="button"
                  onClick={() => {
                    onChange(r);
                    setOpen(false);
                    setQuery("");
                  }}
                  className="block w-full rounded-lg px-3 py-2 text-left text-sm text-ink hover:bg-muted"
                >
                  <span className="block truncate">{r.name}</span>
                  {r.hint && <span className="block truncate text-xs text-ink-3">{r.hint}</span>}
                </button>
              </li>
            ))
          )}
        </ul>
      )}
    </div>
  );
}

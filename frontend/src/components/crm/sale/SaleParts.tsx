"use client";

import { useEffect, useId, useState } from "react";
import { ArrowLeft, ChevronDown, CircleCheck, Loader2, PackageX, Repeat, Search, TriangleAlert } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { qty, sum, type ClientRow, type Page, type Ref, type SaleClient, type StockItem } from "@/lib/crm";
import { avatarInitials, originalOf, pickable } from "@/lib/crm-sale";
import styles from "./SaleDialog.module.css";

/** Поле окна: 42 px на компьютере, 46 px на телефоне, скругление 9; ошибка — красная рамка, подсвеченное (посчитано само) — голубая. */
export const field = (state: { invalid?: boolean; hi?: boolean } = {}) =>
  `h-[46px] md:h-[42px] w-full rounded-[9px] border bg-surface px-3 text-[16px] md:text-[14px] text-ink placeholder:text-ink-4 outline-none transition-colors focus:border-accent focus:ring-[3px] focus:ring-accent/15 disabled:cursor-not-allowed disabled:opacity-60 ${
    state.invalid ? "border-bad" : state.hi ? "border-[var(--sd-field-hi)]" : "border-line hover:border-line-strong"
  }`;

export function Label({ htmlFor, text, required }: { htmlFor?: string; text: string; required?: boolean }) {
  const t = useT();
  return (
    <label htmlFor={htmlFor} className="mb-1.5 block text-[12.5px] font-medium text-ink-2">
      {t(text)}
      {required && (
        <span className="text-bad" aria-hidden>
          {" "}*
        </span>
      )}
    </label>
  );
}

export function Hint({ id, text, error }: { id?: string; text: string | null | undefined; error?: boolean }) {
  if (!text) return null;
  return (
    <p id={id} className={`mt-1.5 text-[11.5px] leading-4 ${error ? "font-medium text-[var(--ov-bad-ink)]" : "text-ink-3"}`}>
      {text}
    </p>
  );
}

/** Шаг окна: номер в тёмном кружке и заголовок; на телефоне — белая карточка. */
export function Step({ n, title, extra, mobile, children }: { n: number; title: string; extra?: React.ReactNode; mobile: boolean; children: React.ReactNode }) {
  const t = useT();
  const id = useId();
  return (
    <section aria-labelledby={id} className={mobile ? "rounded-2xl bg-surface p-4" : ""}>
      <header className="mb-3.5 flex items-center gap-2.5">
        <span className="grid size-5 shrink-0 place-items-center rounded-full bg-[var(--sd-dark)] text-[11px] font-semibold text-[var(--sd-dark-ink)]" aria-hidden>
          {n}
        </span>
        <h3 id={id} className="text-[14px] font-semibold text-ink">
          {t(title)}
        </h3>
        {extra}
      </header>
      {children}
    </section>
  );
}

/** Выпадающий список со значком слева и стрелкой справа. */
export function Select({ id, icon, invalid, describedBy, value, onChange, disabled, children, label }: {
  id: string;
  icon?: React.ReactNode;
  invalid?: boolean;
  describedBy?: string;
  value: string;
  onChange: (value: string) => void;
  disabled?: boolean;
  children: React.ReactNode;
  label?: string;
}) {
  return (
    <div className="relative">
      {icon && <span className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-ink-3 [&>svg]:size-4">{icon}</span>}
      <select id={id} value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled} aria-invalid={invalid || undefined} aria-describedby={describedBy}
        aria-label={label} className={`${field({ invalid })} appearance-none truncate pr-9 ${icon ? "pl-9" : ""}`}>
        {children}
      </select>
      <ChevronDown className="pointer-events-none absolute right-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
    </div>
  );
}

/** Строка о долге клиента: «Долг N сум · ✓ просрочки нет · отсрочка N дн.» или «Просрочено N сум · N дн.». */
function DebtLine({ card, mobile }: { card: SaleClient; mobile: boolean }) {
  const t = useT();
  const term = t("отсрочка {n} дн.", { n: card.termDays });
  const debt = card.debt > 0 ? t("Долг {sum} сум", { sum: sum(card.debt) }) : t("Долга нет");
  if (card.overdue > 0)
    return (
      <p className="text-[12.5px] leading-5 text-ink-2">
        {debt} · <span className="font-semibold text-[var(--ov-bad-ink)]">{t("Просрочено {sum} сум · {days} дн.", { sum: sum(card.overdue), days: card.daysOverdue })}</span> · {term}
      </p>
    );
  return (
    <p className="text-[12.5px] leading-5 text-ink-2">
      {debt}
      {!mobile && (
        <>
          {" · "}
          <span className="font-medium text-[var(--ov-ok-ink)]">✓ {t("просрочки нет")}</span>
        </>
      )}
      {" · "}
      {term}
    </p>
  );
}

/**
 * Карточка клиента: инициалы, название, долг, просрочка и отсрочка (как в «Долгах»). Просрочка — красная карточка и предупреждение;
 * сохранять это не мешает. onChange — «Другой клиент» (на телефоне «Сменить»); при исправлении клиента не меняют.
 */
export function ClientCard({ client, card, onChange, mobile }: { client: Ref; card: SaleClient | null; onChange: (() => void) | null; mobile: boolean }) {
  const t = useT();
  const overdue = (card?.overdue ?? 0) > 0;
  return (
    <div>
      <div className={`flex items-center gap-3 rounded-xl border p-3 ${overdue ? "border-[var(--sd-bad-line)] bg-bad-soft" : "border-transparent bg-[var(--sd-card)]"}`}>
        <span className="grid size-[38px] shrink-0 place-items-center rounded-full bg-accent-soft text-[13px] font-semibold text-accent-strong" aria-hidden>
          {avatarInitials(client.name)}
        </span>
        <div className="min-w-0 flex-1">
          <div className="flex items-baseline justify-between gap-2">
            <p className="truncate text-[15px] font-semibold text-ink">{client.name}</p>
            {mobile && onChange && (
              <button type="button" onClick={onChange} className="shrink-0 text-[13px] font-semibold text-[var(--ov-link)]">
                {t("Сменить")}
              </button>
            )}
          </div>
          {card ? <DebtLine card={card} mobile={mobile} /> : <p className="h-5 w-40 animate-pulse rounded bg-line/60" aria-label={t("Загрузка…")} />}
        </div>
        {!mobile && onChange && (
          <button type="button" onClick={onChange}
            className="inline-flex h-8 shrink-0 items-center gap-1.5 rounded-lg border border-line bg-surface px-2.5 text-[12.5px] font-medium text-ink-2 hover:border-line-strong hover:text-ink">
            <Repeat className="size-3.5" aria-hidden />
            {t("Другой клиент")}
          </button>
        )}
      </div>
      {card && overdue && (
        <p role="status" className="mt-2 flex items-start gap-2 text-[12.5px] font-medium text-[var(--ov-bad-ink)]">
          <TriangleAlert className="mt-0.5 size-4 shrink-0" aria-hidden />
          {t("У клиента просроченный долг — проверьте, можно ли отгружать")}
        </p>
      )}
      {card && !overdue && mobile && (
        <p className="mt-2 flex items-center gap-1.5 text-[12.5px] font-medium text-[var(--ov-ok-ink)]">
          <CircleCheck className="size-4 shrink-0" aria-hidden />
          {t("Просрочки нет — можно отгружать")}
        </p>
      )}
    </div>
  );
}

/** Список подсказок под полем поиска: стрелки — выбор, Enter — взять, Esc — закрыть. */
function useListKeys(count: number, enabled: (i: number) => boolean) {
  const [active, setActive] = useState(-1);
  const move = (step: 1 | -1) => {
    for (let n = 1; n <= count; n++) {
      const i = (((active + step * n) % count) + count) % count;
      if (enabled(i)) return setActive(i);
    }
  };
  return { active, setActive, move };
}

/** Поиск клиента по названию или ИНН (вместо карточки, пока клиент не выбран). */
export function ClientSearch({ id, invalid, describedBy, onPick, inputRef }: {
  id: string;
  invalid: boolean;
  describedBy?: string;
  onPick: (client: Ref) => void;
  inputRef?: React.Ref<HTMLInputElement>;
}) {
  const t = useT();
  const [query, setQuery] = useState("");
  const [found, setFound] = useState<Ref[] | null>(null);
  const [open, setOpen] = useState(false);
  const list = useId();
  const keys = useListKeys(found?.length ?? 0, () => true);
  useEffect(() => {
    if (!open) return;
    let stale = false;
    const timer = setTimeout(() => {
      bff<Page<ClientRow>>(`crm/clients?${new URLSearchParams({ q: query.trim(), pageSize: "8" })}`)
        .then((page) => {
          if (stale) return;
          setFound(page.items.map((c) => ({ id: c.id, name: c.name })));
          keys.setActive(page.items.length ? 0 : -1);
        })
        .catch(() => !stale && setFound([]));
    }, 200);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [query, open]);
  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === "ArrowDown" || e.key === "ArrowUp") {
      e.preventDefault();
      setOpen(true);
      keys.move(e.key === "ArrowDown" ? 1 : -1);
    } else if (e.key === "Enter") {
      e.preventDefault();
      if (found && found[keys.active]) onPick(found[keys.active]);
    } else if (e.key === "Escape" && open && query) {
      // Введённый поиск Esc сначала закрывает; пустой — Esc закрывает окно отгрузки.
      e.stopPropagation();
      setOpen(false);
    }
  };
  return (
    <div className="relative">
      <Search className="pointer-events-none absolute left-3 top-[23px] size-4 -translate-y-1/2 text-ink-3 md:top-[21px]" aria-hidden />
      <input id={id} ref={inputRef} value={query} onChange={(e) => (setQuery(e.target.value), setOpen(true))} onFocus={() => setOpen(true)}
        onBlur={() => setTimeout(() => setOpen(false), 150)} onKeyDown={onKey} className={`${field({ invalid })} pl-9`} autoComplete="off"
        placeholder={t("Найдите клиента по названию или ИНН")} role="combobox" aria-expanded={open} aria-controls={list} aria-autocomplete="list"
        aria-activedescendant={open && keys.active >= 0 ? `${list}-${keys.active}` : undefined} aria-invalid={invalid || undefined} aria-describedby={describedBy} />
      {open && (
        <ul id={list} role="listbox" className="absolute inset-x-0 top-full z-20 mt-1 max-h-64 overflow-y-auto rounded-xl border border-line bg-surface p-1 shadow-lg">
          {found === null ? (
            <li className="flex items-center gap-2 px-3 py-2 text-[13px] text-ink-3">
              <Loader2 className="size-3.5 animate-spin" aria-hidden /> {t("Поиск…")}
            </li>
          ) : found.length === 0 ? (
            <li className="px-3 py-2 text-[13px] text-ink-3">{t("Клиент не найден")}</li>
          ) : (
            found.map((c, i) => (
              <li key={c.id} id={`${list}-${i}`} role="option" aria-selected={i === keys.active}>
                <button type="button" tabIndex={-1} onMouseDown={(e) => e.preventDefault()} onClick={() => onPick(c)} onMouseEnter={() => keys.setActive(i)}
                  className={`flex w-full items-center gap-2.5 rounded-lg px-2.5 py-2 text-left text-[13.5px] text-ink ${i === keys.active ? "bg-muted" : ""}`}>
                  <span className="grid size-7 shrink-0 place-items-center rounded-full bg-accent-soft text-[11px] font-semibold text-accent-strong" aria-hidden>
                    {avatarInitials(c.name)}
                  </span>
                  <span className="truncate">{c.name}</span>
                </button>
              </li>
            ))
          )}
        </ul>
      )}
    </div>
  );
}

/** Строка подсказки: товар склада или позиция без склада (то, что введено). */
type Option = { kind: "item"; item: StockItem; free: number; can: boolean; added: boolean } | { kind: "article"; text: string };

/**
 * Поиск товара склада по названию, коду или артикулу: название, код и сколько доступно; нет на складе — серым, выбрать нельзя; уже в отгрузке —
 * выбор подсвечивает его строку. Последняя строка — позиция без склада с введённым текстом (услуга, доставка). На компьютере — в строке
 * таблицы, на телефоне — на весь экран (fullScreen).
 */
export function ItemSearch({ clientId, originals, added, onPick, onPickArticle, onClose, fullScreen, inputRef, focusKey, disabledArticles }: {
  clientId: string | null;
  originals: Record<string, number>;
  added: Set<string>;
  onPick: (item: StockItem) => void;
  onPickArticle: (text: string) => void;
  onClose: (() => void) | null;
  fullScreen: boolean;
  inputRef?: React.Ref<HTMLInputElement>;
  focusKey?: string;
  disabledArticles?: boolean;
}) {
  const t = useT();
  const [query, setQuery] = useState("");
  const [items, setItems] = useState<StockItem[] | null>(null);
  const [open, setOpen] = useState(fullScreen);
  const list = useId();
  const options: Option[] = [
    ...(items ?? []).map((item): Option => {
      const free = item.available + originalOf(originals, item.id);
      return { kind: "item", item, free, can: pickable(item, originals), added: added.has(item.id) };
    }),
    ...(query.trim() && !disabledArticles ? [{ kind: "article", text: query.trim() } as Option] : []),
  ];
  const enabled = (i: number) => options[i]?.kind === "article" || (options[i]?.kind === "item" && (options[i] as { can: boolean }).can);
  const keys = useListKeys(options.length, enabled);
  useEffect(() => {
    if (!open) return;
    let stale = false;
    const timer = setTimeout(() => {
      const params = new URLSearchParams({ take: "20" });
      if (query.trim()) params.set("q", query.trim());
      if (clientId) params.set("client", clientId);
      bff<StockItem[]>(`crm/stock/items?${params}`)
        .then((list) => {
          if (stale) return;
          setItems(list);
          keys.setActive(-1);
        })
        .catch(() => !stale && setItems([]));
    }, 200);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [query, open, clientId]);
  const choose = (o: Option | undefined) => {
    if (!o) return;
    if (o.kind === "article") onPickArticle(o.text);
    else if (o.can || o.added) onPick(o.item);
  };
  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === "ArrowDown" || e.key === "ArrowUp") {
      e.preventDefault();
      setOpen(true);
      keys.move(e.key === "ArrowDown" ? 1 : -1);
    } else if (e.key === "Enter") {
      e.preventDefault();
      const first = options.findIndex((_, i) => enabled(i));
      choose(options[keys.active >= 0 ? keys.active : first]);
    } else if (e.key === "Escape") {
      if (open && !fullScreen && query) {
        e.stopPropagation();
        setQuery("");
      } else if (onClose) {
        e.stopPropagation();
        onClose();
      }
    }
  };
  const input = (
    <div className="relative flex-1">
      <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
      <input ref={inputRef} data-focus={focusKey} value={query} onChange={(e) => (setQuery(e.target.value), setOpen(true))} onFocus={() => setOpen(true)}
        onBlur={() => !fullScreen && setOpen(false)} onKeyDown={onKey} autoComplete="off" inputMode="search" autoFocus={fullScreen} placeholder={t("Товар: название, код или артикул")} role="combobox" aria-expanded={open}
        aria-controls={list} aria-autocomplete="list" aria-label={t("Поиск товара со склада")}
        aria-activedescendant={open && keys.active >= 0 ? `${list}-${keys.active}` : undefined}
        className={`${fullScreen ? "h-[46px] text-[16px]" : "h-9 text-[13.5px]"} w-full rounded-[9px] border border-line bg-surface pl-9 pr-3 text-ink placeholder:text-ink-4 outline-none focus:border-accent focus:ring-[3px] focus:ring-accent/15`} />
    </div>
  );
  const results = open && (
    <ul id={list} role="listbox" aria-label={t("Товары склада")}
      className={fullScreen ? "flex-1 overflow-y-auto overscroll-contain px-2 pb-[calc(1rem+env(safe-area-inset-bottom))]" : "max-h-72 overflow-y-auto overscroll-contain p-1"}>
      {items === null ? (
        <li className="flex items-center gap-2 px-3 py-2.5 text-[13px] text-ink-3">
          <Loader2 className="size-3.5 animate-spin" aria-hidden /> {t("Поиск…")}
        </li>
      ) : (
        <>
          {items.length === 0 && <li className="px-3 py-2.5 text-[13px] text-ink-3">{t(query.trim() ? "На складе такого товара нет" : "На складе продаж пока нет товаров")}</li>}
          {options.map((o, i) => (
            <li key={o.kind === "item" ? o.item.id : "article"} id={`${list}-${i}`} role="option" aria-selected={i === keys.active}
              aria-disabled={o.kind === "item" && !o.can && !o.added ? true : undefined}>
              <button type="button" tabIndex={-1} onMouseDown={(e) => e.preventDefault()} onClick={() => choose(o)} onMouseEnter={() => enabled(i) && keys.setActive(i)}
                disabled={o.kind === "item" && !o.can && !o.added}
                className={`flex w-full items-center gap-3 rounded-lg px-2.5 text-left ${fullScreen ? "py-3" : "py-2"} ${i === keys.active ? "bg-muted" : ""} ${
                  o.kind === "item" && !o.can && !o.added ? "cursor-not-allowed opacity-55" : "hover:bg-muted"} ${o.kind === "article" ? "border-t border-[var(--ov-divider)]" : ""}`}>
                {o.kind === "item" ? (
                  <>
                    <span className="min-w-0 flex-1">
                      <span className="block truncate text-[13.5px] font-semibold text-ink">{o.item.name}</span>
                      <span className="block truncate text-[11.5px] text-ink-3">{o.item.sku}</span>
                    </span>
                    <span className="shrink-0 text-right text-[12px] tabular-nums">
                      {o.can ? (
                        <span className="text-[var(--ov-ok-ink)]">{t("доступно {n} {unit}", { n: qty(o.free), unit: o.item.unit })}</span>
                      ) : (
                        <span className="inline-flex items-center gap-1 text-ink-3">
                          <PackageX className="size-3.5" aria-hidden />
                          {t("нет на складе")}
                        </span>
                      )}
                      {o.added && <span className="block text-[11px] text-ink-3">{t("уже в отгрузке")}</span>}
                    </span>
                  </>
                ) : (
                  <span className="min-w-0 flex-1">
                    <span className="block truncate text-[13.5px] font-semibold text-ink">{t("Позиция без склада: «{name}»", { name: o.text })}</span>
                    <span className="block text-[11.5px] text-ink-3">{t("Услуга, доставка — склад не списывается")}</span>
                  </span>
                )}
              </button>
            </li>
          ))}
        </>
      )}
    </ul>
  );
  if (fullScreen)
    return (
      <div className="absolute inset-0 z-20 flex flex-col bg-surface" role="dialog" aria-modal="true" aria-label={t("Добавить позицию")}>
        <div className="flex items-center gap-2 border-b border-line px-2 pb-2 pt-[calc(0.5rem+env(safe-area-inset-top))]">
          <button type="button" onClick={() => onClose?.()} aria-label={t("Назад")} className="grid size-10 shrink-0 place-items-center rounded-full text-ink-2 hover:bg-muted">
            <ArrowLeft className="size-5" />
          </button>
          {input}
        </div>
        {results}
      </div>
    );
  return (
    <div>
      {input}
      {results && <div className="mt-1.5 rounded-xl border border-line bg-surface shadow-sm">{results}</div>}
    </div>
  );
}

/** Чипы отсрочки: выбранный — тёмный; отсрочка по договору клиента — с подписью. */
export function TermChips({ chips, value, onPick }: { chips: { days: number; contract: boolean }[]; value: number | null; onPick: (days: number) => void }) {
  const t = useT();
  return (
    <div role="group" aria-label={t("Отсрочка оплаты")} className={`${styles.chips} -mx-4 flex gap-1.5 overflow-x-auto px-4 md:mx-0 md:flex-wrap md:px-0`}>
      {chips.map((c) => {
        const on = c.days === value;
        return (
          <button key={c.days} type="button" aria-pressed={on} onClick={() => onPick(c.days)}
            className={`h-[30px] shrink-0 whitespace-nowrap rounded-full border px-3 text-[12.5px] font-medium tabular-nums transition-colors ${
              on ? "border-transparent bg-[var(--sd-dark)] text-[var(--sd-dark-ink)]" : "border-line bg-surface text-ink-2 hover:border-line-strong hover:text-ink"}`}>
            {t("{n} дн.", { n: c.days })}
            {c.contract && ` · ${t("по договору")}`}
          </button>
        );
      })}
    </div>
  );
}

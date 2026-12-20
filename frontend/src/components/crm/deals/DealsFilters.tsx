"use client";

import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useRef, useState, useTransition } from "react";
import { ChevronDown, Download, KanbanSquare, Layers, Search, SlidersHorizontal, Table2, UserRound, X, type LucideIcon } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import { options, stageLabels, stageOrder, type FormData } from "@/lib/crm";
import styles from "./deals.module.css";
import { control, focusRing, primaryButton, secondaryButton } from "./ui";

export type Params = { get(name: string): string | null };
export type Apply = (patch: Record<string, string | null>) => void;

/**
 * Отборы страницы — в адресе: смена — переход с новыми параметрами (страница перезапрашивает данные на сервере), номер страницы таблицы
 * сбрасывается. pending — пока новый ответ не пришёл: доска и список показывают заготовки.
 */
export function useDealFilters() {
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const [pending, start] = useTransition();
  const apply: Apply = (patch) => {
    // Отборы — из адреса в момент применения: поиск применяется через 300 мс, за это время могли поменять другой отбор.
    const next = new URLSearchParams(window.location.search);
    for (const [k, v] of Object.entries(patch)) {
      if (v) next.set(k, v);
      else next.delete(k);
    }
    next.delete("page");
    start(() => router.push(`${pathname}${next.size ? `?${next}` : ""}`, { scroll: false }));
  };
  return { params, apply, pending };
}

/** Отборы, которые прячутся в шторку на телефоне (точка на кнопке фильтров). Поиск виден всегда — его нет в списке. */
export function sheetFilters(params: Params, board: boolean) {
  return ["manager", "direction", "mine", "year", "client", ...(board ? [] : ["stage"])].some((k) => !!params.get(k));
}

const viewItems = [
  { view: null, label: "Воронка", icon: KanbanSquare },
  { view: "table", label: "Таблица", icon: Table2 },
] as const;

const stageItems = (t: (s: string) => string) => [
  { value: "open", label: t("Открытые") },
  { value: "won", label: t("Выигранные") },
  { value: "lost", label: t("Проигранные") },
  ...stageOrder.map((s) => ({ value: s, label: t(stageLabels[s]) })),
];

// ---------- Поля ----------

/** Поиск: в адрес — через 300 мс после ввода; если поиск сменился снаружи (сброс отборов, «назад»), поле показывает его. */
function SearchField({ params, apply, className, inputClass }: { params: Params; apply: Apply; className: string; inputClass: string }) {
  const t = useT();
  const q = params.get("q") ?? "";
  const [value, setValue] = useState(q);
  const sent = useRef(q);
  useEffect(() => {
    if (q === sent.current) return;
    sent.current = q;
    setValue(q);
  }, [q]);
  useEffect(() => {
    const v = value.trim();
    if (v === sent.current) return;
    const timer = window.setTimeout(() => {
      sent.current = v;
      apply({ q: v || null });
    }, 300);
    return () => window.clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [value]);
  return (
    <label className={`relative block min-w-0 ${className}`}>
      <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
      <span className="sr-only">{t("Поиск")}</span>
      <input
        type="search"
        value={value}
        onChange={(e) => setValue(e.target.value)}
        placeholder={t("Сделка, клиент, номер договора")}
        className={`w-full border border-line bg-surface pl-9 pr-3 text-ink placeholder:text-ink-3 ${focusRing} ${inputClass}`}
      />
    </label>
  );
}

/** Выбор из списка с иконкой слева («Все менеджеры», «Все направления», этап таблицы). */
function IconSelect({
  icon: Icon,
  label,
  all,
  value,
  items,
  onChange,
  className = "",
}: {
  icon: LucideIcon;
  label: string;
  all: string;
  value: string;
  items: { value: string; label: string }[];
  onChange: (value: string | null) => void;
  className?: string;
}) {
  return (
    <label className={`relative inline-flex min-w-0 ${className}`}>
      <Icon className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
      <select
        value={value}
        onChange={(e) => onChange(e.target.value || null)}
        aria-label={label}
        className={`${control} w-full min-w-0 cursor-pointer appearance-none truncate pl-[34px] pr-7 ${focusRing} ${value ? "font-medium" : "text-ink-2"}`}
      >
        <option value="">{all}</option>
        {items.map((i) => (
          <option key={i.value} value={i.value}>
            {i.label}
          </option>
        ))}
      </select>
      <ChevronDown className="pointer-events-none absolute right-2.5 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
    </label>
  );
}

/** Переключатель «Только мои» (role="switch"): выключенный — с рамкой, чтобы был виден на светлом фоне. */
function MineSwitch({ on, onChange, className = "" }: { on: boolean; onChange: (on: boolean) => void; className?: string }) {
  const t = useT();
  return (
    <button type="button" role="switch" aria-checked={on} onClick={() => onChange(!on)}
      className={`inline-flex shrink-0 items-center gap-2.5 whitespace-nowrap rounded-[10px] text-sm text-ink ${focusRing} ${className}`}>
      <span className={`relative h-5 w-9 shrink-0 rounded-full transition-colors ${on ? "bg-accent" : "bg-[var(--ov-track,var(--color-muted))] ring-1 ring-inset ring-line-strong"}`} aria-hidden>
        <span className={`absolute top-0.5 size-4 rounded-full bg-white shadow-[0_1px_2px_rgb(23_23_28/0.2)] transition-[left] ${on ? "left-[18px]" : "left-0.5"}`} />
      </span>
      {t("Только мои")}
    </button>
  );
}

/** Год со сводки («Выиграно за год»): виден и снимается, а не тянется незаметно в другие отборы. */
function YearChip({ year, apply, className }: { year: string; apply: Apply; className: string }) {
  const t = useT();
  return (
    <button type="button" onClick={() => apply({ year: null })} className={`inline-flex shrink-0 items-center gap-1.5 border border-line bg-surface text-sm text-ink hover:bg-muted ${focusRing} ${className}`}>
      {t("Год: {value}", { value: year })} <X className="size-3.5 text-ink-3" aria-hidden />
      <span className="sr-only">{t("Снять отбор")}</span>
    </button>
  );
}

/** «Воронка / Таблица» — сегменты в стиле «Обзора CRM». */
function ViewSegments({ board, apply }: { board: boolean; apply: Apply }) {
  const t = useT();
  return (
    <div role="group" aria-label={t("Вид")} className="inline-flex h-9 shrink-0 items-center rounded-[10px] bg-[var(--ov-segment)] p-[3px]">
      {viewItems.map((v) => {
        const on = (v.view === null) === board;
        const Icon = v.icon;
        return (
          <button key={v.label} type="button" aria-pressed={on} onClick={() => apply({ view: v.view })}
            className={`inline-flex h-[30px] items-center gap-1.5 rounded-[8px] px-3 text-sm font-medium transition-colors ${focusRing} ${
              on ? "bg-[var(--ov-segment-active)] text-ink shadow-[var(--ov-segment-shadow)]" : "text-ink-2 hover:text-ink"
            }`}>
            <Icon className="size-4" aria-hidden /> {t(v.label)}
          </button>
        );
      })}
    </div>
  );
}

// ---------- Десктоп ----------

/** Ряд отборов над полосой этапов: поиск, менеджер, направление, «Только мои», год, этап (таблица) и «Воронка / Таблица». */
export function DealFiltersBar({ form, board, params, apply }: { form: FormData; board: boolean; params: Params; apply: Apply }) {
  const t = useT();
  const year = params.get("year");
  return (
    <div className="flex items-start gap-3">
      <div className="flex min-w-0 flex-1 flex-wrap items-center gap-2.5">
        <SearchField params={params} apply={apply} className="min-w-[200px] max-w-[340px] flex-1" inputClass="h-9 rounded-[10px] text-sm" />
        <IconSelect icon={UserRound} label={t("Менеджер")} all={t("Все менеджеры")} value={params.get("manager") ?? ""} className="w-[192px]"
          items={form.managers.map((m) => ({ value: m.id, label: m.name }))} onChange={(v) => apply({ manager: v })} />
        <IconSelect icon={Layers} label={t("Направление")} all={t("Все направления")} value={params.get("direction") ?? ""} className="w-[192px]"
          items={options(form, "direction").map((d) => ({ value: d.id, label: d.name }))} onChange={(v) => apply({ direction: v })} />
        {!board && (
          <IconSelect icon={KanbanSquare} label={t("Этап")} all={t("Все этапы")} value={params.get("stage") ?? ""} className="w-[150px]"
            items={stageItems(t)} onChange={(v) => apply({ stage: v })} />
        )}
        <MineSwitch on={params.get("mine") === "true"} onChange={(on) => apply({ mine: on ? "true" : null })} className="h-9 px-1.5" />
        {year && <YearChip year={year} apply={apply} className="h-9 rounded-[10px] px-3" />}
      </div>
      <ViewSegments board={board} apply={apply} />
    </div>
  );
}

// ---------- Телефон ----------

/** Чип с выпадающим списком: подпись — выбранное значение или название отбора; список — родной (удобен на телефоне). */
function ChipSelect({ label, value, items, onChange }: { label: string; value: string; items: { value: string; label: string }[]; onChange: (value: string | null) => void }) {
  const t = useT();
  const chosen = items.find((i) => i.value === value);
  return (
    <label className={`relative inline-flex h-8 max-w-[220px] shrink-0 items-center gap-1 rounded-2xl border px-3 text-[13px] focus-within:ring-2 focus-within:ring-accent ${
      chosen ? "border-transparent bg-accent-soft font-medium text-[var(--ov-link)]" : "border-line bg-surface text-ink"
    }`}>
      <span className="truncate">{chosen?.label ?? label}</span>
      <ChevronDown className="size-3.5 shrink-0" aria-hidden />
      <select value={value} onChange={(e) => onChange(e.target.value || null)} aria-label={label} className="absolute inset-0 cursor-pointer opacity-0">
        <option value="">{t("Все")}</option>
        {items.map((i) => (
          <option key={i.value} value={i.value}>
            {i.label}
          </option>
        ))}
      </select>
    </label>
  );
}

/**
 * Телефон: поиск и кнопка фильтров (точка — есть отборы; отборы — в нижней шторке), ниже чипы «Только мои», «Менеджер ▾»,
 * «Направление ▾» (ряд листается вбок, страница — нет).
 */
export function DealFiltersMobile({ form, board, params, apply, exportHref }: { form: FormData; board: boolean; params: Params; apply: Apply; exportHref: string }) {
  const t = useT();
  const [open, setOpen] = useState(false);
  const active = sheetFilters(params, board);
  const mine = params.get("mine") === "true";
  const year = params.get("year");
  const managers = form.managers.map((m) => ({ value: m.id, label: m.name }));
  const directions = options(form, "direction").map((d) => ({ value: d.id, label: d.name }));
  return (
    <>
      <div className="flex gap-2">
        <SearchField params={params} apply={apply} className="flex-1" inputClass="h-[42px] rounded-xl text-[15px]" />
        <button type="button" onClick={() => setOpen(true)} aria-haspopup="dialog"
          className={`relative grid size-[42px] shrink-0 place-items-center rounded-xl border border-line bg-surface text-ink ${focusRing}`}>
          <SlidersHorizontal className="size-[18px]" aria-hidden />
          <span className="sr-only">{active ? t("Фильтры (есть отборы)") : t("Фильтры")}</span>
          {active && <span className="absolute right-2 top-2 size-2 rounded-full bg-accent ring-2 ring-surface" aria-hidden />}
        </button>
      </div>
      <div className={`${styles.rail} -mx-4 flex items-center gap-2 px-4 py-0.5`}>
        <button type="button" aria-pressed={mine} onClick={() => apply({ mine: mine ? null : "true" })}
          className={`inline-flex h-8 shrink-0 items-center rounded-2xl border px-3 text-[13px] ${focusRing} ${
            mine ? "border-transparent bg-accent-soft font-medium text-[var(--ov-link)]" : "border-line bg-surface text-ink"
          }`}>
          {t("Только мои")}
        </button>
        <ChipSelect label={t("Менеджер")} value={params.get("manager") ?? ""} items={managers} onChange={(v) => apply({ manager: v })} />
        <ChipSelect label={t("Направление")} value={params.get("direction") ?? ""} items={directions} onChange={(v) => apply({ direction: v })} />
        {year && <YearChip year={year} apply={apply} className="h-8 rounded-2xl px-3 text-[13px]" />}
      </div>
      <FiltersSheet open={open} onClose={() => setOpen(false)} board={board} params={params} apply={apply} exportHref={exportHref}
        managers={managers} directions={directions} />
    </>
  );
}

/** Шторка фильтров телефона: менеджер, направление, «Только мои», вид (воронка или таблица), этап таблицы, экспорт и сброс. */
function FiltersSheet({
  open,
  onClose,
  board,
  params,
  apply,
  exportHref,
  managers,
  directions,
}: {
  open: boolean;
  onClose: () => void;
  board: boolean;
  params: Params;
  apply: Apply;
  exportHref: string;
  managers: { value: string; label: string }[];
  directions: { value: string; label: string }[];
}) {
  const t = useT();
  const field = "block text-[13px] font-medium text-ink-2";
  const select = `mt-1.5 h-11 w-full rounded-xl border border-line bg-surface px-3 text-[15px] text-ink ${focusRing}`;
  const reset = () => apply({ q: null, manager: null, direction: null, mine: null, year: null, client: null, stage: null });
  return (
    <Sheet open={open} onClose={onClose} title={t("Фильтры")}
      footer={
        <div className="flex gap-2">
          <button type="button" onClick={reset} className={`${secondaryButton} h-11 flex-1 justify-center rounded-xl`}>
            {t("Сбросить фильтры")}
          </button>
          <button type="button" onClick={onClose} className={`${primaryButton} h-11 flex-1 justify-center rounded-xl`}>
            {t("Готово")}
          </button>
        </div>
      }>
      <div className="space-y-4">
        <label className={field}>
          {t("Менеджер")}
          <select value={params.get("manager") ?? ""} onChange={(e) => apply({ manager: e.target.value || null })} className={select}>
            <option value="">{t("Все менеджеры")}</option>
            {managers.map((m) => (
              <option key={m.value} value={m.value}>
                {m.label}
              </option>
            ))}
          </select>
        </label>
        <label className={field}>
          {t("Направление")}
          <select value={params.get("direction") ?? ""} onChange={(e) => apply({ direction: e.target.value || null })} className={select}>
            <option value="">{t("Все направления")}</option>
            {directions.map((d) => (
              <option key={d.value} value={d.value}>
                {d.label}
              </option>
            ))}
          </select>
        </label>
        <MineSwitch on={params.get("mine") === "true"} onChange={(on) => apply({ mine: on ? "true" : null })} className="h-11 w-full text-[15px]" />
        <fieldset>
          <legend className={field}>{t("Вид")}</legend>
          <div className="mt-1.5 grid grid-cols-2 gap-2">
            {viewItems.map((v) => {
              const on = (v.view === null) === board;
              const Icon = v.icon;
              return (
                <button key={v.label} type="button" aria-pressed={on} onClick={() => apply({ view: v.view })}
                  className={`inline-flex h-11 items-center justify-center gap-2 rounded-xl border text-[15px] ${focusRing} ${
                    on ? "border-accent bg-accent-soft font-medium text-ink" : "border-line bg-surface text-ink-2"
                  }`}>
                  <Icon className="size-4" aria-hidden /> {t(v.label)}
                </button>
              );
            })}
          </div>
        </fieldset>
        {!board && (
          <label className={field}>
            {t("Этап")}
            <select value={params.get("stage") ?? ""} onChange={(e) => apply({ stage: e.target.value || null })} className={select}>
              <option value="">{t("Все этапы")}</option>
              {stageItems(t).map((s) => (
                <option key={s.value} value={s.value}>
                  {s.label}
                </option>
              ))}
            </select>
          </label>
        )}
        <a href={exportHref} download className={`${secondaryButton} h-11 w-full justify-center rounded-xl`}>
          <Download className="size-4" aria-hidden /> {t("Экспорт в Excel")}
        </a>
      </div>
    </Sheet>
  );
}

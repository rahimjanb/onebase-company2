"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { BookOpen, ChevronDown, Cog, Factory, Layers, Loader2, Package, PackageSearch, PackageX, SlidersHorizontal, TriangleAlert, Warehouse } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import type { T } from "@/i18n/core";
import { bff } from "@/lib/bff";
import { qty } from "@/lib/crm";
import { plural } from "@/lib/format";
import { grouped, millions } from "@/lib/goods";
import { qs } from "@/lib/tasks";
import {
  modelsOf,
  modelsText,
  rowKey,
  rowMeta,
  rowState,
  rowStateLabels,
  warehouseFilterKeys,
  warehouseQuery,
  warehouseStockHref,
  warehouseTabs,
  type WarehouseOptions,
  type WarehousePage,
  type WarehouseRow,
  type WarehouseTotals,
} from "@/lib/warehouse";
import {
  card,
  CountBadge,
  EmptyCard,
  ErrorCard,
  focusRing,
  GoodsFrame,
  HowNote,
  KpiCard,
  KpiTile,
  linkClass,
  MobileTitle,
  NothingFound,
  Pagination,
  PickSelect,
  primaryButton,
  rail,
  ScreenHeader,
  SearchField,
  secondaryButton,
  ToneBadge,
  useGoodsFilters,
  type Apply,
  type Option,
  type Params,
} from "@/components/goods/kit";
import { WarehouseCardSheet } from "./WarehouseCardSheet";

/*
 * «Склад → Все позиции». Десктоп: шапка, четыре показателя, вкладки со счётчиками, отборы в одну строку, таблица, «Показано N из M» и
 * страницы, «Как считается». Телефон (< 1024): «Фильтры» (шторка), плитки 2×2, поиск, чипы вкладок, карточки, «Показать ещё». Оформление —
 * как у «Товаров» (общие части components/goods/kit). Расчёты — сервера (api/warehouse), здесь только подача.
 */

const SCREEN = "Склад";
const SECTION = { label: "Склад", href: "/warehouse" };

const positionsWord = (t: T, n: number) => t(plural(n, ["позиция", "позиции", "позиций"]));
const partsWord = (t: T, n: number) => t(plural(n, ["деталь", "детали", "деталей"]));

/** Количество с единицей; нет карточки склада — прочерк. */
const amount = (value: number | null, unit: string | null) => (value === null ? "—" : `${qty(value)}${unit ? ` ${unit}` : ""}`);

export function WarehouseScreen({ data, options, seesStock, seesGoods = false }: { data: WarehousePage | null; options: WarehouseOptions; seesStock: boolean; seesGoods?: boolean }) {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const { params, apply, pending } = useGoodsFilters();
  const [sheet, setSheet] = useState(false);

  const status = params.get("status");
  const filtered = warehouseFilterKeys.some((k) => k !== "status" && !!params.get(k));
  const totals = data?.totals ?? null;

  const setTab = (value: string | null) => apply({ status: value });
  const reset = () => apply(Object.fromEntries(warehouseFilterKeys.map((k) => [k, null])));
  /** Карточка — ?item= (позиция склада) или ?part= (деталь каталога) в адресе. */
  const open = (row: WarehouseRow | null) => {
    const next = new URLSearchParams(window.location.search);
    next.delete("item");
    next.delete("part");
    if (row?.itemId) next.set("item", row.itemId);
    else if (row?.partId) next.set("part", row.partId);
    router.push(`${pathname}${next.size ? `?${next}` : ""}`, { scroll: false });
  };

  const stockButton = seesStock && (
    <Link href={warehouseStockHref} className={secondaryButton}>
      <Warehouse className="size-4" aria-hidden />
      {t("Приход и выдача")}
    </Link>
  );

  return (
    <GoodsFrame>
      <MobileTitle title={SCREEN} />
      <ScreenHeader title={SCREEN} section={SECTION} subtitle="Всё, что есть на складе, и все запчасти каталога завода" badge={null} actions={stockButton || undefined} />

      {/* Телефон: «Фильтры» справа. */}
      <div className="flex items-center justify-end gap-3 lg:hidden">
        <FiltersButton params={params} onClick={() => setSheet(true)} />
      </div>

      <Kpis totals={totals} seesCost={data?.seesCost ?? false} status={status} onTab={setTab} pending={pending} />

      {/* Десктоп: вкладки и отборы. */}
      <div className="flex flex-col gap-[18px] max-lg:hidden">
        <StatusTabs totals={totals} status={status} onTab={setTab} />
        <FiltersBar params={params} apply={apply} options={options} />
      </div>

      {/* Телефон: поиск и чипы вкладок. */}
      <div className="flex min-w-0 flex-col gap-3 lg:hidden">
        <SearchField params={params} apply={apply} placeholder="Артикул или название" inputClass="h-[42px] rounded-xl text-[15px]" />
        <StatusChips totals={totals} status={status} onTab={setTab} />
      </div>

      <div id="warehouse-data" aria-busy={pending || undefined} className={`flex min-w-0 flex-col gap-3.5 transition-opacity lg:gap-[18px] ${pending ? "opacity-60" : ""}`}>
        {data === null ? (
          <ErrorCard title={t("Не удалось загрузить склад")} />
        ) : data.items.length === 0 ? (
          filtered || status ? (
            <NothingFound onReset={reset} />
          ) : (
            <EmptyCard
              icon={PackageSearch}
              title={t("Склад пуст")}
              text={t("На складе нет позиций, и каталог запчастей завода не загружен. Каталог загружается в «CRM → Настройки → Перенос из Google-таблиц».")}
            />
          )
        ) : (
          <>
            <WarehouseTable data={data} onOpen={open} apply={apply} />
            <WarehouseCards data={data} params={params} onOpen={open} />
          </>
        )}
      </div>

      <HowNote
        action={
          seesStock ? (
            <Link href={warehouseStockHref} className={linkClass}>
              {t("Остатки и операции")}
            </Link>
          ) : undefined
        }
      >
        <p className="text-ink">
          {t("Здесь всё, что есть на складе OneBase (остаток — по всем складам вместе), и все детали каталога завода, которых на складе нет.")}
        </p>
        <p className="max-lg:hidden">
          {t("Позиция склада и деталь каталога — одна строка, если совпал артикул (без пробелов, дефисов, точек и регистра). Доступно — остаток без резерва заявок. «Подходит к» — модели оборудования по каталогу завода.")}
        </p>
      </HowNote>

      <FiltersSheet open={sheet} onClose={() => setSheet(false)} params={params} apply={apply} options={options} />
      <WarehouseCardSheet item={params.get("item")} part={params.get("part")} seesStock={seesStock} seesGoods={seesGoods} onClose={() => open(null)} />
    </GoodsFrame>
  );
}

// ---------- Показатели ----------

/** Четыре показателя: десктоп — карточки в ряд, телефон — плитки 2×2. Клик — вкладка. Данных нет — «—». */
function Kpis({ totals, seesCost, status, onTab, pending }: { totals: WarehouseTotals | null; seesCost: boolean; status: string | null; onTab: (s: string | null) => void; pending: boolean }) {
  const t = useT();
  const count = (n: number | undefined) => (n === undefined ? "—" : grouped(n));
  const value = seesCost && totals?.value ? millions(totals.value) : null;
  const stockNote = value ? t("запас по закупке {v} {unit}", { v: value.value, unit: value.mn ? t("млн сум") : t("сум") }) : t("позиций с остатком");
  const low = totals?.low ?? 0;
  const out = totals?.out ?? 0;
  return (
    <div className={`transition-opacity ${pending ? "opacity-60" : ""}`}>
      <div className="grid grid-cols-4 gap-4 max-lg:hidden">
        <KpiCard icon={Package} tone="muted" label={t("На складе")} value={count(totals?.inStock)} unit={totals ? positionsWord(t, totals.inStock) : undefined}
          note={stockNote} onClick={() => onTab("stock")} pressed={status === "stock"} />
        <KpiCard icon={TriangleAlert} tone="warn" label={t("Ниже минимума")} value={count(totals?.low)} unit={totals ? positionsWord(t, low) : undefined}
          note={t("доступно меньше минимума")} alarm={low > 0 ? "warn" : undefined} valueTone={low > 0 ? "warn" : undefined} onClick={() => onTab("low")} pressed={status === "low"} />
        <KpiCard icon={PackageX} tone="bad" label={t("Закончились")} value={count(totals?.out)} unit={totals ? positionsWord(t, out) : undefined}
          note={t("карточка на складе есть, остатка нет")} valueTone={out > 0 ? "bad" : undefined} onClick={() => onTab("out")} pressed={status === "out"} />
        <KpiCard icon={BookOpen} tone="muted" label={t("Только в каталоге")} value={count(totals?.catalogOnly)} unit={totals ? partsWord(t, totals.catalogOnly) : undefined}
          note={t("детали завода, которых на складе нет")} onClick={() => onTab("catalog")} pressed={status === "catalog"} />
      </div>
      <div className="grid grid-cols-2 gap-2.5 lg:hidden">
        <KpiTile label={t("На складе")} value={count(totals?.inStock)} unit={totals ? positionsWord(t, totals.inStock) : undefined} note={stockNote}
          onClick={() => onTab("stock")} pressed={status === "stock"} />
        <KpiTile label={t("Ниже минимума")} value={count(totals?.low)} unit={totals ? positionsWord(t, low) : undefined} note={t("меньше минимума")}
          alarm={low > 0 ? "warn" : undefined} valueTone={low > 0 ? "warn" : undefined} onClick={() => onTab("low")} pressed={status === "low"} />
        <KpiTile label={t("Закончились")} value={count(totals?.out)} unit={totals ? positionsWord(t, out) : undefined} note={t("остатка нет")}
          valueTone={out > 0 ? "bad" : undefined} onClick={() => onTab("out")} pressed={status === "out"} />
        <KpiTile label={t("Только в каталоге")} value={count(totals?.catalogOnly)} unit={totals ? partsWord(t, totals.catalogOnly) : undefined} note={t("на складе нет")}
          onClick={() => onTab("catalog")} pressed={status === "catalog"} />
      </div>
    </div>
  );
}

// ---------- Вкладки и отборы ----------

/** Вкладки (десктоп): стрелки переводят фокус, Enter или пробел — выбирают; активная подчёркнута 2 px. */
function StatusTabs({ totals, status, onTab }: { totals: WarehouseTotals | null; status: string | null; onTab: (s: string | null) => void }) {
  const t = useT();
  const refs = useRef<(HTMLButtonElement | null)[]>([]);
  const current = warehouseTabs.findIndex((x) => x.status === (status || null));
  const onKey = (e: KeyboardEvent, i: number) => {
    const last = warehouseTabs.length - 1;
    const to = e.key === "ArrowRight" ? (i === last ? 0 : i + 1) : e.key === "ArrowLeft" ? (i === 0 ? last : i - 1) : e.key === "Home" ? 0 : e.key === "End" ? last : null;
    if (to === null) return;
    e.preventDefault();
    refs.current[to]?.focus();
  };
  return (
    <div role="tablist" aria-label={t("Позиции склада")} className="flex items-end gap-1 overflow-x-auto border-b border-line">
      {warehouseTabs.map((tab, i) => {
        const selected = i === current;
        return (
          <button
            key={tab.label}
            ref={(el) => {
              refs.current[i] = el;
            }}
            type="button"
            role="tab"
            aria-selected={selected}
            aria-controls="warehouse-data"
            tabIndex={selected || (current < 0 && i === 0) ? 0 : -1}
            onClick={() => onTab(tab.status)}
            onKeyDown={(e) => onKey(e, i)}
            className={`-mb-px inline-flex h-11 shrink-0 items-center gap-2 whitespace-nowrap border-b-2 px-4 text-[14px] outline-none focus-visible:rounded-t-lg focus-visible:bg-surface focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-accent ${
              selected ? "border-[var(--gd-chip)] font-semibold text-ink" : "border-transparent font-medium text-ink-2 hover:text-ink"
            }`}
          >
            {t(tab.label)}
            {totals && <CountBadge tone={tab.tone} value={tab.count(totals)} />}
          </button>
        );
      })}
    </div>
  );
}

/** Чипы вкладок (телефон): ряд листается вбок, активный залит тёмным. */
function StatusChips({ totals, status, onTab }: { totals: WarehouseTotals | null; status: string | null; onTab: (s: string | null) => void }) {
  const t = useT();
  const ref = useRef<HTMLDivElement>(null);
  // Выбранный чип за краем ряда (открыли по ссылке с отбором) — ряд прокручивается к нему; страница не двигается.
  useEffect(() => {
    const row = ref.current;
    const chip = row?.querySelector<HTMLElement>("[aria-pressed=true]");
    if (!row || !chip) return;
    const r = row.getBoundingClientRect();
    const c = chip.getBoundingClientRect();
    if (c.left < r.left || c.right > r.right) row.scrollLeft += c.left - r.left - 16;
  }, [status]);
  return (
    <div ref={ref} role="group" aria-label={t("Позиции склада")} className={`${rail} -mx-4 flex items-center gap-2 px-4 py-0.5`}>
      {warehouseTabs.map((tab) => {
        const on = (status || null) === tab.status;
        return (
          <button key={tab.label} type="button" aria-pressed={on} onClick={() => onTab(tab.status)}
            className={`inline-flex h-9 shrink-0 items-center gap-2 rounded-full border px-3.5 text-sm font-medium ${focusRing} ${
              on ? "border-transparent bg-[var(--gd-chip)] text-[var(--gd-chip-ink)]" : "border-line bg-surface text-ink"
            }`}>
            {t(tab.label)}
            {totals && <CountBadge tone={tab.tone} value={tab.count(totals)} inverted={on} />}
          </button>
        );
      })}
    </div>
  );
}

function filterItems(t: T, options: WarehouseOptions, maker: string | null) {
  return {
    categories: [{ value: "", label: t("Все категории") }, ...options.categories.map((c) => ({ value: c.id, label: c.name }))] as Option[],
    makers: [{ value: "", label: t("Все производители") }, ...options.makers.map((m) => ({ value: m.id, label: m.name }))] as Option[],
    models: [{ value: "", label: t("Все модели") }, ...modelsOf(options, maker).map((m) => ({ value: m.id, label: m.name }))] as Option[],
  };
}

/** Производитель сменился — модель другого завода снимается. */
function makerPatch(options: WarehouseOptions, params: Params, maker: string | null): Record<string, string | null> {
  const model = params.get("model");
  const keep = !maker || !model || options.models.some((m) => m.id === model && m.makerId === maker);
  return keep ? { maker } : { maker, model: null };
}

/** Отборы десктопа в одну строку: поиск, категория склада, производитель, модель оборудования. */
function FiltersBar({ params, apply, options }: { params: Params; apply: Apply; options: WarehouseOptions }) {
  const t = useT();
  const items = filterItems(t, options, params.get("maker"));
  return (
    <div className="flex flex-wrap items-center gap-2.5">
      <SearchField params={params} apply={apply} placeholder="Артикул, название, по-русски" className="min-w-[200px] max-w-[320px] flex-1 basis-[240px]" />
      {options.categories.length > 0 && (
        <PickSelect icon={Layers} label={t("Категория")} value={params.get("category") ?? ""} items={items.categories} onChange={(v) => apply({ category: v })} className="max-w-[240px]" />
      )}
      {options.makers.length > 0 && (
        <PickSelect icon={Factory} label={t("Производитель")} value={params.get("maker") ?? ""} items={items.makers} onChange={(v) => apply(makerPatch(options, params, v))}
          className="max-w-[240px]" />
      )}
      {options.models.length > 0 && (
        <PickSelect icon={Cog} label={t("Модель оборудования")} value={params.get("model") ?? ""} items={items.models} onChange={(v) => apply({ model: v })} className="max-w-[280px]" />
      )}
    </div>
  );
}

/** Отборы, которые на телефоне — в шторке (точка на кнопке «Фильтры»). */
const sheetKeys = ["category", "maker", "model"];

function FiltersButton({ params, onClick }: { params: Params; onClick: () => void }) {
  const t = useT();
  const active = sheetKeys.some((k) => !!params.get(k));
  return (
    <button type="button" onClick={onClick} aria-haspopup="dialog" className={`${secondaryButton} relative h-9 rounded-[10px]`}>
      <SlidersHorizontal className="size-4" aria-hidden />
      {t("Фильтры")}
      {active && (
        <>
          <span className="absolute -right-0.5 -top-0.5 size-2.5 rounded-full bg-accent ring-2 ring-[var(--gd-bg)]" aria-hidden />
          <span className="sr-only">{t("(есть отборы)")}</span>
        </>
      )}
    </button>
  );
}

/** Шторка фильтров телефона: категория, производитель, модель; сброс и «Готово». */
function FiltersSheet({ open, onClose, params, apply, options }: { open: boolean; onClose: () => void; params: Params; apply: Apply; options: WarehouseOptions }) {
  const t = useT();
  const items = filterItems(t, options, params.get("maker"));
  const field = "block text-[13px] font-medium text-ink-2";
  const select = `mt-1.5 h-[42px] w-full rounded-xl border border-line bg-surface px-3 text-[15px] text-ink ${focusRing}`;
  const choose = (label: string, value: string, list: Option[], onChange: (v: string | null) => void) => (
    <label className={field}>
      {label}
      <select value={value} onChange={(e) => onChange(e.target.value || null)} className={select}>
        {list.map((i) => (
          <option key={i.value} value={i.value}>
            {i.label}
          </option>
        ))}
      </select>
    </label>
  );
  return (
    <Sheet open={open} onClose={onClose} title={t("Фильтры")}
      footer={
        <div className="flex gap-2">
          <button type="button" onClick={() => apply(Object.fromEntries(sheetKeys.map((k) => [k, null])))} className={`${secondaryButton} h-11 flex-1 rounded-xl`}>
            {t("Сбросить фильтры")}
          </button>
          <button type="button" onClick={onClose} className={`${primaryButton} h-11 flex-1 rounded-xl`}>
            {t("Готово")}
          </button>
        </div>
      }>
      <div className="space-y-4">
        {options.categories.length > 0 && choose(t("Категория"), params.get("category") ?? "", items.categories, (v) => apply({ category: v }))}
        {options.makers.length > 0 && choose(t("Производитель"), params.get("maker") ?? "", items.makers, (v) => apply(makerPatch(options, params, v)))}
        {options.models.length > 0 && choose(t("Модель оборудования"), params.get("model") ?? "", items.models, (v) => apply({ model: v }))}
      </div>
    </Sheet>
  );
}

// ---------- Таблица (десктоп) ----------

const th = "h-10 whitespace-nowrap border-b border-line px-3 text-xs font-medium text-ink-3";
const td = "px-3 py-2.5 align-middle";

/** «Подходит к»: первые модели и «+N»; не стоит ни на одной — прочерк. */
function ModelsCell({ row }: { row: WarehouseRow }) {
  const t = useT();
  const m = modelsText(row);
  if (!m) return <span className="text-ink-3">—</span>;
  return (
    <span className="flex min-w-0 items-center gap-1.5" title={m.more ? t("Ещё моделей: {n}", { n: m.more }) : undefined}>
      <span className="truncate text-ink-2">{m.text}</span>
      {m.more > 0 && <span className="shrink-0 rounded-md bg-[var(--gd-track)] px-1.5 text-xs font-semibold tabular-nums text-ink-2">+{grouped(m.more)}</span>}
    </span>
  );
}

function StateBadge({ row, short = false }: { row: WarehouseRow; short?: boolean }) {
  const t = useT();
  const s = rowStateLabels[rowState(row)];
  return <ToneBadge tone={s.tone}>{t(short ? s.short : s.full)}</ToneBadge>;
}

function WarehouseTable({ data, onOpen, apply }: { data: WarehousePage; onOpen: (row: WarehouseRow) => void; apply: Apply }) {
  const t = useT();
  const pages = Math.max(1, Math.ceil(data.total / data.pageSize));
  const onPage = (page: number) => {
    apply({ page: page > 1 ? String(page) : null }, { keepPage: true });
    document.getElementById("warehouse-data")?.scrollIntoView({ block: "start", behavior: "smooth" });
  };
  return (
    <div className="flex flex-col gap-4 max-lg:hidden">
      <div className={`${card} overflow-x-auto`}>
        <table className="w-full min-w-[1040px] border-collapse text-left text-[13.5px]">
          <thead className="bg-[var(--gd-head)]">
            <tr>
              <th className={`${th} pl-5`}>{t("Позиция")}</th>
              <th className={th}>{t("Подходит к")}</th>
              <th className={`${th} text-right`}>{t("Остаток")}</th>
              <th className={`${th} text-right`}>{t("Резерв")}</th>
              <th className={`${th} text-right`}>{t("Доступно")}</th>
              <th className={`${th} text-right`}>{t("Минимум")}</th>
              {data.seesCost && <th className={`${th} text-right`}>{t("Закупка, сум")}</th>}
              <th className={`${th} pr-5`}>{t("Статус")}</th>
            </tr>
          </thead>
          <tbody>
            {data.items.map((r) => {
              const low = rowState(r) === "low";
              return (
                <tr key={rowKey(r)} onClick={() => onOpen(r)} className="group h-14 cursor-pointer border-b border-[var(--gd-divider)] last:border-0 hover:bg-[var(--gd-head)]">
                  <td className={`${td} pl-5`}>
                    <button type="button" title={[r.name, r.catalogName ?? r.original].filter(Boolean).join(" — ")}
                      className={`line-clamp-2 block max-w-[420px] rounded text-left font-medium text-ink group-hover:text-[var(--gd-link)] ${focusRing}`}>
                      {r.name}
                    </button>
                    <div className="mt-0.5 max-w-[420px] truncate text-[11.5px] text-ink-3">{rowMeta(r)}</div>
                  </td>
                  <td className={`${td} max-w-[240px]`}>
                    <ModelsCell row={r} />
                  </td>
                  <td className={`${td} whitespace-nowrap text-right font-semibold tabular-nums ${r.onHand !== null && r.onHand < 0 ? "text-[var(--gd-bad)]" : "text-ink"}`}>
                    {amount(r.onHand, r.unit)}
                  </td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums ${r.reserved ? "text-ink-2" : "text-ink-3"}`}>{r.reserved ? qty(r.reserved) : "—"}</td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums ${low ? "font-semibold text-[var(--gd-warn-ink)]" : "text-ink-2"}`}>
                    {r.available === null ? "—" : qty(r.available)}
                  </td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums text-ink-3`}>{r.minQty === null ? "—" : qty(r.minQty)}</td>
                  {data.seesCost && <td className={`${td} whitespace-nowrap text-right tabular-nums text-ink-2`}>{r.unitCost === null ? "—" : grouped(r.unitCost)}</td>}
                  <td className={`${td} pr-5`}>
                    <StateBadge row={r} />
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-ink-3 tabular-nums">{t("Показано {n} из {total}", { n: grouped(data.items.length), total: grouped(data.total) })}</p>
        <Pagination page={data.page} pages={pages} onPage={onPage} />
      </div>
    </div>
  );
}

// ---------- Карточки (телефон) ----------

/** Список карточек: страница с сервера и догруженные «Показать ещё» (те же отборы и порядок). Новые данные с сервера — список заново. */
function WarehouseCards({ data, params, onOpen }: { data: WarehousePage; params: Params; onOpen: (row: WarehouseRow) => void }) {
  const t = useT();
  const [source, setSource] = useState(data);
  const [extra, setExtra] = useState<WarehouseRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  if (source !== data) {
    setSource(data);
    setExtra([]);
    setError(null);
  }
  const rows = [...data.items, ...extra];
  const loaded = (data.page - 1) * data.pageSize + rows.length;
  const more = async () => {
    if (loading) return;
    setLoading(true);
    setError(null);
    try {
      const page = data.page + Math.ceil(extra.length / data.pageSize) + 1;
      const next = await bff<WarehousePage>(`warehouse${qs({ ...warehouseQuery((k) => params.get(k)), page })}`);
      setExtra((x) => [...x, ...next.items]);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setLoading(false);
    }
  };
  return (
    <div className="flex min-w-0 flex-col gap-2.5 lg:hidden">
      <ul className="flex flex-col gap-2.5">
        {rows.map((r) => (
          <WarehouseCardItem key={rowKey(r)} row={r} onOpen={onOpen} />
        ))}
      </ul>
      {error && (
        <p role="alert" className="text-sm text-[var(--gd-bad-ink)]">
          {error}
        </p>
      )}
      {loaded < data.total && (
        <button type="button" onClick={more} disabled={loading}
          className={`${card} inline-flex h-12 w-full items-center justify-center gap-1.5 text-[15px] font-medium text-[var(--gd-link)] ${focusRing}`}>
          {loading ? <Loader2 className="size-4 animate-spin" aria-hidden /> : null}
          {t("Показать ещё")}
          {!loading && <ChevronDown className="size-4" aria-hidden />}
        </button>
      )}
      <p className="px-0.5 text-[13px] text-ink-3 tabular-nums">{t("Показано {n} из {total}", { n: grouped(loaded), total: grouped(data.total) })}</p>
    </div>
  );
}

function WarehouseCardItem({ row: r, onOpen }: { row: WarehouseRow; onOpen: (row: WarehouseRow) => void }) {
  const t = useT();
  const label = "text-xs text-ink-3";
  const m = modelsText(r);
  return (
    <li className={`${card} relative p-3.5`}>
      <div className="flex items-start gap-3">
        <div className="min-w-0 flex-1">
          {/* Кнопка растянута на всю карточку: карточка открывается касанием в любом месте. */}
          <button type="button" onClick={() => onOpen(r)}
            className="text-left text-[14.5px] font-medium leading-snug text-ink after:absolute after:inset-0 after:rounded-[14px] after:content-[''] focus-visible:outline-none focus-visible:after:ring-2 focus-visible:after:ring-accent">
            {r.name}
          </button>
          <p className="mt-0.5 truncate text-xs text-ink-3">{rowMeta(r)}</p>
        </div>
        <StateBadge row={r} short />
      </div>
      <dl className="mt-3 grid grid-cols-[1fr_1fr_1.4fr] gap-2 text-[14px]">
        <div className="min-w-0">
          <dt className={label}>{t("Остаток")}</dt>
          <dd className="mt-0.5 truncate font-semibold tabular-nums text-ink">{amount(r.onHand, r.unit)}</dd>
        </div>
        <div className="min-w-0">
          <dt className={label}>{t("Доступно")}</dt>
          <dd className="mt-0.5 truncate tabular-nums text-ink-2">{r.available === null ? "—" : qty(r.available)}</dd>
        </div>
        <div className="min-w-0">
          <dt className={label}>{t("Подходит к")}</dt>
          <dd className="mt-0.5 truncate text-ink-2">{m ? `${m.text}${m.more ? ` +${m.more}` : ""}` : "—"}</dd>
        </div>
      </dl>
    </li>
  );
}

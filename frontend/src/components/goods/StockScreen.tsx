"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { Archive, ArrowDownWideNarrow, ArrowRight, Boxes, ChartPie, ChevronDown, Coins, FileSpreadsheet, Layers, Loader2, PackageMinus, PackageSearch, ShoppingCart, SlidersHorizontal, Timer, TrendingDown, Warehouse, X } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import type { T } from "@/i18n/core";
import { bff } from "@/lib/bff";
import { dateLabel, monthLabel, qty } from "@/lib/crm";
import { plural } from "@/lib/format";
import {
  actualQty,
  coverDays,
  downloadFile,
  goodsPlanHref,
  goodsState,
  goodsStateLabels,
  goodsStateTone,
  grouped,
  millions,
  orderByView,
  STOCK_SORT_DEFAULT,
  stockExportPath,
  stockFilterKeys,
  stockMonths,
  stockQuery,
  stockTabs,
  visibleSorts,
  type GoodsCategory,
  type GoodsOptions,
  type GoodsPage,
  type GoodsRow,
  type GoodsTotals,
} from "@/lib/goods";
import { qs } from "@/lib/tasks";
import { GoodsImportButton, GoodsItemSheet, GoodsSalesImportButton, GoodsStockImportButton } from "./GoodsStock";
import {
  card,
  ChipToggle,
  CountBadge,
  CoverBar,
  coverText,
  EmptyCard,
  FileStockBanner,
  ErrorCard,
  focusRing,
  FreshBadge,
  GoodsFrame,
  HowNote,
  KpiCard,
  KpiTile,
  linkClass,
  MobileTitle,
  NoDataBanner,
  NothingFound,
  Pagination,
  PickSelect,
  primaryButton,
  rail,
  ScreenHeader,
  SearchField,
  secondaryButton,
  Switch,
  ToneBadge,
  useGoodsFilters,
  type Apply,
  type Option,
  type Params,
} from "./kit";

/*
 * «Товары → Остатки» (ТЗ редизайна). Десктоп: шапка, показатели (запас, заказать, скоро, залежалось; фактический склад, не списано в 1С,
 * лишний запас), вкладки состояний со счётчиками, отборы в одну строку, «Склад по категориям», таблица с полосой «Хватит на», «Показано N
 * из M» и страницы, «Как считается». Телефон (< 1024): свежесть 1С и «Фильтры» (шторка), плитки, поиск, чипы состояний, карточки товаров,
 * «Показать ещё», пояснение к риске. Расчёты — сервера (api/goods), здесь только подача. «Хватит на» — по фактическому остатку (без
 * недостачи, не списанной в 1С).
 */

const DEFAULT_MONTHS = "6";
const SCREEN = "Остатки";

const positions = (t: T, n: number) => `${grouped(n)} ${t(plural(n, ["позиция", "позиции", "позиций"]))}`;
const positionsWord = (t: T, n: number) => t(plural(n, ["позиция", "позиции", "позиций"]));

/** Значение отбора в адресе для выбора: значение по умолчанию — пусто. */
const norm = (value: string | null, fallback: string) => (value === fallback ? "" : (value ?? ""));

export function StockScreen({ data, options, manages }: { data: GoodsPage | null; options: GoodsOptions; manages: boolean }) {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const { params, apply, pending } = useGoodsFilters();
  const [error, setError] = useState<string | null>(null);
  const [exporting, setExporting] = useState(false);
  const [sheet, setSheet] = useState(false);

  const status = params.get("status");
  const opened = params.get("item");
  const hasData = data?.hasData ?? true;
  const totals = data && hasData ? data.totals : null;
  const months = data?.months ?? Number(params.get("months") || DEFAULT_MONTHS);
  const filtered = stockFilterKeys.some((k) => k !== "sort" && !!params.get(k));

  const setTab = (value: string | null) => apply({ status: value });
  const reset = () => apply(Object.fromEntries(stockFilterKeys.map((k) => [k, null])));
  /** Карточка товара — ?item= в адресе (как раньше); focus=price — сразу к закупочной цене (из плана закупок). */
  const openItem = (id: string | null) => {
    const next = new URLSearchParams(window.location.search);
    if (id) next.set("item", id);
    else next.delete("item");
    next.delete("focus");
    router.push(`${pathname}${next.size ? `?${next}` : ""}`, { scroll: false });
  };

  /** «Excel»: все товары по отборам и вкладке — таблица с оформлением и листом «По категориям» (сервер). */
  const exportExcel = async () => {
    if (exporting || !data) return;
    setExporting(true);
    setError(null);
    try {
      const path = stockExportPath((k) => params.get(k), data.date);
      await downloadFile(path, decodeURIComponent(path.split("?")[0].split("/").pop()!));
    } catch (e) {
      setError(t("Не удалось выгрузить остатки: {error}", { error: e instanceof Error ? t(e.message) : String(e) }));
    } finally {
      setExporting(false);
    }
  };

  const exportButton = (
    <button type="button" onClick={exportExcel} disabled={exporting || !data || data.total === 0} className={secondaryButton}>
      {exporting ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <FileSpreadsheet className="size-4" aria-hidden />}
      {t("Excel")}
    </button>
  );

  return (
    <GoodsFrame>
      <MobileTitle title={SCREEN} />
      <ScreenHeader
        title={SCREEN}
        subtitle="Остатки по 1С, сколько хватит и когда заказать"
        badge={data && <FreshBadge syncedAt={data.syncedAt} hasData={hasData} file={data.fileStock} />}
        actions={
          <>
            {manages && data && !data.stockFrom1C && <GoodsStockImportButton />}
            {manages && data && !data.salesFrom1C && <GoodsSalesImportButton />}
            {manages && <GoodsImportButton />}
            {exportButton}
          </>
        }
      />

      {/* Телефон: свежесть 1С и «Фильтры». */}
      <div className="flex items-center justify-between gap-3 lg:hidden">
        {data && <FreshBadge syncedAt={data.syncedAt} hasData={hasData} file={data.fileStock} className="min-w-0" />}
        <FiltersButton params={params} onClick={() => setSheet(true)} />
      </div>

      {error && (
        <div role="alert" className="flex items-start gap-3 rounded-xl border border-[var(--gd-bad-line)] bg-[var(--gd-bad-soft)] px-4 py-3 text-sm text-[var(--gd-bad-ink)]">
          <span className="min-w-0 flex-1">{error}</span>
          <button type="button" onClick={() => setError(null)} className={`-m-1 grid size-7 shrink-0 place-items-center rounded-md ${focusRing}`} aria-label={t("Закрыть")}>
            <X className="size-4" aria-hidden />
          </button>
        </div>
      )}
      {!hasData && <NoDataBanner />}
      {data?.fileStock && <FileStockBanner file={data.fileStock} sales={!!data.fileSales} />}
      {data?.fileSales && (
        <p className="rounded-xl border border-line bg-surface px-4 py-3 text-sm text-ink-2">
          {t("Расход — по продажам из файла за {from} – {to} (в 1С продаж пока нет). Загружайте свежий файл продаж раз в неделю или месяц.", {
            from: dateLabel(data.fileSales.from),
            to: dateLabel(data.fileSales.to),
          })}
        </p>
      )}
      {data && hasData && data.balancesMonth === null && (
        <p className="rounded-xl border border-[var(--gd-warn-line)] bg-[var(--gd-warn-soft)] px-4 py-3 text-sm text-[var(--gd-warn-ink)]">
          {t("Оборотно-сальдовой ведомости 1С нет — остатки посчитаны только по проводкам.")}
        </p>
      )}

      <Kpis totals={totals} staleDays={data?.staleDays ?? 180} overstockMonths={data?.overstockMonths ?? 6} status={status} onTab={setTab} pending={pending} />

      {/* Десктоп: вкладки состояний и отборы. */}
      <div className="flex flex-col gap-[18px] max-lg:hidden">
        <StatusTabs totals={totals} status={status} onTab={setTab} />
        <FiltersBar params={params} apply={apply} options={options} seesMargin={!!data?.seesMargin} />
      </div>
      {data?.categories && data.categories.length > 1 && <Categories categories={data.categories} group={params.get("group")} apply={apply} />}

      {/* Телефон: поиск и чипы состояний. */}
      <div className="flex min-w-0 flex-col gap-3 lg:hidden">
        <SearchField params={params} apply={apply} placeholder="Товар, код, артикул" inputClass="h-[42px] rounded-xl text-[15px]" />
        <StatusChips totals={totals} status={status} onTab={setTab} />
        {params.get("group") && <GroupChip group={params.get("group")!} apply={apply} />}
      </div>

      <div id="goods-data" aria-busy={pending || undefined} className={`flex min-w-0 flex-col gap-3.5 transition-opacity lg:gap-[18px] ${pending ? "opacity-60" : ""}`}>
        {data === null ? (
          <ErrorCard title={t("Не удалось загрузить остатки")} />
        ) : !hasData ? (
          <EmptyCard
            icon={PackageSearch}
            title={t("Остатков пока нет")}
            text={
              manages && !data.stockFrom1C
                ? t("Остатки, расход и сроки заказа считаются по данным 1С. До подключения 1С остатки можно загрузить из файла — оборотно-сальдовой ведомости по счёту склада.")
                : t("Остатки, расход и сроки заказа считаются по данным 1С — появятся после подключения.")
            }
            action={manages && !data.stockFrom1C ? <GoodsStockImportButton /> : undefined}
          />
        ) : data.items.length === 0 ? (
          filtered ? (
            <NothingFound onReset={reset} />
          ) : (
            <EmptyCard icon={PackageSearch} title={t("Товаров не найдено")} text={t("В 1С нет товаров с остатком, продажами или настройками.")} />
          )
        ) : (
          <>
            <StockTable data={data} onOpen={openItem} apply={apply} />
            <StockCards data={data} params={params} onOpen={openItem} />
          </>
        )}
      </div>

      <HowNote
        action={
          <Link href={goodsPlanHref} className={`inline-flex items-center gap-1 ${linkClass}`}>
            {t("План закупок")} <ArrowRight className="size-3.5" aria-hidden />
          </Link>
        }
      >
        <p className="text-ink">
          <span className="max-lg:hidden">{t("Как считается: «Хватит на» = фактический остаток ÷ расход в день.")} </span>
          {t("Чёрная риска — срок поставки: если полоса не дотягивает до риски, товар закончится раньше, чем приедет новый.")}
        </p>
        <p className="max-lg:hidden">
          {t("«Заказать до» — когда остаток вместе с заказанным дойдёт до страхового запаса ({n} мес. расхода или минимум, что больше) за вычетом срока поставки. «Не списано в 1С» — недостача последнего пересчёта, пока 1С её не списала. «Лишний запас» — остатка больше чем на {m} мес.", {
            n: data?.safetyMonths ?? 1,
            m: data?.overstockMonths ?? 6,
          })}
        </p>
        {data?.fileStock ? (
          <p className="max-lg:hidden">
            {t("Остатки — из файла-ведомости 1С на {date}. Расход и «Хватит на» появятся после подключения 1С: продажи 1С за {n} мес. без возвратов. Срок поставки не задан — {lead} дн.", {
              date: dateLabel(data.fileStock.date),
              n: data.months,
              lead: data.defaultLeadDays,
            })}
          </p>
        ) : data && hasData && (
          <p className="max-lg:hidden">
            {t("Остатки — по 1С на {date} (ведомость за {month} и проводки после неё). Расход — продажи 1С за {n} мес. без возвратов. Срок поставки не задан — {lead} дн.", {
              date: dateLabel(data.date),
              month: monthLabel(data.balancesMonth),
              n: data.months,
              lead: data.defaultLeadDays,
            })}
          </p>
        )}
      </HowNote>

      <StockFiltersSheet open={sheet} onClose={() => setSheet(false)} params={params} apply={apply} options={options} exportButton={exportButton} seesMargin={!!data?.seesMargin} />
      <GoodsItemSheet itemId={opened} months={months} options={options} onClose={() => openItem(null)} manages={manages} focusPrice={params.get("focus") === "price"} />
    </GoodsFrame>
  );
}

// ---------- Показатели ----------

/**
 * Показатели: десктоп — четыре карточки в ряд и под ними три (фактический склад, не списано в 1С, лишний запас), телефон — плитки 2×3.
 * Клик — вкладка состояния. Данных нет — «—».
 */
function Kpis({ totals, staleDays, overstockMonths, status, onTab, pending }: {
  totals: GoodsTotals | null;
  staleDays: number;
  overstockMonths: number;
  status: string | null;
  onTab: (s: string | null) => void;
  pending: boolean;
}) {
  const t = useT();
  const stock = totals ? millions(totals.value) : null;
  const stale = totals ? millions(totals.staleValue) : null;
  const actual = totals ? millions(totals.value - (totals.unrecordedValue ?? 0)) : null;
  const unrecorded = totals ? millions(totals.unrecordedValue ?? 0) : null;
  const overstock = totals ? millions(totals.overstockValue ?? 0) : null;
  const missing = (totals?.unrecorded ?? 0) > 0;
  const unit = (m: { mn: boolean } | null) => (m ? (m.mn ? t("млн сум") : t("сум")) : undefined);
  const count = (n: number | undefined) => (n === undefined ? "—" : grouped(n));
  const order = totals?.toOrder ?? 0;
  return (
    <div className={`transition-opacity ${pending ? "opacity-60" : ""}`}>
      <div className="grid grid-cols-4 gap-4 max-lg:hidden">
        <KpiCard icon={Coins} tone="muted" label={t("Запас по себестоимости")} value={stock?.value ?? "—"} unit={unit(stock)}
          note={totals ? positions(t, totals.items) : t("нет данных")} onClick={() => onTab(null)} pressed={!status} />
        <KpiCard icon={ShoppingCart} tone="bad" label={t("Заказать сейчас")} value={count(totals?.toOrder)} unit={totals ? positionsWord(t, order) : undefined}
          note={t("запаса меньше, чем срок поставки")} alarm={order > 0 ? "bad" : undefined} valueTone={order > 0 ? "bad" : undefined}
          onClick={() => onTab("order")} pressed={status === "order"} />
        <KpiCard icon={Timer} tone="warn" label={t("Скоро заказать")} value={count(totals?.soon)} unit={totals ? positionsWord(t, totals.soon) : undefined}
          note={t("в ближайшие 30 дней")} onClick={() => onTab("soon")} pressed={status === "soon"} />
        <KpiCard icon={Archive} tone="muted" label={t("Залежалось")} value={stale?.value ?? "—"} unit={unit(stale)}
          note={totals ? `${positions(t, totals.stale)} · ${t("без движения {d}+ дн.", { d: staleDays })}` : t("без движения {d}+ дн.", { d: staleDays })}
          onClick={() => onTab("stale")} pressed={status === "stale"} />
      </div>
      <div className="mt-4 grid grid-cols-3 gap-4 max-lg:hidden">
        <KpiCard icon={Warehouse} tone="muted" label={t("Фактический склад")} value={actual?.value ?? "—"} unit={unit(actual)}
          note={t("запас без недостачи, не списанной в 1С")} />
        <KpiCard icon={PackageMinus} tone="bad" label={t("Не списано в 1С")} value={unrecorded?.value ?? "—"} unit={unit(unrecorded)}
          note={totals ? `${positions(t, totals.unrecorded ?? 0)} · ${t("недостача пересчёта")}` : t("недостача пересчёта")}
          alarm={missing ? "bad" : undefined} valueTone={missing ? "bad" : undefined} onClick={() => onTab("unrecorded")} pressed={status === "unrecorded"} />
        <KpiCard icon={Boxes} tone="warn" label={t("Лишний запас")} value={overstock?.value ?? "—"} unit={unit(overstock)}
          note={totals ? `${positions(t, totals.overstock ?? 0)} · ${t("больше чем на {n} мес.", { n: overstockMonths })}` : t("больше чем на {n} мес.", { n: overstockMonths })}
          onClick={() => onTab("overstock")} pressed={status === "overstock"} />
      </div>
      <div className="grid grid-cols-2 gap-2.5 lg:hidden">
        <KpiTile label={t("Запас")} value={stock?.value ?? "—"} unit={unit(stock)} note={totals ? positions(t, totals.items) : t("нет данных")}
          onClick={() => onTab(null)} pressed={!status} />
        <KpiTile label={t("Заказать сейчас")} value={count(totals?.toOrder)} unit={totals ? positionsWord(t, order) : undefined} note={t("запас < срока поставки")}
          alarm={order > 0 ? "bad" : undefined} valueTone={order > 0 ? "bad" : undefined} onClick={() => onTab("order")} pressed={status === "order"} />
        <KpiTile label={t("Скоро заказать")} value={count(totals?.soon)} unit={totals ? positionsWord(t, totals.soon) : undefined} note={t("в ближайшие 30 дней")}
          valueTone={totals && totals.soon > 0 ? "warn" : undefined} onClick={() => onTab("soon")} pressed={status === "soon"} />
        <KpiTile label={t("Залежалось")} value={stale?.value ?? "—"} unit={unit(stale)}
          note={totals ? `${positions(t, totals.stale)} · ${staleDays}+ ${t("дн.")}` : `${staleDays}+ ${t("дн.")}`} onClick={() => onTab("stale")} pressed={status === "stale"} />
        <KpiTile label={t("Не списано в 1С")} value={unrecorded?.value ?? "—"} unit={unit(unrecorded)}
          note={totals ? `${t("факт. склад")} ${actual?.value ?? "—"} ${unit(actual) ?? ""}` : t("нет данных")}
          alarm={missing ? "bad" : undefined} valueTone={missing ? "bad" : undefined} onClick={() => onTab("unrecorded")} pressed={status === "unrecorded"} />
        <KpiTile label={t("Лишний запас")} value={overstock?.value ?? "—"} unit={unit(overstock)}
          note={totals ? positions(t, totals.overstock ?? 0) : t("нет данных")} onClick={() => onTab("overstock")} pressed={status === "overstock"} />
      </div>
    </div>
  );
}

// ---------- Вкладки и отборы ----------

/** Вкладки состояний (десктоп): стрелки переводят фокус, Enter или пробел — выбирают; активная подчёркнута 2 px. */
function StatusTabs({ totals, status, onTab }: { totals: GoodsTotals | null; status: string | null; onTab: (s: string | null) => void }) {
  const t = useT();
  const refs = useRef<(HTMLButtonElement | null)[]>([]);
  const current = stockTabs.findIndex((x) => x.status === (status || null));
  const onKey = (e: KeyboardEvent, i: number) => {
    const last = stockTabs.length - 1;
    const to = e.key === "ArrowRight" ? (i === last ? 0 : i + 1) : e.key === "ArrowLeft" ? (i === 0 ? last : i - 1) : e.key === "Home" ? 0 : e.key === "End" ? last : null;
    if (to === null) return;
    e.preventDefault();
    refs.current[to]?.focus();
  };
  return (
    <div role="tablist" aria-label={t("Состояние товаров")} className="flex items-end gap-1 overflow-x-auto border-b border-line">
      {stockTabs.map((tab, i) => {
        const selected = i === current;
        return (
          <button
            key={tab.label}
            ref={(el) => {
              refs.current[i] = el;
            }}
            id={`goods-tab-${i}`}
            type="button"
            role="tab"
            aria-selected={selected}
            aria-controls="goods-data"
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

/** Чипы состояний (телефон): ряд листается вбок, активный залит тёмным. */
function StatusChips({ totals, status, onTab }: { totals: GoodsTotals | null; status: string | null; onTab: (s: string | null) => void }) {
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
    <div ref={ref} role="group" aria-label={t("Состояние товаров")} className={`${rail} -mx-4 flex items-center gap-2 px-4 py-0.5`}>
      {stockTabs.map((tab) => {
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

function filterItems(t: T, options: GoodsOptions, seesMargin = false) {
  return {
    directions: [{ value: "", label: t("Все направления") }, ...options.directions.map((d) => ({ value: d.id, label: d.name }))] as Option[],
    warehouses: [{ value: "", label: t("Все склады") }, ...options.warehouses.map((w) => ({ value: w.id, label: w.name }))] as Option[],
    months: stockMonths.map((m) => ({ value: String(m) === DEFAULT_MONTHS ? "" : String(m), label: t("Расход за {n} мес", { n: m }) })) as Option[],
    sorts: visibleSorts(seesMargin).map((s) => ({ value: s.value === STOCK_SORT_DEFAULT ? "" : s.value, label: t(s.label) })) as Option[],
  };
}

/** Отборы десктопа в одну строку: поиск, направление, склад (если их несколько), период расхода, порядок, «Износные детали». */
function FiltersBar({ params, apply, options, seesMargin }: { params: Params; apply: Apply; options: GoodsOptions; seesMargin: boolean }) {
  const t = useT();
  const items = filterItems(t, options, seesMargin);
  const group = params.get("group");
  return (
    <div className="flex flex-wrap items-center gap-2.5">
      <SearchField params={params} apply={apply} placeholder="Товар, код, артикул, группа" className="min-w-[200px] max-w-[320px] flex-1 basis-[240px]" />
      <PickSelect icon={Layers} label={t("Направление")} value={params.get("direction") ?? ""} items={items.directions} onChange={(v) => apply({ direction: v })} className="max-w-[240px]" />
      {options.warehouses.length > 1 && (
        <PickSelect icon={Warehouse} label={t("Склад")} value={params.get("warehouse") ?? ""} items={items.warehouses} onChange={(v) => apply({ warehouse: v })} className="max-w-[220px]" />
      )}
      <PickSelect icon={TrendingDown} label={t("Расход за")} value={norm(params.get("months"), DEFAULT_MONTHS)} items={items.months} onChange={(v) => apply({ months: v })} />
      <PickSelect icon={ArrowDownWideNarrow} label={t("Сортировка")} prefix={t("Сортировка")} value={norm(params.get("sort"), STOCK_SORT_DEFAULT)} items={items.sorts}
        onChange={(v) => apply({ sort: v })} />
      <span className="inline-flex h-9 items-center rounded-[10px] border border-line bg-surface px-3">
        <Switch on={params.get("wear") === "true"} onChange={(on) => apply({ wear: on ? "true" : null })} label={t("Износные детали")} />
      </span>
      {group && <GroupChip group={group} apply={apply} />}
    </div>
  );
}

/** Отбор по группе 1С (из «Склада по категориям»): плашка с крестиком. */
function GroupChip({ group, apply }: { group: string; apply: Apply }) {
  const t = useT();
  return (
    <span className="inline-flex h-9 max-w-[320px] items-center gap-1.5 self-start rounded-[10px] border border-transparent bg-[var(--gd-chip)] pl-3 pr-1.5 text-sm font-medium text-[var(--gd-chip-ink)]">
      <span className="truncate">{t("Группа: {name}", { name: t(group) })}</span>
      <button type="button" onClick={() => apply({ group: null })} aria-label={t("Убрать отбор по группе")} className={`grid size-6 shrink-0 place-items-center rounded-md ${focusRing}`}>
        <X className="size-3.5" aria-hidden />
      </button>
    </span>
  );
}

/**
 * «Склад по категориям»: группы 1С — себестоимость остатка, доля полосой, не списано в 1С (красным). Свёрнут до шести крупных групп;
 * клик — отбор по группе (ещё раз — снять).
 */
function Categories({ categories, group, apply }: { categories: GoodsCategory[]; group: string | null; apply: Apply }) {
  const t = useT();
  const [all, setAll] = useState(false);
  const shown = all ? categories : categories.slice(0, 6);
  const max = Math.max(...categories.map((c) => c.share), 1);
  return (
    <section className={`${card} p-4 lg:p-5`} aria-labelledby="goods-categories">
      <div className="mb-3 flex items-center justify-between gap-3">
        <h2 id="goods-categories" className="flex items-center gap-2 text-[15px] font-semibold text-ink">
          <ChartPie className="size-4 text-ink-3" aria-hidden />
          {t("Склад по категориям")}
        </h2>
        {categories.length > 6 && (
          <button type="button" onClick={() => setAll((v) => !v)} className={`text-sm ${linkClass}`}>
            {all ? t("Свернуть") : t("Все группы ({n})", { n: categories.length })}
          </button>
        )}
      </div>
      <ul className="grid gap-x-8 gap-y-2 lg:grid-cols-2">
        {shown.map((c) => {
          const on = group === c.name;
          const value = millions(c.value);
          const lost = millions(c.unrecordedValue);
          return (
            <li key={c.name}>
              <button type="button" aria-pressed={on} onClick={() => apply({ group: on ? null : c.name })}
                className={`grid w-full grid-cols-[minmax(0,1fr)_auto] items-center gap-x-3 gap-y-1 rounded-lg px-2 py-1.5 text-left hover:bg-[var(--gd-head)] ${on ? "bg-[var(--gd-head)]" : ""} ${focusRing}`}>
                <span className={`truncate text-[13.5px] text-ink ${on ? "font-semibold" : ""}`}>{t(c.name)}</span>
                <span className="whitespace-nowrap text-[13px] tabular-nums text-ink-2">
                  {value.value}
                  {value.mn ? ` ${t("млн")}` : ""} · {grouped(c.share, 1)}%
                </span>
                <span className="col-span-2 flex items-center gap-2">
                  <span className="h-1.5 flex-1 overflow-hidden rounded-full bg-[var(--gd-track)]">
                    <span className="block h-full rounded-full bg-accent" style={{ width: `${Math.max((c.share / max) * 100, 2)}%` }} />
                  </span>
                  <span className="w-[150px] shrink-0 truncate text-right text-xs tabular-nums text-ink-3">
                    {c.unrecordedValue > 0 ? (
                      <span className="font-semibold text-[var(--gd-bad)]">
                        {t("не списано")} {lost.value}
                        {lost.mn ? ` ${t("млн")}` : ""}
                      </span>
                    ) : (
                      positions(t, c.items)
                    )}
                  </span>
                </span>
              </button>
            </li>
          );
        })}
      </ul>
    </section>
  );
}

/** Отборы, которые на телефоне — в шторке (точка на кнопке «Фильтры»). */
const sheetKeys = ["direction", "warehouse", "months", "sort", "wear"];

function FiltersButton({ params, onClick }: { params: Params; onClick: () => void }) {
  const t = useT();
  const active = sheetKeys.some((k) => !!params.get(k));
  return (
    <button type="button" onClick={onClick} aria-haspopup="dialog" className={`${secondaryButton} relative ml-auto h-9 rounded-[10px]`}>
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

/** Шторка фильтров телефона: направление, склад, период расхода, порядок, «Износные детали», экспорт; сброс и «Готово». */
function StockFiltersSheet({ open, onClose, params, apply, options, exportButton, seesMargin }: {
  open: boolean;
  onClose: () => void;
  params: Params;
  apply: Apply;
  options: GoodsOptions;
  exportButton: React.ReactNode;
  seesMargin: boolean;
}) {
  const t = useT();
  const items = filterItems(t, options, seesMargin);
  const field = "block text-[13px] font-medium text-ink-2";
  const select = `mt-1.5 h-[42px] w-full rounded-xl border border-line bg-surface px-3 text-[15px] text-ink ${focusRing}`;
  const choose = (name: string, label: string, value: string, list: Option[]) => (
    <label className={field}>
      {label}
      <select value={value} onChange={(e) => apply({ [name]: e.target.value || null })} className={select}>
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
        {choose("direction", t("Направление"), params.get("direction") ?? "", items.directions)}
        {options.warehouses.length > 1 && choose("warehouse", t("Склад"), params.get("warehouse") ?? "", items.warehouses)}
        {choose("months", t("Расход за период"), norm(params.get("months"), DEFAULT_MONTHS), items.months)}
        {choose("sort", t("Сортировка"), norm(params.get("sort"), STOCK_SORT_DEFAULT), items.sorts)}
        <Switch on={params.get("wear") === "true"} onChange={(on) => apply({ wear: on ? "true" : null })} label={t("Износные детали")} className="h-11 text-[15px]" />
        <div className="[&>button]:h-11 [&>button]:w-full [&>button]:rounded-xl">{exportButton}</div>
      </div>
    </Sheet>
  );
}

// ---------- Таблица (десктоп) ----------

const th = "h-10 whitespace-nowrap border-b border-line px-3 text-xs font-medium text-ink-3";
const td = "px-3 py-2.5 align-middle";

/** «Остаток»: число и единица; минус — красным. Ниже — не списано в 1С (красным) и заказано (едет). */
function QtyCell({ row, extras = true }: { row: GoodsRow; extras?: boolean }) {
  const t = useT();
  return (
    <span className="inline-flex flex-col items-end">
      <span className={`whitespace-nowrap font-semibold tabular-nums ${row.qty < 0 ? "text-[var(--gd-bad)]" : "text-ink"}`}>
        {qty(row.qty)}
        {row.unit ? ` ${row.unit}` : ""}
      </span>
      {extras && (row.unrecorded ?? 0) > 0 && (
        <span className="whitespace-nowrap text-[11.5px] font-medium tabular-nums text-[var(--gd-bad)]" title={t("Недостача пересчёта, ещё не списанная в 1С")}>
          {t("не списано {n}", { n: qty(row.unrecorded!) })}
        </span>
      )}
      {extras && (row.onOrder ?? 0) > 0 && (
        <span className="whitespace-nowrap text-[11.5px] tabular-nums text-[var(--gd-link)]" title={row.onOrderBy ? t("Ждём {date}", { date: dateLabel(row.onOrderBy) }) : undefined}>
          {t("заказано {n}", { n: qty(row.onOrder!) })}
        </span>
      )}
    </span>
  );
}

/** Маржа, %: красным — в минус, приглушённо — неизвестна. */
function MarginCell({ row }: { row: GoodsRow }) {
  const t = useT();
  if (row.margin === null || row.margin === undefined) return <span className="text-ink-3">—</span>;
  return (
    <span className={`whitespace-nowrap tabular-nums ${row.margin < 0 ? "font-semibold text-[var(--gd-bad)]" : "text-ink-2"}`}
      title={row.salePrice != null && row.costPrice != null ? t("Цена продажи {sale} · себестоимость {cost} сум", { sale: grouped(row.salePrice), cost: grouped(row.costPrice) }) : undefined}>
      {grouped(row.margin, 1)}%
    </span>
  );
}

/** «Хватит на» текстом: красным 600, если меньше срока поставки; без расхода — приглушённо. */
function CoverLabel({ row, days, short = false }: { row: GoodsRow; days: number | null; short?: boolean }) {
  const t = useT();
  const late = days !== null && days < row.leadTimeDays;
  const text = coverText(t, days);
  return (
    <span className={`whitespace-nowrap tabular-nums ${days === null ? "text-ink-3" : late ? "font-semibold text-[var(--gd-bad)]" : "text-ink"}`}>
      {short && days !== null ? t("{days} / срок {lead}", { days: text, lead: row.leadTimeDays }) : text}
    </span>
  );
}

/** «Заказать до»: «Уже пора» красным, дата (жёлтая — скоро), прочерк. */
function OrderByCell({ row }: { row: GoodsRow }) {
  const t = useT();
  const view = orderByView(row);
  if (view.kind === "now") return <span className="whitespace-nowrap font-semibold text-[var(--gd-bad)]">{t("Уже пора")}</span>;
  if (view.kind === "none") return <span className="text-ink-3">—</span>;
  return <span className={`whitespace-nowrap tabular-nums ${view.soon ? "font-semibold text-[var(--gd-warn-ink)]" : "text-ink-2"}`}>{dateLabel(view.date)}</span>;
}

function StockTable({ data, onOpen, apply }: { data: GoodsPage; onOpen: (id: string) => void; apply: Apply }) {
  const t = useT();
  const pages = Math.max(1, Math.ceil(data.total / data.pageSize));
  const onPage = (page: number) => {
    apply({ page: page > 1 ? String(page) : null }, { keepPage: true });
    document.getElementById("goods-data")?.scrollIntoView({ block: "start", behavior: "smooth" });
  };
  return (
    <div className="flex flex-col gap-4 max-lg:hidden">
      <div className={`${card} overflow-x-auto`}>
        <table className={`w-full border-collapse text-left text-[13.5px] ${data.seesMargin ? "min-w-[1120px]" : "min-w-[1040px]"}`}>
          <thead className="bg-[var(--gd-head)]">
            <tr>
              <th className={`${th} pl-5`}>{t("Товар")}</th>
              <th className={`${th} text-right`}>{t("Остаток")}</th>
              <th className={`${th} text-right`}>{t("Расход / мес")}</th>
              <th className={`${th} pl-6`}>{t("Хватит на")}</th>
              <th className={`${th} text-right`}>{t("Срок поставки")}</th>
              <th className={th}>{t("Заказать до")}</th>
              <th className={`${th} text-right`}>{t("Запас, сум")}</th>
              {data.seesMargin && <th className={`${th} text-right`}>{t("Маржа")}</th>}
              <th className={`${th} pr-5`}>{t("Статус")}</th>
            </tr>
          </thead>
          <tbody>
            {data.items.map((r) => {
              const days = coverDays(actualQty(r), r.perMonth);
              const state = goodsState(r);
              const value = millions(r.value);
              return (
                <tr key={r.itemId} onClick={() => onOpen(r.itemId)} className="group h-14 cursor-pointer border-b border-[var(--gd-divider)] last:border-0 hover:bg-[var(--gd-head)]">
                  <td className={`${td} pl-5`}>
                    <button type="button" title={r.name} className={`line-clamp-2 block max-w-[380px] rounded text-left font-medium text-ink group-hover:text-[var(--gd-link)] ${focusRing}`}>
                      {r.name}
                    </button>
                    <div className="mt-0.5 truncate text-[11.5px] text-ink-3">{[r.code, r.group].filter(Boolean).join(" · ") || "—"}</div>
                  </td>
                  <td className={`${td} text-right`}>
                    <QtyCell row={r} />
                  </td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums ${r.perMonth ? "text-ink-2" : "text-ink-3"}`}>{qty(r.perMonth)}</td>
                  <td className={`${td} pl-6`}>
                    <span className="flex items-center gap-3">
                      <CoverBar days={days} lead={r.leadTimeDays} status={r.status} />
                      <CoverLabel row={r} days={days} />
                    </span>
                  </td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums ${r.leadTimeSet ? "text-ink-2" : "text-ink-3"}`}
                    title={r.leadTimeSet ? undefined : t("Срок не задан — по умолчанию {n} дн.", { n: data.defaultLeadDays })}>
                    {t("{n} дн.", { n: r.leadTimeDays })}
                  </td>
                  <td className={td}>
                    <OrderByCell row={r} />
                  </td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums text-ink-2`}>{r.value ? `${value.value}${value.mn ? ` ${t("млн")}` : ""}` : "—"}</td>
                  {data.seesMargin && (
                    <td className={`${td} text-right`}>
                      <MarginCell row={r} />
                    </td>
                  )}
                  <td className={`${td} pr-5`}>
                    <ToneBadge tone={goodsStateTone[state]}>{t(goodsStateLabels[state].full)}</ToneBadge>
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
function StockCards({ data, params, onOpen }: { data: GoodsPage; params: Params; onOpen: (id: string) => void }) {
  const t = useT();
  const [source, setSource] = useState(data);
  const [extra, setExtra] = useState<GoodsRow[]>([]);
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
      const next = await bff<GoodsPage>(`goods${qs({ ...stockQuery((k) => params.get(k)), page })}`);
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
          <StockCard key={r.itemId} row={r} onOpen={onOpen} />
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

function StockCard({ row: r, onOpen }: { row: GoodsRow; onOpen: (id: string) => void }) {
  const t = useT();
  const days = coverDays(actualQty(r), r.perMonth);
  const state = goodsState(r);
  const label = "text-xs text-ink-3";
  return (
    <li className={`${card} relative p-3.5`}>
      <div className="flex items-start gap-3">
        <div className="min-w-0 flex-1">
          {/* Кнопка растянута на всю карточку: карточка открывается касанием в любом месте. */}
          <button type="button" onClick={() => onOpen(r.itemId)}
            className={`text-left text-[14.5px] font-medium leading-snug text-ink after:absolute after:inset-0 after:rounded-[14px] after:content-[''] focus-visible:outline-none focus-visible:after:ring-2 focus-visible:after:ring-accent`}>
            {r.name}
          </button>
          <p className="mt-0.5 truncate text-xs text-ink-3">{[r.code, r.group].filter(Boolean).join(" · ") || "—"}</p>
        </div>
        <ToneBadge tone={goodsStateTone[state]}>{t(goodsStateLabels[state].short)}</ToneBadge>
      </div>
      <CoverBar days={days} lead={r.leadTimeDays} status={r.status} className="mt-3 w-full" />
      {((r.unrecorded ?? 0) > 0 || (r.onOrder ?? 0) > 0) && (
        <p className="mt-2 flex flex-wrap gap-x-3 text-xs tabular-nums">
          {(r.unrecorded ?? 0) > 0 && <span className="font-medium text-[var(--gd-bad)]">{t("не списано {n}", { n: qty(r.unrecorded!) })}</span>}
          {(r.onOrder ?? 0) > 0 && <span className="text-[var(--gd-link)]">{t("заказано {n}", { n: qty(r.onOrder!) })}</span>}
        </p>
      )}
      <dl className="mt-3 grid grid-cols-[1fr_1.25fr_1fr] gap-2 text-[14px]">
        <div className="min-w-0">
          <dt className={label}>{t("Остаток")}</dt>
          <dd className="mt-0.5 truncate">
            <QtyCell row={r} extras={false} />
          </dd>
        </div>
        <div className="min-w-0">
          <dt className={label}>{t("Хватит на")}</dt>
          <dd className="mt-0.5 truncate">
            <CoverLabel row={r} days={days} short />
          </dd>
        </div>
        <div className="min-w-0">
          <dt className={label}>{t("Заказать до")}</dt>
          <dd className="mt-0.5 truncate">
            <OrderByCell row={r} />
          </dd>
        </div>
      </dl>
    </li>
  );
}

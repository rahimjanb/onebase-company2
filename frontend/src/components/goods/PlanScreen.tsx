"use client";

import Link from "next/link";
import { useId, useState } from "react";
import { CalendarRange, CircleAlert, CircleCheck, ChevronDown, Coins, Download, FileDown, Layers, ListChecks, PackageSearch, TrendingDown, Truck } from "lucide-react";
import { useT } from "@/i18n/client";
import type { T } from "@/i18n/core";
import { qty } from "@/lib/crm";
import { plural } from "@/lib/format";
import {
  coverDays,
  currencyWord,
  downloadText,
  goodsItemHref,
  goodsItemPriceHref,
  grouped,
  NO_SUPPLIER,
  planCsv,
  planCsvName,
  planGroupMeta,
  planHorizons,
  planMain,
  planMonths,
  shortAmount,
  unitPrice,
  type GoodsOptions,
  type GoodsPlan,
  type GoodsPlanGroup,
  type GoodsPlanRow,
} from "@/lib/goods";
import type { Money } from "@/lib/crm";
import {
  card,
  ChipSelect,
  ChipToggle,
  coverText,
  EmptyCard,
  ErrorCard,
  FileStockBanner,
  focusRing,
  FreshBadge,
  GoodsFrame,
  HowNote,
  KpiCard,
  MobileTitle,
  NoDataBanner,
  NothingFound,
  PickSelect,
  rail,
  ScreenHeader,
  SearchField,
  secondaryButton,
  Switch,
  useGoodsFilters,
  type Apply,
  type Option,
  type Params,
} from "./kit";

/*
 * «Товары → План закупок» (ТЗ редизайна). Десктоп: шапка со «Скачать CSV», отборы, три показателя, поставщики карточками (шапка с суммой и
 * «Заказ CSV», мини-таблица позиций), «Как считается». Телефон (< 1024): свежесть 1С и CSV, чипы отборов, итоговая карточка, поставщики —
 * аккордеоны (первый раскрыт), короткая формула. Сколько заказать, цены и суммы — сервера (api/goods/plan), здесь только подача.
 */

const SCREEN = "План закупок";
const DEFAULT_HORIZON = "3";
const DEFAULT_MONTHS = "12";
/** Значение отбора из адреса, если оно есть в списке; иначе — по умолчанию (адрес могли поправить руками). */
const known = (value: string | null, list: number[], fallback: string) => (value && list.includes(Number(value)) ? value : fallback);
/** Отборы, без которых пустой план — «заказывать нечего», а с ними — «ничего не найдено». */
const searchKeys = ["q", "direction", "supplier", "wear"];

const norm = (value: string | null, fallback: string) => (value === fallback ? "" : (value ?? ""));
const positionsWord = (t: T, n: number) => t(plural(n, ["позиция", "позиции", "позиций"]));
const suppliersWord = (t: T, n: number) => t(plural(n, ["поставщика", "поставщиков", "поставщиков"]));

/** Сумма с валютой: «18 920 EUR», «38 400 000 сум»; short — на телефоне: «38,4 млн сум». */
function moneyText(t: T, m: Money, short = false) {
  return `${short ? shortAmount(m.amount, { bn: t("млрд"), mn: t("млн") }) : grouped(m.amount)} ${t(currencyWord(m.currency))}`;
}

/** Сумма поставщика: валюты через «+», позиции без цены — «+ без цены». */
function groupSum(t: T, g: GoodsPlanGroup, short = false) {
  const { noPrice } = planGroupMeta(g);
  const parts = g.totals.map((m) => moneyText(t, m, short));
  if (noPrice > 0) parts.push(t("без цены"));
  return parts.join(" + ");
}

export function PlanScreen({ plan, options }: { plan: GoodsPlan | null; options: GoodsOptions }) {
  const t = useT();
  const { params, apply, pending } = useGoodsFilters();
  const hasData = plan?.hasData ?? true;
  const filtered = searchKeys.some((k) => !!params.get(k));
  const reset = () => apply(Object.fromEntries([...searchKeys, "horizon", "months"].map((k) => [k, null])));
  const download = (groups: GoodsPlanGroup[], supplier?: string) => plan && downloadText(planCsv(groups, t), planCsvName(plan.date, supplier));
  const horizon = plan?.horizon ?? Number(known(params.get("horizon"), planHorizons, DEFAULT_HORIZON));
  const months = plan?.months ?? Number(known(params.get("months"), planMonths, DEFAULT_MONTHS));
  const empty = !plan || plan.rows === 0;

  return (
    <GoodsFrame>
      <MobileTitle title={SCREEN} />
      <ScreenHeader
        title={SCREEN}
        subtitle="Что и сколько заказать у поставщиков"
        badge={plan && <FreshBadge syncedAt={plan.syncedAt} hasData={hasData} file={plan.fileStock} />}
        actions={
          <button type="button" onClick={() => plan && download(plan.groups)} disabled={empty} className={secondaryButton}>
            <Download className="size-4" aria-hidden />
            {t("Скачать CSV")}
          </button>
        }
      />

      {/* Телефон: свежесть 1С и CSV. */}
      <div className="flex items-center justify-between gap-3 lg:hidden">
        {plan && <FreshBadge syncedAt={plan.syncedAt} hasData={hasData} file={plan.fileStock} className="min-w-0" />}
        <button type="button" onClick={() => plan && download(plan.groups)} disabled={empty} className={`${secondaryButton} ml-auto`}>
          <Download className="size-4" aria-hidden />
          CSV
        </button>
      </div>

      {!hasData && <NoDataBanner />}
      {plan?.fileStock && <FileStockBanner file={plan.fileStock} />}

      <FiltersBar params={params} apply={apply} options={options} suppliers={plan?.suppliers ?? []} />
      <FilterChips params={params} apply={apply} options={options} suppliers={plan?.suppliers ?? []} />

      <div aria-busy={pending || undefined} className={`flex min-w-0 flex-col gap-3.5 transition-opacity lg:gap-[18px] ${pending ? "opacity-60" : ""}`}>
        <Kpis plan={plan && hasData ? plan : null} />
        {plan === null ? (
          <ErrorCard title={t("Не удалось загрузить план закупок")} />
        ) : !hasData ? (
          <EmptyCard icon={PackageSearch} title={t("Плана пока нет")} text={t("План считается по остаткам и продажам 1С — появится после подключения.")} />
        ) : plan.rows === 0 ? (
          filtered ? (
            <NothingFound onReset={reset} />
          ) : plan.movementKnown === false ? (
            <EmptyCard icon={PackageSearch} title={t("Расхода пока нет — план считается только по минимуму")}
              text={t("Продаж из 1С ещё нет, поэтому заказать предлагается лишь то, что ниже минимального остатка. Задайте минимум в карточке товара или дождитесь подключения 1С.")} />
          ) : (
            <EmptyCard icon={CircleCheck} tone="ok" role="status" title={t("Заказывать нечего: запаса хватает на горизонт плана.")}
              text={t("Запас на {h} мес после прихода с учётом срока поставки уже есть.", { h: plan.horizon })} />
          )
        ) : (
          <>
            <div className="flex flex-col gap-[18px] max-lg:hidden">
              {plan.groups.map((g) => (
                <SupplierCard key={g.supplier} group={g} onCsv={() => download([g], g.supplier)} />
              ))}
            </div>
            <SupplierAccordions plan={plan} onCsv={(g) => download([g], g.supplier)} />
          </>
        )}
      </div>

      <div className="max-lg:hidden">
        <HowNote>
          <p className="text-ink">
            {t("Заказать = расход в месяц × (горизонт {h} мес + срок поставки) + минимум − остаток, вверх до целых. Расход — продажи 1С за {m} мес. без возвратов. Поставщик и цена — из настроек товара, иначе из последней закупки в 1С.", {
              h: horizon,
              m: months,
            })}
          </p>
        </HowNote>
      </div>
      <p className="px-0.5 text-[13px] leading-relaxed text-ink-3 lg:hidden">
        {t("Заказать = расход в месяц × ({h} мес + срок поставки) + минимум − остаток. Расход — продажи 1С за {m} мес.", { h: horizon, m: months })}
      </p>
    </GoodsFrame>
  );
}

// ---------- Отборы ----------

function filterItems(t: T, options: GoodsOptions, suppliers: string[], chosen: string | null) {
  const list = chosen && !suppliers.includes(chosen) ? [...suppliers, chosen] : suppliers;
  return {
    horizons: planHorizons.map((m) => ({ value: String(m) === DEFAULT_HORIZON ? "" : String(m), label: t("Запас на {n} мес после прихода", { n: m }) })) as Option[],
    months: planMonths.map((m) => ({ value: String(m) === DEFAULT_MONTHS ? "" : String(m), label: t("Расход за {n} мес", { n: m }) })) as Option[],
    directions: [{ value: "", label: t("Все направления") }, ...options.directions.map((d) => ({ value: d.id, label: d.name }))] as Option[],
    suppliers: [{ value: "", label: t("Все поставщики") }, ...list.map((s) => ({ value: s, label: t(s) }))] as Option[],
  };
}

/** Отборы десктопа: поиск, горизонт, период расхода, направление, поставщик, «Износные детали». */
function FiltersBar({ params, apply, options, suppliers }: { params: Params; apply: Apply; options: GoodsOptions; suppliers: string[] }) {
  const t = useT();
  const items = filterItems(t, options, suppliers, params.get("supplier"));
  return (
    <div className="flex flex-wrap items-center gap-2.5 max-lg:hidden">
      <SearchField params={params} apply={apply} placeholder="Товар, код, артикул" className="w-[300px] max-w-full" />
      <PickSelect icon={CalendarRange} label={t("Горизонт")} value={norm(params.get("horizon"), DEFAULT_HORIZON)} items={items.horizons} onChange={(v) => apply({ horizon: v })} />
      <PickSelect icon={TrendingDown} label={t("Расход за")} value={norm(params.get("months"), DEFAULT_MONTHS)} items={items.months} onChange={(v) => apply({ months: v })} />
      <PickSelect icon={Layers} label={t("Направление")} value={params.get("direction") ?? ""} items={items.directions} onChange={(v) => apply({ direction: v })} className="max-w-[230px]" />
      <PickSelect icon={Truck} label={t("Поставщик")} value={params.get("supplier") ?? ""} items={items.suppliers} onChange={(v) => apply({ supplier: v })} className="max-w-[240px]" />
      <span className="inline-flex h-9 items-center rounded-[10px] border border-line bg-surface px-3">
        <Switch on={params.get("wear") === "true"} onChange={(on) => apply({ wear: on ? "true" : null })} label={t("Износные детали")} />
      </span>
    </div>
  );
}

/** Чипы отборов телефона в ряд с прокруткой вбок; поиск — первой строкой. */
function FilterChips({ params, apply, options, suppliers }: { params: Params; apply: Apply; options: GoodsOptions; suppliers: string[] }) {
  const t = useT();
  const items = filterItems(t, options, suppliers, params.get("supplier"));
  const horizon = known(params.get("horizon"), planHorizons, DEFAULT_HORIZON);
  const months = known(params.get("months"), planMonths, DEFAULT_MONTHS);
  const direction = options.directions.find((d) => d.id === params.get("direction"));
  const supplier = params.get("supplier");
  return (
    <div className="flex min-w-0 flex-col gap-3 lg:hidden">
      <SearchField params={params} apply={apply} placeholder="Товар, код, артикул" inputClass="h-[42px] rounded-xl text-[15px]" />
      <div className={`${rail} -mx-4 flex items-center gap-2 px-4 py-0.5`}>
        <ChipSelect label={t("Горизонт")} text={t("Запас {n} мес", { n: horizon })} value={norm(params.get("horizon"), DEFAULT_HORIZON)} items={items.horizons}
          active={horizon !== DEFAULT_HORIZON} onChange={(v) => apply({ horizon: v })} />
        <ChipSelect label={t("Расход за")} text={t("Расход {n} мес", { n: months })} value={norm(params.get("months"), DEFAULT_MONTHS)} items={items.months}
          active={months !== DEFAULT_MONTHS} onChange={(v) => apply({ months: v })} />
        <ChipSelect label={t("Направление")} text={direction?.name ?? t("Направления")} value={params.get("direction") ?? ""} items={items.directions} active={!!direction}
          onChange={(v) => apply({ direction: v })} />
        <ChipSelect label={t("Поставщик")} text={supplier ? t(supplier) : t("Поставщики")} value={supplier ?? ""} items={items.suppliers} active={!!supplier}
          onChange={(v) => apply({ supplier: v })} />
        <ChipToggle on={params.get("wear") === "true"} onChange={(on) => apply({ wear: on ? "true" : null })}>
          {t("Износные")}
        </ChipToggle>
      </div>
    </div>
  );
}

// ---------- Показатели ----------

/** Десктоп: позиций к заказу, сумма заказа (основная валюта крупно, остальные строкой ниже), без цены. Телефон: итоговая карточка. */
function Kpis({ plan }: { plan: GoodsPlan | null }) {
  const t = useT();
  const { main, rest } = planMain(plan?.totals ?? []);
  const rows = plan?.rows ?? 0;
  const suppliers = plan?.groups.length ?? 0;
  const noPrice = plan?.noPrice ?? 0;
  const restText = rest.map((m) => `+ ${moneyText(t, m)}`).join(" ");
  const restShort = rest.map((m) => `+ ${moneyText(t, m, true)}`).join(" ");
  return (
    <>
      <div className="grid grid-cols-3 gap-4 max-lg:hidden">
        <KpiCard icon={ListChecks} tone="muted" label={t("Позиций к заказу")} value={plan ? grouped(rows) : "—"} unit={plan ? positionsWord(t, rows) : undefined}
          note={plan && suppliers > 0 ? t("у {n} {word}", { n: suppliers, word: suppliersWord(t, suppliers) }) : "—"} />
        <KpiCard icon={Coins} tone="muted" label={t("Сумма заказа")} value={main ? grouped(main.amount) : "—"} unit={main ? t(currencyWord(main.currency)) : undefined}
          note={restText ? `${restText} · ${t("по закупочным ценам")}` : t("по закупочным ценам")} />
        <KpiCard icon={CircleAlert} tone={noPrice > 0 ? "warn" : "muted"} label={t("Без цены")} value={plan ? grouped(noPrice) : "—"}
          unit={plan ? positionsWord(t, noPrice) : undefined} alarm={noPrice > 0 ? "warn" : undefined} valueTone={noPrice > 0 ? "warn" : undefined}
          note={noPrice > 0 ? t("сумма неполная — задайте цену в карточке товара") : plan && rows > 0 ? t("у всех позиций есть цена") : "—"} />
      </div>
      <div className={`${card} p-4 lg:hidden`}>
        <p className="text-[13px] text-ink-2">{t("Сумма заказа")}</p>
        <p className="mt-1.5 flex min-w-0 items-baseline gap-1.5">
          <span className="text-[28px] font-semibold leading-none tracking-[-0.4px] tabular-nums text-ink">{main ? shortAmount(main.amount, { bn: t("млрд"), mn: t("млн") }) : "—"}</span>
          {main && <span className="text-sm text-ink-3">{t(currencyWord(main.currency))}</span>}
        </p>
        <p className="mt-2 text-[13px] text-ink-2">{restShort ? `${restShort} · ${t("по закупочным ценам")}` : t("по закупочным ценам")}</p>
        <dl className="mt-3.5 grid grid-cols-3 gap-2 border-t border-[var(--gd-divider)] pt-3">
          <div>
            <dt className="text-xs text-ink-3">{t("Позиций")}</dt>
            <dd className="mt-0.5 text-[17px] font-semibold tabular-nums text-ink">{plan ? grouped(rows) : "—"}</dd>
          </div>
          <div>
            <dt className="text-xs text-ink-3">{t("Поставщиков")}</dt>
            <dd className="mt-0.5 text-[17px] font-semibold tabular-nums text-ink">{plan ? grouped(suppliers) : "—"}</dd>
          </div>
          <div>
            <dt className="text-xs text-ink-3">{t("Без цены")}</dt>
            <dd className={`mt-0.5 text-[17px] font-semibold tabular-nums ${noPrice > 0 ? "text-[var(--gd-warn-ink)]" : "text-ink"}`}>{plan ? grouped(noPrice) : "—"}</dd>
          </div>
        </dl>
      </div>
    </>
  );
}

// ---------- Поставщики (десктоп) ----------

/** «валюта · срок поставки N дн. · N позиций»; срок разный у позиций — «30–60 дн.». */
function metaText(t: T, g: GoodsPlanGroup) {
  const m = planGroupMeta(g);
  const lead = m.leadMin === m.leadMax ? t("срок поставки {n} дн.", { n: m.leadMin }) : t("срок поставки {from}–{to} дн.", { from: m.leadMin, to: m.leadMax });
  return [m.currencies.map((c) => t(currencyWord(c))).join(", "), lead, `${g.rows.length} ${positionsWord(t, g.rows.length)}`].filter(Boolean).join(" · ");
}

/** Иконка поставщика: грузовик на мягком акценте; «Поставщик не указан» — жёлтая пометка. */
function SupplierIcon({ none, size = "size-10" }: { none: boolean; size?: string }) {
  return (
    <span className={`grid ${size} shrink-0 place-items-center rounded-[10px] ${none ? "bg-[var(--gd-warn-soft)] text-[var(--gd-warn)]" : "bg-accent-soft text-[var(--gd-link)]"}`}>
      {none ? <CircleAlert className="size-5" aria-hidden /> : <Truck className="size-5" aria-hidden />}
    </span>
  );
}

/** «К заказу»: количество с единицей на мягком акценте, 13.5/700. */
function NeedPill({ row }: { row: GoodsPlanRow }) {
  return (
    <span className="inline-flex h-7 items-center whitespace-nowrap rounded-lg bg-accent-soft px-2.5 text-[13.5px] font-bold tabular-nums text-[var(--gd-link)]">
      {qty(row.need)}
      {row.unit ? ` ${row.unit}` : ""}
    </span>
  );
}

/** Нет цены: жёлтая плашка — ведёт в карточку товара к полю закупочной цены. */
function NoPriceLink({ row, short = false }: { row: GoodsPlanRow; short?: boolean }) {
  const t = useT();
  return (
    <Link href={goodsItemPriceHref(row.itemId)}
      className={`inline-flex h-7 items-center gap-1.5 whitespace-nowrap rounded-lg bg-[var(--gd-warn-soft)] px-2.5 text-[13px] font-semibold text-[var(--gd-warn-ink)] hover:underline ${focusRing}`}>
      <CircleAlert className="size-3.5 text-[var(--gd-warn)]" aria-hidden />
      {short ? t("Нет цены") : t("Нет цены — задать")}
    </Link>
  );
}

const th = "h-10 whitespace-nowrap border-b border-line px-3 text-xs font-medium text-ink-3";
const td = "px-3 py-2.5 align-middle";

function SupplierCard({ group: g, onCsv }: { group: GoodsPlanGroup; onCsv: () => void }) {
  const t = useT();
  const id = useId();
  const none = g.supplier === NO_SUPPLIER;
  const meta = planGroupMeta(g);
  const showCurrency = meta.currencies.length > 1;
  return (
    <section aria-labelledby={id} className={`${card} overflow-hidden ${none ? "border-[var(--gd-warn-line)]" : ""}`}>
      <header className="flex items-center gap-4 border-b border-[var(--gd-divider)] px-5 py-4">
        <SupplierIcon none={none} />
        <div className="min-w-0 flex-1">
          <h2 id={id} className="truncate text-[15px] font-semibold text-ink">
            {t(g.supplier)}
          </h2>
          <p className="mt-0.5 truncate text-[12.5px] text-ink-3">
            {metaText(t, g)}
            {none && <span className="text-[var(--gd-warn-ink)]"> · {t("задайте поставщика в карточке товара")}</span>}
          </p>
        </div>
        <div className="shrink-0 text-right">
          <p className="text-xs text-ink-3">{t("Сумма заказа")}</p>
          <p className="mt-0.5 text-[17px] font-semibold tabular-nums text-ink">{groupSum(t, g) || "—"}</p>
        </div>
        <button type="button" onClick={onCsv} className={secondaryButton} aria-label={t("Заказ CSV: {name}", { name: t(g.supplier) })}>
          <FileDown className="size-4" aria-hidden />
          {t("Заказ CSV")}
        </button>
      </header>
      <div className="overflow-x-auto">
        <table className="w-full min-w-[880px] border-collapse text-left text-[13.5px]">
          <thead className="bg-[var(--gd-head)]">
            <tr>
              <th className={`${th} pl-5`}>{t("Товар")}</th>
              <th className={`${th} w-[130px] text-right`}>{t("Остаток")}</th>
              <th className={`${th} w-[120px] text-right`}>{t("Расход / мес")}</th>
              <th className={`${th} w-[110px] text-right`}>{t("Хватит на")}</th>
              <th className={`${th} w-[170px] text-right`}>{t("К заказу")}</th>
              <th className={`${th} w-[110px] text-right`}>{t("Цена")}</th>
              <th className={`${th} w-[130px] pr-5 text-right`}>{t("Сумма")}</th>
            </tr>
          </thead>
          <tbody>
            {g.rows.map((r) => {
              const days = coverDays(r.qty, r.perMonth);
              const late = days !== null && days < r.leadTimeDays;
              return (
                <tr key={r.itemId} className="h-14 border-b border-[var(--gd-divider)] last:border-0">
                  <td className={`${td} pl-5`}>
                    <Link href={goodsItemHref(r.itemId)} className={`rounded font-medium text-ink hover:text-[var(--gd-link)] ${focusRing}`}>
                      {r.name}
                    </Link>
                    <div className="mt-0.5 truncate text-[11.5px] text-ink-3">{r.code || r.article || "—"}</div>
                  </td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums text-ink-2`}>
                    {qty(r.qty)}
                    {r.unit ? ` ${r.unit}` : ""}
                  </td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums text-ink-2`}>{qty(r.perMonth)}</td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums ${days === null ? "text-ink-3" : late ? "font-semibold text-[var(--gd-bad)]" : "text-ink-2"}`}
                    title={t("Срок поставки {n} дн.", { n: r.leadTimeDays })}>
                    {coverText(t, days)}
                  </td>
                  <td className={`${td} text-right`}>
                    <NeedPill row={r} />
                  </td>
                  {r.amount === null || r.price === null ? (
                    <td colSpan={2} className={`${td} pr-5 text-right`}>
                      <NoPriceLink row={r} />
                    </td>
                  ) : (
                    <>
                      <td className={`${td} whitespace-nowrap text-right tabular-nums text-ink-2`}>
                        {unitPrice(r.price)}
                        {showCurrency && r.currency ? ` ${t(currencyWord(r.currency))}` : ""}
                      </td>
                      <td className={`${td} whitespace-nowrap pr-5 text-right font-semibold tabular-nums text-ink`}>
                        {grouped(r.amount)}
                        {showCurrency && r.currency ? ` ${t(currencyWord(r.currency))}` : ""}
                      </td>
                    </>
                  )}
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </section>
  );
}

// ---------- Поставщики (телефон) ----------

/** Аккордеоны поставщиков: по умолчанию раскрыт первый; новые данные с сервера — снова первый. */
function SupplierAccordions({ plan, onCsv }: { plan: GoodsPlan; onCsv: (g: GoodsPlanGroup) => void }) {
  const first = plan.groups[0]?.supplier;
  const [source, setSource] = useState(plan);
  const [open, setOpen] = useState<string[]>(first ? [first] : []);
  if (source !== plan) {
    setSource(plan);
    setOpen(first ? [first] : []);
  }
  const toggle = (s: string) => setOpen((o) => (o.includes(s) ? o.filter((x) => x !== s) : [...o, s]));
  return (
    <div className="flex min-w-0 flex-col gap-2.5 lg:hidden">
      {plan.groups.map((g) => (
        <SupplierAccordion key={g.supplier} group={g} open={open.includes(g.supplier)} onToggle={() => toggle(g.supplier)} onCsv={() => onCsv(g)} />
      ))}
    </div>
  );
}

function SupplierAccordion({ group: g, open, onToggle, onCsv }: { group: GoodsPlanGroup; open: boolean; onToggle: () => void; onCsv: () => void }) {
  const t = useT();
  const id = useId();
  const none = g.supplier === NO_SUPPLIER;
  const meta = planGroupMeta(g);
  const lead = meta.leadMin === meta.leadMax ? t("{n} дн.", { n: meta.leadMin }) : t("{from}–{to} дн.", { from: meta.leadMin, to: meta.leadMax });
  const summary = [t("{n} поз.", { n: g.rows.length }), lead, groupSum(t, g, true)].filter(Boolean).join(" · ");
  return (
    <section className={`overflow-hidden rounded-[14px] border bg-surface ${none ? "border-[var(--gd-warn-line)]" : "border-line"}`}>
      <h2>
        <button type="button" aria-expanded={open} aria-controls={id} onClick={onToggle} className={`flex w-full items-center gap-3 p-3.5 text-left ${focusRing} focus-visible:ring-inset focus-visible:ring-offset-0`}>
          <SupplierIcon none={none} />
          <span className="min-w-0 flex-1">
            <span className="block truncate text-[15px] font-semibold text-ink">{t(g.supplier)}</span>
            <span className="mt-0.5 block text-[13px] text-ink-3">{summary}</span>
          </span>
          {meta.noPrice > 0 && (
            <span className="grid size-7 shrink-0 place-items-center rounded-full bg-[var(--gd-warn-soft)] text-[var(--gd-warn)]" title={t("Есть позиции без цены")}>
              <CircleAlert className="size-4" aria-hidden />
              <span className="sr-only">{t("Есть позиции без цены")}</span>
            </span>
          )}
          <ChevronDown className={`size-5 shrink-0 text-ink-3 transition-transform ${open ? "rotate-180" : ""}`} aria-hidden />
        </button>
      </h2>
      <div id={id} hidden={!open}>
        <ul>
          {g.rows.map((r) => {
            const days = coverDays(r.qty, r.perMonth);
            const late = days !== null && days < r.leadTimeDays;
            return (
              <li key={r.itemId} className="flex items-start gap-3 border-t border-[var(--gd-divider)] px-3.5 py-3">
                <div className="min-w-0 flex-1">
                  <Link href={goodsItemHref(r.itemId)} className={`rounded text-[14.5px] font-medium leading-snug text-ink ${focusRing}`}>
                    {r.name}
                  </Link>
                  <p className={`mt-0.5 text-[13px] tabular-nums ${late ? "text-[var(--gd-bad)]" : "text-ink-3"}`}>
                    {t("остаток {qty}", { qty: `${qty(r.qty)}${r.unit ? ` ${r.unit}` : ""}` })} · {days === null ? t("нет расхода") : t("хватит {days}", { days: coverText(t, days) })}
                  </p>
                </div>
                <div className="flex shrink-0 flex-col items-end gap-1">
                  <NeedPill row={r} />
                  {r.amount === null || r.price === null || !r.currency ? (
                    <NoPriceLink row={r} short />
                  ) : (
                    <span className="text-[13px] tabular-nums text-ink-2">{moneyText(t, { amount: r.amount, currency: r.currency }, true)}</span>
                  )}
                </div>
              </li>
            );
          })}
        </ul>
        <div className="border-t border-[var(--gd-divider)] px-3.5 py-2.5">
          <button type="button" onClick={onCsv} className={`${secondaryButton} h-10 w-full rounded-xl`}>
            <FileDown className="size-4" aria-hidden />
            {t("Заказ CSV")}
          </button>
        </div>
      </div>
    </section>
  );
}

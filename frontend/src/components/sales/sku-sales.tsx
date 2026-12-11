"use client";

import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useCallback, useEffect, useId, useRef, useState } from "react";
import { Search } from "lucide-react";
import { useT } from "@/i18n/client";
import type { T } from "@/i18n/core";
import { Note, Section } from "./bits";
import { DataTable, NameCell, type Column } from "./DataTable";
import { TopChip } from "./outstock";
import { kg, money, monthLabel, monthShort, num, pct, plural, productsLabel, regionsLabel } from "@/lib/sales/format";
import { monthIndex, ym } from "@/lib/sales/months";
import type { SalesMonth, SkuSalesRegionRow, SkuSalesRow, SkuSalesView } from "@/lib/sales/types";

// «Продажи по SKU»: все числа — с сервера (SkuSalesReport), здесь только вывод. Фильтры и период — параметры адреса.

/** Самый длинный отрезок — 24 месяца (так же проверяет сервер). */
const MAX_MONTHS = 24;

const QUARTERS = ["I", "II", "III", "IV"];

/** Продажи без региона: имя строки «Без региона» — подпись сервера, переводится; названия регионов — данные. */
const NO_REGION = "00000000-0000-0000-0000-000000000000";
const regionName = (r: { id: string; name: string }, t: T) => (r.id === NO_REGION ? t(r.name) : r.name);
/** Регион фильтра (null — вся страна). */
const filterRegion = (data: SkuSalesView, t: T) => (data.regionName && data.regionId === NO_REGION ? t(data.regionName) : data.regionName);

const monthOption = (value: string, t: T) => {
  const [y, m] = value.split("-").map(Number);
  return `${monthShort(m, t)} ${y}`;
};

/**
 * Период: быстрые варианты (год, кварталы и месяцы текущего года) и «с … по …» месяцами. Невозможные отрезки в списках выключены
 * (конец раньше начала, длиннее 24 месяцев); перепутанные границы меняются местами. Меняет только параметры адреса from и to.
 */
export function SkuSalesPeriod({ months, from, to }: { months: SalesMonth[]; from: string; to: string }) {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();

  const sorted = [...months].sort((a, b) => a.year * 12 + a.month - (b.year * 12 + b.month));
  const latest = sorted[sorted.length - 1] ?? { year: Number(to.slice(0, 4)), month: Number(to.slice(5, 7)) };
  const year = latest.year;
  const ofYear = sorted.filter((m) => m.year === year);

  const go = (f: string, last: string) => {
    const [a, b] = (monthIndex(f) ?? 0) > (monthIndex(last) ?? 0) ? [last, f] : [f, last];
    const next = new URLSearchParams(params);
    next.set("from", a);
    next.set("to", b);
    router.push(`${pathname}?${next}`);
  };

  // Быстрые варианты без повторов: квартал из одного месяца — это месяц, год из одного квартала — это квартал.
  const monthPresets = [...ofYear].reverse().map((m) => ({ value: `${ym(m.year, m.month)}|${ym(m.year, m.month)}`, label: monthLabel(m.year, m.month, t) }));
  const quarterPresets = [0, 1, 2, 3]
    .map((q) => ofYear.filter((m) => Math.floor((m.month - 1) / 3) === q))
    .filter((list) => list.length > 1)
    .map((list) => {
      const q = Math.floor((list[0].month - 1) / 3);
      const partial = list[list.length - 1].month < q * 3 + 3;
      return {
        value: `${ym(year, q * 3 + 1)}|${ym(year, list[list.length - 1].month)}`,
        label: `${t("{q} квартал {year}", { q: QUARTERS[q], year })}${
          partial ? ` ${t("(по {month})", { month: monthShort(list[list.length - 1].month, t).toLowerCase() })}` : ""
        }`,
      };
    });
  const yearValue = ofYear.length ? `${ym(year, 1)}|${ym(year, ofYear[ofYear.length - 1].month)}` : null;
  const yearPreset =
    yearValue && ofYear.length > 1 && !quarterPresets.some((p) => p.value === yearValue)
      ? [
          {
            value: yearValue,
            label: t("Год {year} ({first}–{last})", {
              year,
              first: monthShort(1, t).toLowerCase(),
              last: monthShort(ofYear[ofYear.length - 1].month, t).toLowerCase(),
            }),
          },
        ]
      : [];
  const current = `${from}|${to}`;
  const known = [...yearPreset, ...quarterPresets, ...monthPresets].some((p) => p.value === current);

  // «С … по …»: все месяцы с данными (и текущие границы, даже если данных за них нет).
  const options = [...new Set([...sorted.map((m) => ym(m.year, m.month)), from, to])].sort((a, b) => (monthIndex(a) ?? 0) - (monthIndex(b) ?? 0));
  const fi = monthIndex(from) ?? 0;
  const ti = monthIndex(to) ?? 0;

  const select = "h-9 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink max-lg:h-11 max-lg:min-w-0 max-lg:flex-1";
  return (
    <div className="flex flex-wrap items-center gap-2 max-lg:w-full">
      <select aria-label={t("Период")} value={known ? current : ""} onChange={(e) => e.target.value && go(...(e.target.value.split("|") as [string, string]))} className={select}>
        {!known && <option value="">{t("Свой период")}</option>}
        {yearPreset.map((p) => (
          <option key={p.value} value={p.value}>
            {p.label}
          </option>
        ))}
        {quarterPresets.length > 0 && (
          <optgroup label={t("Кварталы")}>
            {quarterPresets.map((p) => (
              <option key={p.value} value={p.value}>
                {p.label}
              </option>
            ))}
          </optgroup>
        )}
        <optgroup label={t("Месяцы")}>
          {monthPresets.map((p) => (
            <option key={p.value} value={p.value}>
              {p.label}
            </option>
          ))}
        </optgroup>
      </select>
      <span className="text-[11px] uppercase tracking-wide text-ink-3">{t("с")}</span>
      <select aria-label={t("С месяца")} value={from} onChange={(e) => go(e.target.value, to)} className={select}>
        {options.map((o) => {
          const i = monthIndex(o) ?? 0;
          return (
            <option key={o} value={o} disabled={i > ti || ti - i + 1 > MAX_MONTHS}>
              {monthOption(o, t)}
            </option>
          );
        })}
      </select>
      <span className="text-[11px] uppercase tracking-wide text-ink-3">{t("по")}</span>
      <select aria-label={t("По какой месяц")} value={to} onChange={(e) => go(from, e.target.value)} className={select}>
        {options.map((o) => {
          const i = monthIndex(o) ?? 0;
          return (
            <option key={o} value={o} disabled={i < fi || i - fi + 1 > MAX_MONTHS}>
              {monthOption(o, t)}
            </option>
          );
        })}
      </select>
    </div>
  );
}

const abcClass = { A: "font-bold text-ok", B: "font-bold text-warn", C: "font-semibold text-ink-3" } as const;

/** Название товара с меткой ТОП и номером в рейтинге. */
function ProductCell({ name, top, sub, rank }: { name: string; top: boolean; sub?: string | null; rank?: number }) {
  return (
    <span className="flex max-w-[360px] items-start gap-1.5 whitespace-normal max-lg:max-w-[52vw]">
      {rank != null && <span className="mt-px w-7 shrink-0 text-right tabular-nums text-ink-3">{rank}</span>}
      {top && (
        <span className="mt-0.5">
          <TopChip />
        </span>
      )}
      <NameCell name={name} sub={sub} />
    </span>
  );
}

/** Изменение кг в день: рост — зелёный, падение — красный; «новый» — в первом квартале продаж не было. */
function Dynamics({ value, isNew }: { value: number | null; isNew: boolean }) {
  const t = useT();
  if (isNew) return <span className="text-ok">{t("новый")}</span>;
  if (value == null) return <span className="text-ink-3">—</span>;
  return <span className={value >= 0 ? "text-ok" : "text-bad"}>{`${value >= 0 ? "+" : "−"}${pct(Math.abs(value), 0)}`}</span>;
}

type FooterCell = { value: React.ReactNode; right?: boolean };

/** Итоговые строки таблицы (значения — с сервера). */
function Footer({ rows }: { rows: FooterCell[][] }) {
  return (
    <tfoot>
      {rows.map((cells, r) => (
        <tr key={r} className="bg-muted font-semibold text-ink">
          {cells.map((c, i) => (
            <td key={i} className={`px-3 py-2.5 first:pl-4 last:pr-4 sm:first:pl-5 sm:last:pr-5 ${c.right ? "text-right tabular-nums" : ""}`}>
              {c.value}
            </td>
          ))}
        </tr>
      ))}
    </tfoot>
  );
}

/** «SKU итого»: рейтинг по весу, доли, ABC, АКБ, регионы и динамика первого и последнего квартала отрезка. Сортировка — по клику, «—» в конце. */
export function SkuSalesTable({ data }: { data: SkuSalesView }) {
  const t = useT();
  const q = data.quarters;
  const national = data.regionId == null;
  const prev = data.previous ?? null;
  const columns: Column<SkuSalesRow>[] = [
    {
      key: "name",
      label: t("№ · Продукт"),
      value: (r) => r.rank,
      exportValue: (r) => `${r.rank} · ${r.name}`,
      render: (r) => <ProductCell name={r.name} top={r.isTop} sub={r.code ? t("код {code}", { code: r.code }) : null} rank={r.rank} />,
    },
    { key: "cat", label: t("Категория"), value: (r) => r.category, render: (r) => <span className="text-ink-2">{r.category}</span> },
    { key: "kg", label: t("Кг"), align: "right", value: (r) => r.kg, render: (r) => kg(r.kg) },
    { key: "sum", label: t("Сумма"), align: "right", value: (r) => r.revenue, render: (r) => money(r.revenue, t) },
    { key: "price", label: t("Цена, сум/кг"), align: "right", value: (r) => r.pricePerKg, render: (r) => num(r.pricePerKg) },
    { key: "share", label: t("Доля кг"), align: "right", value: (r) => r.share, render: (r) => pct(r.share, 1) },
    { key: "cum", label: t("Накоп."), align: "right", value: (r) => r.cumulative, render: (r) => <span className="text-ink-3">{pct(r.cumulative)}</span> },
    { key: "abc", label: "ABC", align: "right", value: (r) => r.abc, render: (r) => <span className={abcClass[r.abc]}>{r.abc}</span> },
    { key: "akb", label: t("АКБ"), align: "right", value: (r) => r.akb, render: (r) => num(r.akb) },
    ...(prev
      ? ([
          {
            key: "prev",
            label: t("К прош. периоду"),
            align: "right",
            value: (r) => (r.prevNew ? Number.MAX_SAFE_INTEGER : (r.prevChange ?? Number.MIN_SAFE_INTEGER)),
            exportValue: (r) => (r.prevNew ? t("новый") : (r.prevChange ?? null)),
            render: (r) => <Dynamics value={r.prevChange ?? null} isNew={!!r.prevNew} />,
          },
        ] satisfies Column<SkuSalesRow>[])
      : []),
    ...(national ? ([{ key: "regs", label: t("Регионов"), align: "right", value: (r) => r.regions, render: (r) => num(r.regions) }] satisfies Column<SkuSalesRow>[]) : []),
    ...(q
      ? ([
          { key: "first", label: t("Кг/день · {quarter}", { quarter: t(q.first) }), align: "right", value: (r) => r.firstKgPerDay, render: (r) => <span className="text-ink-3">{kg(r.firstKgPerDay)}</span> },
          { key: "last", label: t("Кг/день · {quarter}", { quarter: t(q.last) }), align: "right", value: (r) => r.lastKgPerDay, render: (r) => kg(r.lastKgPerDay) },
          {
            key: "dyn",
            label: t("Динамика"),
            align: "right",
            value: (r) => (r.isNew ? Number.MAX_SAFE_INTEGER : r.dynamics),
            exportValue: (r) => (r.isNew ? t("новый") : r.dynamics),
            render: (r) => <Dynamics value={r.dynamics} isNew={r.isNew} />,
          },
        ] satisfies Column<SkuSalesRow>[])
      : []),
  ];
  const tot = data.totals;

  return (
    <DataTable
      title={t("SKU итого")}
      hint={t("ABC — первые 80% веса · АКБ — точки, купившие SKU · динамика — кг в день последнего квартала отрезка к первому")}
      columns={columns}
      rows={data.rows}
      rowKey={(r) => String(r.productId)}
      limit={60}
      empty={t("Продаж за период нет")}
      footer={
        data.rows.length > 0 && (
          <Footer
            rows={[
              [
                { value: t("Итого") },
                { value: "" },
                { value: kg(tot.kg), right: true },
                { value: money(tot.revenue, t), right: true },
                { value: num(tot.pricePerKg), right: true },
                { value: "" },
                { value: "" },
                { value: "" },
                { value: "" },
                ...(prev ? [{ value: <Dynamics value={prev.change} isNew={false} />, right: true }] : []),
                ...(national ? [{ value: num(tot.regions), right: true }] : []),
                ...(q ? [{ value: "" }, { value: "" }, { value: "" }] : []),
              ],
            ]}
          />
        )
      }
      note={`${t(
        "Кг и сумма — нетто: заказы по дате приёмки минус возвраты, без «Завода» и «К К Мерч». Ранг, доля, накопленная доля и ABC считаются внутри выборки (регион, ТОП, категории): A — SKU, дающие первые 80% её веса, B — до 95%, C — хвост. АКБ — точки, у которых строка SKU положительна хотя бы в одном месяце отрезка (точка, купившая у двух ТП, — одна).",
      )}${national ? t(" «Регионов» — где у SKU кг больше нуля.") : ""}${
        prev
          ? t(" «К прош. периоду» — кг в день к {from}–{to} ({days} дн.), тот же отрезок сразу перед выбранным; «новый» — тогда продаж не было.", {
              from: ymLabel(prev.from, t),
              to: ymLabel(prev.to, t),
              days: num(prev.days),
            })
          : ""
      }${
        q
          ? t(" Динамика — кг в день в {last} ({lastDays} дн.) к {first} ({firstDays} дн.); «новый» — в первом квартале продаж не было.", {
              last: t(q.last),
              lastDays: num(q.lastDays),
              first: t(q.first),
              firstDays: num(q.firstDays),
            })
          : ""
      }`}
    />
  );
}

type RegionUnit = "kg" | "sum" | "share";

const units: { key: RegionUnit; label: string }[] = [
  { key: "kg", label: "кг" },
  { key: "sum", label: "сум" },
  { key: "share", label: "доля" },
];

/** Переключатель единиц внутри блока — это вид, а не фильтр: в адрес не пишется. */
function UnitSwitch({ value, onChange }: { value: RegionUnit; onChange: (unit: RegionUnit) => void }) {
  const t = useT();
  return (
    <div className="flex overflow-hidden rounded-lg border border-line text-sm" role="group" aria-label={t("Единицы")}>
      {units.map((u) => (
        <button
          key={u.key}
          type="button"
          aria-pressed={value === u.key}
          onClick={() => onChange(u.key)}
          className={`px-3 py-1.5 max-lg:py-2.5 ${value === u.key ? "bg-accent text-white" : "bg-surface text-ink hover:bg-muted"}`}
        >
          {t(u.label)}
        </button>
      ))}
    </div>
  );
}

/** SKU × регионы (по всей стране, регион — колонка): кг, сумма или доля SKU в весе региона. */
export function SkuRegionMatrix({ data }: { data: SkuSalesView }) {
  const t = useT();
  const [unit, setUnit] = useState<RegionUnit>("kg");
  const m = data.regionMatrix;
  const cell = (r: SkuSalesRegionRow, i: number) => {
    const value = unit === "sum" ? r.regionRevenue[i] : unit === "share" ? r.regionShare[i] : r.regionKg[i];
    if (!value) return <span className="text-ink-3">·</span>;
    return unit === "sum" ? money(value, t) : unit === "share" ? pct(value, 1) : kg(value);
  };
  const th = "px-2 py-2 text-right text-[11px] font-semibold uppercase tracking-wide text-ink-3";

  return (
    <Section title={t("По регионам")} hint={t("регион — колонка; фильтры ТОП, категорий и ABC действуют")} actions={<UnitSwitch value={unit} onChange={setUnit} />}>
      {m.rows.length === 0 ? (
        <p className="py-6 text-center text-sm text-ink-3">{t("Продаж за период нет")}</p>
      ) : (
        <div className="-mx-4 max-h-[640px] overflow-auto px-4 sm:-mx-5 sm:px-5">
          <table className="w-full min-w-max border-collapse text-xs">
            <thead className="sticky top-0 z-20 bg-surface-solid">
              <tr className="border-b border-line">
                <th className="sticky left-0 z-10 bg-surface-solid px-2 py-2 text-left text-[11px] font-semibold uppercase tracking-wide text-ink-3">{t("Продукт")}</th>
                {data.regions.map((r) => (
                  <th key={r.id} className={`${th} ${r.id === data.regionId ? "text-accent-strong" : ""}`}>
                    {regionName(r, t)}
                  </th>
                ))}
                <th className={th}>{unit === "share" ? t("Страна") : t("Итого")}</th>
              </tr>
            </thead>
            <tbody>
              {m.rows.map((r) => (
                <tr key={r.productId} className="border-b border-line">
                  <td className="sticky left-0 z-10 max-w-[300px] bg-surface-solid px-2 py-1.5 text-ink" title={`${r.name} · ${r.category} · ${r.abc}`}>
                    <span className="flex items-center gap-1.5">
                      {r.isTop && <TopChip />}
                      <span className="truncate">{r.name}</span>
                    </span>
                  </td>
                  {data.regions.map((reg, i) => (
                    <td key={reg.id} className="px-2 py-1.5 text-right tabular-nums text-ink-2" title={`${regionName(reg, t)}: ${t("АКБ")} ${num(r.regionAkb[i])}`}>
                      {cell(r, i)}
                    </td>
                  ))}
                  <td className="px-2 py-1.5 text-right font-semibold tabular-nums text-ink">
                    {unit === "sum" ? money(r.revenue, t) : unit === "share" ? pct(r.countryShare, 1) : kg(r.kg)}
                  </td>
                </tr>
              ))}
            </tbody>
            {unit !== "share" && (
              <tfoot>
                <tr className="bg-muted font-semibold text-ink">
                  <td className="sticky left-0 z-10 bg-muted-solid px-2 py-2">{t("Итого")}</td>
                  {data.regions.map((reg, i) => (
                    <td key={reg.id} className="px-2 py-2 text-right tabular-nums">
                      {unit === "sum" ? money(m.totalRevenue[i], t) : kg(m.totalKg[i])}
                    </td>
                  ))}
                  <td className="px-2 py-2 text-right tabular-nums">{unit === "sum" ? money(m.revenue, t) : kg(m.kg)}</td>
                </tr>
              </tfoot>
            )}
          </table>
        </div>
      )}
      <Note>
        {t("Доля — вес SKU в весе региона (по строкам таблицы). Наведите на клетку — АКБ SKU в регионе. Регионы — по убыванию веса за период; ABC здесь — по всей стране.")}
      </Note>
    </Section>
  );
}

/** SKU × месяцы: кг по месяцам отрезка (с регионом — по региону), внизу — итог и кг в день. */
export function SkuMonthsTable({ data }: { data: SkuSalesView }) {
  const t = useT();
  const columns: Column<SkuSalesRow>[] = [
    { key: "name", label: t("Продукт"), value: (r) => r.name, render: (r) => <ProductCell name={r.name} top={r.isTop} sub={r.category} /> },
    ...data.months.map(
      (m, i): Column<SkuSalesRow> => ({
        key: `m${i}`,
        label: `${monthShort(m.month, t)}${m.partial ? "*" : ""}${data.months.some((x) => x.year !== m.year) ? ` ${String(m.year).slice(2)}` : ""}`,
        align: "right",
        value: (r) => r.months[i],
        render: (r) => (r.months[i] ? kg(r.months[i]) : <span className="text-ink-3">·</span>),
      }),
    ),
    { key: "kg", label: t("Итого"), align: "right", value: (r) => r.kg, render: (r) => <span className="font-semibold">{kg(r.kg)}</span> },
  ];
  const totals = data.monthTotals;

  return (
    <DataTable
      title={t("По месяцам")}
      hint={t("кг; {scope}; возвраты вычтены", { scope: data.regionName ? t("регион {name}", { name: filterRegion(data, t) ?? "" }) : t("вся страна") })}
      columns={columns}
      rows={data.rows}
      rowKey={(r) => String(r.productId)}
      limit={60}
      empty={t("Продаж за период нет")}
      footer={
        data.rows.length > 0 && (
          <Footer
            rows={[
              [{ value: t("Итого") }, ...totals.map((m) => ({ value: kg(m.kg), right: true })), { value: kg(data.totals.kg), right: true }],
              [{ value: t("Кг в день") }, ...totals.map((m) => ({ value: kg(m.kgPerDay), right: true })), { value: "" }],
            ]}
          />
        )
      }
      note={t("* — месяц не закрыт: данные по отчётный день; кг в день — по дням с данными.")}
    />
  );
}

/** Категории × регионы: вес категорий по регионам и доля категории в весе региона. */
export function SkuCategoryMatrix({ data }: { data: SkuSalesView }) {
  const t = useT();
  const c = data.categoryRegions;
  const th = "px-2 py-2 text-right text-[11px] font-semibold uppercase tracking-wide text-ink-3";
  const head = (last: string) => (
    <thead>
      <tr className="border-b border-line">
        <th className="sticky left-0 z-10 bg-surface-solid px-2 py-2 text-left text-[11px] font-semibold uppercase tracking-wide text-ink-3">{t("Категория")}</th>
        {data.regions.map((r) => (
          <th key={r.id} className={th}>
            {regionName(r, t)}
          </th>
        ))}
        <th className={th}>{t(last)}</th>
        {last === "Итого" && <th className={th}>{t("Доля кг")}</th>}
      </tr>
    </thead>
  );
  const name = (n: string) => <td className="sticky left-0 z-10 bg-surface-solid px-2 py-1.5 text-ink">{n}</td>;

  return (
    <Section title={t("Категории × регионы")} hint={t("вес категорий по регионам и доля категории в весе региона")}>
      {c.rows.length === 0 ? (
        <p className="py-6 text-center text-sm text-ink-3">{t("Продаж за период нет")}</p>
      ) : (
        <div className="space-y-6">
          <div className="-mx-4 overflow-x-auto px-4 sm:-mx-5 sm:px-5">
            <table className="w-full min-w-max border-collapse text-xs">
              {head("Итого")}
              <tbody>
                {c.rows.map((r) => (
                  <tr key={r.name} className="border-b border-line">
                    {name(r.name)}
                    {r.kg.map((v, i) => (
                      <td key={i} className="px-2 py-1.5 text-right tabular-nums text-ink-2">
                        {v ? kg(v) : <span className="text-ink-3">·</span>}
                      </td>
                    ))}
                    <td className="px-2 py-1.5 text-right font-semibold tabular-nums text-ink">{kg(r.totalKg)}</td>
                    <td className="px-2 py-1.5 text-right tabular-nums text-ink-2">{pct(r.totalShare, 1)}</td>
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr className="bg-muted font-semibold text-ink">
                  <td className="sticky left-0 z-10 bg-muted-solid px-2 py-2">{t("Итого")}</td>
                  {c.totalKg.map((v, i) => (
                    <td key={i} className="px-2 py-2 text-right tabular-nums">
                      {kg(v)}
                    </td>
                  ))}
                  <td className="px-2 py-2 text-right tabular-nums">{kg(c.kg)}</td>
                  <td />
                </tr>
              </tfoot>
            </table>
          </div>
          <div>
            <h3 className="mb-2 text-sm font-semibold text-ink">{t("Доля категории в весе региона")}</h3>
            <div className="-mx-4 overflow-x-auto px-4 sm:-mx-5 sm:px-5">
              <table className="w-full min-w-max border-collapse text-xs">
                {head("Страна")}
                <tbody>
                  {c.rows.map((r) => (
                    <tr key={r.name} className="border-b border-line">
                      {name(r.name)}
                      {r.share.map((v, i) => (
                        <td key={i} className="px-2 py-1.5 text-right tabular-nums text-ink-2">
                          {v ? pct(v, 1) : <span className="text-ink-3">·</span>}
                        </td>
                      ))}
                      <td className="px-2 py-1.5 text-right font-semibold tabular-nums text-ink">{pct(r.totalShare, 1)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}
    </Section>
  );
}

/** Топ-10 SKU каждого региона по весу; доля — от веса региона. */
export function SkuTopRegions({ data }: { data: SkuSalesView }) {
  const t = useT();
  return (
    <Section title={t("Топ-10 регионов")} hint={t("топ-10 SKU каждого региона по весу; доля — от веса региона")}>
      {data.topRegions.length === 0 ? (
        <p className="py-6 text-center text-sm text-ink-3">{t("Продаж за период нет")}</p>
      ) : (
        <div className="grid gap-4 md:grid-cols-2 min-[87.5rem]:grid-cols-3">
          {data.topRegions.map((r) => (
            <div key={r.id} className="rounded-xl border border-line bg-surface p-4 shadow-sm">
              <div className="font-semibold text-ink">{regionName(r, t)}</div>
              <div className="text-xs text-ink-3">{t("{kg} кг", { kg: kg(r.kg) })}</div>
              <table className="mt-2 w-full text-xs">
                <tbody>
                  {r.items.map((it, i) => (
                    <tr key={it.productId} className="border-b border-line last:border-0">
                      <td className="w-6 py-1 pr-1 text-right tabular-nums text-ink-3">{i + 1}</td>
                      <td className="max-w-[220px] py-1 pr-2" title={it.name}>
                        <span className="flex items-center gap-1.5">
                          {it.isTop && <TopChip />}
                          <span className="truncate text-ink">{it.name}</span>
                        </span>
                      </td>
                      <td className="py-1 pr-2 text-right tabular-nums text-ink">{kg(it.kg)}</td>
                      <td className="py-1 text-right tabular-nums text-ink-2">{pct(it.share, 1)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ))}
        </div>
      )}
    </Section>
  );
}

/** «Выводы»: концентрация веса — числа с сервера, здесь только текст. */
export function SkuFacts({ data, period }: { data: SkuSalesView; period: string }) {
  const t = useT();
  const f = data.facts;
  const scope = [
    filterRegion(data, t) ?? t("вся страна"),
    data.top === "only" ? t("только ТОП") : data.top === "not" ? t("кроме ТОПа") : null,
    data.selectedCategories.join(", ") || null,
  ]
    .filter(Boolean)
    .join(" · ");
  return (
    <Section title={t("Выводы")} hint={t("{period} · {scope}; без фильтра ABC", { period: t(period), scope })}>
      {f.skus === 0 ? (
        <p className="py-6 text-center text-sm text-ink-3">{t("Продаж за период нет")}</p>
      ) : (
        <div className="space-y-3 text-sm leading-relaxed text-ink-2">
          <p>
            <b className="text-ink">{t("Итого:")}</b>{" "}
            {t("{kg} кг, {sum} сум, {skus} SKU с продажами", { kg: kg(f.kg), sum: money(f.revenue, t), skus: num(f.skus) })}
            {data.regionId == null ? `, ${regionsLabel(f.regions, t)}` : ""}.
          </p>
          <div>
            <div className="font-semibold text-ink">{t("Концентрация")}</div>
            <p>
              {t(
                "Один SKU — {share} всего веса: {name} ({kg} кг, {sum} сум, {money} денег). Топ-5 SKU — {top5} веса, топ-10 — {top10}, топ-25 — {top25}.",
                {
                  share: pct(f.topKgShare, 1),
                  name: f.topName ?? "",
                  kg: kg(f.topKg),
                  sum: money(f.topRevenue, t),
                  money: pct(f.topRevenueShare, 1),
                  top5: pct(f.top5Share),
                  top10: pct(f.top10Share),
                  top25: pct(f.top25Share),
                },
              )}
            </p>
            <p>
              {t(
                "Группа A — {a} SKU (первые 80% веса), B — {b} (до 95%). Хвост группы C — {c} SKU, вместе {share} веса: кандидаты на чистку матрицы.",
                { a: num(f.skusA), b: num(f.skusB), c: num(f.skusC), share: pct(f.groupCShare, 1) },
              )}
            </p>
          </div>
          {data.outsideReport > 0 && (
            <p className="text-xs text-ink-3">
              {t(
                plural(data.outsideReport, [
                  "Ещё {items} других типов Linko (бонус, подарки) продавался за период, но в категории отчёта не входит — здесь его нет.",
                  "Ещё {items} других типов Linko (бонус, подарки) продавались за период, но в категории отчёта не входят — здесь их нет.",
                  "Ещё {items} других типов Linko (бонус, подарки) продавались за период, но в категории отчёта не входят — здесь их нет.",
                ]),
                { items: productsLabel(data.outsideReport, t) },
              )}
            </p>
          )}
        </div>
      )}
    </Section>
  );
}

/** «2026-04» → «апр 2026». */
function ymLabel(value: string, t: T): string {
  const [y, m] = value.split("-").map(Number);
  return `${monthShort(m, t)} ${y}`;
}

/**
 * Выбор SKU (как «Все SKU» у эталона): поиск по названию и коду, галочки; выбранные — сверху. Выбор — фильтр страницы (sku в адресе):
 * таблицы, плитки и график считаются по выбранным, ранг и ABC остаются по всей выборке.
 */
export function SkuPicker({ options, selected }: { options: NonNullable<SkuSalesView["skuOptions"]>; selected: number[] }) {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState("");
  const box = useRef<HTMLDivElement>(null);
  const input = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (!open) return;
    input.current?.focus();
    const close = (e: MouseEvent) => {
      if (box.current && !box.current.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener("mousedown", close);
    return () => document.removeEventListener("mousedown", close);
  }, [open]);

  const apply = (next: number[]) => {
    const q = new URLSearchParams(params.toString());
    if (next.length > 0) q.set("sku", next.join(","));
    else q.delete("sku");
    router.replace(`${pathname}${q.size ? `?${q}` : ""}`, { scroll: false });
  };
  const toggle = (id: number) => apply(selected.includes(id) ? selected.filter((x) => x !== id) : [...selected, id]);

  const picked = selected.map((id) => options.find((o) => o.productId === id)).filter((o): o is NonNullable<typeof o> => !!o);
  const needle = query.trim().toLowerCase();
  const match = (o: (typeof options)[number]) => !needle || o.name.toLowerCase().includes(needle) || (o.code ?? "").toLowerCase().includes(needle);
  const rest = options.filter((o) => !selected.includes(o.productId) && match(o));
  const label =
    picked.length === 0 ? t("Все SKU") : picked.length === 1 ? picked[0].name : t("{n} SKU выбрано", { n: num(picked.length) });

  const item = (o: (typeof options)[number]) => (
    <label key={o.productId} className="flex cursor-pointer items-center gap-2 rounded-md px-2 py-1.5 text-sm hover:bg-muted">
      <input type="checkbox" className="accent-[var(--color-accent)]" checked={selected.includes(o.productId)} onChange={() => toggle(o.productId)} />
      <span className="min-w-0 flex-1 truncate text-ink">
        {o.isTop && <TopChip />} {o.name}
      </span>
      <span className="shrink-0 tabular-nums text-xs text-ink-3">{kg(o.kg)}</span>
    </label>
  );

  return (
    <div ref={box} className="relative">
      <button
        type="button"
        aria-expanded={open}
        onClick={() => setOpen((v) => !v)}
        className={`flex h-9 max-w-[16rem] items-center gap-2 rounded-lg border bg-surface px-3 text-sm text-ink hover:bg-muted ${picked.length ? "border-accent" : "border-line"}`}
      >
        <span className="truncate">{label}</span>
        <span aria-hidden className="text-ink-3">▾</span>
      </button>
      {open && (
        <div className="absolute left-0 top-full z-30 mt-1 w-[min(24rem,calc(100vw-2rem))] rounded-xl border border-line bg-surface-solid p-2 shadow-lg">
          <div className="relative mb-2">
            <Search className="pointer-events-none absolute left-2.5 top-1/2 size-3.5 -translate-y-1/2 text-ink-3" />
            <input
              ref={input}
              type="search"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              onKeyDown={(e) => e.key === "Escape" && setOpen(false)}
              placeholder={t("Найти SKU по названию или коду")}
              className="h-9 w-full rounded-lg border border-line bg-surface pl-8 pr-2 text-sm text-ink outline-none focus:border-accent"
            />
          </div>
          <div className="max-h-80 overflow-y-auto">
            <label className="flex cursor-pointer items-center gap-2 rounded-md px-2 py-1.5 text-sm hover:bg-muted">
              <input type="checkbox" className="accent-[var(--color-accent)]" checked={selected.length === 0} onChange={() => apply([])} />
              <span className="font-medium text-ink">{t("Все SKU")}</span>
            </label>
            {picked.length > 0 && <div className="my-1 border-t border-line" />}
            {picked.map(item)}
            {rest.length > 0 && <div className="my-1 border-t border-line" />}
            {rest.map(item)}
            {rest.length === 0 && needle && <p className="px-2 py-2 text-xs text-ink-3">{t("Ничего не найдено")}</p>}
          </div>
        </div>
      )}
    </div>
  );
}

/** Шкала «15 000 с шагом 2 500»: шаг 1 / 2 / 2,5 / 5 × 10ⁿ, около пяти делений. */
function niceScale(max: number): { top: number; step: number } {
  if (max <= 0) return { top: 10, step: 2 };
  const rough = max / 5;
  const pow = 10 ** Math.floor(Math.log10(rough));
  const step = [1, 2, 2.5, 5, 10].map((m) => m * pow).find((x) => x >= rough) ?? 10 * pow;
  return { top: Math.ceil(max / step) * step, step };
}

const DASH_HEIGHT = 260;

/** Подпись оси сумм коротко: «15 млрд», «2,5 млрд», «500 млн». */
function axisMoney(v: number, t: T): string {
  if (v === 0) return "0";
  return v >= 1e9 ? t("{n} млрд", { n: num(Math.round(v / 1e8) / 10) }) : t("{n} млн", { n: num(Math.round(v / 1e6)) });
}

/**
 * «Динамика по месяцам» (как у эталона): столбцы месяцев отрезка — кг или сумма по строкам таблицы (регион, категории, ТОП, ABC, выбранные
 * SKU); идущий месяц — бледнее, с пунктиром. Наведение — месяц: значение, в день, цена за кг и изменение к прошлому месяцу в день (у первого
 * месяца — к месяцу перед отрезком, если он есть). Ниже — SKU по месяцам: клик по строке выбирает SKU для графика (выбор внутри блока,
 * таблицы страницы не меняются).
 */
export function SkuMonthDash({ data }: { data: SkuSalesView }) {
  const t = useT();
  const [unit, setUnit] = useState<"kg" | "sum">("kg");
  const [chosen, setChosen] = useState<number[]>([]);
  const [hover, setHover] = useState<number | null>(null);
  const [query, setQuery] = useState("");
  const [width, setWidth] = useState(0);
  const gradient = useId();
  const box = useCallback((el: HTMLDivElement | null) => {
    if (!el) return;
    const observer = new ResizeObserver(([entry]) => setWidth(entry.contentRect.width));
    observer.observe(el);
    return () => observer.disconnect();
  }, []);

  const picked = chosen.filter((id) => data.rows.some((r) => r.productId === id));
  const rows = picked.length ? data.rows.filter((r) => picked.includes(r.productId)) : data.rows;
  const sumOf = (r: SkuSalesRow, i: number) => (unit === "sum" ? (r.monthsRevenue?.[i] ?? 0) : r.months[i]);
  const prev = data.previous ?? null;

  const months = data.months.map((m, i) => {
        const kgM = rows.reduce((a, r) => a + r.months[i], 0);
        const sumM = rows.reduce((a, r) => a + (r.monthsRevenue?.[i] ?? 0), 0);
        const value = unit === "sum" ? sumM : kgM;
        // К прошлому месяцу — в день: месяцы разной длины. Первый месяц — к месяцу перед отрезком (если он есть).
        let base: number | null = null;
        let baseDays = 0;
        if (i > 0) {
          base = rows.reduce((a, r) => a + sumOf(r, i - 1), 0);
          baseDays = data.months[i - 1].days;
        } else if (prev) {
          base = rows.reduce((a, r) => a + ((unit === "sum" ? r.beforeRevenue : r.beforeKg) ?? 0), 0);
          baseDays = prev.beforeDays;
        }
        const change = base != null && base > 0 && baseDays > 0 && m.days > 0 ? (value / m.days) / (base / baseDays) - 1 : null;
        return { ...m, kg: kgM, sum: sumM, value, change };
  });

  const n = months.length;
  const narrow = width < 560;
  const pad = { top: 26, right: 12, bottom: 28, left: narrow ? 52 : 68 };
  const plotW = Math.max(1, width - pad.left - pad.right);
  const plotH = DASH_HEIGHT - pad.top - pad.bottom;
  const { top, step } = niceScale(Math.max(0, ...months.map((m) => m.value)));
  const band = plotW / Math.max(1, n);
  const barWidth = Math.min(48, band * 0.6);
  const x = (i: number) => pad.left + band * (i + 0.5);
  const y = (v: number) => pad.top + plotH * (1 - Math.max(0, v) / top);
  const baseY = pad.top + plotH;
  const ticks = Array.from({ length: Math.round(top / step) + 1 }, (_, i) => i * step);
  const best = months.reduce((b, m, i) => (m.value > (months[b]?.value ?? -Infinity) ? i : b), 0);
  const fmt = (v: number) => (unit === "sum" ? money(v, t) : kg(v));
  const twoYears = data.months.some((m) => m.year !== data.months[0]?.year);
  const label = (m: { year: number; month: number; partial: boolean }) => `${monthShort(m.month, t)}${m.partial ? "*" : ""}${twoYears ? ` ${String(m.year).slice(2)}` : ""}`;
  const h = hover != null ? months[hover] : null;

  const needle = query.trim().toLowerCase();
  const list = data.rows.filter((r) => !needle || r.name.toLowerCase().includes(needle) || (r.code ?? "").toLowerCase().includes(needle));
  const toggle = (id: number) => setChosen((c) => (c.includes(id) ? c.filter((x) => x !== id) : [...c, id]));
  const scope = data.regionName ?? t("вся страна");

  return (
    <Section
      title={t("Динамика по месяцам")}
      hint={
        picked.length
          ? t("{scope} · выбрано {n} SKU", { scope, n: num(picked.length) })
          : t("{scope} · все SKU таблицы; клик по SKU ниже — график только по нему", { scope })
      }
      actions={
        <div className="flex overflow-hidden rounded-lg border border-line text-xs" role="group" aria-label={t("Мера")}>
          {(
            [
              ["kg", t("кг")],
              ["sum", t("сум")],
            ] as const
          ).map(([key, text]) => (
            <button
              key={key}
              type="button"
              aria-pressed={unit === key}
              onClick={() => setUnit(key)}
              className={`px-2.5 py-1.5 ${unit === key ? "bg-accent text-white" : "bg-surface text-ink hover:bg-muted"}`}
            >
              {text}
            </button>
          ))}
        </div>
      }
    >
      <div ref={box} className="relative w-full" style={{ height: DASH_HEIGHT }} onMouseLeave={() => setHover(null)}>
        {width > 0 && n > 0 && (
          <svg
            width={width}
            height={DASH_HEIGHT}
            className="block select-none"
            role="img"
            aria-label={t("Динамика по месяцам")}
            onMouseMove={(e) => {
              const left = e.currentTarget.getBoundingClientRect().left;
              setHover(Math.min(n - 1, Math.max(0, Math.floor((e.clientX - left - pad.left) / band))));
            }}
            onClick={(e) => {
              const left = e.currentTarget.getBoundingClientRect().left;
              setHover(Math.min(n - 1, Math.max(0, Math.floor((e.clientX - left - pad.left) / band))));
            }}
          >
            <defs>
              <linearGradient id={gradient} x1="0" y1="0" x2="0" y2="1">
                <stop offset="0" style={{ stopColor: "var(--color-accent-strong)", stopOpacity: 0.95 }} />
                <stop offset="1" style={{ stopColor: "var(--color-accent)", stopOpacity: 1 }} />
              </linearGradient>
            </defs>
            {ticks.map((tick) => (
              <g key={tick}>
                <line x1={pad.left} x2={width - pad.right} y1={y(tick)} y2={y(tick)} stroke="var(--color-line)" />
                <text x={pad.left - 8} y={y(tick)} dy="0.32em" textAnchor="end" fontSize={11} fill="var(--color-ink-3)" className="tabular-nums">
                  {unit === "sum" ? axisMoney(tick, t) : num(tick)}
                </text>
              </g>
            ))}
            {months.map((m, i) => {
              const yTop = y(m.value);
              const hgt = Math.max(0, baseY - yTop);
              const r = Math.min(4, hgt / 2, barWidth / 2);
              const left = x(i) - barWidth / 2;
              const labelled = band >= 34 && m.value > 0 && (i === best || i === n - 1 || hover === i);
              return (
                <g key={`${m.year}-${m.month}`} opacity={hover != null && hover !== i ? 0.55 : 1} className="transition-opacity">
                  {hgt > 0 && (
                    <path
                      d={`M${left},${baseY} V${yTop + r} Q${left},${yTop} ${left + r},${yTop} H${left + barWidth - r} Q${left + barWidth},${yTop} ${left + barWidth},${yTop + r} V${baseY} Z`}
                      fill={`url(#${gradient})`}
                      fillOpacity={m.partial ? 0.45 : 1}
                      stroke={m.partial ? "var(--color-accent-strong)" : "none"}
                      strokeDasharray={m.partial ? "4 3" : undefined}
                    />
                  )}
                  {labelled && (
                    <text x={x(i)} y={yTop - 7} textAnchor="middle" fontSize={11} fontWeight={600} fill={hover === i ? "var(--color-ink)" : "var(--color-ink-2)"} className="tabular-nums">
                      {unit === "sum" ? axisMoney(m.value, t) : num(Math.round(m.value))}
                    </text>
                  )}
                  <text x={x(i)} y={DASH_HEIGHT - 8} textAnchor="middle" fontSize={11} fill={hover === i ? "var(--color-ink)" : "var(--color-ink-3)"}>
                    {label(m)}
                  </text>
                </g>
              );
            })}
          </svg>
        )}
        {h && hover != null && (
          <div
            className="pointer-events-none absolute top-1 z-10 w-56 rounded-lg border border-line bg-surface-solid p-2.5 text-xs shadow-lg"
            style={{ left: Math.min(Math.max(0, x(hover) - 112), Math.max(0, width - 224)) }}
          >
            <div className="font-semibold text-ink">
              {monthLabel(h.year, h.month, t)}
              {h.partial ? t(" (идёт, по {days} дн.)", { days: num(h.days) }) : ""}
            </div>
            <div className="mt-1 flex justify-between gap-3 text-ink-2">
              <span>{unit === "sum" ? t("Сумма") : t("Кг")}</span>
              <span className="tabular-nums text-ink">{fmt(h.value)}</span>
            </div>
            <div className="flex justify-between gap-3 text-ink-2">
              <span>{t("В день")}</span>
              <span className="tabular-nums text-ink">{h.days > 0 ? fmt(h.value / h.days) : "—"}</span>
            </div>
            <div className="flex justify-between gap-3 text-ink-2">
              <span>{t("Цена, сум/кг")}</span>
              <span className="tabular-nums text-ink">{h.kg > 0 ? num(Math.round(h.sum / h.kg)) : "—"}</span>
            </div>
            <div className="flex justify-between gap-3 text-ink-2">
              <span>{t("К прошлому месяцу, в день")}</span>
              <Dynamics value={h.change} isNew={false} />
            </div>
          </div>
        )}
      </div>

      <div className="mt-3 flex flex-wrap items-center gap-2">
        <div className="relative">
          <Search className="pointer-events-none absolute left-2.5 top-1/2 size-3.5 -translate-y-1/2 text-ink-3" />
          <input
            type="search"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder={t("Найти SKU по названию или коду")}
            className="h-8 w-64 max-w-full rounded-lg border border-line bg-surface pl-8 pr-2 text-xs text-ink outline-none focus:border-accent"
          />
        </div>
        {picked.length > 0 && (
          <button type="button" onClick={() => setChosen([])} className="h-8 rounded-lg border border-line bg-surface px-3 text-xs text-ink hover:bg-muted">
            {t("Сбросить выбор ({n})", { n: num(picked.length) })}
          </button>
        )}
      </div>
      <div className="-mx-4 mt-2 max-h-[360px] overflow-auto px-4 sm:-mx-5 sm:px-5">
        <table className="w-full min-w-max border-collapse text-xs">
          <thead className="sticky top-0 z-[1] bg-surface-solid">
            <tr className="border-b border-line text-[11px] uppercase tracking-wide text-ink-3">
              <th className="px-2 py-1.5 text-left font-semibold">{t("SKU по месяцам")}</th>
              {data.months.map((m) => (
                <th key={`${m.year}-${m.month}`} className="px-2 py-1.5 text-right font-semibold">
                  {label(m)}
                </th>
              ))}
              <th className="px-2 py-1.5 text-right font-semibold">{t("Итого")}</th>
            </tr>
          </thead>
          <tbody>
            {list.map((r) => {
              const on = picked.includes(r.productId);
              return (
                <tr
                  key={r.productId}
                  onClick={() => toggle(r.productId)}
                  aria-selected={on}
                  className={`cursor-pointer border-b border-line hover:bg-muted ${on ? "bg-accent-soft" : ""}`}
                >
                  <td className="max-w-[22rem] truncate px-2 py-1.5 text-ink">
                    <span className="mr-1.5 inline-block size-3 rounded-sm border border-line align-[-2px]" style={on ? { background: "var(--color-accent)" } : undefined} />
                    {r.isTop && <TopChip />} {r.name}
                  </td>
                  {data.months.map((m, i) => {
                    const v = sumOf(r, i);
                    return (
                      <td key={`${m.year}-${m.month}`} className="px-2 py-1.5 text-right tabular-nums text-ink">
                        {v ? (unit === "sum" ? money(v, t) : kg(v)) : <span className="text-ink-3">·</span>}
                      </td>
                    );
                  })}
                  <td className="px-2 py-1.5 text-right font-semibold tabular-nums text-ink">{unit === "sum" ? money(r.revenue, t) : kg(r.kg)}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      <Note>{t("* — месяц не закрыт: сравнивайте по строке «в день» в подсказке. Выбор SKU здесь — только для графика; фильтр всей страницы — «Все SKU» вверху.")}</Note>
    </Section>
  );
}

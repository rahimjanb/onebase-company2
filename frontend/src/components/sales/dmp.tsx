"use client";

import Link from "next/link";
import { Fragment, useState } from "react";
import { Database } from "lucide-react";
import { KpiTile, Note } from "./bits";
import { CopyButton } from "./DataTable";
import { Section } from "./Section";
import { useT } from "@/i18n/client";
import { date, dayMonth, kg, money, monthName, monthShort, num, pct, tsvValue } from "@/lib/sales/format";
import type { DmpOrders, DmpPeriod, DmpRouteRow, DmpShop, DmpView } from "@/lib/sales/dmp";

// «ДМП»: стеллажи в магазинах — как вкладка «ДМП» «Полевого контроля». Путь стеллажа: завод → склад дилера (перемещение Linko) → магазин
// (заказ со строкой стеллажа). Всё считает сервер (DmpCompute); страница только отбирает магазины дилера.

const th = "whitespace-nowrap px-2.5 py-2 text-right text-[11px] font-semibold uppercase tracking-wide text-ink-3";
const thFirst = "whitespace-nowrap py-2 pl-4 pr-3 text-left text-[11px] font-semibold uppercase tracking-wide text-ink-3 sm:pl-5";
const thText = "whitespace-nowrap px-2.5 py-2 text-left text-[11px] font-semibold uppercase tracking-wide text-ink-3";
const td = "px-2.5 py-2 text-right tabular-nums";
const tdFirst = "py-2 pl-4 pr-3 sm:pl-5";
const sub = "block text-[11px] font-normal text-ink-3";
const pcs = (v: number) => (v ? num(v, Number.isInteger(v) ? 0 : 2) : "—");
const tsv = (rows: (string | number | null)[][]) => rows.map((r) => r.map(tsvValue).join("\t")).join("\n");

/** «до 5.11» у первого периода (с начала), «с 5.11 до 5.12» у закрытого, «с 5.12» у идущего — как у эталона. */
function periodSub(p: DmpPeriod, asOf: string, t: (key: string, vars?: Record<string, string | number>) => string): string {
  const mm = (iso: string) => iso.slice(5, 7);
  if (p.from == null) return t("до 5.{mm}", { mm: mm(p.to) });
  return p.to < asOf ? t("с 5.{from} до 5.{to}", { from: mm(p.from), to: mm(p.to) }) : t("с 5.{mm}", { mm: mm(p.from) });
}

/** Периоды ДМП: «Всё время» и месяцы с 5-го по 4-е (ссылки — сервер считает период). */
function PeriodBar({ data }: { data: DmpView }) {
  const t = useT();
  const periods = data.periods ?? [];
  if (periods.length === 0) return null;
  const chip = (key: string | null, label: string, sub?: string) => {
    const on = (data.period ?? null) === key;
    return (
      <Link
        key={key ?? "all"}
        href={key ? `/sales/dmp?period=${key}` : "/sales/dmp"}
        aria-current={on ? "page" : undefined}
        className={`whitespace-nowrap rounded-full border px-3 py-1.5 text-xs font-medium ${on ? "border-accent bg-accent text-white" : "border-line bg-surface text-ink hover:bg-muted"}`}
      >
        {label}
        {sub && <span className={on ? " opacity-80" : " text-ink-3"}> {sub}</span>}
      </Link>
    );
  };
  return (
    <div className="mt-3 flex flex-wrap gap-2">
      {chip(null, t("Всё время"))}
      {periods.map((p) => chip(p.key, monthName(p.month, t), periodSub(p, data.asOf, t)))}
    </div>
  );
}

export function DmpReport({ data }: { data: DmpView }) {
  const t = useT();
  const [region, setRegion] = useState<string | null>(null);
  const focus = data.focusCategory;
  const period = (data.periods ?? []).find((p) => p.key === data.period) ?? null;
  const current = !period || period.to >= data.asOf;
  const perName = period ? monthName(period.month, t).toLowerCase() : "";
  const base = data.receivedTotal || data.received;

  return (
    <>
      <p className="flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-ink-3">
        <Database className="size-3.5" aria-hidden />
        <span>
          {t("перемещения, остатки и заказы Linko по {date}", {
            date: date(data.asOf),
          })}
        </span>
        <span>{data.products.join(", ")}</span>
      </p>

      <PeriodBar data={data} />

      <div className="mt-3 grid grid-cols-2 gap-3 lg:grid-cols-4">
        <KpiTile label={t("Получено дилерами")} value={pcs(data.received)} unit={t("шт")}>
          {period
            ? t("за {period} · всего на конец {n}", { period: perName, n: pcs(base) })
            : t("с завода, по приёмке дилера")}
        </KpiTile>
        <KpiTile label={t("На складах дилеров")} value={pcs(data.left)} unit={t("шт")}>
          {current
            ? t("остаток Linko · на складе завода {n} шт", {
                n: pcs(data.factoryLeft),
              })
            : t("на конец периода: получено − установлено")}
        </KpiTile>
        <KpiTile label={t("Установлено в магазины")} value={pcs(data.installed)} unit={t("шт")} tone={data.installed > 0 ? "ink" : "bad"}>
          {t("{share} от полученного · {n} магазинов", {
            share: pct(base ? data.installed / base : null),
            n: num(data.shops),
          })}
        </KpiTile>
        <KpiTile label={t("Выдано, не подтверждено")} value={pcs(data.issued)} unit={t("шт")} tone={data.issued > 0 ? "warn" : "ink"}>
          {t("заказ «отдан», доставка не закрыта")}
        </KpiTile>
      </div>

      <Regions data={data} selected={region} onSelect={(r) => setRegion(region === r ? null : r)} />
      <Route data={data} region={region} focus={focus} />
      <Shops data={data} region={region} focus={focus} onAll={() => setRegion(null)} />
    </>
  );
}

function Regions({ data, selected, onSelect }: { data: DmpView; selected: string | null; onSelect: (region: string) => void }) {
  const t = useT();
  const share = (inst: number, recv: number) => (recv ? pct(inst / recv) : "—");
  const all = !data.period;
  const gap = (v: number | null | undefined) =>
    v == null ? null : Math.round(v) ? <span className="font-semibold text-bad">{`${v > 0 ? "+" : "−"}${num(Math.abs(Math.round(v)))}`}</span> : <span className="text-ink-3">·</span>;

  return (
    <Section title={t("По дилерам")} hint={t("нажмите на дилера — его магазины")} className="mt-4">
      <div className="-mx-4 overflow-x-auto sm:-mx-5">
        <table className="w-full min-w-max border-collapse text-sm">
          <thead>
            <tr className="border-b border-line">
              <th className={`${thFirst} sticky left-0 z-[1] bg-surface-solid`}>{t("Дилер (склад)")}</th>
              <th className={th}>{t("Получено")}</th>
              <th className={th}>{t("Дата прихода")}</th>
              <th className={th}>{t("На складе")}</th>
              <th className={th}>{t("Установлено")}</th>
              <th className={th}>{t("% установлено")}</th>
              <th className={th}>{t("Выдано, не подтв.")}</th>
              <th className={`${th} ${all ? "" : "pr-4 sm:pr-5"}`}>{t("Магазинов")}</th>
              {all && (
                <th
                  className={`${th} pr-4 sm:pr-5`}
                  title={t("Получено − на складе − установлено − выдано. Не ноль — стеллажи нигде не числятся (+) или установлено больше, чем пришло (−).")}
                >
                  {t("Не сходится")}
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {data.regions.map((r) => {
              const on = selected === r.region;
              return (
                <tr
                  key={r.region}
                  onClick={() => onSelect(r.region)}
                  aria-selected={on}
                  className={`group/row cursor-pointer border-b border-line ${on ? "bg-accent-soft" : "hover:bg-muted"}`}
                >
                  <td
                    className={`${tdFirst} sticky left-0 z-[1] font-medium text-ink ${on ? "bg-accent-soft" : "bg-surface-solid group-hover/row:bg-muted-solid"}`}
                  >
                    {r.region}
                  </td>
                  <td className={td}>{pcs(r.received)}</td>
                  <td className={`${td} text-ink-3`}>{r.receivedDates.length ? r.receivedDates.map(dayMonth).join(", ") : "—"}</td>
                  <td className={td}>{pcs(r.left)}</td>
                  <td className={`${td} font-semibold text-ink`}>{pcs(r.installed)}</td>
                  <td className={`${td} ${r.received && !r.installed ? "text-bad" : ""}`}>{share(r.installed, r.receivedTotal || r.received)}</td>
                  <td className={`${td} ${r.issued ? "text-warn" : ""}`}>{pcs(r.issued)}</td>
                  <td className={`${td} ${all ? "" : "pr-4 sm:pr-5"}`}>{r.shops ? num(r.shops) : "—"}</td>
                  {all && <td className={`${td} pr-4 sm:pr-5`}>{gap(r.mismatch)}</td>}
                </tr>
              );
            })}
          </tbody>
          <tfoot>
            <tr className="font-semibold text-ink">
              <td className={`${tdFirst} sticky left-0 z-[1] bg-surface-solid`}>{t("Итого")}</td>
              <td className={td}>{pcs(data.received)}</td>
              <td className={td} />
              <td className={td}>{pcs(data.left)}</td>
              <td className={td}>{pcs(data.installed)}</td>
              <td className={td}>{share(data.installed, data.receivedTotal || data.received)}</td>
              <td className={td}>{pcs(data.issued)}</td>
              <td className={`${td} ${all ? "" : "pr-4 sm:pr-5"}`}>{num(data.shops)}</td>
              {all && <td className={`${td} pr-4 sm:pr-5`}>{gap(data.mismatch)}</td>}
            </tr>
          </tfoot>
        </table>
      </div>
    </Section>
  );
}


type RouteSum = Pick<DmpRouteRow, "plan" | "onPlan" | "offPlan" | "visited" | "orders" | "focus" | "ordersOnVisit">;
const emptySum = (): RouteSum => ({ plan: 0, onPlan: 0, offPlan: 0, visited: 0, orders: 0, focus: 0, ordersOnVisit: 0 });
const addSum = (a: RouteSum, r: RouteSum) => {
  a.plan += r.plan;
  a.onPlan += r.onPlan;
  a.offPlan += r.offPlan;
  a.visited += r.visited;
  a.orders += r.orders;
  a.focus += r.focus;
  a.ordersOnVisit += r.ordersOnVisit;
  return a;
};

/**
 * «ДМП на маршруте» (как у эталона): магазины со стеллажом с дня установки — сколько стояло в плане визитов, куда зашли (по плану и вне),
 * где в тот день был заказ и с категорией стеллажа. Регион раскрывается до ТП (кто ставил стеллаж); день — выбор.
 */
function Route({ data, region, focus }: { data: DmpView; region: string | null; focus: string | null }) {
  const t = useT();
  const [day, setDay] = useState("");
  const [open, setOpen] = useState<Set<string>>(new Set());
  const all = data.route ?? [];
  if (all.length === 0 || !data.routeFrom || !data.routeTo) return null;
  const days = [...new Set(all.map((r) => r.day))].sort();
  const rows = all.filter((r) => (!region || r.region === region) && (!day || r.day === day));
  const groups = new Map<string, { sum: RouteSum; agents: Map<string, RouteSum> }>();
  for (const r of rows) {
    const g = groups.get(r.region) ?? groups.set(r.region, { sum: emptySum(), agents: new Map() }).get(r.region)!;
    addSum(g.sum, r);
    addSum(g.agents.get(r.agent) ?? g.agents.set(r.agent, emptySum()).get(r.agent)!, r);
  }
  const order = (a: RouteSum, b: RouteSum) => b.plan - a.plan || b.visited - a.visited;
  const regions = [...groups.entries()].sort((a, b) => order(a[1].sum, b[1].sum));
  const total = regions.reduce((a, [, g]) => addSum(a, g.sum), emptySum());
  const share = (a: number, b: number) => (b ? pct(a / b) : "—");
  const z = (v: number) => (v ? num(v) : <span className="text-ink-3">·</span>);
  const focusName = focus ? t(focus) : t("категорией стеллажа");
  const cells = (a: RouteSum) => (
    <>
      <td className={`${td} font-semibold`}>{z(a.plan)}</td>
      <td className={`${td} border-l border-line`}>{z(a.onPlan)}</td>
      <td className={td}>{z(a.offPlan)}</td>
      <td className={`${td} font-semibold`}>{z(a.visited)}</td>
      <td className={`${td} ${a.plan && a.onPlan < a.plan ? "text-bad" : ""}`}>{share(a.onPlan, a.plan)}</td>
      <td className={`${td} border-l border-line font-semibold`}>{z(a.orders)}</td>
      <td className={td}>{z(a.focus)}</td>
      <td className={`${td} pr-4 sm:pr-5`}>{share(a.ordersOnVisit, a.visited)}</td>
    </>
  );
  const toggle = (r: string) =>
    setOpen((o) => {
      const next = new Set(o);
      if (next.has(r)) next.delete(r);
      else next.add(r);
      return next;
    });

  return (
    <Section
      title={region ? t("ДМП на маршруте · {region}", { region }) : t("ДМП на маршруте")}
      hint={t("магазины со стеллажом · клик по региону — ТП")}
      className="mt-4"
      actions={
        <select
          value={day}
          onChange={(e) => setDay(e.target.value)}
          aria-label={t("День")}
          className="h-8 rounded-lg border border-line bg-surface px-2 text-xs text-ink"
        >
          <option value="">{`${dayMonth(data.routeFrom)} – ${dayMonth(data.routeTo)}`}</option>
          {days.map((d) => (
            <option key={d} value={d}>
              {dayMonth(d)}
              {data.visitsThrough && d > data.visitsThrough ? t(" · визитов ещё нет в копии") : ""}
            </option>
          ))}
        </select>
      }
    >
      <div className="-mx-4 overflow-x-auto sm:-mx-5">
        <table className="w-full min-w-max border-collapse text-sm">
          <thead>
            <tr className="border-b border-line align-bottom">
              <th className={thFirst}>{t("Регион / ТП")}</th>
              <th className={th}>
                {t("План")}
                <span className={sub}>{t("визитов")}</span>
              </th>
              <th className={`${th} border-l border-line`}>
                {t("Зашли")}
                <span className={sub}>{t("по плану")}</span>
              </th>
              <th className={th}>
                {t("Зашли")}
                <span className={sub}>{t("вне плана")}</span>
              </th>
              <th className={th}>
                {t("Зашли")}
                <span className={sub}>{t("всего")}</span>
              </th>
              <th className={th}>
                {t("Выполнение")}
                <span className={sub}>{t("плана")}</span>
              </th>
              <th className={`${th} border-l border-line`}>{t("Заказ")}</th>
              <th className={th}>
                {t("из них")}
                <span className={sub}>{t("с {focus}", { focus: focusName })}</span>
              </th>
              <th className={`${th} pr-4 sm:pr-5`}>
                {t("Заказ")}
                <span className={sub}>{t("с визита")}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {regions.map(([name, g]) => {
              const isOpen = open.has(name);
              return (
                <Fragment key={name}>
                  <tr onClick={() => toggle(name)} className="cursor-pointer border-b border-line font-medium text-ink hover:bg-muted">
                    <td className={tdFirst}>
                      <span className="inline-block w-4 text-ink-3" aria-hidden>
                        {isOpen ? "▾" : "▸"}
                      </span>
                      {name}
                    </td>
                    {cells(g.sum)}
                  </tr>
                  {isOpen &&
                    [...g.agents.entries()]
                      .sort((a, b) => order(a[1], b[1]))
                      .map(([agent, a]) => (
                        <tr key={agent} className="border-b border-line text-ink-2">
                          <td className={`${tdFirst} pl-9 sm:pl-10`}>{agent}</td>
                          {cells(a)}
                        </tr>
                      ))}
                </Fragment>
              );
            })}
          </tbody>
          <tfoot>
            <tr className="font-semibold text-ink">
              <td className={tdFirst}>{t("Итого")}</td>
              {cells(total)}
            </tr>
          </tfoot>
        </table>
      </div>
      <Note>
        {t(
          "Считаются только магазины со стеллажом ДМП и только с дня установки. «План» — магазин стоял в плане визитов ТП в этот день; «Зашли» — визит сделан (по плану или вне плана); «Выполнение» = зашли по плану ÷ план; «Заказ» — заказ создан в этот день (заказ, которым привезли стеллаж, не считается; отменённые — тоже); «Заказ с визита» — доля зашедших, у кого в тот же день был заказ. ТП — тот, кто ставил стеллаж.",
        )}
        {data.visitsThrough ? t(" Визиты в копии Linko — по {date}.", { date: date(data.visitsThrough) }) : ""}
      </Note>
    </Section>
  );
}

/** Неделя закупа: категория стеллажа (или весь вес) — кг жирно и сумы; до установки «—», ещё не началась «·», прошла без заказов — красный 0. */
function WeekCell({ w, focus }: { w: NonNullable<DmpShop["weeks"]>[number]; focus: boolean }) {
  const t = useT();
  if (w.state === "before") return <span className="text-ink-3">—</span>;
  if (w.state === "future") return <span className="text-ink-3">·</span>;
  if (!w.orders.orders) return <span className="font-semibold text-bad">0</span>;
  const k = focus ? w.orders.focusKg : w.orders.kg;
  const m = focus ? (w.orders.focusSum ?? 0) : (w.orders.sum ?? 0);
  return (
    <span title={t("{n} зак.", { n: num(w.orders.orders) })}>
      <b className="font-semibold text-ink">{t("{kg} кг", { kg: kg(k) })}</b>
      <span className={sub}>{money(m, t)}</span>
    </span>
  );
}

function Shops({ data, region, focus, onAll }: { data: DmpView; region: string | null; focus: string | null; onAll: () => void }) {
  const t = useT();
  const [view, setView] = useState<"weeks" | "windows">("weeks");
  const shops = data.shopRows.filter((s) => !region || s.region === region);
  const hasWeeks = shops.some((s) => s.weeks?.length);
  const focusName = focus ? t(focus) : null;
  const window = (o: DmpOrders) =>
    o.orders || o.kg ? (
      <>
        {num(o.orders)} / {kg(o.kg)}
        {focusName && (
          <>
            {" "}
            / <b className="font-semibold text-ink">{kg(o.focusKg)}</b>
          </>
        )}
      </>
    ) : (
      <span className="text-ink-3">—</span>
    );
  const parts = focusName ? t("заказов / кг / {focus}", { focus: focusName }) : t("заказов / кг");
  const copy = () =>
    tsv([
      [
        t("Дилер"),
        t("ТП"),
        t("Магазин"),
        t("Установлен"),
        t("Шт"),
        t("Выдано"),
        t("Наполнение, кг"),
        ...(focusName ? [t("Наполнение {focus}, кг", { focus: focusName })] : []),
        t("Дней в окне"),
        t("До: заказов"),
        t("До: кг"),
        t("После: заказов"),
        t("После: кг"),
        t("Посл. заказ"),
        ...data.months.map((m) => t("{month}, кг", { month: monthShort(m.month, t) })),
      ],
      ...shops.map((s) => [
        s.region,
        s.agent ?? "",
        s.market,
        date(s.date),
        s.qty,
        s.issued,
        s.fill.kg,
        ...(focusName ? [s.fill.focusKg] : []),
        s.days,
        s.before.orders,
        s.before.kg,
        s.after.orders,
        s.after.kg,
        s.lastOrder ? date(s.lastOrder) : "",
        ...s.months.map((m) => m.kg),
      ]),
    ]);

  return (
    <Section
      title={region ? t("Магазины со стеллажом · {region}", { region }) : t("Магазины со стеллажом")}
      hint={t("{n} магазинов", { n: num(shops.length) })}
      className="mt-4"
      actions={
        <div className="flex flex-wrap items-center gap-2">
          {hasWeeks && (
            <div className="flex overflow-hidden rounded-lg border border-line text-xs" role="group" aria-label={t("Вид")}>
              {(
                [
                  ["weeks", t("По неделям")],
                  ["windows", t("До и после установки")],
                ] as const
              ).map(([key, label]) => (
                <button
                  key={key}
                  type="button"
                  aria-pressed={view === key}
                  onClick={() => setView(key)}
                  className={`px-2.5 py-1.5 ${view === key ? "bg-accent text-white" : "bg-surface text-ink hover:bg-muted"}`}
                >
                  {label}
                </button>
              ))}
            </div>
          )}
          {region && (
            <button type="button" onClick={onAll} className="rounded-lg border border-line px-2.5 py-1 text-xs font-medium text-ink hover:bg-muted">
              {t("Все дилеры")}
            </button>
          )}
          <CopyButton onCopy={copy} excel={t("Магазины со стеллажом")} />
        </div>
      }
    >
      {hasWeeks && view === "weeks" ? (
        <WeeksTable data={data} shops={shops} focus={focus} />
      ) : (
      <div className="-mx-4 overflow-x-auto sm:-mx-5">
        <table className="w-full min-w-max border-collapse text-sm">
          <thead>
            <tr className="border-b border-line align-bottom">
              <th className={thFirst}>{t("Дилер")}</th>
              <th className={thText}>{t("ТП")}</th>
              <th className={thText}>{t("Магазин")}</th>
              <th className={th}>{t("Установлен")}</th>
              <th className={th}>{t("Шт")}</th>
              <th className={`${th} border-l border-line`}>
                {t("Наполнение")}
                <span className={sub}>{focusName ? t("{focus} / всего, кг", { focus: focusName }) : t("всего, кг")}</span>
              </th>
              <th className={`${th} border-l border-line`}>
                {t("До установки")}
                <span className={sub}>{parts}</span>
              </th>
              <th className={th}>
                {t("После установки")}
                <span className={sub}>{parts}</span>
              </th>
              <th className={`${th} border-l border-line`}>{t("Посл. заказ")}</th>
              {data.months.map((m, i) => (
                <th key={`${m.year}-${m.month}`} className={`${th} border-l border-line ${i === data.months.length - 1 ? "pr-4 sm:pr-5" : ""}`}>
                  {t("{month}, кг", { month: monthShort(m.month, t) })}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {shops.map((s) => (
              <tr key={s.marketId} className="border-b border-line hover:bg-muted">
                <td className={`${tdFirst} whitespace-nowrap text-ink-2`}>{s.region}</td>
                <td className="whitespace-nowrap px-2.5 py-2 text-ink-2">
                  {s.agentId ? (
                    <Link href={`/sales/agents/${s.agentId}`} className="hover:text-accent hover:underline">
                      {s.agent ?? "—"}
                    </Link>
                  ) : (
                    "—"
                  )}
                </td>
                <td className="min-w-[180px] px-2.5 py-2 font-medium text-ink">
                  <Link href={`/sales/stores/${s.marketId}`} className="hover:text-accent hover:underline">
                    {s.market}
                  </Link>
                  {!s.qty && s.issued > 0 && (
                    <span className="ml-1.5 rounded-full bg-warn-soft px-2 py-0.5 text-[11px] font-medium text-warn">{t("выдан")}</span>
                  )}
                </td>
                <td className={td}>{dayMonth(s.date)}</td>
                <td className={td}>{pcs(s.qty || s.issued)}</td>
                <td className={`${td} border-l border-line`}>
                  {s.fill.kg ? focusName ? `${kg(s.fill.focusKg)} / ${kg(s.fill.kg)}` : kg(s.fill.kg) : <span className="text-ink-3">—</span>}
                </td>
                <td className={`${td} border-l border-line`}>
                  {window(s.before)}
                  <span className={sub}>{t("{n} дн.", { n: num(s.days) })}</span>
                </td>
                <td className={td}>
                  {window(s.after)}
                  <span className={sub}>{t("{n} дн.", { n: num(s.days) })}</span>
                </td>
                <td className={`${td} border-l border-line`}>
                  {s.lastOrder ? dayMonth(s.lastOrder) : "—"}
                  {s.idleDays != null && (
                    <span className={`${sub} ${s.idleDays > 14 ? "!text-bad" : ""}`}>
                      {s.idleDays === 0 ? t("сегодня") : t("{n} дн. назад", { n: num(s.idleDays) })}
                    </span>
                  )}
                </td>
                {s.months.map((m, i) => (
                  <td key={`${m.year}-${m.month}`} className={`${td} border-l border-line ${i === s.months.length - 1 ? "pr-4 sm:pr-5" : ""}`}>
                    {m.kg ? kg(m.kg) : <span className="text-ink-3">—</span>}
                    {focusName && m.focusKg ? (
                      <span className={sub}>
                        {t("{focus} {kg}", {
                          focus: focusName,
                          kg: kg(m.focusKg),
                        })}
                      </span>
                    ) : null}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      )}
      <Note>
        {t(
          "Путь стеллажа: завод → склад дилера (перемещение Linko, по приёмке дилера) → магазин (заказ со строкой стеллажа: «доставлен» — установлен, «отдан» — выдан, доставка не подтверждена; возврат стеллажа вычитается). «Наполнение» — заказ, которым привезли стеллаж. «До» и «после» — заказы магазина за одинаковое число дней до и после установки (дней от установки до даты данных; заказ наполнения не входит ни в одно окно), возвраты вычтены, по дате реализации, как во вторичке. По месяцам — вес магазина за вычетом возвратов. Реестра «Склад → Работа с инвентарём» (серийные номера) внешний API Linko не отдаёт — в OneBase его нет.",
        )}
      </Note>
    </Section>
  );
}

/** Магазины по неделям месяца даты данных: закуп категории стеллажа, итог месяца, частота закупа и «с начала» (с заказа со стеллажом). */
function WeeksTable({ data, shops, focus }: { data: DmpView; shops: DmpShop[]; focus: string | null }) {
  const t = useT();
  const focusName = focus ? t(focus) : null;
  const heads = (shops.find((s) => s.weeks?.length)?.weeks ?? []).map((w) => `${Number(w.from.slice(8, 10))}–${Number(w.to.slice(8, 10))}.${w.to.slice(5, 7)}`);
  const monthOf = (s: DmpShop) => {
    const done = (s.weeks ?? []).filter((w) => w.state === "done");
    return done.length
      ? done.reduce(
          (a, w) => ({
            orders: a.orders + w.orders.orders,
            kg: a.kg + w.orders.kg,
            focusKg: a.focusKg + w.orders.focusKg,
            sum: (a.sum ?? 0) + (w.orders.sum ?? 0),
            focusSum: (a.focusSum ?? 0) + (w.orders.focusSum ?? 0),
          }),
          { orders: 0, kg: 0, focusKg: 0, sum: 0, focusSum: 0 } as DmpOrders,
        )
      : null;
  };

  return (
    <div className="-mx-4 overflow-x-auto sm:-mx-5">
      <table className="w-full min-w-max border-collapse text-sm">
        <thead>
          <tr className="border-b border-line align-bottom">
            <th className={thFirst}>{t("Дилер")}</th>
            <th className={thText}>{t("ТП")}</th>
            <th className={thText}>{t("Магазин")}</th>
            <th className={th}>
              {t("Стеллаж")}
              <span className={sub}>{t("шт · установлен")}</span>
            </th>
            <th className={th}>
              {t("Закупов в мес.")}
              <span className={sub}>{t("после установки")}</span>
            </th>
            {heads.map((h, i) => (
              <th key={h} className={`${th} ${i === 0 ? "border-l border-line" : ""}`}>
                {t("Нед. {n}", { n: i + 1 })}
                <span className={sub}>{h}</span>
              </th>
            ))}
            <th className={`${th} border-l border-line`}>
              {t("Итого за месяц")}
              <span className={sub}>{focusName ? t("{focus}, кг · сум", { focus: focusName }) : t("кг · сум")}</span>
            </th>
            <th className={`${th} border-l border-line pr-4 sm:pr-5`}>
              {t("С начала")}
              <span className={sub}>{t("кг · заказов")}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {shops.map((s) => {
            const m = monthOf(s);
            return (
              <tr key={s.marketId} className="border-b border-line hover:bg-muted">
                <td className={`${tdFirst} whitespace-nowrap text-ink-2`}>{s.region}</td>
                <td className="whitespace-nowrap px-2.5 py-2 text-ink-2">
                  {s.agentId ? (
                    <Link href={`/sales/agents/${s.agentId}`} className="hover:text-accent hover:underline">
                      {s.agent ?? "—"}
                    </Link>
                  ) : (
                    "—"
                  )}
                </td>
                <td className="min-w-[180px] px-2.5 py-2 font-medium text-ink">
                  <Link href={`/sales/stores/${s.marketId}`} className="hover:text-accent hover:underline">
                    {s.market}
                  </Link>
                  {!s.qty && s.issued > 0 && (
                    <span className="ml-1.5 rounded-full bg-warn-soft px-2 py-0.5 text-[11px] font-medium text-warn">{t("выдан")}</span>
                  )}
                </td>
                <td className={td}>
                  {pcs(s.qty || s.issued)}
                  <span className={sub}>{dayMonth(s.date)}</span>
                </td>
                <td className={td}>
                  {s.perMonth != null ? <b className="font-semibold text-ink">{num(s.perMonth, 1)}</b> : "—"}
                  {s.everyDays != null && <span className={sub}>{t("раз в {n} дн.", { n: num(s.everyDays, s.everyDays < 10 ? 1 : 0) })}</span>}
                </td>
                {(s.weeks ?? []).map((w, i) => (
                  <td key={w.from} className={`${td} ${i === 0 ? "border-l border-line" : ""}`}>
                    <WeekCell w={w} focus={!!focusName} />
                  </td>
                ))}
                <td className={`${td} border-l border-line bg-muted/50`}>
                  {m == null ? (
                    <span className="text-ink-3">—</span>
                  ) : m.orders ? (
                    <WeekCell w={{ from: "", to: "", state: "done", orders: m }} focus={!!focusName} />
                  ) : (
                    <span className="font-semibold text-bad">0</span>
                  )}
                </td>
                <td className={`${td} border-l border-line pr-4 sm:pr-5`}>
                  {s.since?.kg ? <b className="font-semibold text-ink">{t("{kg} кг", { kg: kg(s.since.kg) })}</b> : "—"}
                  <span className={sub}>{t("{n} зак.", { n: num(s.since?.orders ?? 0) })}</span>
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <p className="px-4 pt-2 text-xs text-ink-3 sm:px-5">
        {t("Недели — {month}: закуп {what} без заказа со стеллажом; «—» — неделя до установки, «·» — ещё не началась, красный 0 — прошла без заказов.", {
          month: monthName(Number(data.asOf.slice(5, 7)), t).toLowerCase(),
          what: focusName ? t("категории {focus}", { focus: focusName }) : t("всего"),
        })}
      </p>
    </div>
  );
}

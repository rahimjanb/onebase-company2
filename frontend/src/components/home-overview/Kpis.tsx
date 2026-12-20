"use client";

import { Banknote, Funnel, Package, Target, Wallet } from "lucide-react";
import type { CSSProperties, ReactNode } from "react";
import { useT } from "@/i18n/client";
import type { T } from "@/i18n/core";
import type { Money } from "@/lib/crm";
import { plural } from "@/lib/format";
import {
  currencyAmounts,
  monthIndex,
  monthsDative,
  monthsIn,
  previousMonthIndex,
  share,
  syncLabel,
  weekLabel,
  type HomeCrm,
  type HomeMoney,
} from "@/lib/home-overview";
import { useLocale } from "@/i18n/client";
import { BlockError, card, ChangeChip, KpiCard, Sk, useShort, type BlockState } from "./kit";

const dealsUnit = (t: T, n: number) => t(plural(n, ["сделка", "сделки", "сделок"]));

/** Суммы по валютам строками KPI: «Сумма, EUR — 1,2 млн». */
function moneyRows(list: Money[], label: (c: string) => ReactNode, short: (v: number) => string) {
  return currencyAmounts(list).map((m) => ({ label: label(m.currency), value: `${short(m.amount)} ${m.currency}` }));
}

/** Долг клиентов: полоса просрочено / в срок, «Просрочено · 78%» красным, рост долга — красным. */
function DebtKpi({ crm, mobile }: { crm: HomeCrm; mobile: boolean }) {
  const t = useT();
  const short = useShort();
  const d = crm.debt;
  const overdueShare = share(d.overdue, d.total);
  const prev = t(monthsDative[previousMonthIndex(crm.consumables.month)]);
  return (
    <KpiCard mobile={mobile} icon={Wallet} title={t("Долг клиентов")} href="/crm/debts" value={short(d.total, mobile)} unit={t("сум")}
      rows={[
        { label: `${t("Просрочено")} · ${overdueShare}%`, value: short(d.overdue, mobile), tone: d.overdue > 0 ? "text-[var(--ov-bad-ink)]" : "text-ink" },
        ...(mobile ? [] : [{ label: t("Клиентов с долгом"), value: `${d.clients}` }]),
      ]}
      foot={<ChangeChip change={d.change} upIsGood={false} month={prev} />}>
      <span role="img" aria-label={t("Просрочено {p}% долга: {v} сум", { p: overdueShare, v: short(d.overdue) })}
        className="mt-3 flex h-2 overflow-hidden rounded-full bg-[var(--ov-ontime)]">
        <span className="h-full bg-[var(--home-bad)]" style={{ width: `${overdueShare}%` }} />
      </span>
    </KpiCard>
  );
}

/** Воронка: открытые сделки, суммы по валютам (EUR и UZS не складываются), с учётом вероятности. */
function FunnelKpi({ crm, mobile }: { crm: HomeCrm; mobile: boolean }) {
  const t = useT();
  const short = useShort();
  const f = crm.funnel;
  const amounts = moneyRows(f.amount, (c) => t("Сумма, {c}", { c }), (v) => short(v, mobile));
  const weighted = moneyRows(f.weighted, (c) => t("С учётом вер., {c}", { c }), (v) => short(v, mobile));
  return (
    <KpiCard mobile={mobile} icon={Funnel} title={t("Воронка")} href="/crm/deals" value={f.deals} unit={dealsUnit(t, f.deals)}
      rows={mobile ? currencyAmounts(f.amount).slice(0, 2).map((m) => ({ label: m.currency, value: short(m.amount, true) })) : [...amounts, ...weighted]} />
  );
}

/** Закрытие в месяце: ожидаем закрыть (число и сумма), выиграно в этом месяце. */
function ClosingKpi({ crm }: { crm: HomeCrm }) {
  const t = useT();
  const short = useShort();
  const c = crm.closing;
  const month = t(monthsIn[monthIndex(c.month)]);
  const won = currencyAmounts(c.wonAmount).map((m) => `${short(m.amount)} ${m.currency}`).join(" · ");
  return (
    <KpiCard icon={Target} title={t("Закрытие в {month}", { month })} href="/crm/deals?view=table&stage=open&sort=close" value={c.expected} unit={dealsUnit(t, c.expected)}
      rows={[
        ...moneyRows(c.expectedAmount, (cur) => t("Ожидаем, {c}", { c: cur }), (v) => short(v)),
        { label: t("Выиграно в этом месяце"), value: c.won > 0 ? `${c.won} · ${won || "—"}` : "0", tone: c.won > 0 ? "text-[var(--ov-ok-ink)]" : "text-ink" },
      ]} />
  );
}

/** Деньги на счетах (1С): остаток, через 4 недели, минимум на горизонте (ниже нуля — красным), время обновления 1С. */
function CashKpi({ money, mobile, now }: { money: HomeMoney; mobile: boolean; now: Date }) {
  const t = useT();
  const locale = useLocale();
  const short = useShort();
  const last = money.weeks[money.weeks.length - 1];
  const low = money.weeks[money.minimumWeek];
  return (
    <KpiCard mobile={mobile} icon={Banknote} title={t("Деньги на счетах (1С)")} href="/finance/calendar" value={short(money.opening, mobile)} unit={t("сум")}
      rows={[
        ...(last ? [{ label: t("Через 4 недели"), value: short(last.closing, mobile), tone: last.closing < 0 ? "text-[var(--ov-bad-ink)]" : "text-ink" }] : []),
        ...(!mobile && low
          ? [{ label: t("Минимум · {w}", { w: weekLabel(low.start, low.end, locale) }), value: short(money.minimum), tone: money.minimum < 0 ? "text-[var(--ov-bad-ink)]" : "text-ink" }]
          : []),
      ]}
      foot={
        money.syncedAt ? (
          <span className="inline-flex items-center gap-1.5 text-[11.5px] text-ink-3">
            <span className="size-1.5 rounded-full bg-[var(--home-ok)]" aria-hidden />
            {t("1С · обновлено в {time}", { time: syncLabel(money.syncedAt, now) })}
          </span>
        ) : null
      } />
  );
}

/** Продажи расходников за месяц: сумма, заказы, средний чек, изменение к прошлому месяцу (рост — хорошо). */
function ConsumablesKpi({ crm, mobile }: { crm: HomeCrm; mobile: boolean }) {
  const t = useT();
  const short = useShort();
  const c = crm.consumables;
  const prev = t(monthsDative[previousMonthIndex(c.month)]);
  return (
    <KpiCard mobile={mobile} icon={Package} title={mobile ? t("Расходники за месяц") : t("Продажи расходников за месяц")} href="/crm/sales" value={short(c.amount, mobile)} unit={t("сум")}
      rows={[
        { label: t("Заказов"), value: `${c.orders}` },
        ...(mobile ? [] : [{ label: t("Средний чек"), value: c.average != null ? short(c.average) : "—" }]),
      ]}
      foot={<ChangeChip change={c.change} upIsGood month={prev} />} />
  );
}

function KpiSkeleton() {
  return (
    <div aria-hidden className={`${card} flex min-h-[176px] flex-col gap-3 p-5`}>
      <span className="flex items-center gap-2">
        <Sk className="size-7 rounded-lg" />
        <Sk className="h-3.5 w-28" />
      </span>
      <Sk className="h-7 w-32" />
      <Sk className="h-2 w-full rounded-full" />
      <Sk className="h-3 w-3/4" />
      <Sk className="h-3 w-1/2" />
    </div>
  );
}

/**
 * Ряд показателей. Десктоп — пять карточек одной высоты (долг, воронка, закрытие месяца, деньги 1С, расходники); телефон — 2×2 (долг, деньги,
 * воронка, расходники). Карточка без права или без 1С не рисуется — остальные делят ряд поровну.
 */
export function Kpis({
  crm,
  money,
  mobile,
  now,
}: {
  crm: BlockState<HomeCrm> | null;
  money: BlockState<HomeMoney> | null;
  mobile: boolean;
  now: Date;
}) {
  const t = useT();
  const cells: ReactNode[] = [];
  const crmCells = (render: (data: HomeCrm) => ReactNode, key: string) => {
    if (!crm) return;
    if (crm.data) cells.push(<div key={key} className="grid">{render(crm.data)}</div>);
    else if (!crm.error) cells.push(<KpiSkeleton key={key} />);
  };
  const cash = () => {
    if (!money) return;
    if (money.data) {
      if (money.data.connected) cells.push(<div key="cash" className="grid"><CashKpi money={money.data} mobile={mobile} now={now} /></div>);
    } else if (money.error) cells.push(<BlockError key="cash" section={t("Финансы")} onRetry={money.retry} />);
    else cells.push(<KpiSkeleton key="cash" />);
  };
  const crmError = crm?.error && !crm.data ? <BlockError key="crm-error" section="CRM" onRetry={crm.retry} className={mobile ? "col-span-2" : ""} /> : null;

  if (mobile) {
    crmCells((d) => <DebtKpi crm={d} mobile />, "debt");
    cash();
    crmCells((d) => <FunnelKpi crm={d} mobile />, "funnel");
    crmCells((d) => <ConsumablesKpi crm={d} mobile />, "consumables");
    if (crmError) cells.push(crmError);
    if (cells.length === 0) return null;
    // Нечётное число карточек — последняя на всю ширину: ряд не ломается, дыры нет.
    return <div className="grid grid-cols-2 gap-3 [&>*:last-child:nth-child(odd)]:col-span-2">{cells}</div>;
  }

  crmCells((d) => <DebtKpi crm={d} mobile={false} />, "debt");
  crmCells((d) => <FunnelKpi crm={d} mobile={false} />, "funnel");
  crmCells((d) => <ClosingKpi crm={d} />, "closing");
  if (crmError) cells.push(crmError);
  cash();
  crmCells((d) => <ConsumablesKpi crm={d} mobile={false} />, "consumables");
  if (cells.length === 0) return null;
  return (
    <div className="grid grid-cols-2 gap-4 lg:grid-cols-3 xl:grid-cols-[repeat(var(--cols),minmax(0,1fr))] xl:gap-5" style={{ "--cols": cells.length } as CSSProperties}>
      {cells}
    </div>
  );
}

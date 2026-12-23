"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState, useTransition, type ReactNode } from "react";
import {
  AlertTriangle,
  ArrowRight,
  ChartNoAxesColumn,
  Check,
  ChevronDown,
  ChevronRight,
  Download,
  Funnel,
  ListChecks,
  Percent,
  Plus,
  Trophy,
  Users,
  Wallet,
  type LucideIcon,
} from "lucide-react";
import { useLocale, useT } from "@/i18n/client";
import { formatDate, type T } from "@/i18n/core";
import { plural } from "@/lib/format";
import {
  clientHref,
  clientStatusLabels,
  dateLabel,
  dealHref,
  money,
  moneyList,
  stageLabels,
  sum,
  warrantyLabels,
  type ClientStatus,
  type Dashboard,
  type DebtRow,
  type FormData,
  type Money,
  type StageSum,
} from "@/lib/crm";
import { amountIn, compactAmount, currenciesOf, debtSplit, initials, niceScale, revenueSeries, stageBars, statusShares, yearsOf } from "@/lib/crm-overview";
import { ClientFormSheet } from "./CrmForms";
import { ActivityItem } from "./CrmLists";
import { OverviewBlocksSkeleton, overviewBody, overviewCard, overviewFrame } from "./CrmOverviewSkeleton";

/*
 * «Обзор CRM» (ТЗ редизайна): шапка с годом, экспортом и новым клиентом; ряд показателей (долг клиентов и панель из четырёх колонок); воронка по
 * этапам и клиенты; долги клиентов и выручка по месяцам; ниже — мои шаги, платежи клиентов, менеджеры и гарантии. Только содержимое под
 * верхней строкой приложения: её разметка и стили не меняются. Палитра — CrmPalette.module.css (класс на корне содержимого).
 * Телефон (< 768): одна колонка в порядке ТЗ — долг, показатели 2×2, долги списком, воронка, клиенты, выручка; порядок задают order-*,
 * ряды десктопа там — display: contents.
 */

const STAGE_COLORS = ["var(--ov-stage-1)", "var(--ov-stage-2)", "var(--ov-stage-3)", "var(--ov-stage-4)"];
const STATUS_COLORS: Record<string, string> = {
  Lead: "var(--ov-status-lead)",
  Active: "var(--ov-status-active)",
  Sleeping: "var(--ov-status-sleeping)",
  Lost: "var(--ov-status-lost)",
};

const link = "inline-flex items-center gap-1 rounded text-sm font-medium text-[var(--ov-link)] hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent";
const focusRing = "outline-none focus-visible:ring-2 focus-visible:ring-accent focus-visible:ring-offset-2 focus-visible:ring-offset-[var(--ov-bg)]";
const secondaryButton = `inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3.5 text-sm font-medium text-ink hover:bg-muted ${focusRing}`;

const dealsWord = (t: T, n: number) => t(plural(n, ["сделка", "сделки", "сделок"]));
const dealsLabel = (t: T, n: number) => `${n} ${dealsWord(t, n)}`;

/** Ссылка «Все … →» в шапке карточки. */
function MoreLink({ href, children, className = "" }: { href: string; children: ReactNode; className?: string }) {
  return (
    <Link href={href} className={`${link} ${className}`}>
      {children}
      <ArrowRight className="size-3.5" aria-hidden />
    </Link>
  );
}

/** Карточка блока: шапка (название, серый бейдж, справа — действия) и содержимое на всю высоту. */
function Card({ title, badge, badgeClass = "", action, children, className = "", id }: { title: string; badge?: ReactNode; badgeClass?: string; action?: ReactNode; children: ReactNode; className?: string; id?: string }) {
  return (
    <section aria-labelledby={id} className={`${overviewCard} flex min-w-0 flex-col overflow-hidden ${className}`}>
      <header className="flex min-h-[52px] flex-wrap items-center gap-x-3 gap-y-2 border-b border-[var(--ov-divider)] px-5 py-3 md:min-h-14 md:px-6">
        <h2 id={id} className="text-[16px] font-semibold tracking-[-0.1px] text-ink">
          {title}
        </h2>
        {badge != null && <span className={`rounded-full bg-muted px-2 py-0.5 text-xs font-medium tabular-nums text-ink-2 ${badgeClass}`}>{badge}</span>}
        {action && <div className="ml-auto flex items-center gap-3">{action}</div>}
      </header>
      <div className="flex min-h-0 flex-1 flex-col">{children}</div>
    </section>
  );
}

/** Пусто: иконка в сером квадрате, заголовок, пояснение и действие — по центру карточки. */
function EmptyState({ icon: Icon, title, text, action }: { icon: LucideIcon; title: string; text?: ReactNode; action?: ReactNode }) {
  return (
    <div className="flex flex-1 flex-col items-center justify-center px-6 py-10 text-center">
      <span className="grid size-11 place-items-center rounded-xl bg-muted text-ink-3">
        <Icon className="size-5" aria-hidden />
      </span>
      <p className="mt-4 text-[15px] font-semibold text-ink">{title}</p>
      {text && <p className="mt-1.5 max-w-[340px] text-sm leading-relaxed text-ink-2">{text}</p>}
      {action && <div className="mt-5">{action}</div>}
    </div>
  );
}

// ---------- Шапка ----------

function YearSegments({ year, years, onYear }: { year: number; years: number[]; onYear: (y: number) => void }) {
  const t = useT();
  return (
    <div role="group" aria-label={t("Год")} className="inline-flex h-9 items-center rounded-[10px] bg-[var(--ov-segment)] p-[3px]">
      {years.map((y) => (
        <button
          key={y}
          type="button"
          aria-pressed={y === year}
          onClick={() => onYear(y)}
          className={`h-[30px] rounded-[8px] px-3.5 text-sm font-medium tabular-nums transition-colors ${focusRing} ${
            y === year ? "bg-[var(--ov-segment-active)] text-ink shadow-[var(--ov-segment-shadow)]" : "text-ink-2 hover:text-ink"
          }`}
        >
          {y}
        </button>
      ))}
    </div>
  );
}

function YearSelect({ year, years, onYear }: { year: number; years: number[]; onYear: (y: number) => void }) {
  const t = useT();
  return (
    <div className="relative">
      <select
        aria-label={t("Год")}
        value={year}
        onChange={(e) => onYear(Number(e.target.value))}
        className={`h-10 appearance-none rounded-xl border border-line bg-surface pl-3.5 pr-9 text-[15px] font-semibold tabular-nums text-ink ${focusRing}`}
      >
        {[...years].reverse().map((y) => (
          <option key={y} value={y}>
            {y}
          </option>
        ))}
      </select>
      <ChevronDown className="pointer-events-none absolute right-3 top-1/2 size-4 -translate-y-1/2 text-ink-2" aria-hidden />
    </div>
  );
}

function NewClient({ form }: { form: FormData }) {
  const t = useT();
  const [open, setOpen] = useState(false);
  return (
    <>
      <button
        type="button"
        onClick={() => setOpen(true)}
        className={`inline-flex h-9 items-center gap-1.5 rounded-lg bg-accent px-3.5 text-sm font-semibold text-white hover:bg-[var(--ov-accent-hover)] ${focusRing}`}
      >
        <Plus className="size-4" aria-hidden />
        {t("Новый клиент")}
      </button>
      <ClientFormSheet open={open} onClose={() => setOpen(false)} form={form} client={null} />
    </>
  );
}

function OverviewHeader({ year, years, onYear, form }: { year: number; years: number[]; onYear: (y: number) => void; form: FormData }) {
  const t = useT();
  return (
    <>
      <header className="flex flex-wrap items-center justify-between gap-x-6 gap-y-4 md:items-end">
        <div className="min-w-0">
          <nav aria-label={t("Навигация")} className="mb-2 flex items-center gap-1.5 text-xs text-ink-3 max-lg:hidden">
            <Link href="/" className="rounded hover:text-ink">
              OneBase
            </Link>
            <span aria-hidden>/</span>
            <span className="text-ink-2">{t("CRM")}</span>
          </nav>
          <h1 className="text-[24px] font-semibold leading-tight tracking-[-0.5px] text-ink md:text-[28px]">{t("Обзор CRM")}</h1>
          <p className="mt-1.5 text-sm text-ink-2 max-md:hidden">{t("Клиенты, сделки, долги и следующие шаги за выбранный год")}</p>
        </div>
        <div className="flex items-center gap-3">
          <div className="max-md:hidden">
            <YearSegments year={year} years={years} onYear={onYear} />
          </div>
          <a href={`/bff/api/crm/dashboard/xlsx?year=${year}`} download className={`${secondaryButton} max-md:hidden`}>
            <Download className="size-4" aria-hidden />
            {t("Экспорт")}
          </a>
          <NewClient form={form} />
        </div>
      </header>
      <div className="-my-1 flex items-center justify-between gap-3 md:hidden">
        <span className="text-sm text-ink-2">{t("Показатели за год")}</span>
        <YearSelect year={year} years={years} onYear={onYear} />
      </div>
    </>
  );
}

// ---------- Долг клиентов и показатели ----------

function DebtCard({ data }: { data: Dashboard }) {
  const t = useT();
  const r = data.receivables;
  const split = debtSplit(r.debt, r.overdue);
  const bar = t("Просрочено {p}% — {a} сум; в срок {b} сум", { p: split.overduePct, a: sum(split.overdue), b: sum(split.onTime) });
  return (
    <Link href="/crm/debts" className={`${overviewCard} flex min-w-0 flex-col p-5 transition-colors hover:border-line-strong md:p-6 ${focusRing}`}>
      <div className="flex items-center gap-2.5">
        <span className="grid size-8 shrink-0 place-items-center rounded-lg bg-bad-soft text-[var(--ov-bad-ink)]">
          <Wallet className="size-4" aria-hidden />
        </span>
        <span className="text-[15px] font-medium text-ink-2">
          {t("Долг клиентов")}
          <span className="md:hidden">, {t("сум")}</span>
        </span>
        <span className={`${link} ml-auto max-md:hidden`}>
          {t("Все долги")}
          <ArrowRight className="size-3.5" aria-hidden />
        </span>
        <ChevronRight className="ml-auto size-5 text-ink-3 md:hidden" aria-hidden />
      </div>
      <div className="mt-5 flex items-baseline gap-2 md:mb-6 md:mt-6">
        <span className="text-[30px] font-semibold leading-none tracking-[-0.8px] tabular-nums text-ink md:text-[34px]">{sum(r.debt)}</span>
        <span className="text-[15px] text-ink-3 max-md:hidden">{t("сум")}</span>
      </div>
      {r.debtors > 0 && (
        <p className="-mt-3 mb-6 text-[13px] text-ink-3 max-md:hidden">
          {r.debtors} {t(plural(r.debtors, ["клиент с долгом", "клиента с долгом", "клиентов с долгом"]))}
          {r.overdueDebtors != null && ` · ${t("с просрочкой: {n}", { n: r.overdueDebtors })}`}
        </p>
      )}
      {r.debt > 0 ? (
        <>
          <div role="img" aria-label={bar} className="mt-5 flex h-2 gap-1 md:mt-auto">
            {split.overdue > 0 && <span className="h-full rounded-full bg-bad" style={{ width: `${split.barPct}%` }} />}
            {split.onTime > 0 && <span className="h-full min-w-1 flex-1 rounded-full bg-[var(--ov-ontime)]" />}
          </div>
          <div className="mt-4 flex items-end justify-between gap-4">
            <div className="min-w-0">
              <div className="flex items-center gap-1.5 text-[13px] text-ink-2">
                <span className="size-2 shrink-0 rounded-full bg-bad" aria-hidden />
                {t("Просрочено")} · {split.overduePct}%
              </div>
              <div className={`mt-1 text-lg font-semibold tabular-nums ${split.overdue > 0 ? "text-bad" : "text-ink-3"}`}>{sum(split.overdue)}</div>
            </div>
            <div className="min-w-0 text-right">
              <div className="flex items-center justify-end gap-1.5 text-[13px] text-ink-2">
                <span className="size-2 shrink-0 rounded-full bg-[var(--ov-ontime)]" aria-hidden />
                {t("В срок")}
              </div>
              <div className="mt-1 text-lg font-semibold tabular-nums text-ink">{sum(split.onTime)}</div>
            </div>
          </div>
        </>
      ) : (
        <div className="mt-auto pt-6">
          <span className="inline-flex items-center gap-1.5 rounded-full bg-ok-soft px-2.5 py-1 text-xs font-medium text-[var(--ov-ok-ink)]">
            <Check className="size-3.5" aria-hidden />
            {t("Долгов нет")}
          </span>
        </div>
      )}
    </Link>
  );
}

/** Суммы колонки показателя: первая валюта крупно, остальные — строкой ниже; на телефоне большие — коротко («1,7 млрд UZS»). */
function Amounts({ items }: { items: Money[] }) {
  const t = useT();
  const units = { bn: t("млрд"), mn: t("млн") };
  if (items.length === 0) return <div className="text-[20px] font-semibold leading-tight text-ink md:text-[22px]">—</div>;
  const [first, ...rest] = items;
  return (
    <>
      <div className="text-[19px] font-semibold leading-tight tracking-[-0.3px] tabular-nums text-ink md:text-[22px]">
        <span className="md:hidden">{`${compactAmount(first.amount, units)} ${first.currency}`}</span>
        <span className="max-md:hidden">
          {sum(first.amount)} <span className="inline-block text-[15px] font-medium tracking-normal text-ink-3">{first.currency}</span>
        </span>
      </div>
      {rest.map((m) => (
        <div key={m.currency} className="mt-1 text-[14px] tabular-nums text-ink-2 md:text-[15px]">
          <span className="md:hidden">{`${compactAmount(m.amount, units)} ${m.currency}`}</span>
          <span className="max-md:hidden">{money(m.amount, m.currency)}</span>
        </div>
      ))}
    </>
  );
}

/** Колонка панели показателей (на телефоне — карточка сетки 2×2): значок и подпись, значение, подпись внизу; со ссылкой — вся кликабельна. */
function KpiCell({ icon: Icon, label, href, children, foot }: { icon: LucideIcon; label: ReactNode; href?: string; children: ReactNode; foot?: ReactNode }) {
  const box = `flex min-w-0 flex-col bg-surface p-4 max-md:min-h-[150px] max-md:rounded-2xl max-md:border max-md:border-line md:p-5 @min-[880px]:p-6`;
  const body = (
    <>
      <div className="flex items-center gap-2 text-[13px] font-medium text-ink-2 md:text-sm">
        <Icon className="size-4 shrink-0 text-ink-3" aria-hidden />
        <span className="min-w-0 truncate">{label}</span>
      </div>
      <div className="mt-3 @min-[880px]:mt-4">{children}</div>
      {foot && <div className="mt-auto pt-3 text-xs text-ink-3 md:text-[13px] @min-[880px]:pt-4">{foot}</div>}
    </>
  );
  return href ? (
    <Link href={href} className={`${box} transition-colors hover:bg-[var(--ov-head)] ${focusRing} focus-visible:ring-offset-0`}>
      {body}
    </Link>
  ) : (
    <div className={box}>{body}</div>
  );
}

function KpiPanel({ data }: { data: Dashboard }) {
  const t = useT();
  const calm = data.overdueSteps === 0 && data.todaySteps === 0;
  return (
    <div className="@container min-w-0">
    <div className="grid h-full grid-cols-2 gap-2.5 md:gap-px md:overflow-hidden md:rounded-xl md:border md:border-line md:bg-line @min-[880px]:grid-cols-4">
      <KpiCell icon={Funnel} label={t("Воронка")} href="/crm/deals"
        foot={`${data.openDeals} ${t(plural(data.openDeals, ["открытая сделка", "открытые сделки", "открытых сделок"]))}`}>
        <Amounts items={data.pipeline} />
      </KpiCell>
      <KpiCell icon={Percent} label={<><span className="max-md:hidden">{t("С учётом вероятности")}</span><span className="md:hidden">{t("С вероятностью")}</span></>}
        foot={t("сумма × вероятность этапа")}>
        <Amounts items={data.weighted} />
      </KpiCell>
      <KpiCell icon={Trophy} label={<><span className="max-md:hidden">{t("Выиграно за {year}", { year: data.year })}</span><span className="md:hidden">{t("Выиграно за год")}</span></>}
        href={`/crm/deals?view=table&stage=won&year=${data.year}`}
        foot={`${dealsLabel(t, data.wonDeals)} · ${t("комиссия")} ${moneyList(data.wonCommission)}`}>
        <Amounts items={data.won} />
      </KpiCell>
      <KpiCell icon={ListChecks} label={t("Мои шаги")} href="/crm/activities"
        foot={
          calm ? (
            <span className="inline-flex items-center gap-1.5 rounded-full bg-ok-soft px-2.5 py-1 text-xs font-medium text-[var(--ov-ok-ink)]">
              <Check className="size-3.5" aria-hidden />
              {t("Всё под контролем")}
            </span>
          ) : data.overdueSteps > 0 ? (
            <span className="inline-flex items-center gap-1.5 rounded-full bg-bad-soft px-2.5 py-1 text-xs font-medium text-[var(--ov-bad-ink)]">
              <AlertTriangle className="size-3.5" aria-hidden />
              {t("Просрочено шагов: {n}", { n: data.overdueSteps })}
            </span>
          ) : (
            <span className="inline-flex items-center gap-1.5 rounded-full bg-accent-soft px-2.5 py-1 text-xs font-medium text-[var(--ov-link)]">
              {t("Шагов на сегодня: {n}", { n: data.todaySteps })}
            </span>
          )
        }>
        <div className={`text-[19px] font-semibold leading-tight tracking-[-0.3px] tabular-nums md:text-[22px] ${data.overdueSteps > 0 ? "text-bad" : "text-ink"}`}>
          {t("{n} просрочено", { n: data.overdueSteps })}
        </div>
        <div className="mt-1 text-[14px] tabular-nums text-ink-2 md:text-[15px]">{t("{n} на сегодня", { n: data.todaySteps })}</div>
      </KpiCell>
    </div>
    </div>
  );
}

// ---------- Воронка по этапам ----------

/** Сумма в ячейке воронки: ноль — приглушённым цветом. */
const zeroTone = (value: number) => (value === 0 ? "text-ink-3" : "text-ink");

function StageBar({ width, color, label, className = "" }: { width: number; color: string; label: string; className?: string }) {
  return (
    <span role="img" aria-label={label} className={`block h-2 overflow-hidden rounded-full bg-[var(--ov-track)] ${className}`}>
      <span className="block h-full rounded-full" style={{ width: `${width}%`, background: color }} />
    </span>
  );
}

function FunnelCard({ data, className }: { data: Dashboard; className?: string }) {
  const t = useT();
  const units = { bn: t("млрд"), mn: t("млн") };
  const stages = data.stages;
  const currencies = currenciesOf([data.pipeline, data.weighted, ...stages.flatMap((s) => [s.amount, s.weighted])]);
  const widths = stageBars(stages);
  const color = (i: number) => STAGE_COLORS[Math.min(STAGE_COLORS.length - 1, Math.round((i * (STAGE_COLORS.length - 1)) / Math.max(1, stages.length - 1)))];
  const barLabel = (s: StageSum) => `${t(stageLabels[s.stage])}: ${dealsLabel(t, s.deals)}`;
  // Колонки таблицы: этап, сделки и по столбцу на валюту (в стиле — набор валют приходит с данными). Строки — подсетки общей сетки,
  // поэтому суммы стоят ровно друг под другом; строки этапов делят высоту карточки поровну.
  const cols = "col-span-full grid grid-cols-subgrid items-center px-6";
  const grid = {
    gridTemplateColumns: ["minmax(136px,1fr)", "minmax(96px,212px)", ...currencies.map(() => "max-content")].join(" "),
    gridTemplateRows: `44px repeat(${stages.length}, minmax(64px, 1fr)) minmax(60px, auto)`,
  };
  const empty = data.openDeals === 0;
  return (
    <Card id="ov-funnel" title={t("Воронка по этапам")}
      badge={<><span className="max-md:hidden">{dealsLabel(t, data.openDeals)}</span><span className="md:hidden">{data.openDeals}</span></>}
      action={<MoreLink href="/crm/deals"><span className="max-md:hidden">{t("Все сделки")}</span><span className="md:hidden">{t("Сделки")}</span></MoreLink>}
      className={className}>
      {empty ? (
        <EmptyState icon={Funnel} title={t("Открытых сделок нет")} text={t("Сделки на этапах от лида до переговоров появятся здесь.")} />
      ) : (
        <>
          {/* Десктоп и планшет: таблица, строки этапов делят высоту карточки поровну. */}
          <div role="table" aria-label={t("Воронка по этапам")} style={grid} className="grid flex-1 gap-x-4 max-md:hidden">
            <div role="row" className={`${cols} border-b border-[var(--ov-divider)] bg-[var(--ov-head)] text-[13px] text-ink-3`}>
              <span role="columnheader">{t("Этап")}</span>
              <span role="columnheader">{t("Сделки")}</span>
              {currencies.map((c) => (
                <span key={c} role="columnheader" className="text-right">
                  {t("Сумма, {c}", { c })}
                </span>
              ))}
            </div>
            {stages.map((s, i) => (
              <div key={s.stage} role="row" className={`${cols} border-b border-[var(--ov-divider)] py-3`}>
                <span role="cell" className="flex min-w-0 items-center gap-3">
                  <span className="grid size-6 shrink-0 place-items-center rounded-full bg-accent-soft text-xs font-semibold tabular-nums text-[var(--ov-link)]" aria-hidden>
                    {i + 1}
                  </span>
                  <Link href={`/crm/deals?view=table&stage=${s.stage}`} className="truncate rounded text-[15px] text-ink hover:text-[var(--ov-link)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
                    {t(stageLabels[s.stage])}
                  </Link>
                </span>
                <span role="cell" className="flex min-w-0 items-center gap-3">
                  <StageBar width={widths[i]} color={color(i)} label={barLabel(s)} className="w-[170px] min-w-0 shrink" />
                  <span className="text-[15px] font-semibold tabular-nums text-ink">{s.deals}</span>
                </span>
                {currencies.map((c) => {
                  const amount = amountIn(s.amount, c);
                  const weighted = amountIn(s.weighted, c);
                  return (
                    <span key={c} role="cell" className="text-right">
                      <span className={`block text-sm tabular-nums ${zeroTone(amount)}`}>{sum(amount)}</span>
                      <span className="mt-0.5 block text-xs tabular-nums text-ink-3">{t("с вер. {v}", { v: sum(weighted) })}</span>
                    </span>
                  );
                })}
              </div>
            ))}
            <div role="row" className={`${cols} bg-[var(--ov-head)] py-3`}>
              <span role="cell" className="text-sm text-ink-2">
                {t("Итого открытых")}
              </span>
              <span role="cell" className="text-sm font-semibold text-ink">
                {dealsLabel(t, data.openDeals)}
              </span>
              {currencies.map((c) => (
                <span key={c} role="cell" className="text-right">
                  <span className={`block text-sm font-semibold tabular-nums ${amountIn(data.pipeline, c) === 0 ? "text-ink-3" : "text-ink"}`}>{sum(amountIn(data.pipeline, c))}</span>
                  <span className="mt-0.5 block text-xs tabular-nums text-ink-3">{t("с вер. {v}", { v: sum(amountIn(data.weighted, c)) })}</span>
                </span>
              ))}
            </div>
          </div>

          {/* Телефон: этап в две строки — название и сумма, ниже полоса, «N сд.» и «вер.: X». */}
          <ul className="divide-y divide-[var(--ov-divider)] md:hidden">
            {stages.map((s, i) => {
              const amounts = currencies.map((c) => `${compactAmount(amountIn(s.amount, c), units)} ${c}`).join(" · ");
              const weighted = currencies.filter((c) => amountIn(s.weighted, c) !== 0).map((c) => `${compactAmount(amountIn(s.weighted, c), units)} ${c}`);
              return (
                <li key={s.stage}>
                  <Link href={`/crm/deals?view=table&stage=${s.stage}`} className={`block px-5 py-3.5 ${focusRing} focus-visible:ring-offset-0`}>
                    <span className="flex items-baseline justify-between gap-3">
                      <span className="text-[15px] font-medium text-ink">{t(stageLabels[s.stage])}</span>
                      <span className="text-right text-[14px] tabular-nums text-ink">{amounts || "—"}</span>
                    </span>
                    <span className="mt-2.5 flex items-center gap-3">
                      <StageBar width={widths[i]} color={color(i)} label={barLabel(s)} className="w-[46%] shrink-0" />
                      <span className="text-[14px] font-semibold tabular-nums text-ink">{t("{n} сд.", { n: s.deals })}</span>
                      <span className="ml-auto truncate text-xs tabular-nums text-ink-3">{t("вер.: {v}", { v: weighted.length ? weighted.join(" · ") : "0" })}</span>
                    </span>
                  </Link>
                </li>
              );
            })}
          </ul>
        </>
      )}
    </Card>
  );
}

// ---------- Клиенты ----------

function ClientsCard({ data, className }: { data: Dashboard; className?: string }) {
  const t = useT();
  const rows = statusShares(data.clientsByStatus, data.clients);
  const statusLabel = (name: string) => t(clientStatusLabels[name as ClientStatus] ?? name);
  const barLabel = rows.map((r) => `${statusLabel(r.name)} ${r.count} (${r.label})`).join(", ");
  const lossMax = Math.max(1, ...data.lossReasons.map((l) => l.count));
  const wonMax = Math.max(1, ...data.wonByDirection.map((l) => l.count));
  return (
    <Card id="ov-clients" title={t("Клиенты")} badge={data.clients} badgeClass="md:hidden"
      action={<MoreLink href="/crm/clients"><span className="max-md:hidden">{t("Все клиенты")}</span><span className="md:hidden">{t("Все")}</span></MoreLink>}
      className={className}>
      {data.clients === 0 ? (
        <EmptyState icon={Users} title={t("Клиентов пока нет")} text={t("Добавьте первого клиента кнопкой «Новый клиент» или загрузите таблицу.")} />
      ) : (
        <div className="flex flex-1 flex-col px-5 py-5 md:px-6 md:py-6">
          <div className="flex items-baseline gap-2.5 max-md:hidden">
            <span className="text-[44px] font-semibold leading-none tracking-[-1.2px] tabular-nums text-ink">{data.clients}</span>
            <span className="text-[15px] text-ink-2">{t(plural(data.clients, ["клиент в базе", "клиента в базе", "клиентов в базе"]))}</span>
          </div>
          <div role="img" aria-label={barLabel} className="flex h-2.5 gap-0.5 md:mt-5">
            {rows.filter((r) => r.count > 0).map((r) => (
              <span key={r.name} className="h-full min-w-1 rounded-full" style={{ flexGrow: r.count, flexBasis: 0, background: STATUS_COLORS[r.name] ?? "var(--ov-track)" }} />
            ))}
          </div>
          <ul className="mt-4 grid gap-y-2.5 md:mt-5 md:gap-y-3">
            {rows.map((r) => (
              <li key={r.name} className="flex items-center gap-2.5 text-[14px] md:text-[15px]">
                <span className="size-2.5 shrink-0 rounded-[3px]" style={{ background: STATUS_COLORS[r.name] ?? "var(--ov-track)" }} aria-hidden />
                <Link href={`/crm/clients?status=${r.name}`} className="min-w-0 truncate rounded text-ink-2 hover:text-[var(--ov-link)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
                  {statusLabel(r.name)}
                </Link>
                <span className="ml-auto w-12 text-right text-[13px] tabular-nums text-ink-3">{r.label}</span>
                <span className="w-12 text-right font-semibold tabular-nums text-ink">{r.count}</span>
              </li>
            ))}
          </ul>

          <div className="mt-5 border-t border-[var(--ov-divider)] pt-5 md:mt-auto">
            <div className="flex items-baseline justify-between gap-3">
              <h3 className="text-[15px] font-semibold text-ink">{t("Причины проигрыша")}</h3>
              <span className="text-[13px] text-ink-3">{dealsLabel(t, data.lostDeals)}</span>
            </div>
            {data.lostDeals === 0 ? (
              <p className="mt-2 text-sm text-ink-3">{t("Проигранных сделок за {year} год нет.", { year: data.year })}</p>
            ) : (
              <ul className="mt-3 space-y-2.5">
                {data.lossReasons.map((l) => {
                  const name = l.name || t("Причина не выбрана");
                  return (
                    <li key={l.name} className="grid grid-cols-[minmax(0,1fr)_64px_28px] items-center gap-3 text-[14px] md:grid-cols-[minmax(0,1fr)_minmax(80px,42%)_28px] md:text-[15px]">
                      <span className="truncate text-ink-2">{name}</span>
                      <span role="img" aria-label={`${name}: ${dealsLabel(t, l.count)}`} className="block h-1.5 overflow-hidden rounded-full bg-[var(--ov-track)]">
                        <span className="block h-full rounded-full bg-[var(--ov-loss)]" style={{ width: `${(l.count / lossMax) * 100}%` }} />
                      </span>
                      <span className="text-right font-semibold tabular-nums text-ink">{l.count}</span>
                    </li>
                  );
                })}
              </ul>
            )}
            {data.wonByDirection.length > 0 && (
              <>
                <h3 className="mt-5 text-[15px] font-semibold text-ink">{t("Выиграно по направлениям")}</h3>
                <ul className="mt-3 space-y-2.5">
                  {data.wonByDirection.map((d) => {
                    const name = d.name || t("Без направления");
                    return (
                      <li key={d.name} className="grid grid-cols-[minmax(0,1fr)_64px_28px] items-center gap-3 text-[14px] md:grid-cols-[minmax(0,1fr)_minmax(80px,42%)_28px] md:text-[15px]">
                        <span className="truncate text-ink-2">{name}</span>
                        <span role="img" aria-label={`${name}: ${dealsLabel(t, d.count)}`} className="block h-1.5 overflow-hidden rounded-full bg-[var(--ov-track)]">
                          <span className="block h-full rounded-full bg-accent" style={{ width: `${(d.count / wonMax) * 100}%` }} />
                        </span>
                        <span className="text-right font-semibold tabular-nums text-ink">{d.count}</span>
                      </li>
                    );
                  })}
                </ul>
              </>
            )}
          </div>
        </div>
      )}
    </Card>
  );
}

// ---------- Долги клиентов ----------

function Avatar({ name, late, size }: { name: string; late: boolean; size: "sm" | "lg" }) {
  return (
    <span
      aria-hidden
      className={`grid shrink-0 place-items-center rounded-lg font-semibold ${size === "sm" ? "size-7 text-[11px]" : "size-[34px] text-xs"} ${
        late ? "bg-bad-soft text-[var(--ov-bad-ink)]" : "bg-muted text-ink-2"
      }`}
    >
      {initials(name)}
    </span>
  );
}

function DebtsCard({ data, className }: { data: Dashboard; className?: string }) {
  const t = useT();
  const r = data.receivables;
  const [filter, setFilter] = useState<"all" | "overdue">("all");
  const [more, setMore] = useState(false);
  const overdueCount = r.overdueDebtors ?? r.top.filter((x) => x.overdue > 0).length;
  const source = filter === "overdue" ? (r.topOverdue ?? r.top.filter((x) => x.overdue > 0)) : r.top;
  const rows = [...source].sort((a, b) => b.debt - a.debt);
  const total = filter === "overdue" ? overdueCount : r.debtors;
  const allHref = filter === "overdue" ? "/crm/debts?overdue=true" : "/crm/debts";
  const shown = more ? r.top : r.top.slice(0, 6);
  const share = (x: DebtRow) => (x.debt > 0 ? Math.min(100, Math.round((x.overdue / x.debt) * 100)) : 0);
  return (
    <Card id="ov-debts" title={t("Долги клиентов")} badge={r.debtors} badgeClass="md:hidden"
      action={
        <>
          {r.debtors > 0 && (
            <div role="group" aria-label={t("Какие долги показать")} className="inline-flex items-center rounded-[9px] bg-[var(--ov-segment)] p-[3px] max-md:hidden">
              {(
                [
                  ["all", `${t("Все")} · ${r.debtors}`],
                  ["overdue", `${t("С просрочкой")} · ${overdueCount}`],
                ] as const
              ).map(([key, label]) => (
                <button key={key} type="button" aria-pressed={filter === key} onClick={() => setFilter(key)}
                  className={`h-7 rounded-[7px] px-3 text-[13px] font-medium tabular-nums transition-colors ${focusRing} ${
                    filter === key ? "bg-[var(--ov-segment-active)] text-ink shadow-[var(--ov-segment-shadow)]" : "text-ink-2 hover:text-ink"
                  }`}>
                  {label}
                </button>
              ))}
            </div>
          )}
          <MoreLink href={allHref}>{t("Все долги")}</MoreLink>
        </>
      }
      className={className}>
      {r.debtors === 0 ? (
        <EmptyState icon={Wallet} title={t("Долгов нет")} text={t("Все клиенты рассчитались за отгрузки.")} />
      ) : (
        <>
          {/* Десктоп и планшет: таблица. */}
          <div className="max-md:hidden">
            {rows.length === 0 ? (
              <EmptyState icon={Check} title={t("Просроченных долгов нет")} text={t("Все долги — в пределах отсрочки.")} />
            ) : (
              <table className="w-full table-fixed border-collapse text-sm">
                <colgroup>
                  <col />
                  <col className="w-[120px]" />
                  <col className="w-[120px]" />
                  <col className="w-[108px] max-lg:hidden" />
                  <col className="w-[116px]" />
                </colgroup>
                <thead>
                  <tr className="bg-[var(--ov-head)] text-[13px] leading-tight text-ink-3">
                    <th scope="col" className="h-11 border-b border-[var(--ov-divider)] pl-6 pr-2 text-left font-normal">{t("Клиент")}</th>
                    <th scope="col" className="border-b border-[var(--ov-divider)] px-2 text-right font-normal">{t("Долг, сум")}</th>
                    <th scope="col" className="border-b border-[var(--ov-divider)] px-2 text-right font-normal">{t("Просрочено")}</th>
                    <th scope="col" className="border-b border-[var(--ov-divider)] pl-4 pr-2 text-left font-normal max-lg:hidden">{t("Доля просрочки")}</th>
                    <th scope="col" className="border-b border-[var(--ov-divider)] pl-2 pr-6 text-right font-normal">{t("Последняя отгрузка")}</th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((x) => {
                    const pct = share(x);
                    return (
                      <tr key={x.client.id} className="h-[50px] border-b border-[var(--ov-divider)] last:border-0 hover:bg-[var(--ov-head)]">
                        <td className="pl-6 pr-2">
                          <span className="flex min-w-0 items-center gap-2.5">
                            <Avatar name={x.client.name} late={x.overdue > 0} size="sm" />
                            <Link href={clientHref(x.client.id)} className="truncate rounded text-[15px] text-ink hover:text-[var(--ov-link)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
                              {x.client.name}
                            </Link>
                          </span>
                        </td>
                        <td className="whitespace-nowrap px-2 text-right text-[14px] tabular-nums text-ink">{sum(x.debt)}</td>
                        <td className={`whitespace-nowrap px-2 text-right text-[14px] tabular-nums ${x.overdue > 0 ? "font-semibold text-bad" : "text-ink-3"}`}>
                          {x.overdue > 0 ? sum(x.overdue) : "—"}
                        </td>
                        <td className="pl-4 pr-2 max-lg:hidden">
                          <span className="flex items-center gap-2">
                            <span role="img" aria-label={t("Доля просрочки: {p}%", { p: pct })} className="block h-1.5 w-12 shrink-0 overflow-hidden rounded-full bg-[var(--ov-track)]">
                              <span className="block h-full rounded-full bg-bad" style={{ width: `${pct}%` }} />
                            </span>
                            <span className={`text-[13px] tabular-nums ${pct > 0 ? "text-bad" : "text-ink-3"}`}>{pct}%</span>
                          </span>
                        </td>
                        <td className="whitespace-nowrap pl-2 pr-6 text-right text-[14px] tabular-nums text-ink-2">{dateLabel(x.lastSale)}</td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            )}
            {total > rows.length && rows.length > 0 && (
              <p className="border-t border-[var(--ov-divider)] px-6 py-3 text-[13px] text-ink-3">
                {t("Показаны {n} крупнейших из {total}.", { n: rows.length, total })}{" "}
                <Link href={allHref} className={link}>{t("Все долги")}</Link>
              </p>
            )}
          </div>

          {/* Телефон: список без таблицы, шесть строк и «Показать ещё». */}
          <ul className="divide-y divide-[var(--ov-divider)] md:hidden">
            {shown.map((x) => (
              <li key={x.client.id}>
                <Link href={clientHref(x.client.id)} className={`flex items-center gap-3 px-5 py-3 ${focusRing} focus-visible:ring-offset-0`}>
                  <Avatar name={x.client.name} late={x.overdue > 0} size="lg" />
                  <span className="min-w-0 flex-1">
                    <span className="block truncate text-[15px] text-ink">{x.client.name}</span>
                    <span className="block text-[13px] tabular-nums text-ink-3">{t("Отгрузка {d}", { d: dateLabel(x.lastSale) })}</span>
                  </span>
                  <span className="shrink-0 text-right">
                    <span className="block text-[15px] font-semibold tabular-nums text-ink">{sum(x.debt)}</span>
                    {x.overdue > 0 ? (
                      <span className="block text-[13px] tabular-nums text-bad">{t("просроч. {v}", { v: sum(x.overdue) })}</span>
                    ) : (
                      <span className="block text-[13px] text-ink-3">{t("без просрочки")}</span>
                    )}
                  </span>
                </Link>
              </li>
            ))}
          </ul>
          {r.top.length > 6 && !more && (
            <button type="button" onClick={() => setMore(true)}
              className={`flex h-12 w-full items-center justify-center gap-1.5 border-t border-[var(--ov-divider)] bg-[var(--ov-head)] text-sm font-medium text-[var(--ov-link)] md:hidden ${focusRing} focus-visible:ring-offset-0`}>
              {t("Показать ещё {n}", { n: r.top.length - 6 })}
              <ChevronDown className="size-4" aria-hidden />
            </button>
          )}
          {more && r.debtors > r.top.length && (
            <Link href="/crm/debts" className={`flex h-12 items-center justify-center gap-1.5 border-t border-[var(--ov-divider)] bg-[var(--ov-head)] text-sm font-medium text-[var(--ov-link)] md:hidden ${focusRing} focus-visible:ring-offset-0`}>
              {t("Все долги: {n}", { n: r.debtors })}
              <ArrowRight className="size-3.5" aria-hidden />
            </Link>
          )}
        </>
      )}
    </Card>
  );
}

// ---------- Выручка по месяцам ----------

function useMonths() {
  const locale = useLocale();
  // По-узбекски — formatDate (Intl браузера узбекских месяцев не знает, «M12»); буква — первая буква месяца, как у Intl на сервере.
  const narrow = new Intl.DateTimeFormat(locale, { month: "narrow", timeZone: "UTC" });
  const uz = locale.startsWith("uz");
  return Array.from({ length: 12 }, (_, i) => {
    const d = new Date(Date.UTC(2026, i, 1));
    const name = formatDate(d, locale, { month: "long", timeZone: "UTC" });
    return { letter: uz ? name.charAt(0).toUpperCase() : narrow.format(d), name };
  });
}

function RevenueCard({ data, className }: { data: Dashboard; className?: string }) {
  const t = useT();
  const months = useMonths();
  const units = { bn: t("млрд"), mn: t("млн") };
  const currencies = currenciesOf(data.revenue.map((m) => m.amount));
  const [picked, setPicked] = useState<string | null>(null);
  const currency = picked && currencies.includes(picked) ? picked : currencies[0];
  const series = currency ? revenueSeries(data.revenue, data.year, currency) : [];
  const hasData = series.some((m) => m.amount > 0);
  const negotiation = data.stages.find((s) => s.stage === "Negotiation")?.deals ?? 0;
  const scale = niceScale(Math.max(0, ...series.map((m) => m.amount)));
  const total = series.reduce((s, m) => s + m.amount, 0);
  const wonHref = `/crm/deals?view=table&stage=won&year=${data.year}`;
  const summary = series.filter((m) => m.amount > 0).map((m) => `${months[m.month - 1].name} — ${money(m.amount, currency!)}`).join("; ");

  const header =
    currencies.length > 1 ? (
      <div role="group" aria-label={t("Валюта")} className="inline-flex items-center rounded-[9px] bg-[var(--ov-segment)] p-[3px]">
        {currencies.map((c) => (
          <button key={c} type="button" aria-pressed={c === currency} onClick={() => setPicked(c)}
            className={`h-7 rounded-[7px] px-2.5 text-[13px] font-medium transition-colors ${focusRing} ${c === currency ? "bg-[var(--ov-segment-active)] text-ink shadow-[var(--ov-segment-shadow)]" : "text-ink-2 hover:text-ink"}`}>
            {c}
          </button>
        ))}
      </div>
    ) : (
      <span className="text-[13px] tabular-nums text-ink-3">{currency ? `${data.year} · ${currency}` : data.year}</span>
    );

  const axis = (
    <div className="grid grid-cols-12 gap-1.5 md:gap-2" aria-hidden>
      {months.map((m, i) => (
        <span key={i} className="text-center text-[12px] text-ink-3">
          {m.letter}
        </span>
      ))}
    </div>
  );

  return (
    <>
      {/* Десктоп и планшет: карточка с графиком или пустым состоянием. */}
      <Card id="ov-revenue" title={t("Выручка по месяцам")} action={header} className={`max-md:hidden ${className ?? ""}`}>
        {hasData ? (
          <div className="flex flex-1 flex-col px-6 pb-5 pt-5">
            <div className="flex items-baseline justify-between gap-3">
              <span className="text-[13px] text-ink-3">{t("Итого за {year}", { year: data.year })}</span>
              <span className="text-lg font-semibold tabular-nums text-ink">{money(total, currency!)}</span>
            </div>
            <div className="mt-4 flex min-h-[220px] flex-1 gap-3">
              <div className="flex flex-col-reverse justify-between pb-6 text-right text-[11px] tabular-nums text-ink-3" aria-hidden>
                {scale.ticks.map((v) => (
                  <span key={v} className="leading-none">
                    {compactAmount(v, units)}
                  </span>
                ))}
              </div>
              <div className="flex min-w-0 flex-1 flex-col">
                <div role="img" aria-label={t("Выручка за {year} год, {c}: {list}", { year: data.year, c: currency!, list: summary })} className="relative flex-1">
                  {scale.ticks.map((v) => (
                    <span key={v} className="absolute inset-x-0 border-t border-dashed border-[var(--ov-axis)]" style={{ bottom: `${(v / scale.top) * 100}%` }} aria-hidden />
                  ))}
                  <div className="absolute inset-0 grid grid-cols-12 items-end gap-1.5 md:gap-2">
                    {series.map((m) => (
                      <span key={m.month} title={`${months[m.month - 1].name}: ${money(m.amount, currency!)} · ${dealsLabel(t, m.deals)}`}
                        className="mx-auto w-full max-w-[26px] rounded-t-[4px] bg-accent" style={{ height: `${(m.amount / scale.top) * 100}%` }} />
                    ))}
                  </div>
                </div>
                <div className="mt-2">{axis}</div>
              </div>
            </div>
          </div>
        ) : (
          <div className="flex flex-1 flex-col">
            <EmptyState icon={ChartNoAxesColumn} title={t("Выигранных сделок за {year} год нет", { year: data.year })}
              text={`${t("Выручка появится здесь, когда сделка дойдёт до этапа «Договор».")} ${
                negotiation > 0 ? t("Сейчас {n} на переговорах.", { n: dealsLabel(t, negotiation) }) : t("Сделок на переговорах сейчас нет.")
              }`}
              action={
                <Link href={negotiation > 0 ? "/crm/deals?view=table&stage=Negotiation" : "/crm/deals"} className={secondaryButton}>
                  {negotiation > 0 ? t("Открыть переговоры") : t("Все сделки")}
                  <ArrowRight className="size-3.5" aria-hidden />
                </Link>
              } />
            <div className="px-6 pb-5">
              <div className="grid grid-cols-12 gap-1.5 md:gap-2" aria-hidden>
                {months.map((_, i) => (
                  <span key={i} className="h-1 rounded-full bg-[var(--ov-axis)]" />
                ))}
              </div>
              <div className="mt-2">{axis}</div>
            </div>
          </div>
        )}
      </Card>

      {/* Телефон: компактная строка — значок, текст (или мини-график) и шеврон. */}
      <Link href={wonHref} className={`${overviewCard} flex items-center gap-4 p-4 md:hidden ${focusRing} ${className ?? ""}`}>
        <span className="grid size-12 shrink-0 place-items-center rounded-xl bg-muted text-ink-3">
          <ChartNoAxesColumn className="size-5" aria-hidden />
        </span>
        <span className="min-w-0 flex-1">
          <span className="block text-[16px] font-semibold text-ink">{t("Выручка по месяцам")}</span>
          {hasData ? (
            <>
              <span className="block text-[13px] tabular-nums text-ink-2">{t("Итого за {year}: {v}", { year: data.year, v: `${compactAmount(total, units)} ${currency}` })}</span>
              <span role="img" aria-label={t("Выручка за {year} год, {c}: {list}", { year: data.year, c: currency!, list: summary })} className="mt-2 flex h-8 items-end gap-[3px]">
                {series.map((m) => (
                  <span key={m.month} className="flex-1 rounded-t-[2px] bg-accent" style={{ height: `${Math.max(m.amount > 0 ? 8 : 3, (m.amount / scale.top) * 100)}%`, opacity: m.amount > 0 ? 1 : 0.25 }} />
                ))}
              </span>
            </>
          ) : (
            <span className="block text-[13px] text-ink-2">{t("Выигранных сделок за {year} год пока нет", { year: data.year })}</span>
          )}
        </span>
        <ChevronRight className="size-5 shrink-0 text-ink-3" aria-hidden />
      </Link>
    </>
  );
}

// ---------- Нижние блоки: шаги, платежи, менеджеры, гарантии ----------

function StepsCard({ data, className }: { data: Dashboard; className?: string }) {
  const t = useT();
  return (
    <Card id="ov-steps" title={t("Мои шаги на неделю")} action={<MoreLink href="/crm/activities?view=week">{t("Все шаги")}</MoreLink>} className={className}>
      {data.mySteps.length === 0 ? (
        <EmptyState icon={ListChecks} title={t("Шагов на ближайшую неделю нет.")} />
      ) : (
        <ul className="divide-y divide-[var(--ov-divider)] px-5 md:px-6">
          {data.mySteps.map((a) => (
            <ActivityItem key={a.id} a={a} showClient />
          ))}
        </ul>
      )}
    </Card>
  );
}

function PaymentsCard({ data, className }: { data: Dashboard; className?: string }) {
  const t = useT();
  return (
    <Card id="ov-payments" title={t("Платежи клиентов на 30 дней")} className={className}>
      {data.paymentsDue.length === 0 ? (
        <EmptyState icon={Wallet} title={t("Платежей к сроку нет.")} />
      ) : (
        <ul className="divide-y divide-[var(--ov-divider)]">
          {data.paymentsDue.map((p, i) => (
            <li key={`${p.dealId}-${p.dueDate}-${i}`} className="flex items-center justify-between gap-3 px-5 py-3 md:px-6">
              <span className="min-w-0">
                <Link href={dealHref(p.dealId)} className="block truncate rounded text-[15px] font-medium text-ink hover:text-[var(--ov-link)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
                  {p.deal}
                </Link>
                <Link href={clientHref(p.client.id)} className="block truncate rounded text-[13px] text-ink-3 hover:text-[var(--ov-link)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
                  {p.client.name}
                </Link>
              </span>
              <span className="shrink-0 text-right">
                <span className="block text-[15px] font-semibold tabular-nums text-ink">{money(p.amount, p.currency)}</span>
                <span className={`flex items-center justify-end gap-1 text-[13px] tabular-nums ${p.overdue ? "text-bad" : "text-ink-3"}`}>
                  {p.overdue && <AlertTriangle className="size-3.5" aria-label={t("Просрочено")} />}
                  {dateLabel(p.dueDate)}
                </span>
              </span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

function ManagersCard({ data, manages, className }: { data: Dashboard; manages: boolean; className?: string }) {
  const t = useT();
  const head = "h-11 border-b border-[var(--ov-divider)] px-3 font-normal whitespace-nowrap";
  const cell = "px-3 text-right text-[15px] tabular-nums";
  const name = (m: Dashboard["managers"][number]) =>
    m.manager ? (
      manages ? (
        <Link href={`/crm/deals?view=table&manager=${m.manager.id}`} className="rounded text-ink hover:text-[var(--ov-link)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
          {m.manager.name}
        </Link>
      ) : (
        <span className="text-ink">{m.manager.name}</span>
      )
    ) : (
      <span className="text-ink-3">{t("Без менеджера")}</span>
    );
  return (
    <Card id="ov-managers" title={t("Менеджеры")} className={className}>
      {data.managers.length === 0 ? (
        <EmptyState icon={ListChecks} title={t("Данных пока нет.")} />
      ) : (
        <>
        {/* Телефон: список — имя, ниже цифры строкой; без прокрутки вбок. */}
        <ul className="divide-y divide-[var(--ov-divider)] md:hidden">
          {data.managers.map((m) => (
            <li key={m.manager?.id ?? "none"} className="px-5 py-3">
              <div className="flex items-baseline justify-between gap-3 text-[15px]">
                <span className="min-w-0 truncate">{name(m)}</span>
                {m.overdueSteps > 0 && <span className="shrink-0 text-[13px] font-semibold tabular-nums text-bad">{t("Просрочено шагов: {n}", { n: m.overdueSteps })}</span>}
              </div>
              <div className="mt-1 text-[13px] tabular-nums text-ink-3">
                {t("Клиенты")} {m.clients} · {t("Открыто")} {m.openDeals} · {t("Выиграно")} {m.wonDeals} · {t("Контакты за 30 дн.")} {m.activities30}
              </div>
              {m.won.length > 0 && <div className="text-[13px] tabular-nums text-ink-3">{moneyList(m.won)}</div>}
            </li>
          ))}
        </ul>
        <div className="overflow-x-auto max-md:hidden">
          <table className="w-full min-w-[560px] border-collapse text-sm">
            <thead>
              <tr className="bg-[var(--ov-head)] text-[13px] text-ink-3">
                <th scope="col" className={`${head} pl-5 text-left md:pl-6`}>{t("Менеджер")}</th>
                <th scope="col" className={`${head} text-right`}>{t("Клиенты")}</th>
                <th scope="col" className={`${head} text-right`}>{t("Открыто")}</th>
                <th scope="col" className={`${head} text-right`}>{t("Выиграно")}</th>
                <th scope="col" className={`${head} text-right`}>{t("Контакты за 30 дн.")}</th>
                <th scope="col" className={`${head} pr-5 text-right md:pr-6`}>{t("Просрочено")}</th>
              </tr>
            </thead>
            <tbody>
              {data.managers.map((m) => (
                <tr key={m.manager?.id ?? "none"} className="border-b border-[var(--ov-divider)] last:border-0">
                  <td className="py-3 pl-5 pr-3 text-[15px] md:pl-6">
                    {name(m)}
                    {m.won.length > 0 && <span className="block text-[13px] tabular-nums text-ink-3">{moneyList(m.won)}</span>}
                  </td>
                  <td className={`${cell} text-ink`}>{m.clients}</td>
                  <td className={`${cell} text-ink`}>{m.openDeals}</td>
                  <td className={`${cell} text-ink`}>{m.wonDeals}</td>
                  <td className={`${cell} text-ink`}>{m.activities30}</td>
                  <td className={`${cell} pr-5 md:pr-6 ${m.overdueSteps > 0 ? "font-semibold text-bad" : "text-ink-3"}`}>{m.overdueSteps}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        </>
      )}
    </Card>
  );
}

function WarrantyCard({ data, className }: { data: Dashboard; className?: string }) {
  const t = useT();
  return (
    <Card id="ov-warranty" title={t("Гарантия кончается в 60 дней")} action={
        <MoreLink href="/crm/equipment?warranty=expiring">
          <span className="max-md:hidden xl:max-2xl:hidden">{t("Всё оборудование")}</span>
          <span className="md:max-xl:hidden 2xl:hidden">{t("Все")}</span>
        </MoreLink>
      } className={className}>
      {data.warrantyEnding.length === 0 ? (
        <EmptyState icon={Check} title={t("Гарантия ни у кого не кончается.")} />
      ) : (
        <ul className="divide-y divide-[var(--ov-divider)]">
          {data.warrantyEnding.map((e) => (
            <li key={e.id} className="flex items-center justify-between gap-3 px-5 py-3 md:px-6">
              <span className="min-w-0">
                <span className="block truncate text-[15px] font-medium text-ink">{[e.manufacturer?.name, e.model].filter(Boolean).join(" ")}</span>
                <Link href={clientHref(e.client.id)} className="block truncate rounded text-[13px] text-ink-3 hover:text-[var(--ov-link)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
                  {e.client.name}
                  {e.serialNumber && ` · ${e.serialNumber}`}
                </Link>
              </span>
              <span className="shrink-0 text-[13px] tabular-nums text-warn" title={t(warrantyLabels.expiring)}>
                {dateLabel(e.warrantyUntil)}
              </span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

// ---------- Страница ----------

function Blocks({ data, manages }: { data: Dashboard; manages: boolean }) {
  const row = "grid min-w-0 gap-4 md:gap-5 xl:grid-cols-[minmax(0,3fr)_minmax(0,2fr)] max-md:contents";
  return (
    <>
      <div className="grid min-w-0 gap-4 md:gap-5 xl:grid-cols-[460px_minmax(0,1fr)]">
        <DebtCard data={data} />
        <KpiPanel data={data} />
      </div>
      <div className={row}>
        <FunnelCard data={data} className="max-md:order-2" />
        <ClientsCard data={data} className="max-md:order-3" />
      </div>
      <div className={row}>
        <DebtsCard data={data} className="max-md:order-1" />
        <RevenueCard data={data} className="max-md:order-4" />
      </div>
      <div className="grid min-w-0 gap-4 md:grid-cols-2 md:gap-5 xl:grid-cols-3 max-md:contents">
        <StepsCard data={data} className="max-md:order-5" />
        <PaymentsCard data={data} className="max-md:order-6" />
        <WarrantyCard data={data} className="max-md:order-8 md:col-span-2 xl:col-span-1" />
      </div>
      <ManagersCard data={data} manages={manages} className="max-md:order-7" />
    </>
  );
}

/** «Обзор CRM»: смена года перезагружает все блоки — на это время на их месте заготовки той же формы. */
export function CrmOverview({ data, form }: { data: Dashboard; form: FormData }) {
  const router = useRouter();
  const [pending, start] = useTransition();
  const [target, setTarget] = useState(data.year);
  const year = pending ? target : data.year;
  const choose = (y: number) => {
    if (y === data.year && !pending) return;
    setTarget(y);
    start(() => router.push(`/crm?year=${y}`, { scroll: false }));
  };
  return (
    <div className={overviewFrame}>
      <div className={overviewBody} aria-busy={pending || undefined}>
        <OverviewHeader year={year} years={yearsOf(data)} onYear={choose} form={form} />
        {pending ? <OverviewBlocksSkeleton /> : <Blocks data={data} manages={form.manages} />}
      </div>
    </div>
  );
}

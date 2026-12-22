"use client";

import Link from "next/link";
import { useEffect, useRef, useState, type CSSProperties, type ReactNode } from "react";
import { ChevronDown, Download, FileSpreadsheet, FileText, Moon, Send, Sun, Sunrise, Sunset } from "lucide-react";
import { useLocale, useT } from "@/i18n/client";
import crmPalette from "@/components/crm/CrmPalette.module.css";
import type { AiAlertsView } from "@/lib/ai";
import type { HomeView } from "@/lib/arrivals";
import type { Dashboard } from "@/lib/crm";
import {
  addDays,
  dateLine,
  dayPart,
  greetings,
  tashkent,
  weekEnd,
  type HomeAttention,
  type HomeCrm,
  type HomeGoods,
  type HomeMoney,
  type HomeService,
  type HomeTrade,
} from "@/lib/home-overview";
import type { IssuePage, ManagerKpi } from "@/lib/manage";
import type { CalendarItem } from "@/lib/my-day";
import type { PulseFeed } from "@/lib/pulse";
import type { DepartmentTasks, PageResult, WorkTask } from "@/lib/tasks";
import { AttentionDesktop, AttentionMobile } from "./Attention";
import { CalendarCard, FocusCard, PulseCard } from "./Feed";
import { IssuesCard } from "./Issues";
import { Block, BlockError, focusRing, linkText, SectionHeading, secondaryButton, SkeletonCard, useBlock, type BlockState } from "./kit";
import { Kpis } from "./Kpis";
import { DuesCard, MoneyMobile, MoneySkeleton, WeeksCard } from "./Money";
import { OperationsDesktop, OperationsMobile } from "./Operations";
import { DeadlinesCard, DeadlinesRow, DepartmentsCard, ManagersCard } from "./People";
import { FunnelCard, FunnelMobile, RevenueCard, SalesSkeleton } from "./Sales";
import styles from "./home.module.css";

/** Что открыто пользователю (считается на сервере по правам и выключенным модулям): блоки без доступа не рисуются и не запрашиваются. */
export type HomeAccess = {
  crm: boolean;
  finance: boolean;
  goods: boolean;
  service: boolean;
  issues: boolean;
  tasks: boolean;
  consultant: boolean;
  analytik: boolean;
  requests: boolean;
};

const REFRESH_MS = 5 * 60_000;
const EMPTY_FEED: PulseFeed = { id: "", date: "", label: "", generatedAt: "", total: 0, hasCritical: false, aiWritten: false, events: [] };
const partIcon = { morning: Sunrise, day: Sun, evening: Sunset, night: Moon };

/** Колонки ряда на десктопе (xl): шаблон в переменной — карточки без права не рисуются, остальные делят ряд. */
const rowStyle = (template: string[]) => ({ "--tpl": template.join(" ") }) as CSSProperties;
const row = "grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-[var(--tpl)] xl:gap-5";

// ---------- Шапка ----------

function ExportMenu() {
  const t = useT();
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent | KeyboardEvent) => {
      if (e instanceof KeyboardEvent ? e.key === "Escape" : !box.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener("mousedown", close);
    document.addEventListener("keydown", close);
    return () => {
      document.removeEventListener("mousedown", close);
      document.removeEventListener("keydown", close);
    };
  }, [open]);
  const item = `flex items-center gap-2.5 rounded-md px-2.5 py-2 text-[13px] text-ink hover:bg-muted ${focusRing}`;
  return (
    <div ref={box} className="relative">
      <button type="button" aria-haspopup="menu" aria-expanded={open} onClick={() => setOpen((v) => !v)} className={secondaryButton}>
        <Download className="size-4" aria-hidden />
        {t("Экспорт")}
        <ChevronDown className="size-3.5 text-ink-3" aria-hidden />
      </button>
      {open && (
        <div role="menu" className="absolute right-0 top-full z-20 mt-1.5 w-56 rounded-xl border border-line bg-surface p-1.5 shadow-[0_8px_24px_rgb(23_23_28/0.12)]">
          <a role="menuitem" href="/bff/api/home/export?format=xlsx" download onClick={() => setOpen(false)} className={item}>
            <FileSpreadsheet className="size-4 text-ink-3" aria-hidden />
            {t("Сводка в Excel")}
          </a>
          <a role="menuitem" href="/bff/api/home/export?format=pdf" download onClick={() => setOpen(false)} className={item}>
            <FileText className="size-4 text-ink-3" aria-hidden />
            {t("Сводка в PDF")}
          </a>
        </div>
      )}
    </div>
  );
}

function Header({ name, now, summary, mobile }: { name: string; now: Date; summary: boolean; mobile: boolean }) {
  const t = useT();
  const locale = useLocale();
  const part = dayPart(tashkent(now).hour);
  const Icon = partIcon[part];
  const hello = name ? `${t(greetings[part])}, ${name}` : t(greetings[part]);
  if (mobile) {
    return (
      <header className="flex items-start gap-3">
        <div className="min-w-0 flex-1">
          <h1 className="text-[23px] font-semibold leading-7 tracking-[-0.4px] text-ink">{hello}</h1>
          <p className="mt-1 flex items-center gap-1.5 text-[11px] font-semibold uppercase tracking-[0.6px] text-ink-3">
            <Icon className="size-3.5" aria-hidden />
            {dateLine(now, locale)}
          </p>
        </div>
        {summary && (
          <Link href="/manage/summary" className={`mt-1 inline-flex shrink-0 items-center gap-1 rounded ${linkText} ${focusRing}`}>
            <Send className="size-3.5" aria-hidden />
            {t("Сводка")}
          </Link>
        )}
      </header>
    );
  }
  return (
    <header className="flex flex-wrap items-end justify-between gap-x-6 gap-y-3">
      <div className="min-w-0">
        <p className="flex items-center gap-1.5 text-[11px] font-semibold uppercase tracking-[0.6px] text-ink-3">
          <Icon className="size-3.5" aria-hidden />
          {dateLine(now, locale)}
        </p>
        <h1 className="mt-1.5 text-[30px] font-semibold leading-9 tracking-[-0.6px] text-ink">{hello}</h1>
        <p className="mt-1 text-[14px] text-ink-2">{t("Главное по компании на сегодня")}</p>
      </div>
      <div className="flex items-center gap-4">
        {summary && (
          <Link href="/manage/summary" className={`inline-flex items-center gap-1.5 rounded hover:underline ${linkText} ${focusRing}`}>
            <Send className="size-4" aria-hidden />
            {t("Утренняя сводка в Telegram")}
          </Link>
        )}
        <ExportMenu />
      </div>
    </header>
  );
}

// ---------- Разделы ----------

/** Раздел с заголовком; пустой раздел (нет прав или нечего показать) не рисуется вместе с заголовком. */
function Section({ id, title, tag, children }: { id: string; title: string; tag?: string; children: ReactNode }) {
  return (
    <section aria-labelledby={id} className="flex flex-col gap-3">
      <SectionHeading id={id} title={title} tag={tag} />
      {children}
    </section>
  );
}

/** Деньги показываются, когда «Финансы» связаны с 1С (пока ответа нет — заготовка, ошибка — с повтором). */
const moneyShown = (money: BlockState<HomeMoney> | null) => !!money && (money.data ? money.data.connected : true);

export function HomeOverview({ name, access, initialNow }: { name: string; access: HomeAccess; initialNow: string }) {
  const t = useT();
  const [now, setNow] = useState(() => new Date(initialNow));
  const [tick, setTick] = useState(0);
  useEffect(() => {
    const clock = window.setInterval(() => setNow(new Date()), 30_000);
    const refresh = window.setInterval(() => setTick((x) => x + 1), REFRESH_MS);
    return () => {
      window.clearInterval(clock);
      window.clearInterval(refresh);
    };
  }, []);

  const today = tashkent(now).iso;
  const tomorrow = addDays(today, 1);
  const pick = <T,>(state: BlockState<T>, on: boolean) => (on ? state : null);

  // Каждый блок — свой запрос: медленный раздел не задерживает остальные; без права запроса нет.
  const attention = useBlock<HomeAttention>("home/attention", tick);
  const approvals = useBlock<HomeView>(access.requests ? "procurement/home" : null, tick);
  const crm = useBlock<HomeCrm>(access.crm ? "home/crm" : null, tick);
  const money = useBlock<HomeMoney>(access.finance ? "home/money" : null, tick);
  const dashboard = useBlock<Dashboard>(access.crm ? "crm/dashboard" : null, tick);
  const trade = useBlock<HomeTrade>(access.crm ? "home/trade" : null, tick);
  const goods = useBlock<HomeGoods>(access.goods ? "home/goods" : null, tick);
  const service = useBlock<HomeService>(access.service ? "home/service" : null, tick);
  const departments = useBlock<DepartmentTasks[]>(access.tasks ? "work/departments" : null, tick);
  const deadlines = useBlock<PageResult<WorkTask>>(
    access.tasks ? `work/tasks?scope=all&status=open&dateField=due&to=${weekEnd(today)}&sort=due&pageSize=8` : null,
    tick,
  );
  const kpi = useBlock<ManagerKpi>(access.crm ? "crm/kpi" : null, tick);
  const issues = useBlock<IssuePage>(access.issues ? "manage/issues?urgency=urgent&pageSize=5" : null, tick);
  const alerts = useBlock<AiAlertsView>(access.consultant ? "ai/alerts" : null, tick);
  const pulse = useBlock<PulseFeed>(access.analytik ? "analytik/pulse/feed" : null, tick, EMPTY_FEED);
  const calendar = useBlock<CalendarItem[]>(`calendar?from=${today}&to=${tomorrow}`, tick);

  const waiting = approvals.data?.requests.awaitingMe ?? 0;
  const steps = approvals.data?.requests.processSteps ?? 0;
  const ops = { trade: pick(trade, access.crm), goods: pick(goods, access.goods), service: pick(service, access.service) };
  const showMoney = moneyShown(pick(money, access.finance));
  const people = [access.tasks && "departments", access.tasks && "deadlines", access.crm && "managers"].filter(Boolean) as string[];
  const feed = [access.consultant && "focus", access.analytik && "pulse", "calendar"].filter(Boolean) as string[];

  const desktop = (
    <div className="flex flex-col gap-5">
      <Header name={name} now={now} summary={access.issues} mobile={false} />
      <AttentionDesktop state={attention} approvals={waiting} steps={steps} now={now} />
      <Kpis crm={pick(crm, access.crm)} money={pick(money, access.finance)} mobile={false} now={now} />

      {access.crm && (
        <Section id="home-sales" title={t("Продажи")}>
          <Block state={dashboard} section="CRM" skeleton={<div className={row} style={rowStyle(["540px", "minmax(0,1fr)"])}><SalesSkeleton /><SalesSkeleton /></div>}>
            {(d) => (
              <div className={row} style={rowStyle(["minmax(0,540px)", "minmax(0,1fr)"])}>
                <FunnelCard data={d} />
                <RevenueCard data={d} now={now} />
              </div>
            )}
          </Block>
        </Section>
      )}

      {showMoney && (
        <Section id="home-money" title={t("Деньги")} tag={t("Финансы · 1С")}>
          <Block state={money} section="Финансы" skeleton={<MoneySkeleton />}>
            {(m) => {
              const tpl = ["minmax(0,1fr)", ...(m.clients ? ["var(--side)"] : []), "var(--side)"];
              return (
                <div className={`${row} [--side:300px] 2xl:[--side:360px]`} style={rowStyle(tpl)}>
                  <div className="grid md:col-span-2 xl:col-span-1">
                    <WeeksCard money={m} />
                  </div>
                  {m.clients && <DuesCard kind="clients" money={m} />}
                  <DuesCard kind="loans" money={m} />
                </div>
              );
            }}
          </Block>
        </Section>
      )}

      {(ops.trade || ops.goods || ops.service) && (
        <Section id="home-ops" title={t("Операции")}>
          <OperationsDesktop states={ops} />
        </Section>
      )}

      {people.length > 0 && (
        <Section id="home-people" title={t("Люди и задачи")}>
          <div className={row} style={rowStyle(people.map(() => "minmax(0,1fr)"))}>
            {access.tasks && (
              <Block state={departments} section="Задачи" skeleton={<SkeletonCard rows={5} tall />}>
                {(d) => <DepartmentsCard departments={d} />}
              </Block>
            )}
            {access.tasks && (
              <Block state={deadlines} section="Задачи" skeleton={<SkeletonCard rows={5} tall />}>
                {(d) => <DeadlinesCard tasks={d} today={today} />}
              </Block>
            )}
            {access.crm && (
              <Block state={kpi} section="KPI менеджеров" skeleton={<SkeletonCard rows={5} tall />}>
                {(d) => <ManagersCard kpi={d} />}
              </Block>
            )}
          </div>
        </Section>
      )}

      {access.issues && (
        <Section id="home-issues-section" title={t("Вопросы руководства")}>
          <Block state={issues} section="Вопросы" skeleton={<SkeletonCard rows={3} />}>
            {(d) => <IssuesCard page={d} />}
          </Block>
        </Section>
      )}

      <Section id="home-feed" title={t("Лента дня")}>
        <div className={row} style={rowStyle(feed.map((f) => (f === "calendar" ? "360px" : "minmax(0,1fr)")))}>
          {access.consultant && (
            <Block state={alerts} section="AI-консультант" skeleton={<SkeletonCard rows={4} tall />}>
              {(d) => <FocusCard alerts={d} />}
            </Block>
          )}
          {access.analytik && (
            <Block state={pulse} section="Пульс компании" skeleton={<SkeletonCard rows={5} tall />}>
              {(d) => <PulseCard feed={d} now={now} />}
            </Block>
          )}
          <Block state={calendar} section="Календарь" skeleton={<SkeletonCard rows={3} tall />}>
            {(d) => <CalendarCard items={d} today={today} tomorrow={tomorrow} />}
          </Block>
        </div>
      </Section>
    </div>
  );

  // Телефон: порядок ТЗ — приветствие, «Требует внимания», показатели 2×2, деньги, воронка, операции, задачи. Вопросов и ленты нет.
  const mobile = (
    <div className="flex flex-col gap-4">
      <Header name={name} now={now} summary={access.issues} mobile />
      <AttentionMobile state={attention} approvals={waiting} steps={steps} now={now} />
      <Kpis crm={pick(crm, access.crm)} money={pick(money, access.finance)} mobile now={now} />
      {showMoney && (
        <Block state={money} section="Финансы" skeleton={<MoneySkeleton />}>
          {(m) => <MoneyMobile money={m} />}
        </Block>
      )}
      {access.crm && (
        <Block state={dashboard} section="CRM" skeleton={<SalesSkeleton mobile />}>
          {(d) => <FunnelMobile data={d} />}
        </Block>
      )}
      <OperationsMobile states={ops} />
      {access.tasks && (
        <>
          <Block state={departments} section="Задачи" skeleton={<SkeletonCard rows={4} />}>
            {(d) => <DepartmentsCard departments={d} mobile />}
          </Block>
          {deadlines.data ? <DeadlinesRow tasks={deadlines.data} /> : deadlines.error ? <BlockError section="Задачи" onRetry={deadlines.retry} /> : null}
        </>
      )}
    </div>
  );

  // data-mobile-home — тот же признак, что у прежнего мобильного «Обзора»: существующее правило globals.css (< 768) красит под ним фон
  // всего экрана, поэтому полупрозрачные верхняя и нижняя панели на телефоне выглядят как раньше. Сами панели и globals.css не меняются.
  return (
    <div data-mobile-home className={`${crmPalette.palette} min-h-full`}>
      <div className={`${styles.home} mx-auto w-full max-w-[1800px] overflow-x-clip px-4 pb-10 pt-4 md:px-8 md:pb-12 md:pt-7`}>
        <div className="max-md:hidden">{desktop}</div>
        <div className="md:hidden">{mobile}</div>
      </div>
    </div>
  );
}

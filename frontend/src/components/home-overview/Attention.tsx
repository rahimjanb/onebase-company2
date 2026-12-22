"use client";

import Link from "next/link";
import { useId, useState } from "react";
import {
  CalendarClock,
  CalendarX,
  ChevronDown,
  ChevronRight,
  ClipboardList,
  Landmark,
  ListChecks,
  MessageSquareWarning,
  PackageMinus,
  ShieldCheck,
  Ship,
  ShoppingCart,
  TrendingDown,
  TriangleAlert,
  UserX,
  Wallet,
  Wrench,
  type LucideIcon,
} from "lucide-react";
import { useLocale, useT } from "@/i18n/client";
import type { T } from "@/i18n/core";
import { plural } from "@/lib/format";
import { alertCopy, minutesAgo, sectionNames, visibleAlerts, weekLabel, type HomeAlert, type HomeAttention } from "@/lib/home-overview";
import { card, focusRing, insetRing, Sk, useShort, type BlockState } from "./kit";
import styles from "./home.module.css";

const icons: Record<string, LucideIcon> = {
  "finance.gap": TrendingDown,
  "finance.loans": Landmark,
  "crm.debts": Wallet,
  "crm.steps": ListChecks,
  "crm.close": CalendarClock,
  "trade.late": Ship,
  "service.overdue": Wrench,
  "service.unassigned": UserX,
  "service.plan": CalendarX,
  "goods.belowMin": PackageMinus,
  "goods.toOrder": ShoppingCart,
  "issues.overdue": MessageSquareWarning,
};

const words = (t: T, n: number, forms: [string, string, string]) => `${n} ${t(plural(n, forms))}`;

/** Подпись источника: раздел · страница · подробность («CRM · Долги · 3 клиента», «Финансы · 28 дек. – 3 янв.»). */
function sourceOf(alert: HomeAlert, t: T, locale: string): string {
  const base = t(alertCopy[alert.key]?.source ?? alert.key);
  switch (alert.key) {
    case "crm.debts":
      return `${base} · ${words(t, alert.people ?? alert.count, ["клиент", "клиента", "клиентов"])}`;
    case "crm.steps":
      return alert.people ? `${base} · ${words(t, alert.people, ["менеджер", "менеджера", "менеджеров"])}` : base;
    case "finance.gap":
      return alert.from && alert.to ? `${t("Финансы")} · ${t("неделя {w}", { w: weekLabel(alert.from, alert.to, locale) })}` : base;
    case "finance.loans":
      return [base, alert.name, alert.days ? t("{n} дн.", { n: alert.days }) : null].filter(Boolean).join(" · ");
    default:
      return base;
  }
}

function useAlertView() {
  const t = useT();
  const locale = useLocale();
  const short = useShort();
  return (alert: HomeAlert, mobile: boolean) => {
    const critical = alert.level === "critical";
    const title = t(alertCopy[alert.key]?.title ?? alert.key);
    const source = sourceOf(alert, t, locale);
    const number = alert.amount != null ? short(alert.amount, mobile) : String(alert.count);
    const unit = alert.amount != null ? t("сум") : null;
    return { critical, title, source, number, unit, Icon: icons[alert.key] ?? ClipboardList };
  };
}

function AlertItem({ alert, mobile }: { alert: HomeAlert; mobile: boolean }) {
  const t = useT();
  const view = useAlertView()(alert, mobile);
  const tone = view.critical ? "text-[var(--home-bad)]" : "text-[var(--color-warn)]";
  const iconBox = view.critical ? "bg-[var(--home-bad-soft)] text-[var(--home-bad)]" : "bg-[var(--color-warn-soft)] text-[var(--home-warn-icon)]";
  const label = `${view.title}: ${view.number}${view.unit ? ` ${view.unit}` : ""} — ${view.source}. ${view.critical ? t("Требует действия") : t("Скоро")}`;
  return (
    <Link href={alert.href} aria-label={label} className={`group flex h-full items-center gap-3 px-5 py-3.5 transition-colors hover:bg-muted/60 ${insetRing}`}>
      <span className={`grid size-8 shrink-0 place-items-center rounded-lg ${iconBox}`}>
        <view.Icon className="size-4" aria-hidden />
      </span>
      <span className="min-w-0 flex-1">
        <span className="line-clamp-2 text-[13.5px] font-medium leading-5 text-ink">{view.title}</span>
        <span className="line-clamp-2 text-xs leading-4 text-ink-3">{view.source}</span>
      </span>
      <span className={`shrink-0 text-right text-[18px] font-semibold leading-6 ${tone}`}>
        {view.number}
        {view.unit && <span className="ml-1 text-xs font-medium">{view.unit}</span>}
      </span>
      <ChevronRight className="size-4 shrink-0 text-ink-3 group-hover:text-ink-2" aria-hidden />
    </Link>
  );
}

function ApprovalsButton({ count, mobile, href = "/requests/approvals", label = "Ждут вашего согласования" }: { count: number; mobile?: boolean; href?: string; label?: string }) {
  const t = useT();
  if (count <= 0) return null;
  return (
    <Link href={href}
      className={`inline-flex items-center justify-center gap-2 rounded-lg bg-accent px-3.5 text-[13px] font-medium text-white hover:bg-[var(--ov-accent-hover)] ${focusRing} ${mobile ? "h-11 w-full" : "h-9"}`}>
      {t(label)}
      <span className="rounded-md bg-white/20 px-1.5 text-xs font-semibold">{count}</span>
    </Link>
  );
}

/** Ждут пользователя: согласования прежнего маршрута и этапы процессов закупки («Мои этапы»). */
function Waiting({ approvals, steps, mobile }: { approvals: number; steps: number; mobile?: boolean }) {
  if (approvals <= 0 && steps <= 0) return null;
  return (
    <div className={mobile ? "grid gap-2" : "flex flex-wrap items-center gap-2"}>
      <ApprovalsButton count={approvals} mobile={mobile} />
      <ApprovalsButton count={steps} mobile={mobile} href="/requests/steps" label="Мои этапы закупок" />
    </div>
  );
}

/** Подпись под заголовком: «Собрано из всех разделов · обновлено N мин назад», не ответившие разделы. */
function Meta({ data, now }: { data: HomeAttention; now: Date }) {
  const t = useT();
  const minutes = minutesAgo(data.checkedAt, now);
  return (
    <p className="mt-0.5 text-xs leading-4 text-ink-3">
      {t("Собрано из всех разделов")} · {minutes < 1 ? t("обновлено только что") : t("обновлено {n} мин назад", { n: minutes })}
      {data.failed.length > 0 && (
        <span className="text-[var(--ov-bad-ink)]">
          {" · "}
          {t("не ответили: {list}", { list: data.failed.map((s) => t(sectionNames[s] ?? s)).join(", ") })}
        </span>
      )}
    </p>
  );
}

/** Всё спокойно: зелёная рамка, щит, «Всё под контролем». */
function Calm({ data, approvals, steps, mobile }: { data: HomeAttention; approvals: number; steps: number; mobile: boolean }) {
  const t = useT();
  return (
    <section aria-labelledby={mobile ? "home-calm-m" : "home-calm"} className={`${card} border-[var(--home-calm-border)] bg-[var(--home-calm-head)]`}>
      <div className="flex flex-wrap items-center gap-3 px-5 py-4">
        <span className="grid size-9 shrink-0 place-items-center rounded-lg bg-[var(--home-ok-soft)] text-[var(--home-ok)]">
          <ShieldCheck className="size-5" aria-hidden />
        </span>
        <div className="min-w-0 flex-1">
          <h2 id={mobile ? "home-calm-m" : "home-calm"} className="text-[16px] font-semibold text-ink md:text-[17px]">
            {t("Всё под контролем")}
          </h2>
          <p className="mt-0.5 text-xs text-ink-3">
            {t("Просрочек, разрывов и зависших заявок нет")} · {t("проверено {n}", { n: words(t, data.sources, ["источник", "источника", "источников"]) })}
            {data.failed.length > 0 && (
              <span className="text-[var(--ov-bad-ink)]">
                {" · "}
                {t("не ответили: {list}", { list: data.failed.map((s) => t(sectionNames[s] ?? s)).join(", ") })}
              </span>
            )}
          </p>
        </div>
        {!mobile && <Waiting approvals={approvals} steps={steps} />}
      </div>
      {mobile && approvals + steps > 0 && (
        <div className="px-4 pb-4">
          <Waiting approvals={approvals} steps={steps} mobile />
        </div>
      )}
    </section>
  );
}

/** «Требует внимания» — десктоп: пункты в три колонки с разделителями, вся строка пункта — ссылка с отбором. */
export function AttentionDesktop({ state, approvals, steps = 0, now }: { state: BlockState<HomeAttention>; approvals: number; steps?: number; now: Date }) {
  const t = useT();
  if (!state.data) return <AttentionSkeleton error={state.error} retry={state.retry} />;
  const data = state.data;
  if (data.items.length === 0) return <Calm data={data} approvals={approvals} steps={steps} mobile={false} />;
  return (
    <section aria-labelledby="home-attention" className={`${card} overflow-hidden border-[var(--home-attention-border)]`}>
      <header className="flex flex-wrap items-center gap-x-3 gap-y-2 border-b border-[var(--home-attention-border)] bg-[var(--home-attention-head)] px-5 py-4">
        <TriangleAlert className="size-5 shrink-0 text-[var(--home-bad)]" aria-hidden />
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-2">
            <h2 id="home-attention" className="text-[17px] font-semibold text-ink">
              {t("Требует внимания")}
            </h2>
            <span className="rounded-full bg-[var(--home-bad)] px-2 py-px text-xs font-semibold text-white" aria-label={t("пунктов: {n}", { n: data.items.length })}>
              {data.items.length}
            </span>
          </div>
          <Meta data={data} now={now} />
        </div>
        <Waiting approvals={approvals} steps={steps} />
      </header>
      <div className="overflow-hidden">
        <ul className={`${styles.cells} grid grid-cols-2 min-[1400px]:grid-cols-3`}>
          {data.items.map((a) => (
            <li key={a.key}>
              <AlertItem alert={a} mobile={false} />
            </li>
          ))}
        </ul>
      </div>
    </section>
  );
}

/** «Требует внимания» — телефон: первые пять пунктов, «Ещё N пунктов», кнопка согласований 44px. */
export function AttentionMobile({ state, approvals, steps = 0, now }: { state: BlockState<HomeAttention>; approvals: number; steps?: number; now: Date }) {
  const t = useT();
  const [expanded, setExpanded] = useState(false);
  const listId = useId();
  if (!state.data) return <AttentionSkeleton error={state.error} retry={state.retry} />;
  const data = state.data;
  if (data.items.length === 0) return <Calm data={data} approvals={approvals} steps={steps} mobile />;
  const { shown, hidden } = visibleAlerts(data.items, expanded);
  return (
    <section aria-labelledby="home-attention-m" className={`${card} overflow-hidden border-[var(--home-attention-border)]`}>
      <header className="flex items-start gap-2.5 border-b border-[var(--home-attention-border)] bg-[var(--home-attention-head)] px-4 py-3.5">
        <TriangleAlert className="mt-0.5 size-5 shrink-0 text-[var(--home-bad)]" aria-hidden />
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-2">
            <h2 id="home-attention-m" className="text-[16px] font-semibold text-ink">
              {t("Требует внимания")}
            </h2>
            <span className="rounded-full bg-[var(--home-bad)] px-2 py-px text-xs font-semibold text-white" aria-label={t("пунктов: {n}", { n: data.items.length })}>
              {data.items.length}
            </span>
          </div>
          <Meta data={data} now={now} />
        </div>
      </header>
      <ul id={listId} className="divide-y divide-[var(--ov-divider)] [&_a]:px-4">
        {shown.map((a) => (
          <li key={a.key}>
            <AlertItem alert={a} mobile />
          </li>
        ))}
      </ul>
      {(hidden > 0 || expanded) && data.items.length > 5 && (
        <button type="button" aria-expanded={expanded} aria-controls={listId} onClick={() => setExpanded((v) => !v)}
          className={`flex h-11 w-full items-center justify-center gap-1.5 border-t border-[var(--ov-divider)] text-[13px] font-medium text-[var(--ov-link)] ${insetRing}`}>
          {expanded ? t("Свернуть") : t("Ещё {n}", { n: words(t, hidden, ["пункт", "пункта", "пунктов"]) })}
          <ChevronDown className={`size-4 transition-transform ${expanded ? "rotate-180" : ""}`} aria-hidden />
        </button>
      )}
      {approvals + steps > 0 && (
        <div className="border-t border-[var(--ov-divider)] p-4">
          <Waiting approvals={approvals} steps={steps} mobile />
        </div>
      )}
    </section>
  );
}

function AttentionSkeleton({ error, retry }: { error: string | null; retry: () => void }) {
  const t = useT();
  if (error) {
    // Без «Требует внимания» страница работает дальше: ошибка — в рамке блока, повтор — только его.
    return (
      <section role="alert" className={`${card} flex flex-wrap items-center gap-3 border-[var(--home-attention-border)] px-5 py-4`}>
        <TriangleAlert className="size-5 shrink-0 text-[var(--home-bad)]" aria-hidden />
        <div className="min-w-0 flex-1">
          <p className="text-[15px] font-semibold text-ink">{t("Не удалось загрузить")}</p>
          <p className="text-xs text-ink-2">{t("Раздел «{name}» не ответил. Остальные данные актуальны.", { name: t("Требует внимания") })}</p>
        </div>
        <button type="button" onClick={retry} className={`inline-flex h-9 items-center rounded-lg border border-line bg-surface px-3.5 text-[13px] font-medium text-ink hover:bg-muted ${focusRing}`}>
          {t("Повторить")}
        </button>
      </section>
    );
  }
  return (
    <div role="status" aria-label={t("Загрузка")} className={`${card} overflow-hidden`}>
      <div className="flex items-center gap-3 border-b border-[var(--ov-divider)] px-5 py-4">
        <Sk className="size-5 rounded-md" />
        <div className="flex flex-1 flex-col gap-1.5">
          <Sk className="h-4 w-44" />
          <Sk className="h-3 w-64 max-w-full" />
        </div>
      </div>
      <div className="grid grid-cols-1 md:grid-cols-2 min-[1400px]:grid-cols-3">
        {Array.from({ length: 6 }, (_, i) => (
          <div key={i} className={`flex items-center gap-3 px-5 py-3.5 ${i >= 3 ? "max-md:hidden" : ""}`}>
            <Sk className="size-8 rounded-lg" />
            <div className="flex flex-1 flex-col gap-1.5">
              <Sk className="h-3.5 w-3/4" />
              <Sk className="h-3 w-1/2" />
            </div>
            <Sk className="h-5 w-12" />
          </div>
        ))}
      </div>
    </div>
  );
}

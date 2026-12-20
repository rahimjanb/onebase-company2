"use client";

import Link from "next/link";
import { ChevronRight, Landmark, TriangleAlert, Wallet } from "lucide-react";
import { useLocale, useT } from "@/i18n/client";
import { dateChip, gapWeek, weekBars, weekLabel, type HomeDue, type HomeMoney } from "@/lib/home-overview";
import { BlockEmpty, Card, card, insetRing, MoreLink, Sk, useShort } from "./kit";

/** Сумма платежа в своей валюте: сумы — «412,3 млн сум», остальные — «12 000 EUR». */
function useDueAmount() {
  const t = useT();
  const short = useShort();
  return (d: Pick<HomeDue, "amount" | "currency">, mobile = false) => `${short(d.amount, mobile)} ${d.currency === "UZS" ? t("сум") : d.currency}`;
}

/** Поступления и выплаты по неделям: зелёные — поступления, серые — выплаты; неделя с разрывом — красной рамкой и «Разрыв». */
export function WeeksCard({ money }: { money: HomeMoney }) {
  const t = useT();
  const locale = useLocale();
  const short = useShort();
  const bars = weekBars(money.weeks);
  const gap = gapWeek(money);
  return (
    <Card labelledBy="home-weeks" title={t("Поступления и выплаты")} meta={t("4 недели · под неделей — остаток на её конец")}
      action={<MoreLink href="/finance/calendar">{t("Календарь")}</MoreLink>}>
      <div className="flex flex-1 flex-col px-5 pb-4">
        <ul className="grid flex-1 grid-cols-4 gap-2.5">
          {money.weeks.map((w, i) => {
            const bad = w.closing < 0 && money.connected;
            const label = weekLabel(w.start, w.end, locale);
            return (
              <li key={w.start}
                className={`flex min-w-0 flex-col rounded-lg border px-1.5 pb-2.5 pt-3 ${bad ? "border-[var(--home-gap-border)] bg-[var(--home-gap-bg)]" : "border-transparent"}`}>
                <div role="img" aria-label={t("Неделя {w}: поступления {in}, выплаты {out}, остаток {rest}", { w: label, in: short(w.in), out: short(w.out), rest: short(w.closing) })}
                  className="flex h-[120px] items-end justify-center gap-1.5">
                  <span className="w-[38%] max-w-[26px] rounded-t-[4px] bg-[var(--home-in)]" style={{ height: `${bars[i].in}%` }} />
                  <span className={`w-[38%] max-w-[26px] rounded-t-[4px] ${bad ? "bg-[var(--home-bad)]" : "bg-[var(--home-out)]"}`} style={{ height: `${bars[i].out}%` }} />
                </div>
                <p className="mt-2 text-center text-[11.5px] leading-4 text-ink-3">{label}</p>
                <p className={`truncate text-center text-[13px] font-semibold leading-5 ${bad ? "text-[var(--ov-bad-ink)]" : "text-ink"}`}>{short(w.closing)}</p>
                {bad && (
                  <p className="mt-1 inline-flex items-center justify-center gap-1 text-[11.5px] font-semibold text-[var(--ov-bad-ink)]">
                    <TriangleAlert className="size-3" aria-hidden />
                    {t("Разрыв")}
                  </p>
                )}
              </li>
            );
          })}
        </ul>
        <p className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-ink-3">
          <span className="inline-flex items-center gap-1.5">
            <span className="size-2.5 rounded-sm bg-[var(--home-in)]" aria-hidden />
            {t("Поступления")}
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className="size-2.5 rounded-sm bg-[var(--home-out)]" aria-hidden />
            {t("Выплаты")}
          </span>
          <span className="ml-auto">
            {t("Сейчас на счетах: {v}", { v: `${short(money.opening)} ${t("сум")}` })}
          </span>
        </p>
        {gap >= 0 && <span className="sr-only">{t("Разрыв на неделе {w}", { w: weekLabel(money.weeks[gap].start, money.weeks[gap].end, locale) })}</span>}
      </div>
    </Card>
  );
}

/** Строка платежа: плашка даты (просрочено — красная), плательщик, сумма; у просроченных — «просрочено N дн.». */
function DueRow({ due }: { due: HomeDue }) {
  const t = useT();
  const locale = useLocale();
  const amount = useDueAmount();
  return (
    <li className="flex items-center gap-3 px-5 py-2.5">
      <span className={`w-[62px] shrink-0 whitespace-nowrap rounded-md px-1 py-1 text-center text-[11px] font-medium ${due.overdue ? "bg-[var(--home-bad-soft)] text-[var(--ov-bad-ink)]" : "bg-muted text-ink-2"}`}>
        {dateChip(due.date, locale)}
      </span>
      <span className="min-w-0 flex-1">
        <span className="flex items-baseline gap-2">
          <span className="min-w-0 flex-1 truncate text-[13px] text-ink" title={due.name ?? undefined}>
            {due.name ?? t("Без контрагента")}
          </span>
          <span className={`shrink-0 text-right text-[13px] font-medium ${due.overdue ? "text-[var(--ov-bad-ink)]" : "text-ink"}`}>{amount(due)}</span>
        </span>
        {due.overdue && <span className="block text-[11.5px] text-[var(--ov-bad-ink)]">{t("просрочено {n} дн.", { n: due.days })}</span>}
      </span>
    </li>
  );
}

/** Платежи на 30 дней (клиенты или кредиты): итог крупно, список — просроченные сверху. */
export function DuesCard({ kind, money }: { kind: "clients" | "loans"; money: HomeMoney }) {
  const t = useT();
  const short = useShort();
  const clients = kind === "clients";
  const list = (clients ? money.clients : money.loans) ?? [];
  const total = clients ? money.clientsExpected ?? 0 : money.loansDue;
  const overdue = list.filter((d) => d.overdue).reduce((s, d) => s + (d.amountUzs ?? 0), 0);
  const shown = list.slice(0, 6);
  return (
    <Card labelledBy={`home-dues-${kind}`} title={clients ? t("Платежи клиентов · 30 дней") : t("Платежи по кредитам · 30 дней")}
      action={<MoreLink href={clients ? "/finance/calendar" : "/finance/loans"}>{clients ? t("Календарь") : t("Кредиты")}</MoreLink>}>
      <div className="px-5 pb-3">
        <p className="text-xs text-ink-3">{clients ? t("Ожидаем за 30 дней") : t("К оплате за 30 дней")}</p>
        <p className="text-[20px] font-semibold leading-7 text-ink">
          {short(total)} <span className="text-xs font-medium text-ink-3">{t("сум")}</span>
        </p>
        {overdue > 0 && <p className="text-xs font-medium text-[var(--ov-bad-ink)]">{t("и просрочено {v} сум", { v: short(overdue) })}</p>}
      </div>
      {shown.length === 0 ? (
        <BlockEmpty icon={clients ? Wallet : Landmark} text={clients ? t("Платежей клиентов на 30 дней нет") : t("Платежей по кредитам на 30 дней нет")} />
      ) : (
        <ul className="divide-y divide-[var(--ov-divider)] border-t border-[var(--ov-divider)]">
          {shown.map((d, i) => (
            <DueRow key={`${d.date}-${d.name}-${i}`} due={d} />
          ))}
          {list.length > shown.length && (
            <li className="px-5 py-2.5 text-xs text-ink-3">{t("и ещё {n}", { n: list.length - shown.length })}</li>
          )}
        </ul>
      )}
    </Card>
  );
}

/** Деньги на телефоне: мини-недели, красная плашка разрыва, строки-ссылки на платежи клиентов и кредиты. */
export function MoneyMobile({ money }: { money: HomeMoney }) {
  const t = useT();
  const locale = useLocale();
  const short = useShort();
  const bars = weekBars(money.weeks);
  const gap = gapWeek(money);
  const clientsOverdue = money.clientsOverdue ?? 0;
  const loansOverdue = money.loans.filter((d) => d.overdue).reduce((s, d) => s + (d.amountUzs ?? 0), 0);
  const row = (href: string, title: string, value: string, note: string | null) => (
    <Link href={href} className={`flex items-center gap-3 px-4 py-3 ${insetRing}`}>
      <span className="min-w-0 flex-1">
        <span className="block text-[14px] font-medium text-ink">{title}</span>
        {note && <span className="block text-xs font-medium text-[var(--ov-bad-ink)]">{note}</span>}
      </span>
      <span className="text-[14px] font-semibold text-ink">{value}</span>
      <ChevronRight className="size-4 text-ink-3" aria-hidden />
    </Link>
  );
  return (
    <section aria-labelledby="home-money-m" className={`${card} overflow-hidden`}>
      <header className="flex items-center gap-2 px-4 pb-2 pt-4">
        <h2 id="home-money-m" className="flex-1 text-[16px] font-semibold text-ink">
          {t("Деньги")}
        </h2>
        <MoreLink href="/finance/calendar">{t("Календарь")}</MoreLink>
      </header>
      <ul className="grid grid-cols-4 gap-1.5 px-3 pb-3">
        {money.weeks.map((w, i) => {
          const bad = w.closing < 0 && money.connected;
          return (
            <li key={w.start} className={`flex min-w-0 flex-col items-center rounded-lg border px-1 py-2 ${bad ? "border-[var(--home-gap-border)] bg-[var(--home-gap-bg)]" : "border-transparent"}`}>
              <span role="img" aria-label={t("Неделя {w}: поступления {in}, выплаты {out}, остаток {rest}", { w: weekLabel(w.start, w.end, locale), in: short(w.in, true), out: short(w.out, true), rest: short(w.closing, true) })}
                className="flex h-14 w-full items-end justify-center gap-1">
                <span className="w-2.5 rounded-t-[3px] bg-[var(--home-in)]" style={{ height: `${bars[i].in}%` }} />
                <span className={`w-2.5 rounded-t-[3px] ${bad ? "bg-[var(--home-bad)]" : "bg-[var(--home-out)]"}`} style={{ height: `${bars[i].out}%` }} />
              </span>
              <span className="mt-1.5 w-full truncate text-center text-[10.5px] text-ink-3">{weekLabel(w.start, w.end, locale)}</span>
              <span className={`w-full truncate text-center text-[11px] font-medium ${bad ? "text-[var(--ov-bad-ink)]" : "text-ink-2"}`}>{short(w.closing, true)}</span>
            </li>
          );
        })}
      </ul>
      {gap >= 0 && (
        <p role="note" className="mx-4 mb-3 flex items-start gap-2 rounded-lg bg-[var(--home-bad-soft)] px-3 py-2.5 text-[13px] font-medium text-[var(--ov-bad-ink)]">
          <TriangleAlert className="mt-0.5 size-4 shrink-0" aria-hidden />
          {t("Разрыв {dates}: не хватает {v}", { dates: weekLabel(money.weeks[gap].start, money.weeks[gap].end, locale), v: `${short(-money.weeks[gap].closing, true)} ${t("сум")}` })}
        </p>
      )}
      <div className="divide-y divide-[var(--ov-divider)] border-t border-[var(--ov-divider)]">
        {money.clients !== null &&
          row("/finance/calendar", t("Платежи клиентов · 30 дн."), short(money.clientsExpected ?? 0, true),
            clientsOverdue > 0 ? t("просрочено {v} сум", { v: short(clientsOverdue, true) }) : null)}
        {row("/finance/loans", t("Кредиты · 30 дн."), short(money.loansDue, true), loansOverdue > 0 ? t("просрочено {v} сум", { v: short(loansOverdue, true) }) : null)}
      </div>
    </section>
  );
}

export function MoneySkeleton() {
  return (
    <div aria-hidden className={`${card} flex min-h-[280px] flex-col gap-4 p-5`}>
      <Sk className="h-4 w-48" />
      <div className="grid flex-1 grid-cols-4 items-end gap-3">
        {[70, 45, 85, 55].map((h, i) => (
          <span key={i} className="flex h-[120px] items-end justify-center gap-1.5">
            <Sk className="w-5 rounded-t-[4px]" style={{ height: `${h}%` }} />
            <Sk className="w-5 rounded-t-[4px]" style={{ height: `${h - 20}%` }} />
          </span>
        ))}
      </div>
      <Sk className="h-3 w-2/3" />
    </div>
  );
}

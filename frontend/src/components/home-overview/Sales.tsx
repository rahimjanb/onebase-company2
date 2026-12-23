"use client";

import Link from "next/link";
import { useState } from "react";
import { ArrowRight, ChartNoAxesColumn, Funnel } from "lucide-react";
import { useLocale, useT } from "@/i18n/client";
import { formatDate } from "@/i18n/core";
import type { T } from "@/i18n/core";
import { stageLabels, type Dashboard, type StageSum } from "@/lib/crm";
import { currenciesOf, revenueSeries, stageBars } from "@/lib/crm-overview";
import { plural } from "@/lib/format";
import { chartUnit, chartValue, currencyAmounts, tashkent } from "@/lib/home-overview";
import { BlockEmpty, Card, card, focusRing, insetRing, MoreLink, secondaryButton, Sk, useShort, useUnits } from "./kit";

const STAGES = ["var(--home-stage-1)", "var(--home-stage-2)", "var(--home-stage-3)", "var(--home-stage-4)"];
const stageColor = (i: number, n: number) => STAGES[Math.min(STAGES.length - 1, Math.round((i * (STAGES.length - 1)) / Math.max(1, n - 1)))];
const deals = (t: T, n: number) => `${n} ${t(plural(n, ["сделка", "сделки", "сделок"]))}`;

/** Суммы этапа по валютам одной строкой: «1,2 млн EUR · 20,0 млн UZS» (валюты не складываются). */
function useAmounts() {
  const short = useShort();
  return (list: StageSum["amount"], mobile = false) =>
    currencyAmounts(list)
      .map((m) => `${short(m.amount, mobile)} ${m.currency}`)
      .join(" · ") || "—";
}

/** Воронка по этапам (логика «CRM → Обзор»): этап, полоса цвета этапа с числом сделок, сумма справа; внизу — с учётом вероятности. */
export function FunnelCard({ data }: { data: Dashboard }) {
  const t = useT();
  const amounts = useAmounts();
  const widths = stageBars(data.stages);
  return (
    <Card labelledBy="home-funnel" title={t("Воронка по этапам")} meta={deals(t, data.openDeals)} action={<MoreLink href="/crm/deals">{t("Сделки")}</MoreLink>}>
      {data.openDeals === 0 ? (
        <BlockEmpty icon={Funnel} text={t("Открытых сделок нет")} action={{ label: t("Все сделки"), href: "/crm/deals" }} />
      ) : (
        <div className="flex flex-1 flex-col">
          <ul className="flex flex-1 flex-col justify-around gap-1 px-5 pb-2">
            {data.stages.map((s, i) => (
              <li key={s.stage}>
                <Link href={`/crm/deals?view=table&stage=${s.stage}`} className={`grid grid-cols-[110px_minmax(0,1fr)_auto] items-center gap-3 rounded-lg py-2 ${focusRing}`}>
                  <span className="truncate text-[13px] text-ink-2">{t(stageLabels[s.stage])}</span>
                  <span className="min-w-0">
                    <span role="img" aria-label={t("{stage}: {n}", { stage: t(stageLabels[s.stage]), n: deals(t, s.deals) })}
                      className="flex h-[22px] min-w-[28px] items-center rounded-md px-2 text-xs font-semibold text-white"
                      style={{ width: `${Math.max(widths[i], 0)}%`, background: s.deals > 0 ? stageColor(i, data.stages.length) : "var(--ov-track)" }}>
                      <span className={s.deals > 0 ? "" : "text-ink-3"}>{s.deals}</span>
                    </span>
                  </span>
                  <span className="text-right text-[13px] font-medium text-ink">{amounts(s.amount)}</span>
                </Link>
              </li>
            ))}
          </ul>
          <div className="mt-auto flex items-baseline justify-between gap-3 border-t border-[var(--ov-divider)] bg-[var(--ov-head)] px-5 py-3 text-[13px]">
            <span className="text-ink-2">{t("С учётом вероятности")}</span>
            <span className="text-right font-semibold text-ink">{amounts(data.weighted)}</span>
          </div>
        </div>
      )}
    </Card>
  );
}

/** Воронка на телефоне: этап в две строки — название и сумма, ниже полоса и число сделок. */
export function FunnelMobile({ data }: { data: Dashboard }) {
  const t = useT();
  const amounts = useAmounts();
  const widths = stageBars(data.stages);
  return (
    <Card labelledBy="home-funnel-m" title={t("Воронка")} meta={deals(t, data.openDeals)} action={<MoreLink href="/crm/deals">{t("Сделки")}</MoreLink>}>
      {data.openDeals === 0 ? (
        <BlockEmpty icon={Funnel} text={t("Открытых сделок нет")} action={{ label: t("Все сделки"), href: "/crm/deals" }} />
      ) : (
        <ul className="divide-y divide-[var(--ov-divider)] border-t border-[var(--ov-divider)]">
          {data.stages.map((s, i) => (
            <li key={s.stage}>
              <Link href={`/crm/deals?view=table&stage=${s.stage}`} className={`block px-4 py-3 ${insetRing}`}>
                <span className="flex items-baseline justify-between gap-3">
                  <span className="text-[14px] font-medium text-ink">{t(stageLabels[s.stage])}</span>
                  <span className="text-right text-[13px] text-ink">{amounts(s.amount, true)}</span>
                </span>
                <span className="mt-2 flex items-center gap-3">
                  <span role="img" aria-label={t("{stage}: {n}", { stage: t(stageLabels[s.stage]), n: deals(t, s.deals) })}
                    className="block h-2 w-[60%] overflow-hidden rounded-full bg-[var(--ov-track)]">
                    <span className="block h-full rounded-full" style={{ width: `${widths[i]}%`, background: stageColor(i, data.stages.length) }} />
                  </span>
                  <span className="text-[13px] font-semibold text-ink">{t("{n} сд.", { n: s.deals })}</span>
                </span>
              </Link>
            </li>
          ))}
          <li className="flex items-baseline justify-between gap-3 bg-[var(--ov-head)] px-4 py-3 text-[13px]">
            <span className="text-ink-2">{t("С учётом вероятности")}</span>
            <span className="text-right font-semibold text-ink">{amounts(data.weighted, true)}</span>
          </li>
        </ul>
      )}
    </Card>
  );
}

/** Выручка по месяцам: 12 столбцов с подписями сверху, текущий месяц светлее («Декабрь — на 20.12»); пусто — как в «CRM → Обзор». */
export function RevenueCard({ data, now }: { data: Dashboard; now: Date }) {
  const t = useT();
  const locale = useLocale();
  const units = useUnits();
  const currencies = currenciesOf(data.revenue.map((m) => m.amount));
  const [picked, setPicked] = useState<string | null>(null);
  const currency = picked && currencies.includes(picked) ? picked : currencies[0];
  const series = currency ? revenueSeries(data.revenue, data.year, currency) : [];
  const max = Math.max(0, ...series.map((m) => m.amount));
  const { divisor, unit } = chartUnit(max);
  const today = tashkent(now).iso;
  const current = Number(today.slice(0, 4)) === data.year ? Number(today.slice(5, 7)) : 0;
  // Месяцы — formatDate: по-узбекски Intl браузера названий не знает («M12»).
  const monthName = (m: number) => formatDate(new Date(Date.UTC(data.year, m - 1, 1)), locale, { month: "long", timeZone: "UTC" });
  const letter = (m: number) => formatDate(new Date(Date.UTC(data.year, m - 1, 1)), locale, { month: "short", timeZone: "UTC" }).replace(/\.$/, "");
  const negotiation = data.stages.find((s) => s.stage === "Negotiation")?.deals ?? 0;
  const hasData = max > 0;
  const unitLabel = unit ? `${units[unit]} ${currency}` : currency;
  const summary = series.filter((m) => m.amount > 0).map((m) => `${monthName(m.month)} — ${chartValue(m.amount, divisor)} ${unitLabel}`).join("; ");

  const switcher =
    currencies.length > 1 ? (
      <div role="group" aria-label={t("Валюта")} className="inline-flex items-center rounded-[9px] bg-[var(--ov-segment)] p-[3px]">
        {currencies.map((c) => (
          <button key={c} type="button" aria-pressed={c === currency} onClick={() => setPicked(c)}
            className={`h-7 rounded-[7px] px-2.5 text-[12.5px] font-medium ${focusRing} ${c === currency ? "bg-[var(--ov-segment-active)] text-ink shadow-[var(--ov-segment-shadow)]" : "text-ink-2 hover:text-ink"}`}>
            {c}
          </button>
        ))}
      </div>
    ) : (
      <MoreLink href={`/crm/deals?view=table&stage=won&year=${data.year}`}>{t("Выигранные")}</MoreLink>
    );

  return (
    <Card labelledBy="home-revenue" title={t("Выручка по месяцам")} meta={hasData ? t("{year} · в {unit}", { year: data.year, unit: unitLabel ?? "" }) : `${data.year}`} action={switcher}>
      {hasData ? (
        <div className="flex flex-1 flex-col px-5 pb-4">
          <div role="img" aria-label={t("Выручка за {year} год: {list}", { year: data.year, list: summary })} className="mt-auto grid h-[200px] grid-cols-12 grid-rows-1 gap-1.5">
            {series.map((m) => {
              const isCurrent = m.month === current;
              const future = current > 0 && m.month > current;
              return (
                <span key={m.month} className="flex h-full min-w-0 flex-col items-center justify-end gap-1" title={`${monthName(m.month)}: ${chartValue(m.amount, divisor)} ${unitLabel}`}>
                  <span className="text-[11px] font-medium leading-none text-ink-2">{chartValue(m.amount, divisor)}</span>
                  <span className="w-full max-w-[34px] rounded-t-[4px]"
                    style={{ height: m.amount > 0 ? `${Math.max(2, (m.amount / max) * 78)}%` : "2px", background: m.amount > 0 ? (isCurrent ? "var(--home-current)" : "var(--color-accent)") : future ? "transparent" : "var(--ov-track)" }} />
                </span>
              );
            })}
          </div>
          <div className="mt-2 grid grid-cols-12 gap-1.5 border-t border-[var(--ov-divider)] pt-2" aria-hidden>
            {series.map((m) => (
              <span key={m.month} className={`truncate text-center text-[11px] ${m.month === current ? "font-semibold text-ink" : "text-ink-3"}`}>
                {letter(m.month)}
              </span>
            ))}
          </div>
          {current > 0 && (
            <p className="mt-3 flex items-center gap-2 text-xs text-ink-3">
              <span className="size-2.5 rounded-sm bg-[var(--home-current)]" aria-hidden />
              {t("{month} — на {date}", { month: monthName(current).replace(/^./, (c) => c.toUpperCase()), date: `${today.slice(8, 10)}.${today.slice(5, 7)}` })}
            </p>
          )}
        </div>
      ) : (
        <div className="flex flex-1 flex-col items-center justify-center gap-3 px-6 py-8 text-center">
          <span className="grid size-10 place-items-center rounded-xl bg-muted text-ink-3">
            <ChartNoAxesColumn className="size-5" aria-hidden />
          </span>
          <p className="text-[14px] font-semibold text-ink">{t("Выигранных сделок за {year} год нет", { year: data.year })}</p>
          <p className="max-w-[340px] text-[13px] text-ink-2">
            {t("Выручка появится здесь, когда сделка дойдёт до этапа «Договор».")}{" "}
            {negotiation > 0 ? t("Сейчас {n} на переговорах.", { n: deals(t, negotiation) }) : t("Сделок на переговорах сейчас нет.")}
          </p>
          <Link href={negotiation > 0 ? "/crm/deals?view=table&stage=Negotiation" : "/crm/deals"} className={secondaryButton}>
            {negotiation > 0 ? t("Открыть переговоры") : t("Все сделки")}
            <ArrowRight className="size-3.5" aria-hidden />
          </Link>
        </div>
      )}
    </Card>
  );
}

export function SalesSkeleton({ mobile }: { mobile?: boolean }) {
  return (
    <div aria-hidden className={`${card} flex min-h-[300px] flex-col gap-4 p-5`}>
      <Sk className="h-4 w-40" />
      {Array.from({ length: mobile ? 4 : 5 }, (_, i) => (
        <span key={i} className="grid grid-cols-[110px_1fr_80px] items-center gap-3">
          <Sk className="h-3.5" />
          <Sk className="h-[22px] rounded-md" style={{ width: `${90 - i * 16}%` }} />
          <Sk className="h-3.5" />
        </span>
      ))}
    </div>
  );
}

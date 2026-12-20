"use client";

import Link from "next/link";
import { useEffect, useId, useState, type CSSProperties, type ReactNode } from "react";
import { ChevronDown, ChevronRight, Package, Ship, Truck, Warehouse, Wrench, type LucideIcon } from "lucide-react";
import { useT } from "@/i18n/client";
import type { T } from "@/i18n/core";
import { plural } from "@/lib/format";
import { fullAmount, monthIndex, monthsIn, OPS_KEY, openSection, share, tashkent, type HomeGoods, type HomeService, type HomeTrade, type OpsSection } from "@/lib/home-overview";
import { Block, BlockEmpty, Card, card, insetRing, MoreLink, SkeletonCard, useShort, type BlockState } from "./kit";

const kg = (t: T, v: number) => `${fullAmount(v)} ${t("кг")}`;

/** Строка «подпись — число» со ссылкой на отбор раздела; красное — требует действия, жёлтое — скоро. */
function StatRow({ label, value, href, tone = "none" }: { label: string; value: ReactNode; href: string; tone?: "bad" | "warn" | "none" }) {
  const dot = tone === "bad" ? "bg-[var(--home-bad)]" : tone === "warn" ? "bg-[var(--home-warn-icon)]" : "bg-[var(--ov-track)]";
  const text = tone === "bad" ? "text-[var(--ov-bad-ink)]" : tone === "warn" ? "text-[var(--color-warn)]" : "text-ink";
  return (
    <li>
      <Link href={href} className={`flex items-center gap-2.5 px-5 py-2.5 hover:bg-muted/60 ${insetRing}`}>
        <span className={`size-2 shrink-0 rounded-full ${dot}`} aria-hidden />
        <span className="min-w-0 flex-1 text-[13px] leading-4 text-ink-2">{label}</span>
        <span className={`shrink-0 text-[14px] font-semibold ${text}`}>{value}</span>
      </Link>
    </li>
  );
}

const toneOf = (n: number, tone: "bad" | "warn") => (n > 0 ? tone : "none");

// ---------- ВЭД ----------

function TradeBody({ trade }: { trade: HomeTrade }) {
  const t = useT();
  const s = trade.shipments;
  if (s.ordered + s.transit + s.customs + s.cleared + s.deliveredThisMonth + s.late === 0) {
    return <BlockEmpty icon={Ship} text={t("Поставок в работе нет")} action={{ label: t("Поставки"), href: "/crm/shipments" }} />;
  }
  const month = t(monthsIn[monthIndex(tashkent(new Date()).iso)]);
  const steps = [
    { label: t("Заказано"), value: s.ordered, active: false },
    { label: t("В пути"), value: s.transit, active: true },
    { label: t("Таможня"), value: s.customs + s.cleared, active: false },
    { label: t("Доставлено"), value: s.deliveredThisMonth, active: false },
  ];
  return (
    <div className="@container flex flex-1 flex-col gap-3 px-5 pb-4">
      <ol className="grid grid-cols-2 gap-1 @min-[300px]:grid-cols-4" aria-label={t("Поставки по шагам")}>
        {steps.map((step, i) => (
          <li key={i} className={`relative flex min-w-0 flex-col items-center rounded-lg px-1 py-2 text-center ${step.active ? "bg-accent-soft" : "bg-muted/60"}`}>
            <span className={`text-[17px] font-semibold leading-6 ${step.active ? "text-[var(--ov-link)]" : "text-ink"}`}>{step.value}</span>
            <span className="w-full truncate text-[11px] text-ink-3">{step.label}</span>
          </li>
        ))}
      </ol>
      {s.late > 0 && (
        <Link href="/crm/shipments?late=true" className={`block rounded-lg bg-[var(--home-bad-soft)] px-3 py-2.5 ${insetRing}`}>
          <span className="block text-[13px] font-semibold text-[var(--ov-bad-ink)]">
            {t("Опаздывают {n}", { n: `${s.late} ${t(plural(s.late, ["поставка", "поставки", "поставок"]))}` })}
          </span>
          {trade.late.map((l) => (
            <span key={l.id} className="mt-0.5 flex justify-between gap-2 text-xs text-[var(--ov-bad-ink)]">
              <span className="truncate">{l.title}</span>
              <span className="shrink-0">{t("{n} дн.", { n: l.days })}</span>
            </span>
          ))}
        </Link>
      )}
      <p className="mt-auto text-[11.5px] text-ink-3">{t("«Доставлено» — в {month}", { month })}</p>
    </div>
  );
}

// ---------- Сырьё ----------

function LotsBody({ trade }: { trade: HomeTrade }) {
  const t = useT();
  const short = useShort();
  const l = trade.lots;
  const overdue = share(l.overdue, l.debt);
  if (l.open === 0 && l.inTransitKg === 0 && l.stockKg === 0 && l.debt === 0) {
    return <BlockEmpty icon={Truck} text={t("Партий сырья в работе нет")} action={{ label: t("Партии"), href: "/crm/lots" }} />;
  }
  return (
    <div className="flex flex-1 flex-col gap-3 px-5 pb-4">
      <div className="grid grid-cols-2 gap-2">
        {[
          { label: t("В пути"), value: l.inTransitKg },
          { label: t("На складе"), value: l.stockKg },
        ].map((p) => (
          <Link key={p.label} href="/crm/lots" className={`rounded-lg bg-muted/60 px-3 py-2.5 ${insetRing}`}>
            <span className="block text-[11.5px] text-ink-3">{p.label}</span>
            <span className="block truncate text-[15px] font-semibold text-ink">{kg(t, p.value)}</span>
          </Link>
        ))}
      </div>
      <Link href="/crm/lots" className={`block rounded-lg px-0.5 py-1 ${insetRing}`}>
        <span className="flex items-baseline justify-between gap-2">
          <span className="text-[12.5px] text-ink-3">{t("Долг покупателей")}</span>
          <span className="text-[14px] font-semibold text-ink">
            {short(l.debt)} <span className="text-xs font-medium text-ink-3">{t("сум")}</span>
          </span>
        </span>
        <span role="img" aria-label={t("Просрочено {p}% долга покупателей", { p: overdue })} className="mt-2 flex h-2 overflow-hidden rounded-full bg-[var(--ov-ontime)]">
          <span className="h-full bg-[var(--home-bad)]" style={{ width: `${overdue}%` }} />
        </span>
        {l.overdue > 0 && (
          <span className="mt-1.5 block text-xs font-medium text-[var(--ov-bad-ink)]">
            {t("Просрочено")} · {overdue}% · {short(l.overdue)} {t("сум")}
          </span>
        )}
      </Link>
    </div>
  );
}

// ---------- Склад ----------

function GoodsBody({ goods }: { goods: HomeGoods }) {
  const t = useT();
  const short = useShort();
  if (!goods.hasData) return <BlockEmpty icon={Warehouse} text={t("Остатки из 1С ещё не загружены")} action={{ label: t("Товары"), href: "/goods" }} />;
  const g = goods.totals;
  return (
    <ul className="divide-y divide-[var(--ov-divider)] border-t border-[var(--ov-divider)]">
      <StatRow label={t("Пора заказать")} value={g.toOrder} href="/goods?status=order" tone={toneOf(g.toOrder, "warn")} />
      <StatRow label={t("Скоро заказывать")} value={g.soon} href="/goods?status=soon" />
      <StatRow label={t("Ниже минимума")} value={g.belowMin} href="/goods?status=belowmin" tone={toneOf(g.belowMin, "bad")} />
      <StatRow label={t("Залежалось на сумму")} value={`${short(g.staleValue)} ${t("сум")}`} href="/goods?status=stale" />
    </ul>
  );
}

// ---------- Сервис ----------

function ServiceBody({ service }: { service: HomeService }) {
  const t = useT();
  const s = service.tickets;
  return (
    <ul className="divide-y divide-[var(--ov-divider)] border-t border-[var(--ov-divider)]">
      <StatRow label={t("Открытые")} value={s.open} href="/service" />
      <StatRow label={t("Срочные")} value={s.urgent} href="/service?priority=Urgent" tone={toneOf(s.urgent, "warn")} />
      <StatRow label={t("Просрочены")} value={s.overdue} href="/service?overdue=true" tone={toneOf(s.overdue, "bad")} />
      <StatRow label={t("Без инженера")} value={s.unassigned} href="/service?engineer=none" tone={toneOf(s.unassigned, "bad")} />
      <StatRow label={t("ТО в ближайшие 30 дней")} value={service.planSoon} href="/service/plan?state=soon" />
    </ul>
  );
}

// ---------- Сборка ----------

export type OpsStates = {
  trade: BlockState<HomeTrade> | null;
  goods: BlockState<HomeGoods> | null;
  service: BlockState<HomeService> | null;
};

type OpsItem = {
  key: OpsSection;
  title: string;
  icon: LucideIcon;
  href: string;
  link: string;
  section: string;
  state: BlockState<HomeTrade> | BlockState<HomeGoods> | BlockState<HomeService>;
  body: (data: never) => ReactNode;
  /** Свёрнутая строка на телефоне: что внутри и красное число (если есть). */
  summary: (data: never) => { text: string; alert: number; tone: "bad" | "warn" | "none" };
};

function useOpsItems(states: OpsStates): OpsItem[] {
  const t = useT();
  const short = useShort();
  const items: OpsItem[] = [];
  if (states.trade) {
    items.push({
      key: "trade", title: t("ВЭД"), icon: Ship, href: "/crm/shipments", link: t("Поставки"), section: "ВЭД", state: states.trade,
      body: ((d: HomeTrade) => <TradeBody trade={d} />) as (data: never) => ReactNode,
      summary: ((d: HomeTrade) => ({ text: t("в пути {n}", { n: d.shipments.transit }), alert: d.shipments.late, tone: "bad" })) as OpsItem["summary"],
    });
    items.push({
      key: "lots", title: t("Сырьё"), icon: Truck, href: "/crm/lots", link: t("Партии"), section: "ВЭД", state: states.trade,
      body: ((d: HomeTrade) => <LotsBody trade={d} />) as (data: never) => ReactNode,
      summary: ((d: HomeTrade) => ({ text: t("долг {v}", { v: short(d.lots.debt, true) }), alert: share(d.lots.overdue, d.lots.debt), tone: "bad" })) as OpsItem["summary"],
    });
  }
  if (states.goods) {
    items.push({
      key: "goods", title: t("Склад (1С)"), icon: Package, href: "/goods", link: t("Товары"), section: "Склад", state: states.goods,
      body: ((d: HomeGoods) => <GoodsBody goods={d} />) as (data: never) => ReactNode,
      summary: ((d: HomeGoods) => ({ text: t("пора заказать {n}", { n: d.totals.toOrder }), alert: d.totals.belowMin, tone: "bad" })) as OpsItem["summary"],
    });
  }
  if (states.service) {
    items.push({
      key: "service", title: t("Сервис"), icon: Wrench, href: "/service", link: t("Заявки"), section: "Сервис", state: states.service,
      body: ((d: HomeService) => <ServiceBody service={d} />) as (data: never) => ReactNode,
      summary: ((d: HomeService) => ({
        text: [t("открыто {n}", { n: d.tickets.open }), d.tickets.unassigned > 0 ? t("без инженера {n}", { n: d.tickets.unassigned }) : null].filter(Boolean).join(" · "),
        alert: d.tickets.overdue,
        tone: "bad",
      })) as OpsItem["summary"],
    });
  }
  return items;
}

/** «Операции» на десктопе: четыре карточки одной высоты; без права — карточки нет, остальные делят ряд. */
export function OperationsDesktop({ states }: { states: OpsStates }) {
  const items = useOpsItems(states);
  if (items.length === 0) return null;
  return (
    <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-[repeat(var(--cols),minmax(0,1fr))] xl:gap-5" style={{ "--cols": items.length } as CSSProperties}>
      {items.map((item) => (
        <Block key={item.key} state={item.state as BlockState<unknown>} section={item.section} skeleton={<SkeletonCard rows={4} tall />}>
          {(data) => (
            <Card labelledBy={`home-ops-${item.key}`} title={item.title} action={<MoreLink href={item.href}>{item.link}</MoreLink>}>
              {item.body(data as never)}
            </Card>
          )}
        </Block>
      ))}
    </div>
  );
}

/**
 * «Операции» на телефоне — аккордеоны: свёрнутая строка с красным числом; открыт один раздел; какой — помнит браузер (localStorage).
 * Кнопка раздела — с клавиатуры (Enter, пробел), aria-expanded.
 */
export function OperationsMobile({ states }: { states: OpsStates }) {
  const t = useT();
  const items = useOpsItems(states);
  const baseId = useId();
  const [open, setOpen] = useState<OpsSection | null>(null);
  const available = items.map((i) => i.key);
  const availableKey = available.join(",");

  useEffect(() => {
    try {
      setOpen(openSection(window.localStorage.getItem(OPS_KEY), availableKey.split(",") as OpsSection[]));
    } catch {
      // localStorage недоступен (приватный режим) — все свёрнуты.
    }
  }, [availableKey]);

  const toggle = (key: OpsSection) => {
    const next = open === key ? null : key;
    setOpen(next);
    try {
      if (next) window.localStorage.setItem(OPS_KEY, next);
      else window.localStorage.removeItem(OPS_KEY);
    } catch {
      // не сохранили — не страшно
    }
  };

  if (items.length === 0) return null;
  return (
    <section aria-labelledby="home-ops-m" className={`${card} overflow-hidden`}>
      <h2 id="home-ops-m" className="px-4 pb-2 pt-4 text-[16px] font-semibold text-ink">
        {t("Операции")}
      </h2>
      <ul className="divide-y divide-[var(--ov-divider)] border-t border-[var(--ov-divider)]">
        {items.map((item) => {
          const expanded = open === item.key;
          const panel = `${baseId}-${item.key}`;
          const data = item.state.data;
          const sum = data !== undefined ? item.summary(data as never) : null;
          return (
            <li key={item.key}>
              <button type="button" aria-expanded={expanded} aria-controls={panel} onClick={() => toggle(item.key)}
                className={`flex min-h-[52px] w-full items-center gap-3 px-4 py-3 text-left ${insetRing}`}>
                <span className="grid size-8 shrink-0 place-items-center rounded-lg bg-muted text-ink-2">
                  <item.icon className="size-4" aria-hidden />
                </span>
                <span className="min-w-0 flex-1">
                  <span className="block text-[14px] font-medium text-ink">{item.title}</span>
                  <span className="block truncate text-xs text-ink-3">
                    {sum ? sum.text : item.state.error ? t("Не удалось загрузить") : t("Загрузка")}
                  </span>
                </span>
                {sum && sum.alert > 0 && (
                  <span className="rounded-full bg-[var(--home-bad-soft)] px-2 py-0.5 text-[13px] font-semibold text-[var(--ov-bad-ink)]">
                    {item.key === "lots" ? `${sum.alert}%` : sum.alert}
                  </span>
                )}
                <ChevronDown className={`size-4 shrink-0 text-ink-3 transition-transform ${expanded ? "rotate-180" : ""}`} aria-hidden />
              </button>
              <div id={panel} hidden={!expanded} className="pb-2">
                {expanded && (
                  <Block state={item.state as BlockState<unknown>} section={item.section} skeleton={<SkeletonCard rows={3} className="mx-4 border-0" />} className="mx-4 border-0">
                    {(d) => (
                      <div className="flex flex-col">
                        {item.body(d as never)}
                        <Link href={item.href} className={`mx-4 mt-1 inline-flex items-center gap-1 self-start rounded py-1.5 text-[13px] font-medium text-[var(--ov-link)] ${insetRing}`}>
                          {item.link}
                          <ChevronRight className="size-3.5" aria-hidden />
                        </Link>
                      </div>
                    )}
                  </Block>
                )}
              </div>
            </li>
          );
        })}
      </ul>
    </section>
  );
}

"use client";

import Link from "next/link";
import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { AlertTriangle, ArrowRight, CalendarDays, ChevronRight, Copy, Download, EyeOff, Factory, Loader2, Pencil, Truck, X } from "lucide-react";
import { tNow, useT } from "@/i18n/client";
import type { T } from "@/i18n/core";
import { useSalesAccess } from "@/components/sales/SalesAccess";
import { CopyButton } from "@/components/sales/DataTable";
import { SyncControls } from "@/components/sales/SyncButton";
import { Sheet } from "@/components/Sheet";
import { bff } from "@/lib/bff";
import { kg, money, monthGenitive, monthName, num, plural, tsvValue } from "@/lib/sales/format";
import {
  WEEKDAYS,
  actLines,
  dayMonthOf,
  dayTrips,
  failedCount,
  nextTrip,
  slotParts,
  todayIn,
  tons,
  tonsValue,
  tripTsv,
  weekEnds,
  weekdayOf,
} from "@/lib/sales/shipments";
import type { ShipmentCell, ShipmentDealerRow, ShipmentScheduleView, ShipmentTripView, SyncStatus } from "@/lib/sales/types";
import { ReportScheduleStrip, ScheduleMonths } from "./ScheduleStrip";

// «Первичка → График отгрузок» по макету «Продажи · График отгрузок» (Laptop и Mobile), палитра ТЗ (data-palette="sales-secondary"):
// месяц целиком, ближайшая неделя и дефицит по SKU, календарь дилеры × дни (десктоп) или лента дней и полоски дилеров (телефон), состав
// рейса — поповер на десктопе и шторка на телефоне. Рейсы, суммы, план и дефицит считает сервер (ShipmentScheduleService); здесь — вывод
// и простые сложения клеток календаря.

const WEEKDAYS_FULL = ["Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье"] as const;

/** Дни машин словами: «Ср, Сб», «Чт (1, 3 нед.)» — настройка графика. */
export function slotsText(slots: number[], t: T): string {
  return slotParts(slots).map((p) => (p.weeks ? `${t(WEEKDAYS[p.weekday])} (${p.weeks.join(", ")} ${t("нед.")})` : t(WEEKDAYS[p.weekday]))).join(", ") || "—";
}

export const tripsLabel = (n: number, t: T) => `${num(n)} ${t(plural(n, ["рейс", "рейса", "рейсов"]))}`;

const iso = (year: number, month: number, day: number) => `${year}-${String(month).padStart(2, "0")}-${String(day).padStart(2, "0")}`;
const weekdayDate = (date: string, t: T) => `${t(WEEKDAYS[weekdayOf(date)])} ${dayMonthOf(date)}`;
const flagged = (r: ShipmentDealerRow) => r.late || r.binding === "none";

/** Тонны крупно и «т» мельче. */
function Tons({ kg: value, className = "", unitClass = "" }: { kg: number; className?: string; unitClass?: string }) {
  return (
    <span className={`whitespace-nowrap font-bold tabular-nums tracking-tight ${className}`}>
      {tonsValue(value)}
      <span className={`ml-1 text-[0.45em] font-medium tracking-normal text-ink-3 ${unitClass}`}>т</span>
    </span>
  );
}

/** Плашка клетки календаря: факт — зелёная, рейс по графику — серая, сорвался — красная зачёркнутая. */
function cellPill(kind: ShipmentCell["kind"], value: number): string {
  if (kind === "missed") return "bg-bad/15 text-bad line-through";
  if (kind === "plan") return "bg-muted text-ink-2";
  return value < 0 ? "bg-bad/15 font-bold text-bad" : "bg-ok/[0.18] font-bold text-ok";
}

type Pick = { dealerId: string; date: string; rect: DOMRect | null };

/** Страница «График отгрузок». */
export function ShipmentSchedule({ data, canManage, status }: { data: ShipmentScheduleView; canManage: boolean; status: SyncStatus }) {
  const t = useT();
  const [showSmall, setShowSmall] = useState(false);
  const [pick, setPick] = useState<Pick | null>(null);
  const [deficit, setDeficit] = useState(false);
  const today = todayIn(data.today, data.year, data.month);

  const open = (dealerId: string, date: string, rect: DOMRect | null) =>
    setPick((p) => (p && p.dealerId === dealerId && p.date === date ? null : { dealerId, date, rect }));

  return (
    <>
      <ReportScheduleStrip info={{ months: data.months, year: data.year, month: data.month, anchor: data.anchor, capKg: data.dayCapKg }} />

      {/* Фильтры на телефоне: месяцы, свежесть Linko и «Обновить» (на десктопе — в полосе раздела). */}
      <div className="mb-4 flex items-center gap-2 lg:hidden">
        <ScheduleMonths months={data.months} year={data.year} month={data.month} full={false} />
        <span className="ml-auto">
          <SyncControls initial={status} variant="icon" />
        </span>
      </div>

      {!data.configured ? (
        <Empty canManage={canManage} />
      ) : (
        <div className="space-y-4">
          {data.notes.map((n) => (
            <p key={n} className="flex items-start gap-2 rounded-xl bg-warn-soft px-4 py-3 text-[13px] text-ink">
              <AlertTriangle aria-hidden className="mt-0.5 size-4 shrink-0 text-warn" />
              {t(n)}
            </p>
          ))}
          <div className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_460px]">
            <MonthCard data={data} />
            <WeekCard data={data} onOpen={() => setDeficit(true)} />
          </div>
          <Calendar data={data} today={today} showSmall={showSmall} onShowSmall={setShowSmall} pick={pick} onPick={open} />
          <MobileDays data={data} today={today} showSmall={showSmall} onPick={open} />
          <MobileDealers data={data} today={today} showSmall={showSmall} onShowSmall={setShowSmall} />
          <Method data={data} />
        </div>
      )}

      {pick && <Trip pick={pick} data={data} onClose={() => setPick(null)} />}
      <Sheet open={deficit} onClose={() => setDeficit(false)} title={t("Дефицит по SKU")} subtitle={t("рейсы {from}–{to} против доступного на заводе", { from: dayMonthOf(data.production.from), to: dayMonthOf(data.production.to) })} size="xl">
        <div data-palette="sales-secondary">
          <Production data={data} />
        </div>
      </Sheet>
    </>
  );
}

function Empty({ canManage }: { canManage: boolean }) {
  const t = useT();
  return (
    <div className="flex flex-col items-center rounded-[20px] border border-line bg-surface px-6 py-14 text-center">
      <span className="flex size-12 items-center justify-center rounded-2xl bg-accent-soft text-accent-strong">
        <Truck className="size-6" aria-hidden />
      </span>
      <h2 className="mt-4 text-[17px] font-bold text-ink">{t("Постоянных дилеров в графике нет")}</h2>
      <p className="mt-1.5 max-w-md text-sm text-ink-3">{t("Добавьте дилеров, их дни машин и машину — появятся рейсы, календарь и дефицит для производства.")}</p>
      {canManage && (
        <Link href="/sales/primary/schedule/setup" className="mt-5 inline-flex h-10 items-center rounded-[10px] bg-accent px-4 text-sm font-semibold text-white hover:bg-accent/90">
          {t("Изменить график")}
        </Link>
      )}
    </div>
  );
}

/** «Декабрь целиком»: отгружено, ещё по графику, план месяца и закрываем ли его; полоса факт + график. */
function MonthCard({ data }: { data: ShipmentScheduleView }) {
  const t = useT();
  const tot = data.totals;
  const expected = tot.factKg + tot.scheduledKg;
  const plan = tot.planKg > 0 ? tot.planKg : null;
  const scale = Math.max(expected, plan ?? 0) || 1;
  const factW = (Math.max(0, tot.factKg) / scale) * 100;
  const schedW = (tot.scheduledKg / scale) * 100;
  const noPlan = t("{n} {dealers} без плана — считаем по среднему", {
    n: tot.averageDealers,
    dealers: t(plural(tot.averageDealers, ["дилер", "дилера", "дилеров"])),
  });
  // План на месяц не загружен — у дилеров последний загруженный план этого года (как «Полевой контроль»: декабрь — по плану ноября).
  const borrowedFrom = data.dealers.find((d) => d.planSource === "lastPlan" && d.planFromMonth)?.planFromMonth ?? null;
  const borrowed = borrowedFrom
    ? t("на {month} не загружен — взят план за {from}", { month: monthName(data.month, t), from: monthName(borrowedFrom, t) })
    : null;
  const verdict =
    plan == null
      ? { text: t("сравнить не с чем — план не задан"), cls: "text-warn" }
      : expected >= plan
        ? { text: t("план закрываем с запасом {t} т", { t: tonsValue(expected - plan) }), cls: "text-ok" }
        : { text: t("до плана не хватает {t} т", { t: tonsValue(plan - expected) }), cls: "text-bad" };
  const title = t("{month} целиком", { month: monthName(data.month, t).replace(/^./, (c) => c.toUpperCase()) });
  const ahead = data.isCurrentMonth ? t("{trips} до конца месяца", { trips: tripsLabel(tot.tripsLeft, t) }) : t("{trips} за месяц", { trips: tripsLabel(tot.tripsLeft, t) });

  return (
    <section className="@container rounded-[18px] border border-line bg-surface p-4 lg:rounded-[20px] lg:p-6">
      <div className="flex items-center gap-2.5">
        <CalendarDays aria-hidden className="size-5 text-ink-2 max-lg:hidden" />
        <h2 className="text-[15px] font-bold text-ink lg:text-[17px]">{title}</h2>
        <span className="ml-auto text-[13px] text-ink-3">
          <span className="max-lg:hidden">{t("факт первички по {date}", { date: dayMonthOf(data.asOf) })}</span>
          <span className="lg:hidden">{t("факт по {date}", { date: dayMonthOf(data.asOf) })}</span>
        </span>
      </div>

      <div className="mt-4 grid grid-cols-2 gap-x-6 gap-y-5 lg:mt-5 @[760px]:grid-cols-4 @[760px]:gap-x-0 @[760px]:[&>*+*]:border-l @[760px]:[&>*+*]:border-line @[760px]:[&>*+*]:pl-6 @[760px]:[&>*]:pr-6">
        <div>
          <div className="flex items-center gap-2 text-[13px] font-medium text-ink-2">
            <span aria-hidden className="size-2.5 rounded-[3px] bg-ok" />
            {t("Уже отгружено")}
          </div>
          <Tons kg={tot.factKg} className="mt-2 block text-[28px] leading-none text-ok lg:text-[34px]" />
          <p className="mt-2 text-[13px] text-ink-3 max-lg:hidden">{t("все дилеры графика")}</p>
        </div>
        <div>
          <div className="flex items-center gap-2 text-[13px] font-medium text-ink-2">
            <span aria-hidden className="size-2.5 rounded-[3px] bg-ink-3" />
            {t("Ещё по графику")}
          </div>
          <Tons kg={tot.scheduledKg} className="mt-2 block text-[28px] leading-none text-ink lg:text-[34px]" />
          <p className="mt-2 text-[13px] text-ink-3 max-lg:hidden">{ahead}</p>
        </div>
        <div className="max-lg:hidden">
          <div className="text-[13px] font-medium text-ink-2">{t("План месяца")}</div>
          {plan == null ? (
            <div className="mt-2 whitespace-nowrap text-[34px] font-bold leading-none tracking-tight text-warn">{t("не задан")}</div>
          ) : (
            <Tons kg={plan} className="mt-2 block text-[34px] leading-none text-ink" />
          )}
          <p className="mt-2 text-[13px] text-ink-3">{plan == null || tot.averageDealers > 0 ? noPlan : (borrowed ?? t("план первички дилеров графика"))}</p>
        </div>
        <div className="max-lg:hidden">
          <div className="text-[13px] font-medium text-ink-2">{t("Закрываем план?")}</div>
          {tot.coverage == null ? (
            <div className="mt-2 text-[34px] font-bold leading-none text-ink-3">—</div>
          ) : (
            <div className={`mt-2 text-[34px] font-bold leading-none tracking-tight ${tot.coverage >= 0.995 ? "text-ok" : "text-bad"}`}>{`${num(tot.coverage * 100)}%`}</div>
          )}
          <p className="mt-2 text-[13px] text-ink-3">{tot.coverage == null ? t("станет видно, когда появится план") : t("(факт + график) ÷ план")}</p>
        </div>
      </div>

      <div className="relative mt-5 flex h-2.5 overflow-hidden rounded-full bg-muted lg:mt-6" role="img" aria-label={t("Факт и график месяца")}>
        <div className="h-full bg-ok" style={{ width: `${factW}%` }} />
        <div className="h-full bg-ink-3/45" style={{ width: `${schedW}%` }} />
        {plan != null && <div aria-hidden className="absolute inset-y-0 w-0.5 bg-ink" style={{ left: `calc(${Math.min(100, (plan / scale) * 100)}% - 1px)` }} />}
      </div>
      <div className="mt-2.5 flex flex-wrap items-center justify-between gap-x-4 gap-y-1 text-[13px]">
        <span className="text-ink-2 max-lg:hidden">
          {t("Ожидаем за месяц: {total} т = {fact} факт + {sched} по графику", { total: tonsValue(expected), fact: tonsValue(tot.factKg), sched: tonsValue(tot.scheduledKg) })}
        </span>
        <span className="text-ink-2 lg:hidden">{t("Ожидаем {total} т за месяц · {trips} впереди", { total: tonsValue(expected), trips: tripsLabel(tot.tripsLeft, t) })}</span>
        <span className={`max-lg:hidden ${verdict.cls}`}>{verdict.text}</span>
      </div>
      {plan == null && (
        <p className="mt-3 flex items-start gap-2 rounded-xl bg-warn-soft px-3 py-2.5 text-[13px] text-ink lg:hidden">
          <AlertTriangle aria-hidden className="mt-0.5 size-4 shrink-0 text-warn" />
          {t("План месяца не задан — {text}", { text: t("{n} {dealers} считаем по среднему", { n: tot.averageDealers, dealers: t(plural(tot.averageDealers, ["дилер", "дилера", "дилеров"])) }) })}
        </p>
      )}
      {plan != null && borrowed && (
        <p className="mt-3 flex items-start gap-2 rounded-xl bg-muted px-3 py-2.5 text-[13px] text-ink-2 lg:hidden">
          <AlertTriangle aria-hidden className="mt-0.5 size-4 shrink-0 text-warn" />
          {t("План месяца {text}", { text: borrowed })}
        </p>
      )}
    </section>
  );
}

/** «Ближайшая неделя»: рейсы окна плана и сколько произвести; «Открыть дефицит по SKU» — шторка с товарами. */
function WeekCard({ data, onOpen }: { data: ShipmentScheduleView; onOpen: () => void }) {
  const t = useT();
  const p = data.production;
  const short = p.shortKg > 0;
  return (
    <section className="rounded-[18px] border border-bad/30 bg-[linear-gradient(150deg,color-mix(in_srgb,var(--color-bad)_9%,var(--color-surface))_0%,var(--color-surface)_65%)] p-4 lg:rounded-[20px] lg:p-6">
      <div className="flex items-center gap-2.5">
        <Truck aria-hidden className="size-5 text-accent-strong max-lg:hidden" />
        <h2 className="text-[15px] font-bold text-ink lg:text-[17px]">{t("Ближайшая неделя")}</h2>
        <span className="ml-auto text-[13px] tabular-nums text-ink-3">
          {dayMonthOf(p.from)} – {dayMonthOf(p.to)}
        </span>
      </div>
      <div className="mt-4 grid grid-cols-2 lg:mt-5 [&>*+*]:border-l [&>*+*]:border-line [&>*+*]:pl-4 lg:[&>*+*]:pl-6">
        <div className="pr-4">
          <div className="text-[13px] font-medium text-ink-2">{t("Рейсы")}</div>
          <Tons kg={p.planKg} className="mt-2 block text-[28px] leading-none text-ink lg:text-[34px]" />
          <p className="mt-2 text-[13px] text-ink-3">
            <span className="max-lg:hidden">{t("{n} {cars} к дилерам", { n: num(p.trips), cars: t(plural(p.trips, ["машина уедет", "машины уедут", "машин уедут"])) })}</span>
            <span className="lg:hidden">{t("{n} {cars}", { n: num(p.trips), cars: t(plural(p.trips, ["машина", "машины", "машин"])) })}</span>
          </p>
        </div>
        <div>
          <div className="text-[13px] font-medium text-ink-2">
            <span className="max-lg:hidden">{t("Нужно произвести")}</span>
            <span className="lg:hidden">{t("Произвести")}</span>
          </div>
          <Tons kg={p.shortKg} className={`mt-2 block text-[28px] leading-none lg:text-[34px] ${short ? "text-bad" : "text-ok"}`} />
          <p className={`mt-2 text-[13px] ${short ? "text-bad/90" : "text-ink-3"}`}>
            {short ? (
              <>
                <span className="max-lg:hidden">{t("{n} SKU не хватает на заводе", { n: num(p.shortItems) })}</span>
                <span className="lg:hidden">{t("{n} SKU не хватает", { n: num(p.shortItems) })}</span>
              </>
            ) : (
              t("на заводе хватает на все рейсы")
            )}
          </p>
        </div>
      </div>
      <button
        type="button"
        onClick={onOpen}
        className="mt-5 flex h-12 w-full items-center gap-3 rounded-xl bg-bad-soft px-4 text-left text-[15px] font-semibold text-ink hover:bg-bad/20"
      >
        <Factory aria-hidden className="size-5 text-bad" />
        <span className="flex-1">{short ? t("Открыть дефицит по SKU") : t("Что уходит в рейсы по SKU")}</span>
        <ArrowRight aria-hidden className="size-5 text-ink-2" />
      </button>
    </section>
  );
}

function Legend({ data, today }: { data: ShipmentScheduleView; today: number | null }) {
  const t = useT();
  const pill = "inline-flex h-7 min-w-9 items-center justify-center rounded-[6px] px-1.5 text-[12px] tabular-nums";
  return (
    <div className="mt-4 flex flex-wrap items-center gap-x-6 gap-y-2 text-[13px] text-ink-2">
      <span className="inline-flex items-center gap-2">
        <span className={`${pill} ${cellPill("fact", 1)}`}>7,4</span>
        {t("Отгружено (факт)")}
      </span>
      <span className="inline-flex items-center gap-2">
        <span className={`${pill} ${cellPill("plan", 1)}`}>6,0</span>
        {t("Рейс по графику")}
      </span>
      <span className="inline-flex items-center gap-2">
        <span className={`${pill} ${cellPill("missed", 1)}`}>3,1</span>
        {t("Рейс не состоялся")}
      </span>
      {today != null && today > 0 && (
        <span className="inline-flex items-center gap-2">
          <span className={`${pill} border-2 border-accent font-bold text-accent-strong`}>{today}</span>
          {t("Сегодня, {day} {month}", { day: today, month: monthGenitive(data.month, t) })}
        </span>
      )}
      <span className="inline-flex items-center gap-2">
        <AlertTriangle aria-hidden className="size-4 text-bad" />
        {t("дилер требует внимания")}
      </span>
    </div>
  );
}

/** Календарь отгрузок (десктоп): дилеры × рабочие дни месяца, факт / график / план, «Итого за день». */
function Calendar({
  data,
  today,
  showSmall,
  onShowSmall,
  pick,
  onPick,
}: {
  data: ShipmentScheduleView;
  today: number | null;
  showSmall: boolean;
  onShowSmall: (v: boolean) => void;
  pick: Pick | null;
  onPick: (dealerId: string, date: string, rect: DOMRect | null) => void;
}) {
  const t = useT();
  const rows = showSmall ? data.dealers : data.dealers.filter((d) => !d.small);
  const small = data.dealers.filter((d) => d.small);
  const ends = weekEnds(data.days);
  const cells = useMemo(() => new Map(data.dealers.map((d) => [d.id, new Map(d.cells.map((c) => [c.day, c]))])), [data.dealers]);
  const tot = data.totals;
  const dayCls = (i: number) => {
    const d = data.days[i];
    return `${d.isToday ? "bg-accent/10" : d.isPast ? "bg-black/15" : ""} ${ends[i] ? "border-r border-line-strong" : ""}`;
  };
  const zebra = (i: number) => (i % 2 ? "bg-[color-mix(in_srgb,var(--color-surface)_70%,var(--color-muted))]" : "bg-surface");

  return (
    <section className="overflow-hidden rounded-[20px] border border-line bg-surface max-lg:hidden">
      <div className="px-6 pb-4 pt-5">
        <div className="flex flex-wrap items-baseline gap-x-3 gap-y-1">
          <h2 className="text-[17px] font-bold text-ink">{t("Календарь отгрузок")}</h2>
          <span className="text-[13px] text-ink-3">{t("в тоннах · нажмите на вес, чтобы увидеть товары")}</span>
        </div>
        <Legend data={data} today={today} />
      </div>
      <div className="overflow-x-auto">
        <table className="w-full min-w-[980px] table-fixed border-collapse">
          <colgroup>
            <col className="w-[172px] min-[1600px]:w-[200px]" />
            {data.days.map((d) => (
              <col key={d.day} />
            ))}
            <col className="w-[58px] min-[1600px]:w-[64px]" />
            <col className="w-[64px] min-[1600px]:w-[70px]" />
            <col className="w-[72px] min-[1600px]:w-[78px]" />
          </colgroup>
          <thead>
            <tr className="bg-muted">
              <th className="sticky left-0 z-10 bg-muted py-2.5 pl-6 pr-2 text-left text-[13px] font-semibold text-ink-2">{t("Дилер")}</th>
              {data.days.map((d, i) => (
                <th key={d.day} className={`py-2 text-center ${d.isToday ? "bg-accent text-white" : ""} ${ends[i] ? "border-r border-line-strong" : ""}`}>
                  <div className={`text-[13px] font-bold tabular-nums ${d.isToday ? "text-white" : "text-ink"}`}>{d.day}</div>
                  <div className={`text-[10px] font-medium ${d.isToday ? "text-white/80" : "text-ink-3"}`}>{t(WEEKDAYS[d.weekday])}</div>
                </th>
              ))}
              <th className="pr-2 text-right text-[13px] font-semibold text-ok">{t("Факт")}</th>
              <th className="pr-2 text-right text-[13px] font-semibold text-ink-2">{t("График")}</th>
              <th className="pr-5 text-right text-[13px] font-semibold text-ink-2">{t("План")}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r, ri) => {
              const z = zebra(ri);
              const warn = flagged(r);
              return (
                <tr key={r.id} className={`h-[38px] border-b border-line ${z}`}>
                  <td
                    className={`sticky left-0 z-10 truncate pl-6 pr-2 text-[14px] font-semibold ${z} ${warn ? "text-bad" : r.small ? "text-ink-3" : "text-ink"}`}
                    title={
                      r.late
                        ? t("не брал {n} дн. — уточнить у РМ", { n: num(r.daysSinceLast) })
                        : r.binding === "none"
                          ? t("не найден в первичке — проверьте контрагента в графике")
                          : r.name
                    }
                  >
                    {warn && <AlertTriangle aria-hidden className="mr-1.5 inline size-4 -translate-y-px" />}
                    {r.name}
                    {r.small && <span className="ml-1.5 rounded bg-muted px-1.5 py-0.5 text-[10px] font-medium text-ink-3">{t("не в итоге")}</span>}
                  </td>
                  {data.days.map((d, i) => {
                    const c = cells.get(r.id)?.get(d.day);
                    const date = iso(data.year, data.month, d.day);
                    const on = pick?.dealerId === r.id && pick.date === date;
                    return (
                      <td key={d.day} className={`px-[3px] py-[5px] ${dayCls(i)}`}>
                        {c && (
                          <button
                            type="button"
                            onClick={(e) => onPick(r.id, date, e.currentTarget.getBoundingClientRect())}
                            title={`${r.name} · ${dayMonthOf(date)} · ${c.kind === "fact" ? t("Факт") : c.kind === "plan" ? t("По графику") : t("Рейс не состоялся")}: ${kg(c.kg)} ${t("кг")}`}
                            className={`h-7 w-full rounded-[6px] text-[12px] leading-none tabular-nums hover:ring-1 hover:ring-accent ${cellPill(c.kind, c.kg)} ${on ? "ring-2 ring-accent" : ""}`}
                          >
                            {tons(c.kg)}
                          </button>
                        )}
                      </td>
                    );
                  })}
                  <td className="pr-2 text-right text-[13px] font-bold tabular-nums text-ok">{r.calendarFactKg ? tons(r.calendarFactKg) : <span className="font-normal text-ink-4">—</span>}</td>
                  <td className="pr-2 text-right text-[13px] font-bold tabular-nums text-ink">{r.calendarPlanKg ? tons(r.calendarPlanKg) : <span className="font-normal text-ink-4">—</span>}</td>
                  <td
                    className="pr-5 text-right text-[13px] tabular-nums text-ink-3"
                    title={
                      r.planIsAverage
                        ? t("Плана завода у дилера нет — подставлено среднее за 6 месяцев. В итог плана и % выполнения не входит.")
                        : r.planSource === "lastPlan" && r.planFromMonth
                          ? t("Плана на месяц нет — взят последний загруженный план: за {month}", { month: monthName(r.planFromMonth, t) })
                          : r.planSource === "lastYear"
                            ? t("Плана на месяц нет — взят план того же месяца прошлого года")
                            : undefined
                    }
                  >
                    {r.planKg ? `${r.planIsAverage ? "≈ " : ""}${tons(r.planKg)}` : "—"}
                  </td>
                </tr>
              );
            })}
          </tbody>
          <tfoot>
            <tr className="h-[42px] bg-muted font-semibold">
              <td className="sticky left-0 z-10 bg-muted pl-6 pr-2 text-[14px] text-ink">{t("Итого за день")}</td>
              {data.days.map((d, i) => {
                const v = d.factKgLarge + d.planKgLarge;
                const factOnly = d.planKgLarge === 0 && d.factKgLarge !== 0;
                return (
                  <td
                    key={d.day}
                    className={`px-0 text-center text-[11px] tracking-[-0.03em] tabular-nums min-[1600px]:text-[12px] ${dayCls(i)} ${d.overCap ? "text-bad" : factOnly ? "text-ok" : "text-ink"}`}
                    title={d.overCap ? t("больше {cap} т в день", { cap: num(data.dayCapKg / 1000) }) : undefined}
                  >
                    {v ? tons(v) : ""}
                  </td>
                );
              })}
              <td className="pr-2 text-right text-[13px] tabular-nums text-ok">{tons(tot.calendarFactKgLarge)}</td>
              <td className="pr-2 text-right text-[13px] tabular-nums text-ink">{tons(tot.calendarPlanKgLarge)}</td>
              <td className="pr-5 text-right text-[13px] tabular-nums text-ink-3">{tot.planKg ? tons(tot.planKg) : "—"}</td>
            </tr>
          </tfoot>
        </table>
      </div>
      {small.length > 0 && (
        <div className="flex items-center gap-3 border-t border-line px-6 py-3.5 text-[13px] text-ink-3">
          <EyeOff aria-hidden className="size-4 shrink-0" />
          <span className="flex-1">
            {showSmall
              ? t("Показаны {n} {dealers} с рейсом меньше {kg} т — в итог за день они не входят", {
                  n: small.length,
                  dealers: t(plural(small.length, ["дилер", "дилера", "дилеров"])),
                  kg: num(data.smallTripKg / 1000),
                })
              : t("Скрыто {n} {dealers} с рейсом меньше {kg} т ({t} т за месяц, в итог не входят): {names}", {
                  n: small.length,
                  dealers: t(plural(small.length, ["дилер", "дилера", "дилеров"])),
                  kg: num(data.smallTripKg / 1000),
                  t: tonsValue(tot.smallKg),
                  names: small.map((d) => d.name).join(", "),
                })}
          </span>
          <button type="button" onClick={() => onShowSmall(!showSmall)} className="h-9 shrink-0 rounded-[10px] border border-line px-4 font-semibold text-ink hover:bg-muted">
            {showSmall ? t("Скрыть") : t("Показать")}
          </button>
        </div>
      )}
    </section>
  );
}

/** «Рейсы по дням» (телефон): лента дней с тоннами и столбиком; тап — список рейсов дня, тап по рейсу — состав. */
function MobileDays({ data, today, showSmall, onPick }: { data: ShipmentScheduleView; today: number | null; showSmall: boolean; onPick: (dealerId: string, date: string, rect: DOMRect | null) => void }) {
  const t = useT();
  const first = data.days.find((d) => d.isToday) ?? data.days.find((d) => !d.isPast) ?? data.days[0];
  const [day, setDay] = useState<number | null>(first?.day ?? null);
  const strip = useRef<HTMLDivElement>(null);
  const totals = data.days.map((d) => (showSmall ? d.factKg + d.planKg : d.factKgLarge + d.planKgLarge));
  const max = Math.max(1, ...totals.map(Math.abs));

  useLayoutEffect(() => {
    const el = strip.current?.querySelector<HTMLElement>("[data-start]");
    if (el && strip.current) strip.current.scrollLeft = el.offsetLeft - 16;
  }, []);

  if (data.days.length === 0 || day == null) return null;
  const sel = data.days.find((d) => d.day === day) ?? data.days[0];
  const trips = dayTrips(data.dealers, sel.day, showSmall);
  const date = iso(data.year, data.month, sel.day);
  const sum = trips.reduce((a, x) => a + (x.kind === "missed" ? 0 : x.kg), 0);
  const bar = (kind: string) => (kind === "fact" ? "bg-ok" : kind === "missed" ? "bg-bad" : "bg-accent");

  return (
    <section className="lg:hidden">
      <div className="mb-3 flex items-baseline justify-between">
        <h2 className="text-[17px] font-bold text-ink">{t("Рейсы по дням")}</h2>
        <span className="text-[13px] text-ink-3">{t("тонн в день")}</span>
      </div>
      <div ref={strip} className="no-scrollbar -mx-4 flex gap-2 overflow-x-auto px-4 pb-1">
        {data.days.map((d, i) => {
          const on = d.day === sel.day;
          const v = totals[i];
          return (
            <button
              key={d.day}
              type="button"
              data-start={d.day === first?.day || undefined}
              onClick={() => setDay(d.day)}
              aria-pressed={on}
              className={`flex h-[92px] w-14 shrink-0 flex-col items-center justify-between rounded-xl border py-2 ${on ? "border-accent bg-accent text-white" : d.isToday ? "border-accent bg-surface text-ink" : "border-line bg-surface text-ink"}`}
            >
              <span className={`text-[12px] font-semibold tabular-nums ${on ? "text-white" : "text-ink-2"}`}>{v ? tons(v) : "·"}</span>
              <span className="flex h-5 w-5 items-end" aria-hidden>
                <span className={`w-full rounded-[3px] ${on ? "bg-white/90" : d.isPast ? "bg-ok/60" : "bg-accent/60"}`} style={{ height: `${v ? Math.max(18, (Math.abs(v) / max) * 100) : 6}%` }} />
              </span>
              <span className="text-[17px] font-bold leading-none tabular-nums">{d.day}</span>
              <span className={`text-[11px] ${on ? "text-white/85" : "text-ink-3"}`}>{d.isToday ? t("Сегодня") : t(WEEKDAYS[d.weekday])}</span>
            </button>
          );
        })}
      </div>
      <div className="mt-3 overflow-hidden rounded-[18px] border border-line bg-surface">
        <div className="flex items-center gap-2 border-b border-line px-4 py-3">
          <CalendarDays aria-hidden className="size-4 text-accent-strong" />
          <span className="text-[15px] font-semibold text-ink">
            {t(WEEKDAYS_FULL[sel.weekday])}, {sel.day} {monthGenitive(data.month, t)}
          </span>
          <span className="ml-auto text-[13px] tabular-nums text-ink-3">
            {tripsLabel(trips.length, t)} · {tonsValue(sum)} {t("т")}
          </span>
        </div>
        {trips.length === 0 ? (
          <p className="px-4 py-5 text-center text-sm text-ink-3">{t("В этот день рейсов нет")}</p>
        ) : (
          <ul className="divide-y divide-line">
            {trips.map((x) => (
              <li key={`${x.id}-${x.kind}`}>
                <button type="button" onClick={() => onPick(x.id, date, null)} className="flex w-full items-center gap-3 px-4 py-3 text-left hover:bg-muted">
                  <span className={`min-w-0 flex-1 truncate text-[15px] font-medium ${x.small ? "text-ink-3" : "text-ink"}`}>{x.name}</span>
                  <span aria-hidden className="h-1.5 w-20 shrink-0 overflow-hidden rounded-full bg-muted">
                    <span className={`block h-full rounded-full ${bar(x.kind)}`} style={{ width: `${Math.max(6, x.share * 100)}%` }} />
                  </span>
                  <span className={`w-16 shrink-0 text-right text-[15px] font-semibold tabular-nums ${x.kind === "missed" ? "text-bad line-through" : x.kind === "fact" ? "text-ok" : "text-ink"}`}>
                    {tonsValue(x.kg)} {t("т")}
                  </span>
                  <ChevronRight aria-hidden className="size-4 shrink-0 text-ink-3" />
                </button>
              </li>
            ))}
          </ul>
        )}
      </div>
    </section>
  );
}

/** «Дилеры · декабрь» (телефон): полоска месяца по рабочим дням, следующий рейс и срывы. */
function MobileDealers({ data, today, showSmall, onShowSmall }: { data: ShipmentScheduleView; today: number | null; showSmall: boolean; onShowSmall: (v: boolean) => void }) {
  const t = useT();
  const rows = showSmall ? data.dealers : data.dealers.filter((d) => !d.small);
  const small = data.dealers.filter((d) => d.small);
  const ends = weekEnds(data.days);
  const color = (c: ShipmentCell | undefined) => (!c ? "bg-muted" : c.kind === "fact" ? (c.kg < 0 ? "bg-bad" : "bg-ok") : c.kind === "missed" ? "bg-bad" : "bg-ink-3/50");
  const square = "inline-block size-3 rounded-[3px]";

  return (
    <section className="lg:hidden">
      <div className="mb-3 flex items-baseline justify-between">
        <h2 className="text-[17px] font-bold text-ink">
          {t("Дилеры")} · {monthName(data.month, t)}
        </h2>
        <span className="text-[13px] text-ink-3">
          {num(rows.length)} {t(plural(rows.length, ["дилер", "дилера", "дилеров"]))}
        </span>
      </div>
      <div className="mb-3 rounded-[14px] bg-muted px-3.5 py-3">
        <div className="flex flex-wrap items-center gap-x-4 gap-y-1.5 text-[13px] text-ink-2">
          <span className="inline-flex items-center gap-1.5">
            <span className={`${square} bg-ok`} />
            {t("факт")}
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className={`${square} bg-ink-3/50`} />
            {t("по графику")}
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className={`${square} bg-bad`} />
            {t("сорвался")}
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className={`${square} ring-2 ring-inset ring-accent`} />
            {t("сегодня")}
          </span>
        </div>
        <p className="mt-1.5 text-[12px] text-ink-3">{t("Полоска — весь {month} по дням (Пн–Сб), недели разделены промежутком", { month: monthName(data.month, t) })}</p>
      </div>
      <ul className="divide-y divide-line overflow-hidden rounded-[18px] border border-line bg-surface">
        {rows.map((r) => {
          const cells = new Map(r.cells.map((c) => [c.day, c]));
          const next = nextTrip(r.cells, today);
          const failed = failedCount(r.cells);
          const warn = flagged(r);
          return (
            <li key={r.id} className="px-4 py-3.5">
              <div className="flex items-baseline gap-2">
                <span className={`min-w-0 flex-1 truncate text-[15px] font-semibold ${warn ? "text-bad" : r.small ? "text-ink-3" : "text-ink"}`}>
                  {warn && <AlertTriangle aria-hidden className="mr-1 inline size-4 -translate-y-px" />}
                  {r.name}
                </span>
                <span className="shrink-0 text-[13px] tabular-nums">
                  <span className={r.calendarFactKg ? "font-semibold text-ok" : "text-ink-3"}>{t("факт {t}", { t: r.calendarFactKg ? tons(r.calendarFactKg) : "0" })}</span>
                  <span className="text-ink-3"> · </span>
                  <span className="font-semibold text-ink">{t("ещё {t} т", { t: tonsValue(r.calendarPlanKg) })}</span>
                </span>
              </div>
              <div className="mt-2 flex h-4 gap-[2px]" aria-hidden>
                {data.days.map((d, i) => (
                  <span key={d.day} className={`h-4 min-w-0 flex-1 rounded-[3px] ${color(cells.get(d.day))} ${d.isToday ? "ring-2 ring-inset ring-accent" : ""} ${ends[i] ? "mr-[4px]" : ""}`} />
                ))}
              </div>
              <div className="mt-2 flex items-center gap-2 text-[13px]">
                <Truck aria-hidden className="size-4 shrink-0 text-ink-3" />
                <span className={`min-w-0 flex-1 truncate ${next?.isToday ? "font-medium text-accent-strong" : "text-ink-2"}`}>
                  {next
                    ? next.isToday
                      ? t("Сегодня · {t} т", { t: tonsValue(next.kg) })
                      : t("След. рейс: {day} · {t} т", { day: `${t(WEEKDAYS[weekdayOf(iso(data.year, data.month, next.day))])} ${next.day}`, t: tonsValue(next.kg) })
                    : t("Рейсов впереди нет")}
                </span>
                {failed > 0 ? (
                  <span className="shrink-0 font-medium text-bad">{t(plural(failed, ["{n} рейс сорвался", "{n} рейса сорвались", "{n} рейсов сорвались"]), { n: failed })}</span>
                ) : r.planKg ? (
                  <span className="shrink-0 tabular-nums text-ink-3">
                    {t("план")} {r.planIsAverage ? "≈ " : ""}
                    {tons(r.planKg)}
                  </span>
                ) : null}
              </div>
            </li>
          );
        })}
      </ul>
      {small.length > 0 && (
        <div className="mt-3 flex items-center gap-3 rounded-[14px] border border-line bg-surface px-4 py-3 text-[13px] text-ink-3">
          <EyeOff aria-hidden className="size-4 shrink-0" />
          <span className="flex-1">
            {showSmall
              ? t("Показаны {n} {dealers} с рейсом меньше {kg} т — в итог не входят", { n: small.length, dealers: t(plural(small.length, ["дилер", "дилера", "дилеров"])), kg: num(data.smallTripKg / 1000) })
              : t("Скрыто {n} {dealers} с рейсом меньше {kg} т ({t} т)", {
                  n: small.length,
                  dealers: t(plural(small.length, ["дилер", "дилера", "дилеров"])),
                  kg: num(data.smallTripKg / 1000),
                  t: tonsValue(data.totals.smallKg),
                })}
          </span>
          <button type="button" onClick={() => onShowSmall(!showSmall)} className="shrink-0 font-semibold text-accent-strong">
            {showSmall ? t("Скрыть") : t("Показать")}
          </button>
        </div>
      )}
    </section>
  );
}

/** «Как считается» — свёрнуто внизу. */
function Method({ data }: { data: ShipmentScheduleView }) {
  const t = useT();
  return (
    <details className="rounded-[14px] border border-line bg-surface px-4 py-3 text-[13px] text-ink-3 lg:rounded-[18px] lg:px-6">
      <summary className="cursor-pointer font-medium text-ink-2">{t("Как считается")}</summary>
      <p className="mt-2 leading-relaxed">
        {t(
          "Дни машин — 4-недельный цикл Пн–Сб («Доимий график»), его ведут в «Изменить график». Вес рейса = план первички месяца ÷ рейсов в месяц (рейсов за 4 недели × 13 ÷ 12), до 50 кг, в пределах мин–макс машины; плана месяца нет — план того же месяца прошлого года, нет и его — среднее за 6 месяцев (серым «≈», в итог плана и проценты не входит). Факт — первичка: перемещения завода дилеру и заказы прямых клиентов завода, нетто возвратов. Прошедший день рейса без отгрузки ни в этот, ни в соседние дни — «рейс не состоялся» (машина на день раньше или позже рейс закрывает). Состав рейса — как в «Автозаказе»: ближайший рейс добивает то, чего не хватает до запаса на {cover} дн., остальной вес — по доле продаж товаров в регионе; у машины с минимумом — дозагрузка ходовых до {top} дн. запаса. Рейсы ближайших {days} дней по очереди разбирают доступный остаток завода (остаток − бронь): сначала первые рейсы дилеров, потом повторные.",
          { cover: data.coverDays, top: data.topUpDays, days: data.planDays },
        )}{" "}
        {t("Дилер с ⚠ не брал товар дольше {n} дн. или не найден в первичке.", { n: data.lateDays })}
      </p>
    </details>
  );
}

// ---------------------------------------------------------------- состав рейса

/** Пояснение, как набран рейс (те же слова, что в «Полевом контроле»). */
function tripHow(trip: ShipmentTripView, t: T): string {
  const region = trip.regionName ?? trip.dealer;
  const min = trip.truckMinKg != null ? num(trip.truckMinKg / 1000, 1) : "—";
  const max = trip.truckMaxKg != null ? num(trip.truckMaxKg / 1000, 1) : "—";
  const price = trip.priceList ? ` ${t("Сумма — по прайсу «{list}».", { list: trip.priceList })}` : "";
  if (trip.kind === "fact") return t("Факт из первички: коробки, кг и сумма перемещения (по цене дилера); количество — коробки × вложение.");
  const missed = trip.kind === "missed";
  if (missed && trip.lines.length === 0) return t("Рейс не состоялся: отгрузки дилеру ни в этот день, ни в соседние нет.");
  // Рейс не состоялся, и отгрузок после него не было — состав, если машина поедет сейчас (как ближайший рейс, без учёта завода).
  const lead = missed ? `${t("Рейс не состоялся, и после него отгрузок не было. Ниже — что везти, если машина поедет сейчас.")} ` : "";
  if (trip.mode === "history") return lead + t("Склада дилера в остатках нет — состав по его отгрузкам за прошлый и текущий месяц.");
  let how: string;
  switch (trip.mode) {
    case "need":
      how = t("Ближайший рейс: то, чего на складе {region} не хватает до запаса на {cover} дн. Машина {min}–{max} т — запас её заполняет, дозагрузка не нужна.", { region, cover: trip.coverDays, min, max });
      break;
    case "cut":
      how = t("Ближайший рейс: нехватка до {cover} дн. на складе {region} больше макс. машины {max} т — урезана пропорционально до {max} т.", { region, cover: trip.coverDays, max });
      break;
    case "top":
    case "short":
    case "nofac":
      how = t("Ближайший рейс: запаса до {cover} дн. (склад {region}) не хватало до мин. машины {min} т — дозагружены ходовые товары до {top} дн. запаса, по убыванию продаж (помечены «+ дозагрузка»). Выше {max} т не грузим.", {
        region,
        cover: trip.coverDays,
        min,
        max,
        top: trip.topUpDays,
      });
      if (trip.mode === "short") how += ` ${t("Даже с запасом {top} дн. до {min} т не хватило — остаток веса разложен по доле продаж.", { top: trip.topUpDays, min })}`;
      if (trip.mode === "nofac") how += ` ${t("До мин. машины {min} т на заводе товара не хватило.", { min })}`;
      break;
    default:
      how = trip.first
        ? t("Ближайший рейс: сначала то, чего на складе {region} не хватает до запаса на {cover} дн., остальной вес — по доле продаж товаров. Как в «Автозаказе».", { region, cover: trip.coverDays })
        : t("Дальний рейс: вес рейса разложен по доле продаж товаров в регионе {region} (нехватку до {cover} дн. закрывает ближайший рейс).", { region, cover: trip.coverDays });
  }

  how += price;
  how += ` ${
    trip.factoryChecked
      ? t("Учтён склад завода: рейсы по {end} разбирают доступный остаток завода (остаток − бронь) — сначала первые рейсы дилеров, потом повторные; чего нет на заводе, не рекомендуется.", { end: dayMonthOf(trip.windowEnd) })
      : missed
        ? t("Состав без учёта остатка завода.")
        : t("Рейс дальше ближайших дней — состав без учёта остатка завода.")
  }`;
  return lead + how;
}

/** Скачать акт приёма-передачи «Завод → регион» по коробкам рейса — рекомендованным или отгруженным (тот же сервер, что у «Автозаказа»). */
async function downloadAct(trip: ShipmentTripView, t: T) {
  const lines = actLines(trip.lines);
  if (!trip.regionId || lines.length === 0) throw new Error(t("В рейсе нет ни одной коробки"));
  const [y, m, d] = trip.date.split("-");
  const name = `${t("Акт приёма-передачи")} ${trip.regionName ?? trip.dealer} ${d}.${m}.${y}`.replace(/[\\/:*?"<>|«»]/g, " ").replace(/\s+/g, " ").trim();
  const response = await fetch(`/bff/api/sales/stock/autoorder/act/${encodeURIComponent(name)}.xlsx`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ regionId: trip.regionId, date: trip.date, lines }),
  });
  if (!response.ok) {
    const text = await response.text();
    let error = text;
    try {
      const json = JSON.parse(text);
      error = json.error ?? json.detail ?? json.title ?? text;
    } catch {
      // не JSON
    }
    throw new Error(response.status === 403 ? tNow("Недостаточно прав.") : error ? tNow(error) : tNow("Ошибка {status}", { status: response.status }));
  }

  const url = URL.createObjectURL(await response.blob());
  const a = Object.assign(document.createElement("a"), { href: url, download: `${name}.xlsx` });
  document.body.append(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
}

/** Состав рейса: поповер у клетки на десктопе (rect), шторка на телефоне. */
function Trip({ pick, data, onClose }: { pick: Pick; data: ShipmentScheduleView; onClose: () => void }) {
  const t = useT();
  const [trip, setTrip] = useState<ShipmentTripView | null>(null);
  const [error, setError] = useState<string | null>(null);
  const dealer = data.dealers.find((d) => d.id === pick.dealerId);

  useEffect(() => {
    let alive = true;
    setTrip(null);
    setError(null);
    bff<ShipmentTripView>(`sales/primary/schedule/trip?dealer=${encodeURIComponent(pick.dealerId)}&date=${pick.date}`)
      .then((v) => alive && setTrip(v))
      .catch((e: Error) => alive && setError(e.message));
    return () => {
      alive = false;
    };
  }, [pick.dealerId, pick.date]);

  const title = `${dealer?.name ?? ""} · ${weekdayDate(pick.date, t)}`;
  const kindText = !trip ? "" : trip.kind === "plan" ? t("рекомендуемый состав") : trip.kind === "missed" ? t("рейс не состоялся") : t("факт");
  const body = <TripBody trip={trip} error={error} />;

  if (!pick.rect) {
    return (
      <Sheet open onClose={onClose} title={title} subtitle={trip ? `${kindText}${trip.kind !== "fact" && trip.planKg != null ? ` · ${t("рейс {kg} кг", { kg: kg(trip.planKg) })}` : ""}` : undefined}>
        <div data-palette="sales-secondary">{body}</div>
      </Sheet>
    );
  }

  return (
    <Popover rect={pick.rect} onClose={onClose}>
      <div className="flex shrink-0 items-start gap-3 border-b border-line px-5 py-3.5">
        <div className="min-w-0 flex-1">
          <div className="truncate text-[15px] font-bold text-ink">{title}</div>
          <div className="text-[12px] text-ink-3">
            {kindText}
            {trip && trip.kind !== "fact" && trip.lines.length > 0 && trip.planKg != null && ` · ${t("рейс по графику {plan} кг · в коробках вышло {got} кг", { plan: kg(trip.planKg), got: kg(trip.saleKg) })}`}
          </div>
        </div>
        <button type="button" onClick={onClose} aria-label={t("Закрыть")} className="flex size-8 shrink-0 items-center justify-center rounded-lg text-ink-3 hover:bg-muted">
          <X className="size-4" />
        </button>
      </div>
      <div className="min-h-0 overflow-y-auto px-5 py-3">{body}</div>
    </Popover>
  );
}

type PopoverPlace = { left: number; top?: number; bottom?: number; maxHeight: number };

/**
 * Поповер у клетки: под ней, если там помещается окно полной высоты (или снизу просторнее), иначе над ней — тогда окно прижато низом к
 * клетке и растёт вверх. Сторона выбирается по полной высоте окна, а не по загрузчику: состав рейса приходит позже и окно вырастает.
 * Высота окна не больше свободного места до края экрана (сверху — до верхней панели) — длинный состав прокручивается внутри. Закрывается Esc, кликом мимо и заметной
 * прокруткой страницы (больше 48 px).
 */
function Popover({ rect, onClose, children }: { rect: DOMRect; onClose: () => void; children: React.ReactNode }) {
  const box = useRef<HTMLDivElement>(null);
  const [place, setPlace] = useState<PopoverPlace | null>(null);

  useLayoutEffect(() => {
    const layout = () => {
      const vw = window.innerWidth;
      const vh = window.innerHeight;
      const gap = 8;
      const edge = 16;
      const w = Math.min(720, vw - edge * 2);
      const want = Math.min(vh * 0.6, 520) + 96; // состав + шапка окна
      // сверху окно не заходит на верхнюю панель приложения
      const ceiling = Math.max(edge, (document.querySelector("[data-topbar]")?.getBoundingClientRect().bottom ?? 0) + gap);
      const spaceBelow = vh - rect.bottom - gap - edge;
      const spaceAbove = rect.top - gap - ceiling;
      const below = spaceBelow >= want || spaceBelow >= spaceAbove;
      const left = Math.min(Math.max(edge, rect.left + rect.width / 2 - w / 2), vw - w - edge);
      const maxHeight = Math.max(160, Math.min(want, below ? spaceBelow : spaceAbove));
      setPlace(below ? { left, top: rect.bottom + gap, maxHeight } : { left, bottom: vh - rect.top + gap, maxHeight });
    };
    layout();
    window.addEventListener("resize", layout);
    return () => window.removeEventListener("resize", layout);
  }, [rect]);

  useEffect(() => {
    const down = (e: PointerEvent) => {
      if (box.current && !box.current.contains(e.target as Node)) onClose();
    };
    const key = (e: KeyboardEvent) => e.key === "Escape" && onClose();
    const app = document.querySelector<HTMLElement>("[data-app-scroll]");
    const top = () => (app ? app.scrollTop : window.scrollY);
    const start = top();
    const scroll = () => Math.abs(top() - start) > 48 && onClose();
    const scroller: HTMLElement | Window = app ?? window;
    // Клик по другой клетке тоже «мимо»: поповер закрывается, клетка открывает свой — в том же кадре.
    document.addEventListener("pointerdown", down, true);
    document.addEventListener("keydown", key);
    scroller.addEventListener("scroll", scroll, { passive: true });
    return () => {
      document.removeEventListener("pointerdown", down, true);
      document.removeEventListener("keydown", key);
      scroller.removeEventListener("scroll", scroll);
    };
  }, [onClose]);

  const host = typeof document === "undefined" ? null : (document.querySelector<HTMLElement>("[data-app-shell]") ?? document.body);
  const panel = (
    <div data-palette="sales-secondary" className="contents">
      <div
        ref={box}
        role="dialog"
        className="fixed z-50 flex w-[min(720px,calc(100vw-32px))] flex-col overflow-hidden rounded-2xl border border-line-strong bg-surface shadow-[0_24px_60px_rgb(0_0_0/0.45)]"
        style={place ? { left: place.left, top: place.top, bottom: place.bottom, maxHeight: place.maxHeight } : { left: -9999, top: -9999 }}
      >
        {children}
      </div>
    </div>
  );
  return host ? createPortal(panel, host) : panel;
}

function TripBody({ trip, error }: { trip: ShipmentTripView | null; error: string | null }) {
  const t = useT();
  const { canExport } = useSalesAccess();
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  if (error) return <p className="py-4 text-sm text-bad">{error}</p>;
  if (!trip) {
    return (
      <span className="flex items-center gap-2 py-6 text-sm text-ink-3">
        <Loader2 className="size-4 animate-spin" />
        {t("Загрузка…")}
      </span>
    );
  }

  const sale = trip.lines.filter((l) => !l.isReturn);
  const back = trip.lines.filter((l) => l.isReturn);
  const plan = trip.kind === "plan";
  const header = [t("Код"), t("Товар"), t("Коробки"), t("Кол-во"), t("Ед."), t("Кг"), t("Сумма, сум")];
  const act = async () => {
    setBusy(true);
    setMessage(null);
    try {
      await downloadAct(trip, t);
    } catch (e) {
      setMessage(e instanceof TypeError ? t("Нет связи с сервером OneBase — ответ не пришёл. Обновите страницу и проверьте, не выполнилось ли действие, затем повторите.") : (e as Error).message);
    } finally {
      setBusy(false);
    }
  };
  const th = "whitespace-nowrap px-2 py-2 text-[11px] font-semibold uppercase tracking-wide text-ink-3";
  const td = "px-2 py-1.5 text-right tabular-nums";
  const line = (l: ShipmentTripView["lines"][number], i: number) => (
    <tr key={`${l.productId}-${l.isReturn}-${i}`} className={`border-b border-line ${l.isReturn ? "text-bad" : "text-ink"}`}>
      <td className="px-2 py-1.5 text-ink-3 max-sm:hidden">{l.code ?? ""}</td>
      <td className="px-2 py-1.5">
        <span className="line-clamp-2">
          {l.name}
          {l.isReturn && ` · ${t("возврат")}`}
        </span>
        {l.topUp && <span className="mt-0.5 inline-block rounded-full bg-warn-soft px-2 py-0.5 text-[11px] font-medium text-warn">{t("+ дозагрузка")}</span>}
        <span className="block text-[11px] text-ink-3 sm:hidden">
          {l.boxes != null ? `${num(l.boxes)} ${t("кор.")}` : ""} {l.quantity != null ? `· ${num(l.quantity, l.quantity % 1 ? 1 : 0)} ${l.unit ?? ""}` : ""} {l.sum != null ? `· ${money(l.sum, t)}` : ""}
        </span>
      </td>
      <td className={`${td} max-sm:hidden`}>{l.boxes != null ? num(l.boxes, l.boxes % 1 ? 1 : 0) : "·"}</td>
      <td className={`${td} max-sm:hidden`}>{l.quantity != null ? num(l.quantity, l.quantity % 1 ? 1 : 0) : "·"}</td>
      <td className="px-2 py-1.5 text-ink-3 max-sm:hidden">{l.unit ?? ""}</td>
      <td className={`${td} font-semibold`}>{num(l.kg, 1)}</td>
      <td className={`${td} max-sm:hidden`}>{l.sum != null ? money(l.sum, t) : "—"}</td>
    </tr>
  );
  const total = (label: string, kgValue: number, boxes: number | null, sum: number | null) => (
    <tr className="font-semibold text-ink">
      <td className="max-sm:hidden" />
      <td className="px-2 py-1.5">{label}</td>
      <td className={`${td} max-sm:hidden`}>{boxes != null ? num(boxes) : ""}</td>
      <td className="max-sm:hidden" />
      <td className="max-sm:hidden" />
      <td className={td}>{num(kgValue, 1)}</td>
      <td className={`${td} max-sm:hidden`}>{sum != null ? money(sum, t) : ""}</td>
    </tr>
  );

  return (
    <div className="text-[13px]">
      <p className="leading-relaxed text-ink-2">{tripHow(trip, t)}</p>
      <div className="mt-3 flex flex-wrap items-center gap-2">
        <CopyButton onCopy={() => tripTsv(header, trip.lines, t("возврат"))} />
        {/* Акт — у любого рейса со складом региона: по графику и несостоявшийся — по рекомендации, факт — по отгруженным коробкам. */}
        {trip.regionId && canExport && sale.length > 0 && (
          <button
            type="button"
            onClick={act}
            disabled={busy}
            title={trip.kind === "fact" ? t("Акт приёма-передачи по отгруженным коробкам, датой отгрузки") : t("Акт приёма-передачи по рекомендованным коробкам, датой рейса")}
            className="inline-flex h-8 items-center gap-1.5 rounded-lg border border-line bg-surface px-2.5 text-xs font-medium text-ink hover:bg-muted disabled:opacity-50"
          >
            {busy ? <Loader2 className="size-3.5 animate-spin" /> : <Download className="size-3.5" />}
            {t("Акт Excel")}
          </button>
        )}
        {message && <span className="text-xs text-bad">{message}</span>}
      </div>
      <table className="mt-3 w-full border-collapse">
        <thead>
          <tr className="border-b border-line">
            <th className={`${th} text-left max-sm:hidden`}>{header[0]}</th>
            <th className={`${th} text-left`}>{header[1]}</th>
            <th className={`${th} text-right max-sm:hidden`}>{header[2]}</th>
            <th className={`${th} text-right max-sm:hidden`}>{header[3]}</th>
            <th className={`${th} text-left max-sm:hidden`}>{header[4]}</th>
            <th className={`${th} text-right`}>{header[5]}</th>
            <th className={`${th} text-right max-sm:hidden`}>{header[6]}</th>
          </tr>
        </thead>
        <tbody>
          {trip.lines.length === 0 && (
            <tr>
              <td colSpan={7} className="px-2 py-4 text-center text-ink-3">
                {plan ? t("Рекомендовать нечего: ни нехватки до запаса, ни продаж, ни товара на заводе.") : t("В первичке за этот день строк нет.")}
              </td>
            </tr>
          )}
          {sale.map(line)}
          {sale.length > 0 && total(t("Итого"), trip.saleKg, trip.saleBoxes, trip.saleSum)}
          {back.map(line)}
          {back.length > 0 && total(t("Итого возврат"), trip.returnKg, null, trip.returnSum)}
        </tbody>
      </table>
      {trip.lack.length > 0 && (
        <p className="mt-2 text-xs text-bad">
          {t("Нужно было, но на заводе нет (кг): {list}.", {
            list:
              trip.lack
                .slice(0, 12)
                .map((l) => `${l.code ?? l.name} −${num(l.kg)}`)
                .join(", ") + (trip.lack.length > 12 ? " …" : ""),
          })}
        </p>
      )}
    </div>
  );
}

// ---------------------------------------------------------------- дефицит по SKU

function Production({ data }: { data: ShipmentScheduleView }) {
  const t = useT();
  const p = data.production;
  const [onlyShort, setOnlyShort] = useState(p.shortItems > 0);
  const items = onlyShort ? p.items.filter((i) => i.shortKg > 0) : p.items;
  const th = "whitespace-nowrap px-2 py-2 text-[11px] font-semibold uppercase tracking-wide text-ink-3";
  const td = "px-2 py-1.5 text-right tabular-nums";
  const copy = () =>
    [
      [t("Код"), t("Товар"), t("Категория"), t("Нужно, кг"), t("Нужно, кор."), t("На заводе, кг"), t("Уйдёт в рейсы, кг"), t("Произвести, кг"), t("Произвести, кор.")].join("\t"),
      ...items.map((i) => [i.code ?? "", i.name, i.category, tsvValue(i.needKg), tsvValue(i.needBoxes), tsvValue(i.factoryKg), tsvValue(i.loadedKg), tsvValue(i.shortKg), tsvValue(i.shortBoxes)].join("\t")),
    ].join("\n");
  const fact = (label: string, value: string, tone = "text-ink") => (
    <div className="min-w-0">
      <div className="text-[10px] font-medium uppercase tracking-[0.08em] text-ink-3">{label}</div>
      <div className={`text-base font-semibold tabular-nums ${tone}`}>{value}</div>
    </div>
  );

  return (
    <div className="pb-2 text-[13px]">
      <div className="grid grid-cols-2 gap-3 rounded-xl bg-muted px-4 py-3 sm:flex sm:flex-wrap sm:gap-x-8">
        {fact(t("Рейсы"), `${tripsLabel(p.trips, t)} · ${tonsValue(p.planKg)} ${t("т")}`)}
        {fact(t("Нужно по товарам"), `${tonsValue(p.needKg)} ${t("т")}`)}
        {fact(t("Уйдёт с завода"), `${tonsValue(p.loadedKg)} ${t("т")}`)}
        {fact(t("Произвести"), `${tonsValue(p.shortKg)} ${t("т")}`, p.shortKg > 0 ? "text-bad" : "text-ok")}
      </div>
      {p.categories.length > 0 && (
        <div className="mt-4 overflow-x-auto">
          <table className="w-full min-w-[520px] border-collapse">
            <thead>
              <tr className="border-b border-line">
                <th className={`${th} text-left`}>{t("Категория")}</th>
                <th className={`${th} text-right`}>{t("Нужно, кг")}</th>
                <th className={`${th} text-right`}>{t("На заводе, кг")}</th>
                <th className={`${th} text-right`}>{t("Уйдёт в рейсы, кг")}</th>
                <th className={`${th} text-right`}>{t("Произвести, кг")}</th>
              </tr>
            </thead>
            <tbody>
              {p.categories.map((c) => (
                <tr key={c.category} className="border-b border-line">
                  <td className="px-2 py-1.5 font-medium text-ink">{t(c.category)}</td>
                  <td className={td}>{kg(c.needKg)}</td>
                  <td className={td}>{kg(c.factoryKg)}</td>
                  <td className={td}>{kg(c.loadedKg)}</td>
                  <td className={`${td} font-semibold ${c.shortKg > 0 ? "text-bad" : "text-ink-3"}`}>{c.shortKg > 0 ? kg(c.shortKg) : "·"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <div className="mt-4 flex flex-wrap items-center gap-3">
        <label className="flex items-center gap-1.5 text-xs text-ink-2">
          <input type="checkbox" checked={onlyShort} onChange={(e) => setOnlyShort(e.target.checked)} className="size-4 accent-[var(--color-accent)]" />
          {t("только нехватка")}
        </label>
        <CopyButton onCopy={copy} excel={t("График отгрузок")} />
      </div>
      <div className="mt-2 overflow-x-auto">
        <table className="w-full min-w-[720px] border-collapse">
          <thead>
            <tr className="border-b border-line">
              <th className={`${th} text-left`}>{t("Код")}</th>
              <th className={`${th} text-left`}>{t("Товар")}</th>
              <th className={`${th} text-right`}>{t("Нужно, кг")}</th>
              <th className={`${th} text-right`}>{t("кор.")}</th>
              <th className={`${th} text-right`}>{t("На заводе, кг")}</th>
              <th className={`${th} text-right`}>{t("Уйдёт в рейсы, кг")}</th>
              <th className={`${th} text-right`}>{t("Произвести, кг")}</th>
              <th className={`${th} text-right`}>{t("кор.")}</th>
            </tr>
          </thead>
          <tbody>
            {items.length === 0 && (
              <tr>
                <td colSpan={8} className="px-2 py-6 text-center text-ink-3">
                  {onlyShort ? t("На заводе хватает товара на все рейсы ближайших дней.") : t("Рейсов в ближайшие дни нет.")}
                </td>
              </tr>
            )}
            {items.map((i) => (
              <tr key={i.productId} className="border-b border-line">
                <td className="px-2 py-1.5 text-ink-3">{i.code ?? ""}</td>
                <td className="max-w-[380px] px-2 py-1.5 text-ink">
                  {i.name}
                  <div className="text-[11px] text-ink-3">{t(i.category)}</div>
                </td>
                <td className={td}>{kg(i.needKg)}</td>
                <td className={`${td} text-ink-3`}>{i.needBoxes != null ? num(i.needBoxes) : "·"}</td>
                <td className={td}>{kg(i.factoryKg)}</td>
                <td className={td}>{kg(i.loadedKg)}</td>
                <td className={`${td} font-semibold ${i.shortKg > 0 ? "text-bad" : "text-ink-3"}`}>{i.shortKg > 0 ? kg(i.shortKg) : "·"}</td>
                <td className={`${td} ${i.shortKg > 0 ? "text-bad" : "text-ink-3"}`}>{i.shortBoxes ? num(i.shortBoxes) : "·"}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p className="mt-3 border-l-2 border-line pl-3 text-xs leading-relaxed text-ink-3">
        {t(
          "«Нужно» — состав рейсов ближайших {days} дней без учёта завода: первый рейс дилера добивает запас до {cover} дн., остальной вес — по доле продаж. «На заводе» — доступно сейчас (остаток − бронь). «Уйдёт в рейсы» — что рейсы разберут по очереди из этого остатка. «Произвести» = нужно − доступно на заводе.",
          { days: data.planDays, cover: data.coverDays },
        )}
        {p.withoutStock.length > 0 && ` ${t("Склада в остатках нет — состав по истории отгрузок: {list}.", { list: p.withoutStock.join(", ") })}`}
      </p>
    </div>
  );
}

/** Кнопки в шапке страницы (десктоп): «Копировать таблицу» (календарь TSV, собран сервером страницы) и «Изменить график». */
export function ScheduleActions({ tsv, canManage }: { tsv: string; canManage: boolean }) {
  const t = useT();
  const [copied, setCopied] = useState<boolean | null>(null);
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(tsv);
      setCopied(true);
    } catch {
      setCopied(false);
    }
    setTimeout(() => setCopied(null), 1800);
  };
  return (
    <div className="flex items-center gap-3 max-lg:hidden">
      <button type="button" onClick={copy} className="inline-flex h-11 items-center gap-2 rounded-[10px] border border-line bg-surface px-4 text-[15px] font-semibold text-ink hover:bg-muted">
        <Copy aria-hidden className="size-4 text-ink-2" />
        {copied === true ? t("Скопировано") : copied === false ? t("Не удалось скопировать") : t("Копировать таблицу")}
      </button>
      {canManage && (
        <Link href="/sales/primary/schedule/setup" className="inline-flex h-11 items-center gap-2 rounded-[10px] bg-accent px-4 text-[15px] font-semibold text-white hover:bg-accent/90">
          <Pencil aria-hidden className="size-4" />
          {t("Изменить график")}
        </Link>
      )}
    </div>
  );
}

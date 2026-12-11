"use client";

import Link from "next/link";
import { usePathname, useSearchParams } from "next/navigation";
import { useEffect, useSyncExternalStore } from "react";
import { Repeat } from "lucide-react";
import { useT } from "@/i18n/client";
import { monthName, monthShort, num } from "@/lib/sales/format";
import { dayMonthOf } from "@/lib/sales/shipments";

// Полоса раздела на «Графике отгрузок» (макет «Продажи · График отгрузок»): месяцы «Ноябрь 2026 | Декабрь 2026 | Январь 2027» и чип
// цикла графика. Полоса живёт в layout раздела, а месяцы и цикл знает ответ страницы: страница сообщает (ReportScheduleStrip), полоса
// читает — через общее хранилище модуля (провайдер в layout не нужен).

export type ScheduleStripInfo = { months: { year: number; month: number }[]; year: number; month: number; anchor: string; capKg: number };

let current: ScheduleStripInfo | null = null;
const listeners = new Set<() => void>();
const subscribe = (l: () => void) => {
  listeners.add(l);
  return () => {
    listeners.delete(l);
  };
};
const publish = (info: ScheduleStripInfo | null) => {
  current = info;
  listeners.forEach((l) => l());
};

/** Страница сообщает полосе свои месяцы и цикл; ничего не рисует. Уход со страницы — полоса пустеет. */
export function ReportScheduleStrip({ info }: { info: ScheduleStripInfo }) {
  const key = JSON.stringify(info);
  useEffect(() => {
    publish(JSON.parse(key) as ScheduleStripInfo);
    return () => publish(null);
  }, [key]);
  return null;
}

const cap = (s: string) => s.charAt(0).toUpperCase() + s.slice(1);

/**
 * Переключатель месяцев графика: ссылки ?year=…&month=… (остальные параметры адреса сохраняются). full — «Декабрь 2026» у всех (десктоп);
 * иначе выбранный месяц полностью, остальные — коротко («Ноя | Декабрь | Янв», телефон).
 */
export function ScheduleMonths({ months, year, month, full }: { months: ScheduleStripInfo["months"]; year: number; month: number; full: boolean }) {
  const t = useT();
  const pathname = usePathname();
  const params = useSearchParams();
  const href = (y: number, m: number) => {
    const next = new URLSearchParams(params);
    next.set("year", String(y));
    next.set("month", String(m));
    return `${pathname}?${next}`;
  };

  return (
    <nav aria-label={t("Месяц")} className="inline-flex rounded-xl border border-line bg-surface p-1">
      {months.map((m) => {
        const on = m.year === year && m.month === month;
        return (
          <Link
            key={`${m.year}-${m.month}`}
            href={href(m.year, m.month)}
            aria-current={on ? "page" : undefined}
            scroll={false}
            className={`inline-flex h-8 items-center whitespace-nowrap rounded-[9px] text-[13px] font-semibold ${full ? "px-3" : "px-2.5"} ${on ? "bg-accent-soft text-accent-strong" : "text-ink-3 hover:text-ink"}`}
          >
            {full ? `${cap(monthName(m.month, t))} ${m.year}` : on ? cap(monthName(m.month, t)) : monthShort(m.month, t)}
          </Link>
        );
      })}
    </nav>
  );
}

/** Полоса раздела на десктопе: месяцы и «Цикл 4 недели · Пн–Сб · с 23.11 · до 40 т/день». Пока страница не сообщила — пусто. */
export function ScheduleStrip() {
  const t = useT();
  const info = useSyncExternalStore(subscribe, () => current, () => null);
  if (!info) return <span className="h-10" />;
  return (
    <div className="flex flex-wrap items-center gap-3 max-lg:hidden">
      <ScheduleMonths months={info.months} year={info.year} month={info.month} full />
      <span className="inline-flex h-10 items-center gap-2 rounded-xl border border-line bg-surface px-3.5 text-[13px] font-medium text-ink-2">
        <Repeat aria-hidden className="size-4 text-ink-3" />
        {t("Цикл 4 недели · Пн–Сб · с {date} · до {cap} т/день", { date: dayMonthOf(info.anchor), cap: num(info.capKg / 1000) })}
      </span>
    </div>
  );
}

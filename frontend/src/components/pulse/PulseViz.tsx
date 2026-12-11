"use client";

import { Check, Circle, Package, Store, Timer, TrendingDown, TrendingUp, User, type LucideIcon } from "lucide-react";
import { useT } from "@/i18n/client";
import type { PulseEvent, PulseLevel, PulseViz as Viz } from "@/lib/pulse";
import styles from "./pulse.module.css";

/** Классы цвета уровня на светлой/тёмной странице (переменные --pulse-* из pulse.module.css). */
export const TONE: Record<PulseLevel, { text: string; fill: string; soft: string; dot: string }> = {
  critical: { text: "text-(--pulse-critical)", fill: "bg-(--pulse-critical-fill)", soft: "bg-(--pulse-critical-soft)", dot: "bg-(--pulse-critical-fill)" },
  warning: { text: "text-(--pulse-warning)", fill: "bg-(--pulse-warning-fill)", soft: "bg-(--pulse-warning-soft)", dot: "bg-(--pulse-warning-fill)" },
  good: { text: "text-(--pulse-good)", fill: "bg-(--pulse-good-fill)", soft: "bg-(--pulse-good-soft)", dot: "bg-(--pulse-good-fill)" },
  info: { text: "text-(--pulse-info)", fill: "bg-(--pulse-info-fill)", soft: "bg-(--pulse-info-soft)", dot: "bg-(--pulse-info-fill)" },
};

export const tone = (level: string) => TONE[(level as PulseLevel) in TONE ? (level as PulseLevel) : "info"];

const DOT_ICONS: Record<string, LucideIcon> = { store: Store, package: Package, user: User };

export type VizSize = "card" | "hero";

const max = (values: number[]) => Math.max(0, ...values.map((v) => Math.abs(v)));
const share = (value: number, of: number) => (of > 0 ? Math.min(1, Math.abs(value) / of) : 0);

/**
 * Инфографика события из его чисел (без фото): занимает всю область родителя (сверху родитель оставляет место под бейджи). Тип неизвестен
 * или данных не хватает — крупная цифра события с изменением. Подписи и числа — как прислал сервер; размеры столбиков — пропорции значений.
 */
export function PulseViz({ event, size = "card" }: { event: Pick<PulseEvent, "viz" | "level" | "metric">; size?: VizSize }) {
  const viz = event.viz;
  const level = event.level;
  switch (viz?.type) {
    case "trend_bars":
      return viz.points && viz.points.length > 1 ? <TrendBars viz={viz} level={level} /> : <Fallback event={event} size={size} />;
    case "compare_bars":
      return viz.prev && viz.curr ? <CompareBars viz={viz} level={level} /> : <Fallback event={event} size={size} />;
    case "compare_columns":
      return viz.prev && viz.curr ? <CompareColumns viz={viz} level={level} size={size} /> : <Fallback event={event} size={size} />;
    case "waffle":
      return viz.total ? <Waffle viz={viz} level={level} size={size} /> : <Fallback event={event} size={size} />;
    case "ring":
      return viz.percent != null ? <Ring viz={viz} level={level} size={size} /> : <Fallback event={event} size={size} />;
    case "streak":
      return viz.curr ? <Streak viz={viz} level={level} /> : <Fallback event={event} size={size} />;
    case "people":
      return viz.count != null ? <People viz={viz} level={level} size={size} /> : <Fallback event={event} size={size} />;
    case "segments":
      return viz.total ? <Segments viz={viz} level={level} /> : <Fallback event={event} size={size} />;
    case "ranking":
      return viz.items && viz.items.length > 0 ? <Ranking viz={viz} level={level} /> : <Fallback event={event} size={size} />;
    default:
      return <Fallback event={event} size={size} />;
  }
}

function Fallback({ event, size }: { event: Pick<PulseEvent, "level" | "metric">; size: VizSize }) {
  const c = tone(event.level);
  const down = event.metric.delta?.trim().startsWith("−") || event.metric.delta?.trim().startsWith("-");
  const Arrow = down ? TrendingDown : TrendingUp;
  return (
    <div className="flex h-full items-center gap-3">
      <span className={`font-bold leading-none tabular-nums ${c.text} ${size === "hero" ? "text-[56px] max-md:text-[40px]" : "text-[40px] max-md:text-[34px]"}`}>
        {event.metric.value}
      </span>
      {event.metric.delta && (
        <span className={`inline-flex items-center gap-1 rounded-lg px-2 py-1 text-[13px] font-bold text-white ${c.fill}`}>
          <Arrow className="size-3.5" aria-hidden />
          {event.metric.delta}
        </span>
      )}
    </div>
  );
}

function TrendBars({ viz, level }: { viz: Viz; level: PulseLevel }) {
  const points = viz.points!;
  const top = max(points.map((p) => p.value));
  const c = tone(level);
  const n = points.length;
  // Короткие числа («41,2 т») — над своими столбиками, как в макете; длинные («1,92 млрд») не помещаются над узкими — строкой сверху справа.
  const legend = points.slice(-2).some((p) => (p.text?.length ?? 0) > 7);
  return (
    <div className="flex h-full flex-col">
      {legend && (
        <div className="mb-1 flex items-baseline justify-end gap-1.5 text-[11px] font-semibold tabular-nums">
          <span className="text-ink-2">{points[n - 2].text}</span>
          <span className="text-ink-3" aria-hidden>
            →
          </span>
          <span className={c.text}>{points[n - 1].text}</span>
        </div>
      )}
      <div className="flex min-h-0 flex-1 items-end gap-[3%]">
        {points.map((p, i) => {
          const last = i === n - 1;
          const prev = i === n - 2;
          return (
            <div key={`${p.label}-${i}`} className="flex h-full min-w-0 flex-1 flex-col items-center justify-end gap-1">
              {!legend && (last || prev) && p.text && (
                <span className={`whitespace-nowrap text-[11px] font-semibold tabular-nums ${last ? c.text : "text-ink-2"}`}>{p.text}</span>
              )}
              <div
                className={`${styles.growY} w-full rounded-t-[5px] ${last ? c.fill : prev ? `${c.fill} opacity-45` : "bg-(--pulse-prev)"}`}
                style={{ height: `${4 + share(p.value, top) * 72}%`, animationDelay: `${i * 30}ms` }}
              />
            </div>
          );
        })}
      </div>
      <div className="mt-1.5 flex justify-between text-[10.5px] text-ink-3">
        <span>{points[0].label}</span>
        <span>{points[n - 1].label}</span>
      </div>
    </div>
  );
}

function CompareBars({ viz, level }: { viz: Viz; level: PulseLevel }) {
  const t = useT();
  const c = tone(level);
  const top = max([viz.prev!.value, viz.curr!.value]);
  const rows = [
    { v: viz.prev!, cur: false },
    { v: viz.curr!, cur: true },
  ];
  return (
    <div className="flex h-full flex-col justify-center gap-3">
      {rows.map(({ v, cur }) => (
        <div key={cur ? "curr" : "prev"}>
          <div className="mb-1 flex items-baseline justify-between gap-3 text-[11px]">
            <span className="truncate text-ink-3">{v.label ? t(v.label) : ""}</span>
            <span className={`shrink-0 font-semibold tabular-nums ${cur ? c.text : "text-ink-2"}`}>{v.text}</span>
          </div>
          <div
            className={`${styles.growX} h-3.5 rounded-full ${cur ? c.fill : "bg-(--pulse-prev)"}`}
            style={{ width: `${Math.max(3, share(v.value, top) * 100)}%` }}
          />
        </div>
      ))}
      {viz.note && <p className="truncate text-[11px] text-ink-2">{viz.note}</p>}
    </div>
  );
}

function Dots({ dots, size }: { dots: NonNullable<Viz["dots"]>[number]; size: VizSize }) {
  const t = useT();
  const c = tone(dots.tone);
  const Icon = DOT_ICONS[dots.icon] ?? Circle;
  const shown = Math.min(dots.total, 16);
  const px = size === "hero" ? "size-4 max-md:size-[11px]" : "size-[11px]";
  return (
    <div className="min-w-0">
      <div className="flex items-baseline gap-2">
        <span className={`font-bold tabular-nums ${c.text} ${size === "hero" ? "text-[22px] max-md:text-[15px]" : "text-[15px]"}`}>
          {t("{marked} из {total}", { marked: dots.marked, total: dots.total })}
        </span>
        <span className="truncate text-[11px] text-ink-2">{t(dots.label)}</span>
      </div>
      <div className="mt-1.5 flex flex-wrap gap-1" aria-hidden>
        {Array.from({ length: shown }, (_, i) => (
          <span key={i} className={`grid ${px} place-items-center rounded-full ${i < dots.marked ? `${c.fill} text-white` : "border border-line-strong bg-surface text-ink-4"}`}>
            {size === "hero" && <Icon className="size-2.5 max-md:hidden" strokeWidth={2.2} />}
          </span>
        ))}
      </div>
    </div>
  );
}

function CompareColumns({ viz, level, size }: { viz: Viz; level: PulseLevel; size: VizSize }) {
  const t = useT();
  const c = tone(level);
  const top = max([viz.prev!.value, viz.curr!.value]);
  const hero = size === "hero";
  const down = viz.delta?.startsWith("−") || viz.delta?.startsWith("-");
  const Arrow = down ? TrendingDown : TrendingUp;
  // Кружки «N из M» — только у главного события (в карточке им не хватает места) и только если отмечено хоть что-то.
  const dots = hero ? (viz.dots ?? []).filter((d) => d.marked > 0).slice(0, 2) : [];
  const side = dots.length > 0 || !!(viz.note && hero);
  const column = (v: NonNullable<Viz["prev"]>, cur: boolean) => (
    <div className={`flex h-full flex-col items-center justify-end ${hero ? (side ? "w-24 max-md:w-[70px]" : "w-36 max-md:w-[84px]") : "w-[76px]"}`}>
      <span className={`mb-1 whitespace-nowrap font-bold tabular-nums ${cur ? c.text : "text-ink-2"} ${hero ? "text-[18px] max-md:text-[13px]" : "text-[13px]"}`}>
        {v.text}
      </span>
      <div className={`${styles.growY} w-full rounded-t-lg ${cur ? c.fill : "bg-(--pulse-prev)"}`} style={{ height: `${6 + share(v.value, top) * (hero ? 66 : 52)}%` }} />
      {v.label && <span className="mt-1 line-clamp-2 max-w-full text-center text-[10.5px] leading-tight text-ink-3">{t(v.label)}</span>}
    </div>
  );
  return (
    <div className={`flex h-full ${hero ? "gap-8 max-md:gap-4" : "gap-4"}`}>
      <div className="flex h-full shrink-0 items-end gap-3">
        {column(viz.prev!, false)}
        {column(viz.curr!, true)}
        {viz.delta && (
          <span className={`mb-[30%] inline-flex items-center gap-1 self-center rounded-lg px-2 py-1 font-bold text-white ${c.fill} ${hero ? "text-[14px] max-md:text-[12px]" : "text-[12px]"}`}>
            <Arrow className="size-3.5" aria-hidden />
            {viz.delta}
          </span>
        )}
      </div>
      {side && (
        <div className="flex min-w-0 flex-1 flex-col justify-center gap-4">
          {dots.map((d) => (
            <Dots key={d.label} dots={d} size={size} />
          ))}
          {viz.note && hero && <p className="rounded-xl bg-surface px-3 py-2 text-[12px] font-medium text-ink max-md:hidden">{viz.note}</p>}
        </div>
      )}
    </div>
  );
}

function Waffle({ viz, level, size }: { viz: Viz; level: PulseLevel; size: VizSize }) {
  const t = useT();
  const c = tone(level);
  const total = viz.total!;
  const marked = Math.min(viz.marked ?? 0, total);
  // Клеток — сколько позиций; колонок больше при большом числе, чтобы поместились все (не пропорция — каждая клетка своя позиция).
  const cols = total <= 140 ? 20 : total <= 300 ? 30 : 40;
  const cell = total <= 140 ? (size === "hero" ? 12 : 9) : total <= 300 ? 6 : 4;
  const gap = total <= 140 ? 3 : 2;
  return (
    <div className="flex h-full items-center gap-5">
      <div className="grid shrink-0" style={{ gridTemplateColumns: `repeat(${cols}, ${cell}px)`, gap }} aria-hidden>
        {Array.from({ length: Math.min(total, 800) }, (_, i) => (
          <span key={i} className={`rounded-[2px] ${i < marked ? c.fill : "bg-(--pulse-prev)"}`} style={{ width: cell, height: cell }} />
        ))}
      </div>
      <div className="min-w-0">
        <div className={`font-bold leading-none tabular-nums ${c.text} ${size === "hero" ? "text-[52px]" : "text-[40px] max-md:text-[32px]"}`}>{marked}</div>
        {viz.caption && <div className="mt-1 text-[11px] text-ink-2">{t(viz.caption)}</div>}
        {viz.badge && <span className={`mt-2 inline-block rounded-md px-1.5 py-0.5 text-[10.5px] font-bold ${c.soft} ${c.text}`}>{viz.badge}</span>}
      </div>
    </div>
  );
}

function Ring({ viz, level, size }: { viz: Viz; level: PulseLevel; size: VizSize }) {
  const t = useT();
  const c = tone(level);
  const px = size === "hero" ? 150 : 112;
  const stroke = px * 0.1;
  const r = (px - stroke) / 2;
  const len = 2 * Math.PI * r;
  const value = Math.max(0, Math.min(100, viz.percent!));
  const color = `var(--pulse-${level}-fill)`;
  const rows = [
    viz.prevPercent != null ? { label: viz.legend?.[0], value: viz.prevPercent, cur: false } : null,
    { label: viz.legend?.[1] ?? viz.caption, value: viz.percent!, cur: true },
  ].filter((x): x is { label: string | null | undefined; value: number; cur: boolean } => x !== null);
  return (
    <div className="flex h-full items-center gap-6 max-md:gap-4">
      <div className="relative shrink-0 max-md:scale-[0.82]" style={{ width: px, height: px }}>
        <svg viewBox={`0 0 ${px} ${px}`} width={px} height={px} aria-hidden className="-rotate-90">
          <circle cx={px / 2} cy={px / 2} r={r} fill="none" stroke="var(--pulse-prev)" strokeWidth={stroke} />
          <circle cx={px / 2} cy={px / 2} r={r} fill="none" stroke={color} strokeWidth={stroke} strokeLinecap="round" strokeDasharray={`${(value / 100) * len} ${len}`} />
        </svg>
        <div className="absolute inset-0 grid place-items-center text-center">
          <div>
            <div className={`font-bold leading-none tabular-nums ${c.text} ${size === "hero" ? "text-[30px]" : "text-[22px]"}`}>{fmt(viz.percent!)}%</div>
            {viz.caption && <div className="mt-1 text-[10.5px] text-ink-3">{t(viz.caption)}</div>}
          </div>
        </div>
      </div>
      <div className="flex min-w-0 flex-1 flex-col justify-center gap-3">
        {rows.map((row) => (
          <div key={row.cur ? "curr" : "prev"}>
            <div className="mb-1 flex justify-between gap-2 text-[11px]">
              <span className="truncate text-ink-3">{row.label ? t(row.label) : ""}</span>
              <span className={`font-semibold tabular-nums ${row.cur ? c.text : "text-ink-2"}`}>{fmt(row.value)}%</span>
            </div>
            <div className="h-2.5 rounded-full bg-(--pulse-prev)/40">
              <div className={`${styles.growX} h-full rounded-full ${row.cur ? c.fill : "bg-(--pulse-prev)"}`} style={{ width: `${Math.max(2, Math.min(100, row.value))}%` }} />
            </div>
          </div>
        ))}
        {viz.badge && <span className={`self-start rounded-md px-1.5 py-0.5 text-[10.5px] font-bold ${c.soft} ${c.text}`}>{viz.badge}</span>}
      </div>
    </div>
  );
}

const fmt = (n: number) => (Math.round(n * 10) / 10).toLocaleString("ru-RU");

function Streak({ viz, level }: { viz: Viz; level: PulseLevel }) {
  const t = useT();
  const c = tone(level);
  return (
    <div className="flex h-full flex-col justify-center gap-3">
      <div className="flex items-end gap-4">
        {viz.prev && (
          <div>
            <div className="text-[10.5px] text-ink-3">{viz.prev.label ? t(viz.prev.label) : ""}</div>
            <div className="text-[20px] font-bold tabular-nums text-ink-2">{viz.prev.text}</div>
          </div>
        )}
        <span className="pb-1.5 text-ink-3" aria-hidden>
          →
        </span>
        <div>
          <div className="text-[10.5px] text-ink-3">{viz.curr!.label}</div>
          <div className={`text-[30px] font-bold leading-none tabular-nums ${c.text}`}>{viz.curr!.text}</div>
        </div>
      </div>
      {viz.days && viz.days.length > 0 && (
        <div className="flex flex-wrap items-center gap-1.5">
          {viz.days.map((d, i) => (
            <span key={`${d}-${i}`} className={`inline-flex items-center gap-0.5 rounded-md px-1.5 py-1 text-[10.5px] font-bold text-white ${c.fill}`}>
              <Check className="size-3" strokeWidth={3} aria-hidden />
              {t(d)}
            </span>
          ))}
          {viz.caption && <span className="text-[10.5px] text-ink-2">{t(viz.caption)}</span>}
        </div>
      )}
    </div>
  );
}

function People({ viz, level, size }: { viz: Viz; level: PulseLevel; size: VizSize }) {
  const t = useT();
  const c = tone(level);
  const count = viz.count!;
  const shown = Math.min(count, size === "hero" ? 10 : 7);
  return (
    <div className="flex h-full flex-col justify-center gap-3">
      <div className="flex flex-wrap gap-1.5" aria-hidden>
        {Array.from({ length: shown }, (_, i) => (
          <span key={i} className={`grid size-9 place-items-center rounded-full border-2 max-md:size-7 ${c.text} border-current bg-surface`}>
            <User className="size-4 max-md:size-3.5" />
          </span>
        ))}
        {count > shown && <span className="grid h-9 place-items-center rounded-full bg-surface px-2 text-[12px] font-bold text-ink-2 max-md:h-7">+{count - shown}</span>}
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <span className={`text-[28px] font-bold leading-none tabular-nums ${c.text}`}>{t("{count} чел.", { count })}</span>
        {viz.badge && (
          <span className="inline-flex items-center gap-1 rounded-md bg-surface px-1.5 py-0.5 text-[10.5px] font-semibold text-ink">
            <Timer className="size-3" aria-hidden />
            {t(viz.badge)}
          </span>
        )}
      </div>
    </div>
  );
}

function Segments({ viz, level }: { viz: Viz; level: PulseLevel }) {
  const t = useT();
  const c = tone(level);
  const step = Math.max(1, viz.segmentSize ?? 1);
  const segments = Math.min(60, Math.ceil(viz.total! / step));
  const done = Math.floor((viz.done ?? 0) / step);
  const near = Math.floor(((viz.done ?? 0) + (viz.near ?? 0)) / step);
  return (
    <div className="flex h-full flex-col justify-center gap-2.5">
      <div className="flex items-baseline gap-2">
        <span className={`text-[34px] font-bold leading-none tabular-nums ${c.text}`}>{viz.done ?? 0}</span>
        {viz.headline && <span className="text-[11px] text-ink-2">{t(viz.headline)}</span>}
      </div>
      <div className="flex gap-[3px]" aria-hidden>
        {Array.from({ length: segments }, (_, i) => (
          <span key={i} className={`h-4 flex-1 rounded-[3px] ${i < done ? "bg-accent" : i < near ? "bg-accent/35" : "bg-(--pulse-prev)"}`} />
        ))}
      </div>
      {viz.legend && viz.legend.length > 0 && (
        <div className="flex flex-wrap gap-x-3 gap-y-1 text-[10.5px] text-ink-2">
          {viz.legend.map((l) => (
            <span key={l}>{t(l)}</span>
          ))}
          {viz.badge && <span className="font-semibold text-accent-strong">{t(viz.badge)}</span>}
        </div>
      )}
    </div>
  );
}

function Ranking({ viz, level }: { viz: Viz; level: PulseLevel }) {
  const t = useT();
  const c = tone(level);
  const items = viz.items!.slice(0, 4);
  const top = max(items.map((i) => i.value));
  return (
    <div className="flex h-full flex-col justify-center gap-2">
      {items.map((item, i) => (
        <div key={`${item.label}-${i}`} className="flex items-center gap-3">
          <span className="w-28 shrink-0 truncate text-[11.5px] text-ink-2 max-md:w-24">{t(item.label)}</span>
          <div className="min-w-0 flex-1">
            <div
              className={`${styles.growX} h-3 rounded-full ${c.fill}`}
              style={{ width: `${Math.max(4, share(item.value, top) * 100)}%`, opacity: 1 - i * 0.18 }}
            />
          </div>
          <span className="w-12 shrink-0 text-right text-[12px] font-bold tabular-nums text-ink">{item.text ?? item.value}</span>
        </div>
      ))}
      {viz.footer && <p className={`truncate text-[10.5px] font-semibold ${c.text}`}>{viz.footer}</p>}
    </div>
  );
}

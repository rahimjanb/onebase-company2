"use client";

import Link from "next/link";
import {
  ArrowRight,
  ChartLine,
  CircleCheck,
  Factory,
  ListPlus,
  Sparkles,
  Star,
  TrendingDown,
  TrendingUp,
  Users,
  Wallet,
  Warehouse,
  type LucideIcon,
} from "lucide-react";
import { useT } from "@/i18n/client";
import { LEVEL_LABEL, type PulseEvent, type PulsePlanItem } from "@/lib/pulse";
import { PulseViz, tone } from "./PulseViz";

const DEPARTMENT_ICONS: Record<string, LucideIcon> = {
  "chart-line": ChartLine,
  factory: Factory,
  warehouse: Warehouse,
  users: Users,
  wallet: Wallet,
  "circle-check": CircleCheck,
};

export const deptIcon = (name: string): LucideIcon => DEPARTMENT_ICONS[name] ?? ChartLine;

/** Бейдж уровня поверх инфографики: тёмная плашка с цветной точкой. */
export function LevelBadge({ level }: { level: PulseEvent["level"] }) {
  const t = useT();
  return (
    <span className="inline-flex items-center gap-1.5 rounded-md bg-(--pulse-badge) px-2 py-1 text-[11px] font-bold leading-none text-white">
      <span className={`size-1.5 rounded-full ${tone(level).dot}`} aria-hidden />
      {t(LEVEL_LABEL[level])}
    </span>
  );
}

/** Бейдж отдела (и области) поверх инфографики. */
export function DeptBadge({ event }: { event: PulseEvent }) {
  const t = useT();
  const Icon = deptIcon(event.departmentIcon);
  return (
    <span className="inline-flex min-w-0 items-center gap-1.5 rounded-md bg-surface-solid px-2 py-1 text-[11px] font-semibold leading-none text-ink shadow-sm">
      <Icon className="size-3.5 shrink-0" aria-hidden />
      <span className="truncate">
        {t(event.departmentName)}
        {event.scope && event.scope !== event.departmentName ? ` · ${event.scope}` : ""}
      </span>
    </span>
  );
}

/** Пометка новизны: «новое» или «N-й день». */
function Freshness({ event }: { event: PulseEvent }) {
  const t = useT();
  if (event.urgent) return <span className="rounded-md bg-(--pulse-critical-fill) px-1.5 py-1 text-[10.5px] font-bold leading-none text-white">{t("срочно")}</span>;
  if (event.fresh) return null;
  return (
    <span className="rounded-md bg-surface-solid/80 px-1.5 py-1 text-[10.5px] font-semibold leading-none text-ink-2" title={t("То же, что и в прошлые дни")}>
      {t("{n}-й день", { n: event.streak })}
    </span>
  );
}

function Delta({ event, big = false }: { event: PulseEvent; big?: boolean }) {
  if (!event.metric.delta) return null;
  const c = tone(event.metric.deltaTone ?? event.level);
  return <span className={`rounded-md px-1.5 py-0.5 font-bold tabular-nums ${c.soft} ${c.text} ${big ? "text-[13px]" : "text-[11.5px]"}`}>{event.metric.delta}</span>;
}

/** Кнопка «+ Задача». */
export function TaskButton({ onClick, square = false }: { onClick: () => void; square?: boolean }) {
  const t = useT();
  return square ? (
    <button
      type="button"
      onClick={onClick}
      aria-label={t("Создать задачу")}
      className="grid size-10 shrink-0 place-items-center rounded-xl bg-muted text-ink-2 transition-colors hover:bg-line hover:text-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"
    >
      <ListPlus className="size-[18px]" />
    </button>
  ) : (
    <button
      type="button"
      onClick={onClick}
      className="inline-flex h-8 items-center gap-1 rounded-lg bg-muted px-2.5 text-[12.5px] font-semibold text-ink-2 transition-colors hover:bg-line hover:text-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"
    >
      + {t("Задача")}
    </button>
  );
}

/**
 * Карточка события: сверху инфографика на фоне цвета уровня с бейджами, ниже заголовок, цифра с изменением, текст, действие и «+ Задача».
 * На телефоне действие — кнопкой во всю ширину. Нажатие на заголовок — подробности (причины и действия).
 */
export function EventCard({
  event,
  onOpen,
  onTask,
  highlight,
}: {
  event: PulseEvent;
  onOpen: () => void;
  onTask: (() => void) | null;
  highlight: string | null;
}) {
  const t = useT();
  const c = tone(event.level);
  return (
    <article id={`pulse-${event.id}`} className={`flex min-w-0 scroll-mt-24 flex-col overflow-hidden rounded-[18px] border border-line bg-surface ${highlight ?? ""}`}>
      <div className={`relative h-[190px] px-4 pb-3 pt-12 max-md:h-[150px] max-md:pt-11 ${c.soft}`}>
        <div className="absolute inset-x-3 top-3 flex min-w-0 items-center gap-1.5">
          <LevelBadge level={event.level} />
          <DeptBadge event={event} />
          <Freshness event={event} />
        </div>
        <PulseViz event={event} />
      </div>
      <div className="flex flex-1 flex-col gap-1.5 p-4">
        <h3 className="text-[15px] font-bold leading-snug text-ink">
          <button type="button" onClick={onOpen} className="text-left hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
            {event.title}
          </button>
        </h3>
        <div className="flex flex-wrap items-baseline gap-2">
          <span className="text-[22px] font-bold leading-tight tabular-nums text-ink">{event.metric.value}</span>
          <Delta event={event} />
        </div>
        <p className="text-[13px] leading-snug text-ink-2">{event.description}</p>
        <div className="mt-auto flex items-center justify-between gap-2 border-t border-line pt-3 max-md:border-0 max-md:pt-2">
          {event.action ? (
            <>
              <Link href={event.action.href} className="inline-flex items-center gap-1 text-[13px] font-semibold text-accent-strong hover:underline max-md:hidden">
                {t(event.action.label)} <ArrowRight className="size-3.5" aria-hidden />
              </Link>
              <Link
                href={event.action.href}
                className="grid h-10 flex-1 place-items-center rounded-xl bg-muted text-[13px] font-semibold text-ink transition-colors hover:bg-line md:hidden"
              >
                {t(event.action.label)}
              </Link>
            </>
          ) : (
            <span />
          )}
          {onTask && (
            <>
              <span className="max-md:hidden">
                <TaskButton onClick={onTask} />
              </span>
              <span className="md:hidden">
                <TaskButton onClick={onTask} square />
              </span>
            </>
          )}
        </div>
      </div>
    </article>
  );
}

/** Причины события: «Почему — по мнению AI» (тексты модели) или «Почему — по данным» (тексты кода). */
export function Reasons({ event, ai }: { event: PulseEvent; ai: boolean }) {
  const t = useT();
  if (event.reasons.length === 0) return null;
  return (
    <div className="rounded-2xl bg-muted p-4">
      <div className="mb-2 flex items-center gap-1.5 text-[12px] font-semibold text-violet-strong">
        <Sparkles className="size-3.5" aria-hidden />
        {ai ? t("Почему — по мнению AI") : t("Почему — по данным")}
      </div>
      <ul className="space-y-1.5">
        {event.reasons.map((r) => (
          <li key={r} className="flex gap-2 text-[13px] leading-snug text-ink">
            <span className="mt-[7px] size-1 shrink-0 rounded-full bg-ink-3" aria-hidden />
            {r}
          </li>
        ))}
      </ul>
    </div>
  );
}

/**
 * Главное событие дня: на компьютере — инфографика слева (крупно), справа заголовок, цифра, причины и действия; на телефоне — инфографика
 * сверху, ниже текст и кнопка действия во всю ширину с квадратной «задачей».
 */
export function HeroCard({
  event,
  ai,
  onTask,
  highlight,
}: {
  event: PulseEvent;
  ai: boolean;
  onTask: (() => void) | null;
  highlight: string | null;
}) {
  const t = useT();
  const c = tone(event.level);
  const down = event.metric.delta?.startsWith("−") || event.metric.delta?.startsWith("-");
  const Arrow = down ? TrendingDown : TrendingUp;
  return (
    <article
      id={`pulse-${event.id}`}
      className={`grid scroll-mt-24 overflow-hidden rounded-[20px] border border-line bg-surface lg:grid-cols-[minmax(0,620px)_minmax(0,1fr)] ${highlight ?? ""}`}
    >
      <div className={`relative h-[340px] px-6 pb-5 pt-14 lg:h-auto lg:min-h-[340px] max-md:h-[200px] max-md:px-4 max-md:pb-3 max-md:pt-12 ${c.soft}`}>
        <div className="absolute inset-x-4 top-4 flex min-w-0 items-center gap-1.5 max-md:inset-x-3 max-md:top-3">
          <LevelBadge level={event.level} />
          <DeptBadge event={event} />
          <Freshness event={event} />
        </div>
        <PulseViz event={event} size="hero" />
      </div>
      <div className="flex min-w-0 flex-col gap-4 p-7 max-md:gap-3 max-md:p-4">
        <h2 className="text-[24px] font-bold leading-tight text-ink max-md:text-[18px]">{event.title}</h2>
        <div>
          <div className="flex flex-wrap items-center gap-2">
            <span className={`text-[30px] font-bold leading-none tabular-nums max-md:text-[26px] ${c.text}`}>{event.metric.value}</span>
            {event.metric.delta && (
              <span className={`inline-flex items-center gap-1 rounded-md px-1.5 py-0.5 text-[13px] font-bold ${c.soft} ${c.text}`}>
                <Arrow className="size-3.5" aria-hidden />
                {event.metric.delta}
              </span>
            )}
          </div>
          <p className="mt-2 text-[13.5px] leading-snug text-ink-2">{event.description}</p>
        </div>
        <div className="max-md:hidden">
          <Reasons event={event} ai={ai} />
        </div>
        <div className="mt-auto flex flex-wrap items-center gap-2.5 max-md:flex-nowrap">
          {onTask && (
            <button
              type="button"
              onClick={onTask}
              className="inline-flex h-10 items-center gap-1.5 rounded-xl bg-accent px-4 text-[13.5px] font-semibold text-white transition-colors hover:bg-accent-strong max-md:hidden"
            >
              <ListPlus className="size-4" aria-hidden />
              {t("Создать задачу")}
            </button>
          )}
          {event.action && (
            <Link
              href={event.action.href}
              className="inline-flex h-10 items-center justify-center rounded-xl border border-line bg-surface px-4 text-[13.5px] font-semibold text-ink transition-colors hover:border-line-strong max-md:flex-1 max-md:border-0 max-md:bg-accent max-md:text-white"
            >
              {t(event.action.label)}
            </Link>
          )}
          {onTask && (
            <span className="md:hidden">
              <TaskButton onClick={onTask} square />
            </span>
          )}
        </div>
      </div>
    </article>
  );
}

/** План на день: нумерованные действия (переход к событию) и «Создать N задач». */
export function PlanCard({
  plan,
  ai,
  onGo,
  onCreate,
  created,
}: {
  plan: PulsePlanItem[];
  ai: boolean;
  onGo: (eventId: string) => void;
  onCreate: (() => void) | null;
  created: number | null;
}) {
  const t = useT();
  if (plan.length === 0) return null;
  return (
    <section className="flex min-w-0 flex-col gap-4 rounded-[18px] bg-[linear-gradient(160deg,var(--pulse-plan-from),var(--pulse-plan-to))] p-5 text-white">
      <header className="flex items-center gap-2.5">
        <span className="grid size-9 place-items-center rounded-xl bg-white/15">
          <Sparkles className="size-[18px]" aria-hidden />
        </span>
        <h2 className="text-[16px] font-bold">{ai ? t("AI-план на сегодня") : t("План на сегодня")}</h2>
      </header>
      <ol className="space-y-3">
        {plan.map((p, i) => (
          <li key={`${p.text}-${i}`} className="flex gap-3">
            <span className="grid size-6 shrink-0 place-items-center rounded-full bg-white/20 text-[11px] font-bold">{i + 1}</span>
            {p.eventId ? (
              <button type="button" onClick={() => onGo(p.eventId!)} className="text-left text-[13.5px] leading-snug text-white/95 hover:underline">
                {p.text}
              </button>
            ) : (
              <span className="text-[13.5px] leading-snug text-white/95">{p.text}</span>
            )}
          </li>
        ))}
      </ol>
      {onCreate && (
        <button
          type="button"
          onClick={onCreate}
          disabled={created !== null}
          className="mt-auto inline-flex h-11 items-center justify-center gap-2 rounded-xl bg-white text-[13.5px] font-semibold text-[#4b32b8] transition-opacity disabled:opacity-80"
        >
          <ListPlus className="size-4" aria-hidden />
          {created !== null ? t("Создано задач: {n}", { n: created }) : t("Создать задачи: {n}", { n: plan.length })}
        </button>
      )}
    </section>
  );
}

/** Подзаголовок секции «Главное событие дня». */
export function HeroTitle() {
  const t = useT();
  return (
    <h2 className="flex items-center gap-2 text-[17px] font-bold text-ink">
      <Star className="size-[18px] text-(--pulse-warning-fill)" aria-hidden />
      {t("Главное событие дня")}
    </h2>
  );
}

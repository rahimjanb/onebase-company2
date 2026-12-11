"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useCallback, useEffect, useRef, useState } from "react";
import { Activity, ArrowRight, ChevronLeft, ChevronRight, Pause, Play, TrendingDown, TrendingUp } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { LEVEL_LABEL, nextIndex, whenLabel, type PulseEvent, type PulseFeed, type PulseLevel } from "@/lib/pulse";
import { deptIcon } from "./PulseCards";
import styles from "./pulse.module.css";

/** Цвета уровней на тёмной карточке сайдбара (сайдбар тёмный в обеих темах). */
const DARK: Record<PulseLevel, { text: string; bg: string }> = {
  critical: { text: "#FF8A95", bg: "rgb(255 90 106 / 0.2)" },
  warning: { text: "#FFC56E", bg: "rgb(246 169 59 / 0.2)" },
  good: { text: "#5EE3A0", bg: "rgb(43 212 125 / 0.2)" },
  info: { text: "#B7C6FF", bg: "rgb(61 123 255 / 0.2)" },
};

const SLIDE_MS = 3000;
const REFRESH_MS = 10 * 60_000;

/**
 * «Пульс компании» в сайдбаре: карусель до 5 событий последнего пульса, смена каждые 3 секунды по кругу (полоски сверху — как в сторис:
 * слайд меняется, когда текущая заполнилась). Пауза — наведение, фокус внутри, скрытая вкладка, кнопка паузы (Space); «уменьшить
 * движение» — без автосмены. Стрелки, свайп и ←/→ листают вручную (отсчёт заново). Клик по слайду — страница пульса с этим событием,
 * «Все события» — страница сверху. Лента обновляется раз в 10 минут (срочные события дня).
 */
export function PulseCarousel() {
  const t = useT();
  const router = useRouter();
  const [feed, setFeed] = useState<PulseFeed | null | undefined>(undefined);
  const [error, setError] = useState(false);
  const [index, setIndex] = useState(0);
  const [cycle, setCycle] = useState(0);
  const [hover, setHover] = useState(false);
  const [focus, setFocus] = useState(false);
  const [hidden, setHidden] = useState(false);
  const [stopped, setStopped] = useState(false);
  const [reduced, setReduced] = useState(false);
  const start = useRef<number | null>(null);
  // Сайдбар виден только от 1024 px: на телефоне карусель смонтирована, но ленту не грузит.
  const [desktop, setDesktop] = useState(false);
  useEffect(() => {
    const media = window.matchMedia("(min-width: 1024px)");
    const on = () => setDesktop(media.matches);
    on();
    media.addEventListener("change", on);
    return () => media.removeEventListener("change", on);
  }, []);

  const load = useCallback(async () => {
    try {
      const data = await bff<PulseFeed | undefined>("analytik/pulse/feed");
      setFeed(data ?? null);
      setError(false);
    } catch {
      setError(true);
    }
  }, []);

  useEffect(() => {
    if (!desktop) return;
    void load();
    const timer = setInterval(() => void load(), REFRESH_MS);
    return () => clearInterval(timer);
  }, [load, desktop]);

  useEffect(() => {
    const onVisibility = () => setHidden(document.visibilityState !== "visible");
    onVisibility();
    document.addEventListener("visibilitychange", onVisibility);
    const media = window.matchMedia("(prefers-reduced-motion: reduce)");
    const onMotion = () => setReduced(media.matches);
    onMotion();
    media.addEventListener("change", onMotion);
    return () => {
      document.removeEventListener("visibilitychange", onVisibility);
      media.removeEventListener("change", onMotion);
    };
  }, []);

  const events = feed?.events ?? [];
  const count = events.length;
  useEffect(() => {
    if (index >= count) setIndex(0);
  }, [count, index]);

  const move = (step: number) => {
    setIndex((i) => nextIndex(i, count, step));
    setCycle((c) => c + 1);
  };
  const paused = hover || focus || hidden || stopped;
  const auto = count > 1 && !reduced;

  const shell =
    "flex flex-col gap-3 rounded-2xl border border-[#9aa6d866] bg-[linear-gradient(180deg,rgb(255_255_255/0.14),rgb(255_255_255/0.05))] p-[14px] pb-3 shadow-[0_8px_24px_rgb(26_31_46/0.4)]";

  const header = (
    <div className="flex items-center gap-2.5">
      <span className="grid size-8 shrink-0 place-items-center rounded-[10px] bg-white/12">
        <Activity className="size-[17px] text-[#B7C6FF]" strokeWidth={2} aria-hidden />
      </span>
      <div className="min-w-0 flex-1">
        <div className="text-[14px] font-bold leading-tight text-white">{t("Пульс компании")}</div>
        <div className="text-[10px] leading-tight text-[#D5DAE6]">{feed?.aiWritten ? t("AI · события отделов") : t("события отделов за день")}</div>
      </div>
      {feed && count > 0 && (
        <span className="relative grid size-3.5 place-items-center" title={t("Обновляется каждый день")} aria-hidden>
          <span className={`absolute inset-0 rounded-full bg-[#5EE3A040] ${styles.live}`} />
          <span className="size-1.5 rounded-full bg-[#5EE3A0]" />
        </span>
      )}
    </div>
  );

  if (feed === undefined && !error) {
    return (
      <div className={shell} aria-busy="true">
        {header}
        <div className="h-[146px] animate-pulse rounded-xl bg-white/8" />
      </div>
    );
  }

  if (error && !feed) {
    return (
      <div className={shell}>
        {header}
        <div className="rounded-xl border border-white/14 bg-white/8 p-3 text-[12px] text-[#D5DAE6]">
          {t("Не удалось загрузить")}
          <button type="button" onClick={() => void load()} className="mt-2 block font-semibold text-[#B7C6FF] hover:underline">
            {t("Повторить")}
          </button>
        </div>
      </div>
    );
  }

  if (!feed || count === 0) {
    return (
      <Link href="/analytik/pulse" className={`${shell} transition-colors hover:border-[#b7c6ff99]`}>
        {header}
        <p className="rounded-xl border border-white/14 bg-white/8 p-3 text-[12px] leading-snug text-[#D5DAE6]">
          {feed ? t("Заметных событий по вашим разделам нет.") : t("Первый пульс появится утром — после загрузки вчерашних продаж.")}
        </p>
      </Link>
    );
  }

  const current = events[Math.min(index, count - 1)];
  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === "ArrowLeft") {
      e.preventDefault();
      move(-1);
    } else if (e.key === "ArrowRight") {
      e.preventDefault();
      move(1);
    }
  };

  return (
    <section
      role="region"
      aria-roledescription="carousel"
      aria-label={t("Пульс компании")}
      className={shell}
      onMouseEnter={() => setHover(true)}
      onMouseLeave={() => setHover(false)}
      onFocus={() => setFocus(true)}
      onBlur={(e) => !e.currentTarget.contains(e.relatedTarget as Node | null) && setFocus(false)}
      onKeyDown={onKey}
    >
      {header}
      {count > 1 && (
        <div className="flex gap-1" aria-hidden>
          {events.map((e, i) => (
            <span key={e.id} className="h-[3px] flex-1 overflow-hidden rounded-[2px] bg-white/20">
              {i < index && <span className="block h-full w-full bg-white" />}
              {i === index &&
                (auto ? (
                  <span
                    key={`${index}-${cycle}`}
                    className={`block h-full w-full bg-white ${styles.progress} ${paused ? styles.paused : ""}`}
                    style={{ ["--pulse-slide" as string]: `${SLIDE_MS}ms` }}
                    onAnimationEnd={() => move(1)}
                  />
                ) : (
                  <span className="block h-full w-full bg-white" />
                ))}
            </span>
          ))}
        </div>
      )}
      <div
        role="group"
        aria-roledescription="slide"
        aria-label={t("{n} из {total}", { n: index + 1, total: count })}
        onPointerDown={(e) => (start.current = e.clientX)}
        onPointerUp={(e) => {
          if (start.current !== null && Math.abs(e.clientX - start.current) > 40) move(e.clientX < start.current ? 1 : -1);
          start.current = null;
        }}
      >
        <Slide key={`${current.id}-${cycle}`} event={current} onOpen={() => router.push(`/analytik/pulse?event=${current.id}`)} />
      </div>
      <div className="flex items-center gap-2">
        <Link href="/analytik/pulse" className="inline-flex min-w-0 items-center gap-1.5 whitespace-nowrap text-[12px] font-semibold text-white hover:underline">
          {t("Все события")}
          <span className="rounded-full bg-white/15 px-1.5 py-px text-[10.5px] font-bold tabular-nums">{feed.total}</span>
        </Link>
        {count > 1 && (
          <div className="ml-auto flex shrink-0 items-center gap-1">
            <RoundButton label={stopped ? t("Продолжить") : t("Пауза")} onClick={() => setStopped((s) => !s)}>
              {stopped ? <Play className="size-3" /> : <Pause className="size-3" />}
            </RoundButton>
            <RoundButton label={t("Предыдущее событие")} onClick={() => move(-1)}>
              <ChevronLeft className="size-3.5" />
            </RoundButton>
            <RoundButton label={t("Следующее событие")} onClick={() => move(1)}>
              <ChevronRight className="size-3.5" />
            </RoundButton>
          </div>
        )}
      </div>
    </section>
  );
}

function RoundButton({ label, onClick, children }: { label: string; onClick: () => void; children: React.ReactNode }) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-label={label}
      title={label}
      className="grid size-6 place-items-center rounded-full bg-white/10 text-white transition-colors hover:bg-white/20 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#B7C6FF]"
    >
      {children}
    </button>
  );
}

function Slide({ event, onOpen }: { event: PulseEvent; onOpen: () => void }) {
  const t = useT();
  const c = DARK[event.level] ?? DARK.info;
  const Icon = deptIcon(event.departmentIcon);
  const down = event.metric.delta?.startsWith("−") || event.metric.delta?.startsWith("-");
  const Trend = down ? TrendingDown : TrendingUp;
  const when = whenLabel(event.occurredAt);
  const time = when.kind === "today" ? t("сегодня, {time}", { time: when.time }) : when.kind === "yesterday" ? t("вчера") : when.date;
  return (
    <button
      type="button"
      onClick={onOpen}
      className={`flex w-full flex-col gap-2.5 rounded-xl border border-white/14 bg-white/8 p-3 text-left transition-colors hover:bg-white/12 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#B7C6FF] ${styles.slideIn}`}
    >
      <span className="flex w-full items-center gap-2">
        <span className="grid size-[22px] shrink-0 place-items-center rounded-full" style={{ background: c.bg, color: c.text }}>
          <Icon className="size-3" aria-hidden />
        </span>
        <span className="min-w-0 flex-1 truncate text-[11px] font-semibold text-[#EEF1F7]">{t(event.departmentName)}</span>
        <span className="inline-flex shrink-0 items-center gap-1 rounded-md px-1.5 py-0.5 text-[10px] font-bold" style={{ background: c.bg, color: c.text }}>
          <span className="size-[5px] rounded-full" style={{ background: c.text }} aria-hidden />
          {t(LEVEL_LABEL[event.level])}
        </span>
      </span>
      <span className="line-clamp-2 min-h-[34px] text-[13px] font-semibold leading-[17px] text-white">{event.title}</span>
      <span className="block">
        <span className="flex items-center gap-1.5">
          <Trend className="size-[18px] shrink-0" style={{ color: c.text }} aria-hidden />
          <span
            className={`truncate font-bold leading-none tabular-nums ${event.metric.value.length > 8 ? "text-[18px]" : "text-[22px]"}`}
            style={{ color: c.text }}
          >
            {event.metric.value}
          </span>
        </span>
        <span className="mt-1 block truncate text-[10px] text-[#D5DAE6]">
          {event.metric.delta ? `${event.metric.delta} · ` : ""}
          {event.description}
        </span>
      </span>
      <span className="flex w-full items-center justify-between border-t border-white/12 pt-2">
        <span className="inline-flex items-center gap-1 text-[11px] font-semibold text-[#B7C6FF]">
          {t("Подробнее")} <ArrowRight className="size-3" aria-hidden />
        </span>
        <span className="text-[10px] text-[#D5DAE6]">{time}</span>
      </span>
    </button>
  );
}

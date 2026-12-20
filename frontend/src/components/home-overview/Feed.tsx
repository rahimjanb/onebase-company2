"use client";

import Link from "next/link";
import { Activity, ArrowRight, CalendarDays, Sparkles } from "lucide-react";
import { useT } from "@/i18n/client";
import type { AiAlertsView } from "@/lib/ai";
import { insightsOf } from "@/lib/dashboard";
import type { CalendarItem } from "@/lib/my-day";
import { whenLabel, type PulseFeed } from "@/lib/pulse";
import { BlockEmpty, Card, card, focusRing, insetRing, MoreLink } from "./kit";
import styles from "./home.module.css";

/** «Фокус дня» — находки AI-консультанта: нумерованный список со ссылками на действие, «Спросить AI». */
export function FocusCard({ alerts }: { alerts: AiAlertsView }) {
  const t = useT();
  const insights = insightsOf(alerts, t);
  const tone = { bad: "text-[var(--ov-bad-ink)]", warn: "text-[var(--color-warn)]", ok: "text-[var(--ov-ok-ink)]" } as Record<string, string>;
  return (
    <section aria-labelledby="home-focus" className={`${card} ${styles.focus} flex flex-col`}>
      <header className="flex items-start gap-3 px-5 pb-3 pt-4">
        <span className="grid size-8 shrink-0 place-items-center rounded-lg bg-surface text-[var(--ov-link)]">
          <Sparkles className="size-4" aria-hidden />
        </span>
        <div className="min-w-0 flex-1">
          <h3 id="home-focus" className="text-[14.5px] font-semibold text-ink">
            {t("Фокус дня")}
          </h3>
          <p className="text-xs text-ink-3">{t("AI-консультант")}</p>
        </div>
        <Link href="/consultant" className={`inline-flex h-8 shrink-0 items-center gap-1.5 rounded-lg bg-accent px-3 text-[12.5px] font-medium text-white hover:bg-[var(--ov-accent-hover)] ${focusRing}`}>
          <Sparkles className="size-3.5" aria-hidden />
          {t("Спросить AI")}
        </Link>
      </header>
      {insights.length === 0 ? (
        <p className="flex flex-1 items-center px-5 pb-5 text-[13px] text-ink-2">{t("Новых находок нет — консультант проверит данные при следующем проходе.")}</p>
      ) : (
        <ol className="flex flex-1 flex-col gap-2 px-5 pb-5">
          {insights.map((x, i) => (
            <li key={x.id} className="flex gap-3 rounded-lg bg-[var(--home-step)] px-3 py-2.5">
              <span className="grid size-6 shrink-0 place-items-center rounded-full bg-accent-soft text-xs font-semibold text-[var(--ov-link)]" aria-hidden>
                {i + 1}
              </span>
              <span className="min-w-0 flex-1">
                <span className={`block text-[11px] font-semibold uppercase tracking-[0.4px] ${tone[x.level] ?? "text-ink-3"}`}>
                  {t(x.levelLabel)} · {t(x.department)}
                </span>
                <span className="mt-0.5 block text-[13px] leading-5 text-ink">{x.text}</span>
                <Link href={x.href} className={`mt-1 inline-flex items-center gap-1 rounded text-[12.5px] font-medium text-[var(--ov-link)] hover:underline ${focusRing}`}>
                  {t(x.action)}
                  <ArrowRight className="size-3" aria-hidden />
                </Link>
              </span>
            </li>
          ))}
        </ol>
      )}
    </section>
  );
}

const levelDot: Record<string, string> = {
  critical: "bg-[var(--home-bad)]",
  warning: "bg-[var(--home-warn-icon)]",
  good: "bg-[var(--home-ok)]",
  info: "bg-[var(--home-stage-2)]",
};

/** «Пульс компании»: последние события — точка уровня, текст, «отдел · время». */
export function PulseCard({ feed, now }: { feed: PulseFeed; now: Date }) {
  const t = useT();
  const events = [...feed.events].sort((a, b) => b.occurredAt.localeCompare(a.occurredAt)).slice(0, 7);
  return (
    <Card labelledBy="home-pulse" title={t("Пульс компании")} meta={t("последние события")} action={<MoreLink href="/analytik/pulse">{t("Пульс")}</MoreLink>}>
      {events.length === 0 ? (
        <BlockEmpty icon={Activity} text={t("Событий пока нет")} />
      ) : (
        <ul className="flex flex-1 flex-col pb-2">
          {events.map((e) => {
            const when = whenLabel(e.occurredAt, now.toISOString());
            const time = when.kind === "today" ? when.time : when.kind === "yesterday" ? `${t("вчера")} ${when.time}` : `${when.date} ${when.time}`;
            return (
              <li key={e.id}>
                <Link href={`/analytik/pulse?event=${e.id}`} className={`flex gap-3 px-5 py-2 hover:bg-muted/60 ${insetRing}`}>
                  <span className={`mt-1.5 size-2 shrink-0 rounded-full ${levelDot[e.level] ?? levelDot.info}`} aria-hidden />
                  <span className="min-w-0 flex-1">
                    <span className="block text-[13px] leading-5 text-ink">{e.title}</span>
                    <span className="block text-xs text-ink-3">
                      {t(e.departmentName)} · {time}
                    </span>
                  </span>
                </Link>
              </li>
            );
          })}
        </ul>
      )}
    </Card>
  );
}

function EventRow({ item }: { item: CalendarItem }) {
  const t = useT();
  const time = item.allDay || !item.start ? t("весь день") : item.start.slice(0, 5);
  return (
    <li>
      <Link href={item.href} className={`flex items-center gap-3 px-5 py-2 hover:bg-muted/60 ${insetRing}`}>
        <span className={`w-[64px] shrink-0 text-xs font-medium ${item.overdue ? "text-[var(--ov-bad-ink)]" : "text-ink-2"}`}>{time}</span>
        <span className="min-w-0 flex-1 truncate text-[13px] text-ink">{item.title}</span>
      </Link>
    </li>
  );
}

/** «Сегодня в календаре»: события сегодня (нет — «На сегодня событий нет») и блок «Завтра». */
export function CalendarCard({ items, today, tomorrow }: { items: CalendarItem[]; today: string; tomorrow: string }) {
  const t = useT();
  const now = items.filter((i) => i.date.slice(0, 10) === today);
  const next = items.filter((i) => i.date.slice(0, 10) === tomorrow);
  return (
    <Card labelledBy="home-calendar" title={t("Сегодня в календаре")} action={<MoreLink href="/calendar">{t("Календарь")}</MoreLink>}>
      {now.length === 0 ? (
        <div className="flex flex-col items-center gap-2 px-5 py-5 text-center">
          <span className="grid size-10 place-items-center rounded-xl bg-muted text-ink-3">
            <CalendarDays className="size-5" aria-hidden />
          </span>
          <p className="text-[13px] text-ink-2">{t("На сегодня событий нет")}</p>
        </div>
      ) : (
        <ul className="pb-1">
          {now.slice(0, 5).map((i) => (
            <EventRow key={i.id} item={i} />
          ))}
        </ul>
      )}
      <div className="mt-auto border-t border-[var(--ov-divider)] pb-2 pt-3">
        <p className="px-5 pb-1 text-[11px] font-semibold uppercase tracking-[0.6px] text-ink-3">{t("Завтра")}</p>
        {next.length === 0 ? (
          <p className="px-5 py-1.5 text-[13px] text-ink-3">{t("Событий нет")}</p>
        ) : (
          <ul>
            {next.slice(0, 3).map((i) => (
              <EventRow key={i.id} item={i} />
            ))}
          </ul>
        )}
      </div>
    </Card>
  );
}

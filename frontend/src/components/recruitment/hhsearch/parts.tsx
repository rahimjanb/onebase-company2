"use client";

import { CheckCircle2, CircleHelp, XCircle } from "lucide-react";
import { useT } from "@/i18n/client";
import { freshnessBadge, jobStatusBadge, type Badge } from "@/lib/hh-freshness";
import { categoryLabel, categoryOf, criterionStatusLabel, scoreTone, toneSoft, toneStroke, toneText, type CriterionResult, type Tone } from "@/lib/hh-search";

/** Процент соответствия кольцом (90 / 75 / 60 — цвет); нет оценки — серое кольцо и «—». Размер 44 — список, 96 — карточка. */
export function MatchRing({ score, size = 56, preliminary }: { score: number | null; size?: 44 | 56 | 96; preliminary?: boolean }) {
  const t = useT();
  const tone = scoreTone(score);
  const r = 42;
  const c = 2 * Math.PI * r;
  const text = size === 96 ? "text-[26px]" : size === 56 ? "text-[17px]" : "text-[13px]";
  return (
    <span
      className="relative inline-grid shrink-0 place-items-center"
      style={{ width: size, height: size }}
      role="img"
      aria-label={score == null ? t("Нет оценки") : t("Соответствие {n}%", { n: score })}
      title={preliminary ? t("Предварительно — по краткому резюме из выдачи поиска") : undefined}
    >
      <svg viewBox="0 0 100 100" className="absolute inset-0 -rotate-90" aria-hidden>
        <circle cx="50" cy="50" r={r} fill="none" stroke="var(--color-muted)" strokeWidth="8" />
        {score != null && (
          <circle cx="50" cy="50" r={r} fill="none" stroke={toneStroke[tone]} strokeWidth="8" strokeLinecap="round" strokeDasharray={preliminary ? `${(c * score) / 100 - 4} 4` : `${(c * score) / 100} ${c}`} />
        )}
      </svg>
      <span className={`font-bold tabular-nums leading-none text-ink ${text}`}>
        {score ?? "—"}
        {score != null && <span className="text-[0.55em] font-semibold text-ink-3">%</span>}
      </span>
    </span>
  );
}

export function Pill({ tone = "neutral", children, title }: { tone?: Tone; children: React.ReactNode; title?: string }) {
  return (
    <span title={title} className={`inline-flex shrink-0 items-center gap-1 whitespace-nowrap rounded-[7px] px-2 py-[3px] text-[11px] font-semibold ${toneSoft[tone]}`}>
      {children}
    </span>
  );
}

/** Свежесть резюме и статус поиска работы (07.12): «обновлено 12 дн. назад» + «Активно ищет работу», «резюме устарело: 150 дн.», «Не ищет работу». */
export function FreshnessPills({ freshness, ageDays, status }: { freshness: string | null; ageDays: number | null; status: string | null }) {
  const t = useT();
  const badges = [freshnessBadge(freshness, ageDays, status), jobStatusBadge(freshness, status)].filter((b): b is Badge => b !== null);
  return (
    <>
      {badges.map((b) => (
        <Pill key={b.text} tone={b.tone}>
          {t(b.text, b.vars)}
        </Pill>
      ))}
    </>
  );
}

export function CategoryPill({ score }: { score: number | null }) {
  const t = useT();
  const cat = categoryOf(score);
  return cat ? <Pill tone={scoreTone(score)}>{t(categoryLabel[cat])}</Pill> : <Pill>{t("не оценено")}</Pill>;
}

/**
 * Разбор оценки: по каждому критерию — полоса шириной в его вес, заполнена баллами; «28/30». Неподтверждённый цитатой критерий — штриховка и
 * пометка, «не указано в резюме» — серым: HR видит разницу между несоответствием и нехваткой данных.
 */
export function Breakdown({ criteria, total }: { criteria: CriterionResult[]; total: number | null }) {
  const t = useT();
  return (
    <div className="space-y-2.5">
      {criteria.map((c) => {
        const share = c.weight > 0 ? c.points / c.weight : 0;
        const tone: Tone = c.status === "not_stated" ? "neutral" : share >= 0.85 ? "ok" : share >= 0.6 ? "accent" : share >= 0.4 ? "warn" : "bad";
        return (
          <div key={c.code}>
            <div className="flex items-baseline justify-between gap-2 text-[13px]">
              <span className="flex min-w-0 items-center gap-1.5 text-ink">
                {c.confirmed ? (
                  <CheckCircle2 className="size-3.5 shrink-0 text-ok" aria-label={t("подтверждено цитатой")} />
                ) : c.status === "not_met" ? (
                  <XCircle className="size-3.5 shrink-0 text-bad" aria-label={t("не соответствует")} />
                ) : (
                  <CircleHelp className="size-3.5 shrink-0 text-ink-4" aria-label={t("не подтверждено")} />
                )}
                <span className="truncate">{t(c.label)}</span>
              </span>
              <span className="shrink-0 tabular-nums text-ink-2">
                <b className="text-ink">{fmt(c.points)}</b>/{c.weight}
              </span>
            </div>
            <div className="mt-1 h-2 overflow-hidden rounded-full bg-muted" aria-hidden>
              <div
                className="h-full rounded-full"
                style={{
                  width: `${Math.round(share * 100)}%`,
                  background: c.confirmed || c.status === "not_met" ? toneStroke[tone] : `repeating-linear-gradient(45deg, ${toneStroke[tone]} 0 4px, transparent 4px 7px)`,
                }}
              />
            </div>
            <span className={`mt-0.5 block text-[11px] ${toneText[c.status === "not_stated" ? "neutral" : tone]}`}>
              {t(criterionStatusLabel[c.status])}
              {!c.confirmed && c.status !== "not_stated" && ` · ${t("без подтверждающей цитаты — не выше половины веса")}`}
            </span>
          </div>
        );
      })}
      {total != null && (
        <div className="flex items-baseline justify-between border-t border-line pt-2 text-[13px]">
          <span className="font-semibold text-ink">{t("Итого")}</span>
          <span className="tabular-nums">
            <b className="text-ink">{total}</b>/100
          </span>
        </div>
      )}
    </div>
  );
}

const fmt = (n: number) => (Number.isInteger(n) ? String(n) : n.toFixed(1).replace(".", ","));

export function Fact({ label, children }: { label: string; children: React.ReactNode }) {
  const t = useT();
  return (
    <div className="min-w-0">
      <dt className="text-[12px] text-ink-3">{t(label)}</dt>
      <dd className="text-[14px] text-ink">{children}</dd>
    </div>
  );
}

export function Bullets({ title, items, tone = "neutral" }: { title: string; items: string[]; tone?: Tone }) {
  const t = useT();
  if (items.length === 0) return null;
  return (
    <div>
      <p className={`text-[12px] font-semibold ${toneText[tone]}`}>{t(title)}</p>
      <ul className="mt-1 list-disc space-y-0.5 pl-5 text-[13px] text-ink">
        {items.map((x) => (
          <li key={x}>{x}</li>
        ))}
      </ul>
    </div>
  );
}

/** Мягкий фон и цвет текста по тону (для бейджей групп и допуска). */
export const toneSoftOf = (tone: Tone) => toneSoft[tone];

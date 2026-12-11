"use client";

import { CornerDownRight, UserRound, UserRoundX } from "lucide-react";
import { useT } from "@/i18n/client";
import { fillRatio, fillTone, initials, type FillTone, type OrgNode, type OrgStaffing, type OrgTone } from "@/lib/hr-org";

/** Цвет роли: точка, текст подписи, мягкий фон аватара. */
export const toneDot: Record<OrgTone, string> = { accent: "bg-accent", success: "bg-ok", warning: "bg-warn", violet: "bg-violet" };
export const toneText: Record<OrgTone, string> = { accent: "text-accent-strong", success: "text-ok", warning: "text-warn", violet: "text-violet-strong" };
export const toneSoft: Record<OrgTone, string> = {
  accent: "bg-accent-soft text-accent-strong",
  success: "bg-ok-soft text-ok",
  warning: "bg-warn-soft text-warn",
  violet: "bg-violet-soft text-violet-strong",
};

const fillBar: Record<FillTone, string> = { ok: "bg-ok", warn: "bg-warn", bad: "bg-bad", none: "bg-line-strong" };
const fillStroke: Record<FillTone, string> = { ok: "var(--color-ok)", warn: "var(--color-warn)", bad: "var(--color-bad)", none: "var(--color-line-strong)" };

/** Полоска укомплектованности: занято / ставок, цвет по порогам 85% / 50%. */
export function FillBar({ s, size = 4, className = "" }: { s: OrgStaffing; size?: 3 | 4 | 6; className?: string }) {
  const r = fillRatio(s) ?? 0;
  return (
    <div className={`w-full overflow-hidden rounded-full bg-muted ${size === 3 ? "h-[3px]" : size === 6 ? "h-1.5" : "h-1"} ${className}`} aria-hidden>
      <div className={`h-full rounded-full ${fillBar[fillTone(s)]}`} style={{ width: `${Math.max(r > 0 ? 3 : 0, r * 100)}%` }} />
    </div>
  );
}

/** Кольцо укомплектованности (телефон, строки регионов). */
export function FillRing({ s, size = 36 }: { s: OrgStaffing; size?: number }) {
  const r = fillRatio(s) ?? 0;
  const radius = (size - 6) / 2;
  const length = 2 * Math.PI * radius;
  return (
    <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} className="shrink-0 -rotate-90" aria-hidden>
      <circle cx={size / 2} cy={size / 2} r={radius} fill="none" stroke="var(--color-muted)" strokeWidth={4} />
      {r > 0 && (
        <circle
          cx={size / 2}
          cy={size / 2}
          r={radius}
          fill="none"
          stroke={fillStroke[fillTone(s)]}
          strokeWidth={4}
          strokeLinecap="round"
          strokeDasharray={`${Math.max(r * length, 2)} ${length}`}
        />
      )}
    </svg>
  );
}

/** «31 вак.» — открытые вакансии; нет — ничего. */
export function VacBadge({ n, className = "" }: { n: number; className?: string }) {
  const t = useT();
  if (n <= 0) return null;
  return (
    <span className={`inline-flex h-5 shrink-0 items-center rounded-md bg-bad-soft px-1.5 text-[11.5px] font-semibold tabular-nums text-bad ${className}`}>
      {t("{n} вак.", { n })}
    </span>
  );
}

/** «145 из 228» + подпись «занято». */
export function FilledOf({ s, label = true, className = "" }: { s: OrgStaffing; label?: boolean; className?: string }) {
  const t = useT();
  return (
    <span className={`whitespace-nowrap text-[13px] tabular-nums text-ink-2 ${className}`}>
      <b className="font-semibold text-ink">{t("{filled} из {positions}", { filled: s.filled, positions: s.positions })}</b>
      {label && <> {t("занято")}</>}
    </span>
  );
}

export function Avatar({ name, tone, size = 34, active = false }: { name: string | null; tone: OrgTone; size?: 30 | 34 | 36 | 42; active?: boolean }) {
  const text = initials(name) || "—";
  return (
    <span
      aria-hidden
      className={`grid shrink-0 place-items-center rounded-full font-semibold ${active ? "bg-accent text-white" : toneSoft[tone]} ${
        size === 42 ? "size-[42px] text-[15px]" : size === 36 ? "size-9 text-[13px]" : size === 30 ? "size-[30px] text-[11px]" : "size-[34px] text-[13px]"
      }`}
    >
      {text.slice(0, size >= 42 ? 2 : 1)}
    </span>
  );
}

/** Роль капсом с цветной точкой: «● КОММЕРЧЕСКИЙ ДИРЕКТОР». */
export function RoleLabel({ node, className = "" }: { node: OrgNode; className?: string }) {
  return (
    <div className={`flex min-w-0 items-start gap-2 text-[11.5px] font-semibold uppercase leading-snug tracking-[0.03em] text-ink-2 ${className}`}>
      <span aria-hidden className={`mt-[5px] size-1.5 shrink-0 rounded-full ${toneDot[node.tone]}`} />
      <span className="line-clamp-2 min-w-0">{node.title}</span>
    </div>
  );
}

/** Кто на ставке: ФИО; нет — «ФИО не указано» (warning), если роли нужен человек. */
export function PersonName({ node, className = "" }: { node: OrgNode; className?: string }) {
  const t = useT();
  if (node.personName) return <span className={className}>{node.personName}</span>;
  return <span className={`${className} text-warn`}>{t("ФИО не указано")}</span>;
}

/** Строка СВР региона: «СВР: Иван Иванов» или «СВР вакансия · общий» (warning). */
export function SvrLine({ node, compact = false }: { node: OrgNode; compact?: boolean }) {
  const t = useT();
  if (node.personName)
    return (
      <span className="flex min-w-0 items-start gap-1.5 text-[13px] text-ink-2">
        {!compact && <UserRound aria-hidden className="mt-0.5 size-3.5 shrink-0 text-ink-3" strokeWidth={1.8} />}
        <span className="min-w-0">{t("СВР: {name}", { name: node.personName })}</span>
      </span>
    );
  return (
    <span className="flex min-w-0 items-start gap-1.5 text-[13px] text-warn">
      {!compact && <UserRoundX aria-hidden className="mt-0.5 size-3.5 shrink-0" strokeWidth={1.8} />}
      <span className="min-w-0">{compact ? t("СВР: вакансия / общий") : t("СВР вакансия · общий")}</span>
    </span>
  );
}

/** Пилюля подчинения: «↳ Подчиняются коммерческому директору». */
export function SubordinationPill({ label }: { label: string }) {
  return (
    <span className="inline-flex h-7 max-w-full items-center gap-1.5 rounded-full border border-accent/40 bg-accent-soft px-3 text-[12.5px] font-medium text-accent-strong">
      <CornerDownRight aria-hidden className="size-3.5 shrink-0" strokeWidth={2} />
      <span className="truncate">{label}</span>
    </span>
  );
}

/** Легенда: цвета укомплектованности, «СВР не назначен», формат «14 из 27» и бейдж вакансий. */
export function OrgLegend({ className = "" }: { className?: string }) {
  const t = useT();
  const row = "flex items-center gap-2.5";
  return (
    <div className={`rounded-2xl border border-line bg-surface p-4 text-[12.5px] text-ink-2 ${className}`}>
      <div className="mb-2.5 text-[11.5px] font-semibold uppercase tracking-[0.04em] text-ink-3">{t("Укомплектованность")}</div>
      <div className="grid gap-1.5">
        <span className={row}>
          <span aria-hidden className="h-1 w-4 rounded-full bg-ok" />
          {t("85% и выше")}
        </span>
        <span className={row}>
          <span aria-hidden className="h-1 w-4 rounded-full bg-warn" />
          {t("50–84%")}
        </span>
        <span className={row}>
          <span aria-hidden className="h-1 w-4 rounded-full bg-bad" />
          {t("ниже 50%")}
        </span>
        <span className={row}>
          <UserRoundX aria-hidden className="size-3.5 text-warn" strokeWidth={1.8} />
          {t("СВР не назначен")}
        </span>
        <span className={`${row} mt-1.5`}>
          <b className="shrink-0 whitespace-nowrap font-semibold tabular-nums text-ink">{t("{filled} из {positions}", { filled: 14, positions: 27 })}</b>
          <span>— {t("занято из ставок")}</span>
        </span>
        <span className={row}>
          <VacBadge n={4} />
          <span>— {t("открытые вакансии")}</span>
        </span>
      </div>
    </div>
  );
}

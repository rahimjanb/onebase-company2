"use client";

import Link from "next/link";
import { MessageSquareText } from "lucide-react";
import { useLocale, useT } from "@/i18n/client";
import { issueHref, type IssuePage } from "@/lib/manage";
import { dateChip } from "@/lib/home-overview";
import { Avatar, BlockEmpty, Card, insetRing, MoreLink } from "./kit";
import styles from "./home.module.css";

/**
 * Вопросы руководства (во всю ширину): четыре счётчика — открыто, срочных (жёлтым), просрочено (красным), решено за месяц (зелёным) — и три
 * последних срочных вопроса: ярлык «Срочно», ответственный, срок (просрочен — красным).
 */
export function IssuesCard({ page }: { page: IssuePage }) {
  const t = useT();
  const locale = useLocale();
  const totals = page.totals;
  const counters = [
    { label: t("Открыто"), value: totals.open, tone: "text-ink", href: "/manage" },
    { label: t("Срочных"), value: totals.urgent, tone: totals.urgent > 0 ? "text-[var(--color-warn)]" : "text-ink", href: "/manage?urgency=urgent" },
    { label: t("Просрочено"), value: totals.overdue, tone: totals.overdue > 0 ? "text-[var(--ov-bad-ink)]" : "text-ink", href: "/manage?overdue=true" },
    { label: t("Решено за месяц"), value: totals.decidedThisMonth, tone: totals.decidedThisMonth > 0 ? "text-[var(--ov-ok-ink)]" : "text-ink", href: "/manage?status=decided" },
  ];
  return (
    <Card labelledBy="home-issues" title={t("Открытые и срочные")} meta={t("срочные — три последних")} action={<MoreLink href="/manage">{t("Все вопросы")}</MoreLink>}>
      <div className="grid flex-1 border-t border-[var(--ov-divider)] lg:grid-cols-[minmax(0,1fr)_minmax(0,1.4fr)]">
        <div className="overflow-hidden border-[var(--ov-divider)] max-lg:border-b lg:border-r">
          <ul className={`${styles.cells} grid h-full grid-cols-2 xl:grid-cols-4 lg:max-xl:grid-cols-2`}>
            {counters.map((c) => (
              <li key={c.label}>
                <Link href={c.href} className={`flex h-full flex-col px-5 py-4 hover:bg-muted/60 ${insetRing}`}>
                  <span className={`text-[24px] font-semibold leading-8 ${c.tone}`}>{c.value}</span>
                  <span className="text-xs text-ink-3">{c.label}</span>
                </Link>
              </li>
            ))}
          </ul>
        </div>
        {page.items.length === 0 ? (
          <BlockEmpty icon={MessageSquareText} text={t("Срочных вопросов нет")} action={{ label: t("Все вопросы"), href: "/manage" }} />
        ) : (
          <ul className="divide-y divide-[var(--ov-divider)]">
            {page.items.slice(0, 3).map((issue) => (
              <li key={issue.id}>
                <Link href={issueHref(issue.id)} className={`flex items-center gap-3 px-5 py-3 hover:bg-muted/60 ${insetRing}`}>
                  <span className="shrink-0 rounded-md bg-[var(--color-warn-soft)] px-1.5 py-0.5 text-[11px] font-semibold text-[var(--color-warn)]">{t("Срочно")}</span>
                  <span className="min-w-0 flex-1 truncate text-[13.5px] font-medium text-ink">{issue.title}</span>
                  {issue.owner && (
                    <span className="flex shrink-0 items-center gap-1.5 max-sm:hidden">
                      <Avatar name={issue.owner.name} size={24} />
                      <span className="max-w-[140px] truncate text-xs text-ink-2">{issue.owner.name}</span>
                    </span>
                  )}
                  <span className={`w-[64px] shrink-0 text-right text-xs font-medium ${issue.overdue ? "text-[var(--ov-bad-ink)]" : "text-ink-3"}`}>
                    {issue.dueDate ? dateChip(issue.dueDate, locale) : "—"}
                  </span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </div>
    </Card>
  );
}

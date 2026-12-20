"use client";

import Link from "next/link";
import { CalendarCheck, ChevronRight, Target, Users } from "lucide-react";
import { useLocale, useT } from "@/i18n/client";
import { plural } from "@/lib/format";
import { barWidth, dayChip, dueTone, planTone } from "@/lib/home-overview";
import type { ManagerKpi } from "@/lib/manage";
import type { DepartmentTasks, PageResult, WorkTask } from "@/lib/tasks";
import { Avatar, BlockEmpty, Card, card, insetRing, MoreLink, useShort } from "./kit";

/** Задачи по отделам: полоса открытых с красной частью просроченных, число открытых, просрочено — красным или «—». */
export function DepartmentsCard({ departments, mobile = false }: { departments: DepartmentTasks[]; mobile?: boolean }) {
  const t = useT();
  const rows = departments.filter((d) => d.hasTasks && d.openTasks > 0).sort((a, b) => b.overdueTasks - a.overdueTasks || b.openTasks - a.openTasks);
  const max = Math.max(0, ...rows.map((d) => d.openTasks));
  return (
    <Card labelledBy={mobile ? "home-departments-m" : "home-departments"} title={t("Задачи по отделам")} meta={t("открыто · просрочено")}
      action={<MoreLink href="/tasks">{t("Задачи")}</MoreLink>}>
      {rows.length === 0 ? (
        <BlockEmpty icon={Users} text={t("Открытых задач в отделах нет")} action={{ label: t("Задачи"), href: "/tasks" }} />
      ) : (
        <ul className="flex flex-1 flex-col justify-around pb-2">
          {rows.slice(0, mobile ? 6 : 8).map((d) => {
            const width = barWidth(d.openTasks, max);
            const late = d.openTasks > 0 ? Math.min(100, (d.overdueTasks / d.openTasks) * 100) : 0;
            return (
              <li key={d.code}>
                <Link href={`/tasks/${d.code}`} className={`grid grid-cols-[minmax(0,118px)_minmax(0,1fr)_32px_40px] items-center gap-3 px-5 py-2 hover:bg-muted/60 ${insetRing}`}>
                  <span className="truncate text-[13px] text-ink">{t(d.name)}</span>
                  <span role="img" aria-label={t("{name}: открыто {open}, просрочено {late}", { name: t(d.name), open: d.openTasks, late: d.overdueTasks })}
                    className="block h-2 overflow-hidden rounded-full bg-[var(--ov-track)]">
                    <span className="flex h-full overflow-hidden rounded-full bg-accent" style={{ width: `${width}%` }}>
                      <span className="ml-auto h-full bg-[var(--home-bad)]" style={{ width: `${late}%` }} />
                    </span>
                  </span>
                  <span className="text-right text-[13px] font-semibold text-ink">{d.openTasks}</span>
                  <span className={`text-right text-[13px] font-semibold ${d.overdueTasks > 0 ? "text-[var(--ov-bad-ink)]" : "text-ink-3"}`}>{d.overdueTasks > 0 ? d.overdueTasks : "—"}</span>
                </Link>
              </li>
            );
          })}
        </ul>
      )}
    </Card>
  );
}

/** Дедлайны недели: плашка дня (просрочено и сегодня — красная), задача, отдел · исполнитель, аватар. */
export function DeadlinesCard({ tasks, today }: { tasks: PageResult<WorkTask>; today: string }) {
  const t = useT();
  const locale = useLocale();
  return (
    <Card labelledBy="home-deadlines" title={t("Дедлайны недели")} meta={t("{n} открыто до воскресенья", { n: tasks.total })}
      action={<MoreLink href="/tasks/all">{t("Все задачи")}</MoreLink>}>
      {tasks.items.length === 0 ? (
        <BlockEmpty icon={CalendarCheck} text={t("Сроков на этой неделе нет")} action={{ label: t("Задачи"), href: "/tasks" }} />
      ) : (
        <ul className="divide-y divide-[var(--ov-divider)] border-t border-[var(--ov-divider)]">
          {tasks.items.slice(0, 6).map((task) => {
            const due = (task.dueDate ?? today).slice(0, 10);
            const tone = task.overdue ? "overdue" : dueTone(due, today);
            const chip = dayChip(due, locale);
            const red = tone !== "soon";
            return (
              <li key={task.id}>
                <Link href={`/tasks/task/${task.id}`} className={`flex items-center gap-3 px-5 py-2.5 hover:bg-muted/60 ${insetRing}`}>
                  <span className={`flex w-11 shrink-0 flex-col items-center rounded-md py-1 leading-none ${red ? "bg-[var(--home-bad-soft)] text-[var(--ov-bad-ink)]" : "bg-muted text-ink-2"}`}>
                    <span className="text-[10px] font-semibold uppercase tracking-[0.4px]">{chip.weekday}</span>
                    <span className="mt-0.5 text-[14px] font-semibold">{chip.day}</span>
                  </span>
                  <span className="min-w-0 flex-1">
                    <span className="block truncate text-[13px] font-medium text-ink">{task.title}</span>
                    <span className="block truncate text-xs text-ink-3">
                      {[t(task.departmentName), task.assigneeName].filter(Boolean).join(" · ")}
                      {tone === "overdue" && <span className="text-[var(--ov-bad-ink)]"> · {t("просрочено")}</span>}
                    </span>
                  </span>
                  {task.assigneeName && <Avatar name={task.assigneeName} />}
                </Link>
              </li>
            );
          })}
        </ul>
      )}
    </Card>
  );
}

/** Менеджеры: план / факт из KPI — выигранные сделки за месяц к плану (сумы); от 100 % — зелёным, ниже 50 % — красным. */
export function ManagersCard({ kpi }: { kpi: ManagerKpi }) {
  const t = useT();
  const short = useShort();
  const rows = kpi.rows.filter((r) => r.manager && r.target?.wonUzs).sort((a, b) => (b.wonPercent ?? 0) - (a.wonPercent ?? 0));
  const color = { ok: "var(--home-ok)", bad: "var(--home-bad)", accent: "var(--color-accent)", none: "var(--ov-track)" };
  const text = { ok: "text-[var(--ov-ok-ink)]", bad: "text-[var(--ov-bad-ink)]", accent: "text-ink", none: "text-ink-3" };
  return (
    <Card labelledBy="home-managers" title={t("Менеджеры: план / факт")} meta={t("выигранные сделки за месяц, сум")} action={<MoreLink href="/crm/kpi">{t("KPI")}</MoreLink>}>
      {rows.length === 0 ? (
        <BlockEmpty icon={Target} text={t("Планы менеджеров на месяц не заданы")} action={{ label: t("KPI менеджеров"), href: "/crm/kpi" }} />
      ) : (
        <ul className="flex flex-1 flex-col justify-around pb-2">
          {rows.slice(0, 6).map((r) => {
            const tone = planTone(r.wonPercent);
            const percent = Math.round(r.wonPercent ?? 0);
            return (
              <li key={r.manager!.id} className="flex items-center gap-3 px-5 py-2">
                <Avatar name={r.manager!.name} />
                <span className="min-w-0 flex-1">
                  <span className="flex items-baseline justify-between gap-2">
                    <span className="truncate text-[13px] text-ink">{r.manager!.name}</span>
                    <span className="shrink-0 text-xs text-ink-3">
                      {short(r.wonUzs ?? 0)} / {short(r.target!.wonUzs!)}
                    </span>
                  </span>
                  <span role="img" aria-label={t("{name}: {p}% плана", { name: r.manager!.name, p: percent })} className="mt-1.5 block h-1.5 overflow-hidden rounded-full bg-[var(--ov-track)]">
                    <span className="block h-full rounded-full" style={{ width: `${Math.min(100, percent)}%`, background: color[tone] }} />
                  </span>
                </span>
                <span className={`w-11 shrink-0 text-right text-[13px] font-semibold ${text[tone]}`}>{percent}%</span>
              </li>
            );
          })}
        </ul>
      )}
    </Card>
  );
}

/** Телефон: строка-ссылка «Дедлайны недели» с числом. */
export function DeadlinesRow({ tasks }: { tasks: PageResult<WorkTask> }) {
  const t = useT();
  const late = tasks.items.filter((x) => x.overdue).length;
  return (
    <Link href="/tasks/all" className={`${card} flex items-center gap-3 px-4 py-3.5 ${insetRing}`}>
      <span className="grid size-8 shrink-0 place-items-center rounded-lg bg-muted text-ink-2">
        <CalendarCheck className="size-4" aria-hidden />
      </span>
      <span className="min-w-0 flex-1">
        <span className="block text-[14px] font-medium text-ink">{t("Дедлайны недели")}</span>
        {late > 0 && <span className="block text-xs font-medium text-[var(--ov-bad-ink)]">{t("просрочено {n}", { n: `${late} ${t(plural(late, ["задача", "задачи", "задач"]))}` })}</span>}
      </span>
      <span className="text-[15px] font-semibold text-ink">{tasks.total}</span>
      <ChevronRight className="size-4 text-ink-3" aria-hidden />
    </Link>
  );
}

import Link from "next/link";
import { AlarmClock, ArrowRight, Workflow } from "lucide-react";
import { AssignmentProblemsSection } from "@/components/requests/process/AssignmentProblemsSection";
import { requireRequests } from "@/components/requests/RequestListPage";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { stampRu, type RequestNav } from "@/lib/procurement";
import { assigneeRoleLabel, dueText, sortMySteps, stepKindLabel, type AssignmentProblems, type MyStep } from "@/lib/procurement-process";
import { apiGet, apiGetOrNull } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Мои этапы · OneBase") };
}

/**
 * «Мои этапы» — этапы процессов закупки, где пользователь исполнитель, соисполнитель или согласующий: просроченные первыми, потом по
 * сроку. Действие — в карточке заявки (панель процесса). Тем, кто назначает ответственных, — этапы без исполнителя и работа отключённых
 * сотрудников с передачей другому.
 */
export default async function MyStepsPage() {
  await requireRequests();
  const t = await getT();
  const nav = await apiGet<RequestNav>("/api/procurement/nav", "/requests/steps");
  const [rows, problems] = await Promise.all([
    apiGet<MyStep[]>("/api/procurement/process/my-steps", "/requests/steps"),
    nav.assignsProcess ? apiGetOrNull<AssignmentProblems>("/api/procurement/process/assignment-problems") : Promise.resolve(null),
  ]);
  const steps = sortMySteps(rows);
  const overdue = steps.filter((s) => s.overdue).length;

  return (
    <>
      <PageHeader
        title={t("Мои этапы")}
        subtitle={t("Этапы процессов закупки, где вы исполнитель или согласующий: просроченные — первыми")}
        breadcrumbs={[{ label: "OneBase", href: "/" }, { label: t("Заявки"), href: "/requests" }, { label: t("Мои этапы") }]}
      />
      <PageBody>
        {steps.length === 0 ? (
          <section className="flex flex-col items-center rounded-2xl border border-line bg-surface px-6 py-14 text-center">
            <span className="grid size-14 place-items-center rounded-2xl bg-ok-soft text-ok">
              <Workflow className="size-7" aria-hidden />
            </span>
            <h2 className="mt-4 text-lg font-semibold text-ink">{t("Этапов, которые ждут вас, нет")}</h2>
            <p className="mt-1.5 max-w-md text-sm text-ink-2">{t("Этап появится здесь, когда заявка по процессу дойдёт до вас.")}</p>
          </section>
        ) : (
          <>
            <p className="mb-3 text-sm text-ink-2">
              {t("Ждут вас: {n}", { n: steps.length })}
              {overdue > 0 && <span className="font-medium text-bad">{` · ${t("просрочено: {n}", { n: overdue })}`}</span>}
            </p>
            <ul className="space-y-2">
              {steps.map((s) => {
                const due = dueText({ dueAt: s.dueAt, overdue: s.overdue, status: "Active" });
                const role = assigneeRoleLabel[s.role];
                return (
                  <li key={s.assignmentId}>
                    <Link
                      href={s.link}
                      className={`group flex flex-wrap items-center gap-3 rounded-2xl border bg-surface p-4 ${due?.overdue ? "border-bad/40 hover:border-bad/70" : "border-line hover:border-accent/50"}`}
                    >
                      <span className="min-w-0 flex-1 basis-60">
                        <span className="flex flex-wrap items-center gap-2 text-xs text-ink-3">
                          <span className="rounded-full bg-accent-soft px-2 py-0.5 font-medium text-accent-strong">{t(stepKindLabel[s.kind] ?? s.kind)}</span>
                          {s.kind === "approval" && <span>{t("уровень {n}", { n: s.level + 1 })}</span>}
                          {role && <span>{t(role)}</span>}
                          <span>{t("с {date}", { date: stampRu(s.enteredAt) })}</span>
                        </span>
                        <span className="mt-1 block font-semibold text-ink group-hover:text-accent-strong">{s.stepName}</span>
                        <span className="line-clamp-2 text-sm text-ink-2">{s.subjectTitle}</span>
                      </span>
                      <span className="flex items-center gap-2 max-sm:w-full max-sm:justify-between">
                        {due && (
                          <span className={`inline-flex items-center gap-1 rounded-full px-2.5 py-1 text-xs font-medium ${due.overdue ? "bg-bad-soft text-bad" : "bg-muted text-ink-2"}`}>
                            {due.overdue && <AlarmClock className="size-3.5" aria-hidden />}
                            {t(due.key, { date: due.date })}
                          </span>
                        )}
                        <ArrowRight className="size-4 text-ink-3 group-hover:text-accent-strong" aria-hidden />
                      </span>
                    </Link>
                  </li>
                );
              })}
            </ul>
          </>
        )}

        {problems && <AssignmentProblemsSection problems={problems} />}
      </PageBody>
    </>
  );
}

import Link from "next/link";
import { ArrowRight, CircleDashed } from "lucide-react";
import { ReassignUserWork } from "@/components/requests/process/ReassignUserWork";
import { getT } from "@/i18n/server";
import { stampRu } from "@/lib/procurement";
import { stepKindLabel, type AssignmentProblems, type InactiveWork } from "@/lib/procurement-process";

/**
 * «Нужно назначить» (тем, кто назначает ответственных): этапы, где по правилу никого не нашлось, и работа отключённых сотрудников с передачей
 * другому. Показывается в «Мои этапы» и в «Настройки → Закупки → Ответственные»; empty — что писать, когда всё назначено (null — ничего).
 */
export async function AssignmentProblemsSection({ problems, empty = null }: { problems: AssignmentProblems; empty?: string | null }) {
  const t = await getT();
  const byUser = new Map<string, { name: string; items: InactiveWork[] }>();
  for (const w of problems.inactive) {
    const group = byUser.get(w.userId) ?? { name: w.userName, items: [] };
    group.items.push(w);
    byUser.set(w.userId, group);
  }
  const unassigned = problems.unassigned;
  if (unassigned.length === 0 && byUser.size === 0) return empty ? <p className="mt-3 text-sm text-ok">{t(empty)}</p> : null;
  return (
    <section className="mt-8" aria-labelledby="steps-problems">
      <h2 id="steps-problems" className="text-base font-semibold text-ink">
        {t("Нужно назначить")}
      </h2>
      <p className="mt-1 text-sm text-ink-2">{t("Этапы, где никого не нашлось по правилу, и работа отключённых сотрудников.")}</p>
      {unassigned.length > 0 && (
        <ul className="mt-3 space-y-2">
          {unassigned.map((u) => (
            <li key={u.stepId}>
              <Link href={u.link} className="group flex flex-wrap items-center gap-3 rounded-2xl border border-warn/30 bg-surface p-4 hover:border-warn/60">
                <CircleDashed className="size-5 shrink-0 text-warn" aria-hidden />
                <span className="min-w-0 flex-1 basis-52">
                  <span className="block font-semibold text-ink group-hover:text-accent-strong">
                    {u.stepName} · {t(stepKindLabel[u.kind] ?? u.kind)}
                  </span>
                  <span className="line-clamp-2 text-sm text-ink-2">{u.subjectTitle}</span>
                </span>
                <span className="text-xs text-ink-3">{t("без исполнителя с {date}", { date: stampRu(u.enteredAt) })}</span>
                <ArrowRight className="size-4 text-ink-3 group-hover:text-accent-strong" aria-hidden />
              </Link>
            </li>
          ))}
        </ul>
      )}
      {byUser.size > 0 && (
        <div className="mt-3 grid gap-3">
          {[...byUser.entries()].map(([id, g]) => (
            <ReassignUserWork key={id} userId={id} userName={g.name} items={g.items} />
          ))}
        </div>
      )}
    </section>
  );
}

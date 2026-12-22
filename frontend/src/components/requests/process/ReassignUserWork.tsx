"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { ArrowRight, UserX } from "lucide-react";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { stampRu } from "@/lib/procurement";
import { stepKindLabel, type InactiveWork, type Lookup } from "@/lib/procurement-process";
import { LookupPicker } from "./LookupPicker";

/**
 * Работа отключённого сотрудника на этапах процессов закупки: список его этапов и «Передать всю работу» другому сотруднику (право
 * «Назначать ответственных»). Передача — на сервере, по каждому активному назначению, с записью в журнал процесса.
 */
export function ReassignUserWork({ userId, userName, items }: { userId: string; userName: string; items: InactiveWork[] }) {
  const t = useT();
  const router = useRouter();
  const [to, setTo] = useState<Lookup | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<number | null>(null);

  const move = async () => {
    if (!to) return setError(t("Выберите сотрудника."));
    setBusy(true);
    setError(null);
    try {
      const res = await bff<{ moved: number }>("procurement/process/reassign-user", { method: "POST", body: JSON.stringify({ fromUserId: userId, toUserId: to.id }) });
      setDone(res.moved);
      router.refresh();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="rounded-2xl border border-warn/30 bg-surface p-4">
      <p className="flex items-center gap-2 font-semibold text-ink">
        <UserX className="size-4 text-warn" aria-hidden /> {userName}
        <span className="text-sm font-normal text-ink-3">{t("отключён · этапов: {n}", { n: items.length })}</span>
      </p>
      <ul className="mt-2 space-y-1">
        {items.map((w) => (
          <li key={w.assignmentId}>
            <Link href={w.link} className="flex flex-wrap items-baseline gap-x-2 text-sm hover:text-accent-strong">
              <span className="min-w-0 truncate text-ink">{w.subjectTitle}</span>
              <span className="text-ink-2">
                {w.stepName} · {t(stepKindLabel[w.kind] ?? w.kind)}
              </span>
              <span className="text-xs text-ink-3">{t("назначен {date}", { date: stampRu(w.assignedAt) })}</span>
            </Link>
          </li>
        ))}
      </ul>
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <div className="min-w-0 flex-1 sm:max-w-xs">
          <LookupPicker path="procurement/process/lookup/users" value={to} onChange={setTo} label={t("Кому передать")} placeholder={t("ФИО сотрудника")} />
        </div>
        <button
          type="button"
          disabled={busy || !to}
          onClick={move}
          className="inline-flex h-10 items-center gap-1.5 rounded-[10px] bg-accent px-3.5 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50"
        >
          {t("Передать всю работу")} <ArrowRight className="size-4" aria-hidden />
        </button>
      </div>
      {done !== null && <p className="mt-2 text-sm text-ok">{t("Передано этапов: {n}", { n: done })}</p>}
      <div className="mt-2">
        <ErrorNote text={error} />
      </div>
    </div>
  );
}

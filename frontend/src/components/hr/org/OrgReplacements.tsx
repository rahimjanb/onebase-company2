"use client";

import { BriefcaseBusiness, ChevronRight, ClipboardList, ExternalLink, FileText, Info, ListChecks, UserRoundCheck, UserRoundX } from "lucide-react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { Sheet } from "@/components/analytik/simulator/SimSheet";
import { useLocale, useT } from "@/i18n/client";
import { formatDate } from "@/i18n/core";
import { bff } from "@/lib/bff";
import { openTask, type ReplacementCandidate, type ReplacementDecision, type ReplacementRequestRef, type Replacements } from "@/lib/hr-org";
import { Avatar } from "./OrgBits";

const pct = (e: number | null) => (e === null ? "—" : `${Math.round(e * 100)}%`);
const kg = (v: number | null) => (v === null ? "—" : Math.round(v).toLocaleString("ru-RU"));

function useMonthLabel() {
  const locale = useLocale();
  return (year: number, month: number, long = false) => {
    const date = new Date(Date.UTC(year, month - 1, 15));
    return long ? `${formatDate(date, locale, { month: "long" })} ${year}` : formatDate(date, locale, { month: "short" }).replace(".", "");
  };
}

/** Отметки состояния: начат подбор (вакансия), поставлена задача, оставлен. */
function StatusBadges({ c, compact = false }: { c: ReplacementCandidate; compact?: boolean }) {
  const t = useT();
  const request = c.request;
  const task = openTask(c);
  const badge = "inline-flex h-6 items-center gap-1 rounded-md px-2 text-[12px] font-medium";
  return (
    <span className="flex flex-wrap gap-1.5">
      {c.status === "kept" && (
        <span className={`${badge} bg-muted text-ink-2`}>
          <UserRoundCheck aria-hidden className="size-3.5" />
          {t("Оставлен")}
        </span>
      )}
      {request && request.status === "Submitted" && (
        <span className={`${badge} bg-accent-soft text-accent-strong`}>
          <FileText aria-hidden className="size-3.5" />
          {t("Заявка № {n}", { n: request.number })}
        </span>
      )}
      {request && request.vacancyNumber && (
        <span className={`${badge} bg-accent-soft text-accent-strong`}>
          <BriefcaseBusiness aria-hidden className="size-3.5" />
          {compact ? t("Подбор") : t("Подбор: V{n}", { n: request.vacancyNumber })}
        </span>
      )}
      {task && (
        <span className={`${badge} bg-warn-soft text-warn`}>
          <ListChecks aria-hidden className="size-3.5" />
          {t("Задача")}
        </span>
      )}
      {c.status === "new" && !request && !task && <span className={`${badge} bg-bad-soft text-bad`}>{t("Решения нет")}</span>}
    </span>
  );
}

/** Три месяца выполнения: «0% · 3% · 11%», каждый — красным (ниже 30%). */
function MonthChips({ c }: { c: ReplacementCandidate }) {
  const label = useMonthLabel();
  return (
    <span className="flex gap-1.5">
      {c.months.map((m) => (
        <span key={`${m.year}-${m.month}`} className="flex min-w-[46px] flex-col items-center rounded-lg bg-bad-soft px-2 py-1" title={label(m.year, m.month, true)}>
          <span className="text-[13px] font-semibold tabular-nums text-bad">{pct(m.execution)}</span>
          <span className="text-[10.5px] text-ink-3">{label(m.year, m.month)}</span>
        </span>
      ))}
    </span>
  );
}

/**
 * «Агенты на замену»: ТП, которые три закрытых месяца подряд выполнили план меньше чем на 30% (план ТП из Linko, факт — как в «Продажах»).
 * Строка — выполнение по месяцам и что уже решено; по нажатию — данные агента и действия. Оставленные до следующего месяца — свёрнуты.
 */
export function OrgReplacements({ data, error, onOpen }: { data: Replacements | null; error: string | null; onOpen: (agentId: number) => void }) {
  const t = useT();
  const label = useMonthLabel();
  const [showKept, setShowKept] = useState(false);
  if (error) return <p className="mb-6 rounded-2xl border border-line bg-surface px-4 py-3 text-[13px] text-bad">{error}</p>;
  if (!data)
    return (
      <div className="mb-6 rounded-2xl border border-line bg-surface px-4 py-4 text-[13px] text-ink-3" aria-busy>
        {t("Считаем агентов на замену по планам и продажам трёх месяцев…")}
      </div>
    );
  if (!data.available) return null;

  const kept = data.candidates.filter((c) => c.status === "kept");
  const rows = showKept ? data.candidates : data.candidates.filter((c) => c.status !== "kept");
  const period =
    data.months.length > 0
      ? `${label(+data.months[0].slice(0, 4), +data.months[0].slice(5), true)} — ${label(+data.months[data.months.length - 1].slice(0, 4), +data.months[data.months.length - 1].slice(5), true)}`
      : "";
  return (
    <section className="mb-7 overflow-hidden rounded-2xl border border-line bg-surface" aria-labelledby="org-replacements">
      <div className="flex flex-wrap items-start justify-between gap-3 border-b border-line px-4 py-3.5 sm:px-5">
        <div className="min-w-0">
          <h2 id="org-replacements" className="flex items-center gap-2 text-[15px] font-bold text-ink">
            <UserRoundX aria-hidden className="size-4 text-bad" strokeWidth={1.9} />
            {t("Агенты на замену")}
            <span className="rounded-md bg-bad-soft px-1.5 text-[12.5px] tabular-nums text-bad">{data.candidates.length - kept.length}</span>
          </h2>
          <p className="mt-0.5 text-[12.5px] leading-snug text-ink-2">
            {t("ТП, которые {period} каждый месяц выполнили план меньше чем на {threshold}% — три закрытых месяца подряд", {
              period,
              threshold: Math.round(data.threshold * 100),
            })}
          </p>
        </div>
        {kept.length > 0 && (
          <button type="button" onClick={() => setShowKept((v) => !v)} aria-pressed={showKept} className="h-8 rounded-lg border border-line px-3 text-[12.5px] text-ink-2 hover:text-ink">
            {showKept ? t("Скрыть оставленных") : t("Оставленные: {n}", { n: kept.length })}
          </button>
        )}
      </div>
      {rows.length === 0 ? (
        <p className="flex items-start gap-2 px-4 py-4 text-[13px] text-ink-2 sm:px-5">
          <Info aria-hidden className="mt-0.5 size-3.5 shrink-0 text-ink-3" />
          {data.candidates.length === 0
            ? t("Таких агентов нет: каждый ТП хотя бы в одном из трёх месяцев выполнил 30% плана или больше.")
            : t("Все агенты на замену оставлены до следующего закрытого месяца.")}
        </p>
      ) : (
        <ul>
          {rows.map((c) => (
            <li key={c.agentId} className="border-b border-line last:border-b-0">
              <button
                type="button"
                data-replacement={c.agentId}
                onClick={() => onOpen(c.agentId)}
                className={`flex w-full flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3 text-left hover:bg-muted focus-visible:bg-muted focus-visible:outline-none sm:px-5 ${c.status === "kept" ? "opacity-70" : ""}`}
              >
                <span className="flex min-w-0 flex-1 basis-[220px] items-center gap-3">
                  <Avatar name={c.name.replace(/^\d+\s+/, "")} tone="warning" size={36} />
                  <span className="min-w-0">
                    <span className="block truncate text-[14.5px] font-semibold text-ink">{c.name}</span>
                    <span className="block truncate text-[12.5px] text-ink-2">
                      {[c.regionName, c.directionName, c.supervisor ? t("СВР: {name}", { name: c.supervisor }) : null].filter(Boolean).join(" · ")}
                    </span>
                  </span>
                </span>
                <MonthChips c={c} />
                <span className="flex min-w-[150px] items-center justify-between gap-2 max-sm:w-full">
                  <StatusBadges c={c} compact />
                  <ChevronRight aria-hidden className="size-4 shrink-0 text-ink-3" />
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

type Mode = null | "request" | "keep" | "task";

/**
 * Панель агента на замену: план, факт и выполнение по месяцам, визиты и заказы, что уже решено и история; действия — начать подбор
 * (черновик вакансии в «Подборе» и +1 вакансия в регионе структуры), оставить с причиной, задача СВР / PM, карточка агента в «Продажах».
 */
export function ReplacementPanel({
  candidate,
  data,
  onClose,
  onChanged,
}: {
  candidate: ReplacementCandidate;
  data: Replacements;
  onClose: () => void;
  onChanged: (c: ReplacementCandidate) => void;
}) {
  const router = useRouter();
  const t = useT();
  const locale = useLocale();
  const label = useMonthLabel();
  const [mode, setMode] = useState<Mode>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [reason, setReason] = useState("");
  const [assignee, setAssignee] = useState<string>(candidate.assignees[0]?.id ?? "");
  const [due, setDue] = useState(() => {
    const d = new Date();
    d.setDate(d.getDate() + 3);
    return d.toISOString().slice(0, 10);
  });
  const [note, setNote] = useState("");
  const request = candidate.request;
  const last = candidate.months[candidate.months.length - 1];

  const run = async (path: string, body: unknown) => {
    setBusy(true);
    setError(null);
    try {
      const next = await bff<ReplacementCandidate>(`hr/org/replacements/${candidate.agentId}/${path}`, { method: "POST", body: JSON.stringify(body) });
      setMode(null);
      onChanged(next);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  // Заявка на замену: HR подтверждает предложение OneBase, руководитель выдвигает с причиной; дальше — в HR → «Заявки на замену».
  const requestReplacement = async () => {
    setBusy(true);
    setError(null);
    try {
      const made = await bff<ReplacementRequestRef>(`hr/org/replacements/${candidate.agentId}/request`, {
        method: "POST",
        body: JSON.stringify({ note: reason || null, system: data.canConfirm }),
      });
      router.push(`/hr/replacements?request=${made.id}`);
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
    }
  };

  const input = "w-full rounded-[9px] border border-line bg-surface px-3 text-[14px] text-ink outline-none focus:border-accent focus:ring-2 focus:ring-accent/25";
  const button = "flex h-9 items-center gap-1.5 rounded-[9px] border border-line px-3 text-[13px] font-medium text-ink hover:bg-muted disabled:opacity-50";
  const primary = "flex h-9 items-center gap-1.5 rounded-[9px] bg-accent px-3.5 text-[13px] font-semibold text-white hover:bg-accent-strong disabled:opacity-60";

  return (
    <Sheet
      open
      onClose={onClose}
      label="Агент на замену"
      width="md:w-[480px]"
      header={
        <div className="min-w-0">
          <div className="flex items-center gap-2 text-[11.5px] font-semibold uppercase tracking-[0.04em] text-bad">
            <UserRoundX aria-hidden className="size-3.5" />
            {t("Агент на замену")}
          </div>
          <div className="mt-0.5 truncate text-[12px] text-ink-3">{[candidate.regionName, candidate.orgNodeTitle ? t("в структуре: {name}", { name: candidate.orgNodeTitle }) : null].filter(Boolean).join(" · ")}</div>
        </div>
      }
      footer={
        mode === null ? (
          <div className="flex flex-wrap gap-2">
            {request ? (
              <Link href={`/hr/replacements?request=${request.id}`} className={primary}>
                <FileText aria-hidden className="size-3.5" />
                {t("Заявка на замену № {n}", { n: request.number })}
              </Link>
            ) : data.canConfirm || data.canRequest ? (
              <button
                type="button"
                onClick={() => {
                  setReason("");
                  setMode("request");
                }}
                className={primary}
              >
                <BriefcaseBusiness aria-hidden className="size-3.5" />
                {data.canConfirm ? t("Подтвердить замену") : t("Предложить на замену")}
              </button>
            ) : null}
            <button type="button" onClick={() => setMode("task")} className={button}>
              <ClipboardList aria-hidden className="size-3.5" />
              {t("Задача СВР / PM")}
            </button>
            {candidate.status !== "kept" && (
              <button type="button" onClick={() => setMode("keep")} className={button}>
                <UserRoundCheck aria-hidden className="size-3.5" />
                {t("Оставить")}
              </button>
            )}
            <Link href={`/sales/agents/${candidate.agentId}?year=${last?.year}&month=${last?.month}`} className={button}>
              <ExternalLink aria-hidden className="size-3.5" />
              {t("Карточка агента")}
            </Link>
          </div>
        ) : null
      }
    >
      <div className="grid gap-5 py-4">
        <div className="flex items-center gap-3.5">
          <Avatar name={candidate.name.replace(/^\d+\s+/, "")} tone="warning" size={42} />
          <div className="min-w-0">
            <span className="block text-[17px] font-bold text-ink">{candidate.name}</span>
            <span className="block text-[13px] text-ink-2">
              {[
                candidate.regionName,
                candidate.supervisor ? t("СВР: {name}", { name: candidate.supervisor }) : t("СВР не назначен"),
                candidate.directionName ? (candidate.manager ? `${candidate.directionName} (${candidate.manager})` : candidate.directionName) : null,
              ]
                .filter(Boolean)
                .join(" · ")}
            </span>
          </div>
        </div>
        <StatusBadges c={candidate} />

        <div className="overflow-x-auto rounded-xl border border-line">
          <table className="w-full text-[13px] tabular-nums">
            <thead className="bg-muted text-[12px] text-ink-3">
              <tr>
                <th className="px-3 py-2 text-left font-medium">{t("Месяц")}</th>
                <th className="px-3 py-2 text-right font-medium">{t("План, кг")}</th>
                <th className="px-3 py-2 text-right font-medium">{t("Факт, кг")}</th>
                <th className="px-3 py-2 text-right font-medium">{t("Выполнение")}</th>
                <th className="px-3 py-2 text-right font-medium">{t("Визиты")}</th>
                <th className="px-3 py-2 text-right font-medium">{t("Заказы")}</th>
              </tr>
            </thead>
            <tbody>
              {candidate.months.map((m) => (
                <tr key={`${m.year}-${m.month}`} className="border-t border-line">
                  <td className="whitespace-nowrap px-3 py-2 text-ink">{label(m.year, m.month, true)}</td>
                  <td className="px-3 py-2 text-right text-ink-2">{kg(m.planKg)}</td>
                  <td className="px-3 py-2 text-right text-ink-2">{kg(m.factKg)}</td>
                  <td className="px-3 py-2 text-right font-semibold text-bad">{pct(m.execution)}</td>
                  <td className="px-3 py-2 text-right text-ink-2">{m.visits}</td>
                  <td className="px-3 py-2 text-right text-ink-2">{m.orders}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <p className="-mt-2 text-[12.5px] text-ink-3">
          {t("В среднем {pct} плана за три месяца. Порог — {threshold}% в каждом месяце.", { pct: pct(candidate.avgExecution), threshold: Math.round(data.threshold * 100) })}
        </p>

        {mode === "request" && (
          <ActionBox title={data.canConfirm ? t("Подтвердить замену") : t("Предложить на замену")} onCancel={() => setMode(null)}>
            <p className="text-[13px] text-ink-2">
              {data.canConfirm
                ? t("Появится заявка на замену в HR → «Заявки на замену»: там заполните вакансию, откройте её и запустите поиск.")
                : t("Заявка уйдёт HR в «Заявки на замену»: HR подтвердит, откроет вакансию и начнёт поиск.")}
            </p>
            <label className="block">
              <span className="mb-1 block text-[12.5px] font-medium text-ink-2">
                {data.canConfirm ? t("Комментарий (необязательно)") : t("Почему заменить")} {!data.canConfirm && "*"}
              </span>
              <textarea value={reason} onChange={(e) => setReason(e.target.value)} rows={3} maxLength={500} autoFocus className={`${input} py-2`} />
            </label>
            <button type="button" disabled={busy || (!data.canConfirm && reason.trim().length < 3)} onClick={() => void requestReplacement()} className={primary}>
              {busy ? t("Сохранение…") : t("Создать заявку на замену")}
            </button>
          </ActionBox>
        )}

        {mode === "keep" && (
          <ActionBox title={t("Оставить агента")} onCancel={() => setMode(null)}>
            <label className="block">
              <span className="mb-1 block text-[12.5px] font-medium text-ink-2">{t("Почему оставляем")} *</span>
              <textarea value={reason} onChange={(e) => setReason(e.target.value)} rows={3} maxLength={1000} autoFocus className={`${input} py-2`} placeholder={t("Новый ТП, сезон, сменился маршрут…")} />
            </label>
            <p className="text-[12px] text-ink-3">{t("Агент уйдёт из списка до следующего закрытого месяца: если план снова ниже 30%, он вернётся.")}</p>
            <button type="button" disabled={busy || reason.trim().length < 3} onClick={() => void run("keep", { reason })} className={primary}>
              {busy ? t("Сохранение…") : t("Оставить")}
            </button>
          </ActionBox>
        )}

        {mode === "task" && (
          <ActionBox title={t("Задача СВР / PM")} onCancel={() => setMode(null)}>
            <label className="block">
              <span className="mb-1 block text-[12.5px] font-medium text-ink-2">{t("Исполнитель")}</span>
              <select value={assignee} onChange={(e) => setAssignee(e.target.value)} className={`${input} h-10`}>
                {candidate.assignees.map((a) => (
                  <option key={a.id} value={a.id}>
                    {`${a.name} — ${a.role}`}
                  </option>
                ))}
                <option value="">{t("Без исполнителя — в отдел «Продажи»")}</option>
              </select>
              {candidate.assignees.length === 0 && <span className="mt-1 block text-[12px] text-ink-3">{t("У региона нет пользователей OneBase с охватом СВР или РМ — задача уйдёт в отдел «Продажи».")}</span>}
            </label>
            <label className="block">
              <span className="mb-1 block text-[12.5px] font-medium text-ink-2">{t("Срок")}</span>
              <input type="date" value={due} onChange={(e) => setDue(e.target.value)} className={`${input} h-10`} />
            </label>
            <label className="block">
              <span className="mb-1 block text-[12.5px] font-medium text-ink-2">{t("Дополнение к задаче")}</span>
              <textarea value={note} onChange={(e) => setNote(e.target.value)} rows={2} maxLength={1000} className={`${input} py-2`} />
            </label>
            <button type="button" disabled={busy} onClick={() => void run("task", { assigneeId: assignee || null, dueDate: due || null, note: note || null })} className={primary}>
              {busy ? t("Сохранение…") : t("Поставить задачу")}
            </button>
          </ActionBox>
        )}

        {error && <p className="rounded-lg bg-bad-soft px-3 py-2 text-[13px] text-bad">{error}</p>}

        <section>
          <h3 className="mb-2 text-[12px] font-semibold uppercase tracking-[0.05em] text-ink-3">{t("Решения")}</h3>
          {candidate.decisions.length === 0 ? (
            <p className="text-[13px] text-ink-3">{t("Решений по агенту ещё не было.")}</p>
          ) : (
            <ol className="grid gap-3">
              {candidate.decisions.map((d) => (
                <Decision key={d.id} d={d} locale={locale} />
              ))}
            </ol>
          )}
        </section>
      </div>
    </Sheet>
  );
}

function ActionBox({ title, onCancel, children }: { title: string; onCancel: () => void; children: React.ReactNode }) {
  const t = useT();
  return (
    <div className="grid gap-3 rounded-xl border border-accent/40 bg-accent-soft/40 p-3.5">
      <div className="flex items-center justify-between gap-2">
        <h3 className="text-[14px] font-semibold text-ink">{title}</h3>
        <button type="button" onClick={onCancel} className="text-[12.5px] text-ink-2 hover:text-ink">
          {t("Отмена")}
        </button>
      </div>
      {children}
    </div>
  );
}

const TASK_STATUS: Record<string, string> = { New: "новая", InProgress: "в работе", Review: "на проверке", Done: "выполнена", Cancelled: "отменена" };

function Decision({ d, locale }: { d: ReplacementDecision; locale: string }) {
  const t = useT();
  const when = formatDate(new Date(d.at), locale, { day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" });
  return (
    <li className="text-[13px]">
      <div className="text-ink-2">
        <span className="tabular-nums">{when}</span> · {d.actor ?? t("Система")}
      </div>
      {d.action === "kept" && (
        <div className="text-ink">
          {t("Оставили")}: <span className="text-ink-2">{d.reason}</span>
        </div>
      )}
      {d.action === "task" && (
        <div className="text-ink">
          {t("Задача")}:{" "}
          {d.taskId ? (
            <Link href={`/tasks/task/${d.taskId}`} className="text-accent-strong hover:underline">
              {d.taskTitle}
            </Link>
          ) : (
            t("задача удалена")
          )}
          {d.taskStatus && <span className="text-ink-3"> · {t(TASK_STATUS[d.taskStatus] ?? d.taskStatus)}</span>}
          {d.reason && <div className="text-ink-2">{d.reason}</div>}
        </div>
      )}
    </li>
  );
}

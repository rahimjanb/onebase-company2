"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import {
  AlertTriangle,
  Ban,
  BadgeCheck,
  Check,
  ChevronDown,
  Circle,
  CircleCheck,
  CircleDot,
  CircleSlash,
  CornerUpLeft,
  Forward,
  History,
  Loader2,
  OctagonX,
  RefreshCw,
  RotateCcw,
  Send,
  SkipForward,
  Undo2,
  UserPlus,
  Workflow,
  X,
  type LucideIcon,
} from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { money, stampRu } from "@/lib/procurement";
import {
  activeAssignees,
  assigneeRoleLabel,
  currentStep,
  decisionLabel,
  dueText,
  levelText,
  needsComment,
  processActions,
  processStatusLabel,
  stepKindLabel,
  stepStatusLabel,
  versionNote,
  visibleSteps,
  type Lookup,
  type ProcessAction,
  type ProcessAssignee,
  type ProcessStatus,
  type ProcessStep,
  type RequestProcess,
  type StepStatus,
} from "@/lib/procurement-process";
import { LookupPicker } from "./LookupPicker";

const card = "rounded-2xl border border-line bg-surface p-4 sm:p-5";
const secondary = "inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3.5 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50";
const primary = "inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-3.5 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50";
const danger = "inline-flex h-9 items-center gap-2 rounded-lg border border-bad/40 bg-surface px-3.5 text-sm font-medium text-bad hover:bg-bad-soft disabled:opacity-50";
const textarea =
  "min-h-24 w-full rounded-[10px] border border-line bg-surface px-3 py-2 text-sm text-ink placeholder:text-ink-3 focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/25";

const actionLook: Record<ProcessAction, { label: string; icon: LucideIcon; style: string }> = {
  resume: { label: "Возобновить процесс", icon: RotateCcw, style: primary },
  approve: { label: "Согласовать", icon: BadgeCheck, style: primary },
  reject: { label: "Отказать", icon: OctagonX, style: danger },
  returnBack: { label: "Вернуть на доработку", icon: Undo2, style: secondary },
  yes: { label: "Да", icon: Check, style: primary },
  no: { label: "Нет", icon: X, style: secondary },
  complete: { label: "Выполнить", icon: Check, style: primary },
  check: { label: "Проверить сейчас", icon: RefreshCw, style: secondary },
  returnTo: { label: "Вернуть на этап…", icon: CornerUpLeft, style: secondary },
  skip: { label: "Пропустить", icon: SkipForward, style: secondary },
  delegate: { label: "Передать", icon: Forward, style: secondary },
  assign: { label: "Добавить исполнителя", icon: UserPlus, style: secondary },
  cancel: { label: "Отменить заявку", icon: Ban, style: danger },
};

const stepLook: Record<StepStatus, { icon: LucideIcon; tone: string }> = {
  Active: { icon: CircleDot, tone: "text-accent-strong" },
  Done: { icon: CircleCheck, tone: "text-ok" },
  Skipped: { icon: CircleSlash, tone: "text-ink-3" },
  Rejected: { icon: OctagonX, tone: "text-bad" },
  Returned: { icon: Undo2, tone: "text-warn" },
  Cancelled: { icon: Ban, tone: "text-ink-3" },
};

const processTone: Record<ProcessStatus, string> = {
  Running: "bg-accent-soft text-accent-strong",
  Completed: "bg-ok-soft text-ok",
  Cancelled: "bg-muted text-ink-2",
  Error: "bg-bad-soft text-bad",
};

type Dialog = { action: ProcessAction | "reassign"; assignment?: ProcessAssignee };

/**
 * Ход процесса заявки по типу закупки: текущий этап (срок, исполнители, уровень согласования, чего не хватает) и кнопки, которые сервер
 * разрешил этому сотруднику; пройденные этапы, решения согласующих и журнал процесса. Черновик — что заполнить и «Отправить по процессу».
 * Каждое действие уходит с версией процесса: если его уже изменили — 409 «обновите страницу».
 */
export function ProcessPanel({ requestId, data, meId }: { requestId: string; data: RequestProcess; meId: string | null }) {
  const t = useT();
  const router = useRouter();
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [comment, setComment] = useState("");
  const [target, setTarget] = useState("");
  const [person, setPerson] = useState<Lookup | null>(null);
  const [role, setRole] = useState<"main" | "co">("main");
  const [journal, setJournal] = useState(false);
  const base = `procurement/process/requests/${requestId}`;
  const p = data.process;

  const run = async (name: string, action: () => Promise<unknown>) => {
    setBusy(name);
    setError(null);
    try {
      await action();
      setDialog(null);
      router.refresh();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(null);
    }
  };
  const post = (path: string, body?: object) => bff(`${base}/${path}`, { method: "POST", body: body ? JSON.stringify(body) : undefined });

  if (!p) {
    return (
      <section className={card} aria-labelledby="rq-process">
        <h2 id="rq-process" className="flex items-center gap-2 text-base font-semibold text-ink">
          <Workflow className="size-4 text-accent-strong" aria-hidden /> {t("Процесс «{name}»", { name: data.typeName ?? "—" })}
        </h2>
        {data.canStart ? (
          <>
            <p className="mt-1 text-sm text-ink-2">{t("Заявка ещё не отправлена. После отправки она пойдёт по этапам процесса этого типа закупки.")}</p>
            {data.missingFields.length > 0 && (
              <p className="mt-3 flex items-start gap-2 rounded-xl bg-warn-soft px-3 py-2 text-sm text-ink">
                <AlertTriangle className="mt-0.5 size-4 shrink-0 text-warn" aria-hidden />
                <span>
                  {t("Заполните обязательные поля типа:")} {data.missingFields.map((f) => t(f)).join(", ")}
                </span>
              </p>
            )}
            <div className="mt-3 flex flex-wrap items-center gap-2">
              <button type="button" className={primary} disabled={busy !== null || data.missingFields.length > 0} onClick={() => run("start", () => post("start"))}>
                {busy === "start" ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <Send className="size-4" aria-hidden />}
                {t("Отправить по процессу")}
              </button>
            </div>
            <div className="mt-2">
              <ErrorNote text={error} />
            </div>
          </>
        ) : (
          <p className="mt-1 text-sm text-ink-2">{t("Процесс начнётся, когда автор отправит заявку.")}</p>
        )}
      </section>
    );
  }

  const step = currentStep(p);
  const actions = processActions(p);
  const mine = step && meId ? activeAssignees(step).find((a) => a.userId === meId) : undefined;
  const steps = visibleSteps(p);
  const note = versionNote(p);
  const due = step ? dueText(step) : null;

  const open = (action: ProcessAction | "reassign", assignment?: ProcessAssignee) => {
    setError(null);
    setComment("");
    setTarget(p.can.returnTo[0]?.key ?? "");
    setPerson(null);
    setRole("main");
    if (action === "resume") return run("resume", () => post("resume"));
    if (action === "check") return run("check", () => post("check"));
    if (action === "delegate" && mine) return setDialog({ action, assignment: mine });
    setDialog({ action, assignment });
  };

  const submit = () => {
    if (!dialog) return;
    const text = comment.trim() || null;
    const version = p.version;
    const a = dialog.action;
    if (a !== "reassign" && a !== "delegate" && a !== "assign" && needsComment(a) && !text) {
      setError(t("Напишите комментарий — без него это действие не выполнить."));
      return;
    }
    if ((a === "reassign" || a === "delegate" || a === "assign") && !person) {
      setError(t("Выберите сотрудника."));
      return;
    }
    const call = (): Promise<unknown> => {
      switch (a) {
        case "approve":
          return post(`steps/${step!.id}/decide`, { decision: "Approved", comment: text, version });
        case "reject":
          return post(`steps/${step!.id}/decide`, { decision: "Rejected", comment: text, version });
        case "returnBack":
          return post(`steps/${step!.id}/decide`, { decision: "Returned", comment: text, version });
        case "yes":
        case "no":
          return post(`steps/${step!.id}/complete`, { comment: text, answer: a === "yes", version });
        case "complete":
          return post(`steps/${step!.id}/complete`, { comment: text, version });
        case "returnTo":
          return post(`steps/${step!.id}/return`, { target, comment: text, version });
        case "skip":
          return post(`steps/${step!.id}/skip`, { comment: text, version });
        case "assign":
          return post(`steps/${step!.id}/assignees`, { userId: person!.id, role: step!.kind === "approval" ? "main" : role });
        case "delegate":
        case "reassign":
          return post(`assignments/${dialog.assignment!.id}/reassign`, { userId: person!.id, comment: text });
        case "cancel":
          return post("cancel", { comment: text, version });
        default:
          return Promise.resolve();
      }
    };
    return run(a, call);
  };

  const dialogTitle = !dialog
    ? ""
    : dialog.action === "reassign"
      ? t("Сменить исполнителя: {name}", { name: dialog.assignment?.name ?? "" })
      : dialog.action === "yes" || dialog.action === "no"
        ? t("Ответ «{answer}»", { answer: t(actionLook[dialog.action].label) })
        : t(actionLook[dialog.action].label);
  const confirmLook = dialog && dialog.action !== "reassign" ? actionLook[dialog.action] : actionLook.delegate;

  return (
    <section className={card} aria-labelledby="rq-process">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id="rq-process" className="flex items-center gap-2 text-base font-semibold text-ink">
          <Workflow className="size-4 text-accent-strong" aria-hidden /> {t("Ход процесса")}
        </h2>
        <span className="inline-flex flex-wrap items-center gap-2 text-xs text-ink-3">
          <span>{data.typeName}</span>
          <span className="tabular-nums">· {t("версия {n}", { n: p.versionNumber })}</span>
          <span className={`rounded-full px-2 py-0.5 font-medium ${processTone[p.status]}`}>{t(processStatusLabel[p.status])}</span>
        </span>
      </div>
      {note && <p className="mt-1 text-xs text-ink-3">{t(note)}</p>}
      {p.status === "Error" && (
        <p role="alert" className="mt-3 flex items-start gap-2 rounded-xl bg-bad-soft px-3 py-2 text-sm text-bad">
          <AlertTriangle className="mt-0.5 size-4 shrink-0" aria-hidden />
          <span>
            {t("Процесс остановлен ошибкой:")} {p.error ? t(p.error) : "—"}
          </span>
        </p>
      )}

      {step ? (
        <div className="mt-3 rounded-xl border border-accent/30 bg-accent-soft/40 p-3 sm:p-4">
          <div className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
            <div className="min-w-0">
              <div className="text-xs font-medium uppercase tracking-wide text-accent-strong">
                {t("Сейчас")} · {t(stepKindLabel[step.kind] ?? step.kind)}
                {levelText(step) && ` · ${t(levelText(step)!)}`}
              </div>
              <div className="mt-0.5 text-base font-semibold text-ink">{step.name}</div>
            </div>
            {due && <span className={`text-sm tabular-nums ${due.overdue ? "font-semibold text-bad" : "text-ink-2"}`}>{t(due.key, { date: due.date })}</span>}
          </div>
          {step.rule && <p className="mt-1 text-xs text-ink-3">{t("Уровни — по правилу «{rule}»", { rule: step.rule })}</p>}
          {p.can.question && <p className="mt-2 text-sm text-ink">{p.can.question}</p>}
          {p.can.missingDocuments.length > 0 && (
            <p className="mt-2 flex items-start gap-2 text-sm text-warn">
              <AlertTriangle className="mt-0.5 size-4 shrink-0" aria-hidden />
              <span>
                {t("Не хватает документов:")} {p.can.missingDocuments.join(", ")}
              </span>
            </p>
          )}
          <Assignees step={step} canAssign={p.can.assign} onChange={(a) => open("reassign", a)} />
          {actions.length > 0 && (
            <div className="mt-3 flex flex-wrap gap-2">
              {actions.map((a) => {
                const look = actionLook[a];
                return (
                  <button key={a} type="button" className={look.style} disabled={busy !== null} onClick={() => open(a)}>
                    {busy === a ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <look.icon className="size-4" aria-hidden />}
                    {t(look.label)}
                  </button>
                );
              })}
            </div>
          )}
        </div>
      ) : (
        p.status === "Running" && <p className="mt-3 text-sm text-ink-2">{t("Процесс переходит к следующему этапу — обновите страницу.")}</p>
      )}
      {!dialog && (
        <div className="mt-2">
          <ErrorNote text={error} />
        </div>
      )}

      <ol className="mt-4 space-y-0">
        {steps.map((s, i) => (
          <StepRow key={s.id} step={s} last={i === steps.length - 1} />
        ))}
      </ol>

      {p.decisions.length > 0 && (
        <div className="mt-4">
          <h3 className="mb-1.5 text-xs font-semibold uppercase tracking-wide text-ink-3">{t("Решения согласующих")}</h3>
          <ul className="divide-y divide-line text-sm">
            {[...p.decisions].reverse().map((d) => (
              <li key={d.id} className="py-2">
                <div className="flex flex-wrap items-baseline justify-between gap-x-3">
                  <span className="text-ink">
                    <span className={d.decision === "Approved" ? "text-ok" : d.decision === "Rejected" ? "text-bad" : "text-warn"}>{t(decisionLabel[d.decision])}</span> — {d.userName}
                  </span>
                  <span className="text-xs tabular-nums text-ink-3">{stampRu(d.at)}</span>
                </div>
                <div className="text-xs text-ink-3">
                  {d.stepName}
                  {d.amount != null && d.amount > 0 && ` · ${money(d.amount)} ${t("сум")}`}
                </div>
                {d.comment && <p className="mt-0.5 whitespace-pre-line text-sm text-ink-2">{d.comment}</p>}
              </li>
            ))}
          </ul>
        </div>
      )}

      {p.events.length > 0 && (
        <div className="mt-4">
          <button type="button" onClick={() => setJournal((v) => !v)} className="inline-flex items-center gap-1.5 text-sm font-medium text-accent-strong hover:underline" aria-expanded={journal}>
            <History className="size-4" aria-hidden /> {t("Журнал процесса ({n})", { n: p.events.length })}
            <ChevronDown className={`size-4 transition-transform ${journal ? "rotate-180" : ""}`} aria-hidden />
          </button>
          {journal && (
            <ul className="mt-2 max-h-96 space-y-2 overflow-y-auto pr-1 text-sm">
              {[...p.events].reverse().map((e) => (
                <li key={e.id} className="border-l-2 border-line pl-3">
                  <p className="text-ink-2">{t(e.text)}</p>
                  <p className="text-xs text-ink-3">
                    {e.actorName} · <span className="tabular-nums">{stampRu(e.at)}</span>
                  </p>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}

      <Sheet
        open={dialog !== null}
        onClose={() => setDialog(null)}
        title={dialogTitle}
        subtitle={step ? step.name : undefined}
        footer={
          <div className="flex gap-2">
            <button type="button" onClick={() => setDialog(null)} className="h-11 flex-1 rounded-xl border border-line bg-surface text-sm font-semibold text-ink-2">
              {t("Отмена")}
            </button>
            <button type="button" onClick={submit} disabled={busy !== null} className="inline-flex h-11 flex-1 items-center justify-center gap-2 rounded-xl bg-accent text-sm font-semibold text-white disabled:opacity-50">
              {busy !== null && <Loader2 className="size-4 animate-spin" aria-hidden />}
              {dialog?.action === "reassign" ? t("Сменить") : t(confirmLook.label)}
            </button>
          </div>
        }
      >
        {dialog && (
          <div className="space-y-3">
            {dialog.action === "complete" && p.can.partOnly && <p className="text-sm text-ink-2">{t("Вы соисполнитель: отметится только ваша часть, этап закроет главный исполнитель.")}</p>}
            {dialog.action === "complete" && p.can.missingDocuments.length > 0 && (
              <p className="text-sm text-warn">
                {t("Не хватает документов:")} {p.can.missingDocuments.join(", ")}
              </p>
            )}
            {dialog.action === "returnTo" && (
              <label className="grid gap-1 text-xs font-medium text-ink-2">
                {t("На какой этап вернуть")}
                <select value={target} onChange={(e) => setTarget(e.target.value)} className="h-10 rounded-[10px] border border-line bg-surface px-3 text-sm text-ink">
                  {p.can.returnTo.map((r) => (
                    <option key={r.key} value={r.key}>
                      {r.name}
                    </option>
                  ))}
                </select>
              </label>
            )}
            {(dialog.action === "reassign" || dialog.action === "delegate" || dialog.action === "assign") && (
              <LookupPicker path="procurement/process/lookup/users" value={person} onChange={setPerson} label={t("Сотрудник")} placeholder={t("Имя сотрудника")} required />
            )}
            {dialog.action === "assign" && step?.kind !== "approval" && (
              <fieldset className="flex gap-4 text-sm text-ink">
                <legend className="sr-only">{t("Роль")}</legend>
                {(["main", "co"] as const).map((r) => (
                  <label key={r} className="inline-flex items-center gap-2">
                    <input type="radio" name="role" checked={role === r} onChange={() => setRole(r)} />
                    {r === "main" ? t("Исполнитель") : t("Соисполнитель")}
                  </label>
                ))}
              </fieldset>
            )}
            {dialog.action !== "assign" && (
              <label className="grid gap-1 text-xs font-medium text-ink-2">
                {needsComment(dialog.action === "reassign" ? "delegate" : dialog.action) ? (
                  <span>
                    {t("Комментарий")} <span className="text-bad">*</span>
                  </span>
                ) : (
                  t("Комментарий (необязательно)")
                )}
                <textarea value={comment} onChange={(e) => setComment(e.target.value)} maxLength={2000} className={textarea} />
              </label>
            )}
            <ErrorNote text={error} />
          </div>
        )}
      </Sheet>
    </section>
  );
}

/** Исполнители текущего этапа: имя, роль (соисполнитель, замещающий), от кого передан, отключён ли; «Сменить» — тем, кто назначает. */
function Assignees({ step, canAssign, onChange }: { step: ProcessStep; canAssign: boolean; onChange: (a: ProcessAssignee) => void }) {
  const t = useT();
  const people = activeAssignees(step);
  if (people.length === 0) {
    return (
      <p className="mt-2 flex items-start gap-2 text-sm text-warn">
        <AlertTriangle className="mt-0.5 size-4 shrink-0" aria-hidden />
        {step.kind === "wait" || step.kind === "payment" || step.kind === "document"
          ? t("Этап ждёт события — исполнители не нужны.")
          : t("Исполнитель не назначен — назначит сотрудник с правом «Назначать ответственных».")}
      </p>
    );
  }
  return (
    <ul className="mt-2 flex flex-wrap gap-2">
      {people.map((a) => (
        <li key={a.id} className="inline-flex max-w-full items-center gap-1.5 rounded-full border border-line bg-surface py-1 pl-3 pr-1.5 text-sm text-ink">
          <span className="truncate">{a.name}</span>
          {assigneeRoleLabel[a.role] && <span className="text-xs text-ink-3">({t(assigneeRoleLabel[a.role])})</span>}
          {!a.userActive && <span className="text-xs font-medium text-bad">{t("отключён")}</span>}
          {a.reassignedFromName && <span className="text-xs text-ink-3">{t("от {name}", { name: a.reassignedFromName })}</span>}
          {canAssign && (
            <button type="button" onClick={() => onChange(a)} className="rounded-full px-2 py-0.5 text-xs font-medium text-accent-strong hover:bg-accent-soft">
              {t("Сменить")}
            </button>
          )}
        </li>
      ))}
    </ul>
  );
}

/** Строка хода процесса: значок состояния, этап, кто и когда закрыл, комментарий; линия к следующему этапу. */
function StepRow({ step, last }: { step: ProcessStep; last: boolean }) {
  const t = useT();
  const look = stepLook[step.status];
  const finished = step.status !== "Active";
  const who = finished ? step.finishedByName : activeAssignees(step).map((a) => a.name).join(", ");
  return (
    <li className="relative flex gap-3 pb-3">
      {!last && <span className="absolute left-[9px] top-6 h-[calc(100%-18px)] w-px bg-line" aria-hidden />}
      {step.status === "Active" ? <CircleDot className={`mt-0.5 size-[18px] shrink-0 ${look.tone}`} aria-hidden /> : finished ? <look.icon className={`mt-0.5 size-[18px] shrink-0 ${look.tone}`} aria-hidden /> : <Circle className="mt-0.5 size-[18px] shrink-0 text-ink-3" aria-hidden />}
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-baseline justify-between gap-x-3">
          <span className={`text-sm font-medium ${step.status === "Active" ? "text-ink" : "text-ink-2"}`}>{step.name}</span>
          <span className="text-xs tabular-nums text-ink-3">{stampRu(step.finishedAt ?? step.enteredAt)}</span>
        </div>
        <div className="text-xs text-ink-3">
          <span className={look.tone}>{t(stepStatusLabel[step.status])}</span>
          {who && ` · ${who}`}
          {step.status === "Active" && step.overdue && <span className="font-medium text-bad"> · {t("просрочен")}</span>}
        </div>
        {step.comment && <p className="mt-0.5 whitespace-pre-line text-sm text-ink-2">{step.comment}</p>}
      </div>
    </li>
  );
}

"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { MessageSquare, Pencil, Plus, Trash2, TriangleAlert, X } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { area, card, danger, Field, FormFooter, input, json, orNull, Panel, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { FilterSelect, Pager, SearchBox, Toggle, useFilters } from "@/components/crm/CrmLists";
import { useT } from "@/i18n/client";
import { dateLabel, momentLabel, type Ref } from "@/lib/crm";
import {
  isActive,
  issueHref,
  issueNumber,
  issueStatuses,
  issueUrgencies,
  statusFilters,
  statusLabels,
  statusTone,
  urgencyLabels,
  urgencyTone,
  type IssueCard,
  type IssueOptions,
  type IssuePage,
  type IssueRow,
  type IssueStatus,
  type IssueUrgency,
} from "@/lib/manage";

const badge = "inline-flex rounded-full px-2 py-0.5 text-xs font-medium whitespace-nowrap";

export function UrgencyBadge({ urgency }: { urgency: IssueUrgency }) {
  const t = useT();
  return <span className={`${badge} ${urgencyTone[urgency]}`}>{t(urgencyLabels[urgency])}</span>;
}

export function IssueStatusBadge({ status }: { status: IssueStatus }) {
  const t = useT();
  return <span className={`${badge} ${statusTone[status]}`}>{t(statusLabels[status])}</span>;
}

function DueCell({ issue }: { issue: IssueRow }) {
  const t = useT();
  if (!issue.dueDate) return <span className="text-ink-3">{t("без срока")}</span>;
  return (
    <span className={issue.overdue ? "text-bad" : ""}>
      {dateLabel(issue.dueDate)}
      {issue.overdue && <span className="block text-xs">{t("просрочен на {n} дн.", { n: issue.overdueDays ?? 0 })}</span>}
    </span>
  );
}

/** «Управление → Вопросы»: что решить руководству — срочность, сфера, ответственный, срок; решение и ход — в карточке. */
export function IssuesView({ data, options, owner }: { data: IssuePage; options: IssueOptions; owner: Ref | null }) {
  const t = useT();
  const { apply } = useFilters();
  const [creating, setCreating] = useState(false);
  const k = data.totals;
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Kpi label="Открытые вопросы" value={String(k.open)} href="/manage" />
        <Kpi label="Срочные" value={String(k.urgent)} href="/manage?urgency=urgent" />
        <Kpi label="Просрочены" value={String(k.overdue)} tone={k.overdue > 0 ? "bad" : undefined} href="/manage?overdue=true" />
        <Kpi label="Мои вопросы" value={String(k.mine)} note={t("автор или ответственный")} href="/manage?mine=true" />
        <Kpi label="Решено в этом месяце" value={String(k.decidedThisMonth)} href="/manage?status=decided" />
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="№, вопрос, решение, ответственный" />
        <FilterSelect name="status" label="Состояние" all="Открытые и в работе" items={statusFilters.map((s) => ({ value: s.value, label: t(s.label) }))} />
        <FilterSelect name="urgency" label="Срочность" all="Любая срочность"
          items={issueUrgencies.map((u) => ({ value: u.toLowerCase(), label: t(urgencyLabels[u]) }))} />
        <FilterSelect name="area" label="Сфера" all="Все сферы" items={options.areas.map((a) => ({ value: a, label: t(a) }))} />
        <Toggle name="mine" label="Мои" />
        <Toggle name="overdue" label="Просроченные" />
        {owner && (
          <button type="button" onClick={() => apply({ owner: null })} className="inline-flex h-9 items-center gap-1.5 rounded-lg bg-accent-soft px-3 text-sm text-accent-strong">
            {t("Ответственный: {name}", { name: owner.name })}
            <X aria-hidden className="size-3.5" />
          </button>
        )}
        <button type="button" className={secondary} onClick={() => setCreating(true)}>
          <Plus aria-hidden className="size-4" />
          {t("Вопрос")}
        </button>
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>
          {t("Вопросов нет. Запишите, что нужно решить: срочность, сферу, ответственного и срок — OneBase напомнит, когда срок пройдёт.")}
        </p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[960px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Вопрос")}</th>
                <th className={th}>{t("Срочность")}</th>
                <th className={th}>{t("Сфера")}</th>
                <th className={th}>{t("Ответственный")}</th>
                <th className={th}>{t("Срок")}</th>
                <th className={th}>{t("Состояние")}</th>
                <th className={th}>{t("Ход и решение")}</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((i) => (
                <tr key={i.id}>
                  <td className={td}>
                    <Link href={issueHref(i.id)} className="font-medium text-accent hover:underline">{i.title}</Link>
                    <div className="text-xs text-ink-3">
                      {issueNumber(i.number)}
                      {i.author && ` · ${i.author.name}`}
                    </div>
                  </td>
                  <td className={td}><UrgencyBadge urgency={i.urgency} /></td>
                  <td className={`${td} whitespace-nowrap`}>{i.area ? t(i.area) : "—"}</td>
                  <td className={`${td} whitespace-nowrap`}>
                    {i.owner ? (
                      <button type="button" className="hover:underline" onClick={() => apply({ owner: i.owner!.id })}>{i.owner.name}</button>
                    ) : (
                      <span className="text-ink-3">{t("не назначен")}</span>
                    )}
                  </td>
                  <td className={`${td} whitespace-nowrap`}>{isActive(i.status) ? <DueCell issue={i} /> : dateLabel(i.closedOn)}</td>
                  <td className={td}><IssueStatusBadge status={i.status} /></td>
                  <td className={`${td} max-w-[320px] text-ink-2`}>
                    <span className="line-clamp-2">{i.decision ?? i.lastNote ?? "—"}</span>
                    {i.notes > 0 && (
                      <span className="mt-0.5 inline-flex items-center gap-1 text-xs text-ink-3">
                        <MessageSquare aria-hidden className="size-3" />
                        {i.notes}
                      </span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
      <IssueSheet open={creating} issue={null} options={options} onClose={() => setCreating(false)} />
    </div>
  );
}

/** Карточка вопроса: подробности, решение, ход (заметки) — с правами автора, ответственного и руководства. */
export function IssueCardView({ data, options }: { data: IssueCard; options: IssueOptions }) {
  const t = useT();
  const router = useRouter();
  const i = data.issue;
  const [editing, setEditing] = useState(false);
  const [note, setNote] = useState("");
  const [run, busy, error] = useCrmAction();
  const canDelete = options.manages || i.author?.id === options.userId;
  const remove = () => {
    if (window.confirm(t("Удалить вопрос «{name}» вместе с заметками?", { name: i.title }))) void run(`manage/issues/${i.id}`, json("DELETE"), () => router.push("/manage"));
  };
  const addNote = async (e: React.FormEvent) => {
    e.preventDefault();
    await run(`manage/issues/${i.id}/notes`, json("POST", { text: note }), () => setNote(""));
  };
  const removeNote = (id: string) => {
    if (window.confirm(t("Удалить заметку?"))) void run(`manage/issue-notes/${id}`, json("DELETE"));
  };
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <UrgencyBadge urgency={i.urgency} />
        <IssueStatusBadge status={i.status} />
        {i.overdue && (
          <span className="inline-flex items-center gap-1 text-sm text-bad">
            <TriangleAlert aria-hidden className="size-4" />
            {t("просрочен на {n} дн.", { n: i.overdueDays ?? 0 })}
          </span>
        )}
        <div className="ml-auto flex flex-wrap gap-2">
          {i.canEdit && (
            <button type="button" className={secondary} onClick={() => setEditing(true)}>
              <Pencil aria-hidden className="size-4" />
              {t(isActive(i.status) ? "Изменить или решить" : "Изменить")}
            </button>
          )}
          {canDelete && (
            <button type="button" className={danger} onClick={remove} disabled={busy}>
              <Trash2 aria-hidden className="size-4" />
              {t("Удалить")}
            </button>
          )}
        </div>
      </div>
      {error && <p className="text-sm text-bad">{error}</p>}
      <div className="grid gap-4 lg:grid-cols-3">
        <div className="space-y-4 lg:col-span-2">
          <Panel title="Вопрос">
            <p className="whitespace-pre-line text-sm text-ink">{i.details ?? t("Подробностей нет.")}</p>
          </Panel>
          {i.decision && (
            <Panel title={i.status === "Dropped" ? "Почему снят" : "Решение"}>
              <p className="whitespace-pre-line text-sm text-ink">{i.decision}</p>
              {i.closedOn && <p className="mt-2 text-xs text-ink-3">{t("Закрыт {date}", { date: dateLabel(i.closedOn) })}</p>}
            </Panel>
          )}
          <Panel title="Ход">
            {data.notes.length === 0 ? (
              <p className="text-sm text-ink-3">{t("Заметок пока нет: пишите, что сделано и что мешает, — автор и ответственный получат уведомление.")}</p>
            ) : (
              <ul className="space-y-3">
                {data.notes.map((n) => (
                  <li key={n.id} className="rounded-lg border border-line/60 p-3">
                    <div className="flex items-center gap-2 text-xs text-ink-3">
                      <span>{n.author?.name ?? "—"}</span>
                      <span>·</span>
                      <span>{momentLabel(n.createdAt)}</span>
                      {n.canDelete && (
                        <button type="button" className="ml-auto text-bad hover:underline" onClick={() => removeNote(n.id)}>{t("Удалить")}</button>
                      )}
                    </div>
                    <p className="mt-1 whitespace-pre-line text-sm text-ink">{n.text}</p>
                  </li>
                ))}
              </ul>
            )}
            <form onSubmit={addNote} className="mt-3 space-y-2">
              <label className="sr-only" htmlFor="issue-note">{t("Заметка")}</label>
              <textarea id="issue-note" className={area} rows={3} value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000}
                placeholder={t("Что сделано, что мешает, что дальше")} />
              <button type="submit" className={secondary} disabled={busy || note.trim() === ""}>
                <MessageSquare aria-hidden className="size-4" />
                {t("Добавить заметку")}
              </button>
            </form>
          </Panel>
        </div>
        <Panel title="Кратко">
          <dl className="space-y-2 text-sm">
            {[
              ["Номер", issueNumber(i.number)],
              ["Сфера", i.area ? t(i.area) : "—"],
              ["Ответственный", i.owner?.name ?? t("не назначен")],
              ["Срок", i.dueDate ? dateLabel(i.dueDate) : t("без срока")],
              ["Автор", i.author?.name ?? "—"],
              ["Записан", momentLabel(i.createdAt)],
              ["Изменён", i.updatedAt ? momentLabel(i.updatedAt) : "—"],
            ].map(([label, value]) => (
              <div key={label} className="flex gap-3">
                <dt className="w-32 shrink-0 text-ink-3">{t(label)}</dt>
                <dd className="min-w-0 flex-1 break-words">{value}</dd>
              </div>
            ))}
          </dl>
        </Panel>
      </div>
      <IssueSheet open={editing} issue={i} options={options} onClose={() => setEditing(false)} />
    </div>
  );
}

type IssueForm = { title: string; details: string; urgency: IssueUrgency; area: string; ownerId: string; dueDate: string; status: IssueStatus; decision: string };

const blank: IssueForm = { title: "", details: "", urgency: "Important", area: "", ownerId: "", dueDate: "", status: "Open", decision: "" };

function IssueSheet({ open, issue, options, onClose }: { open: boolean; issue: IssueRow | null; options: IssueOptions; onClose: () => void }) {
  const t = useT();
  const router = useRouter();
  const [state, setState] = useState<IssueForm>(blank);
  const [run, busy, error] = useCrmAction();
  useEffect(() => {
    if (!open) return;
    setState(
      issue
        ? {
            title: issue.title, details: issue.details ?? "", urgency: issue.urgency, area: issue.area ?? "", ownerId: issue.owner?.id ?? "",
            dueDate: issue.dueDate ?? "", status: issue.status, decision: issue.decision ?? "",
          }
        : blank,
    );
  }, [open, issue]);
  const set = (patch: Partial<IssueForm>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const body = {
      title: state.title, details: orNull(state.details), urgency: state.urgency, area: orNull(state.area), ownerId: state.ownerId || null,
      dueDate: state.dueDate || null, status: issue ? state.status : null, decision: issue ? orNull(state.decision) : null,
    };
    if (issue) await run(`manage/issues/${issue.id}`, json("PUT", body), onClose);
    else await run<{ id: string }>("manage/issues", json("POST", body), (r) => {
      onClose();
      router.push(issueHref(r.id));
    });
  };
  // Ответственный из списка; уже назначенный, но отключённый — остаётся в списке, чтобы форма его не сбросила.
  const users = issue?.owner && !options.users.some((u) => u.id === issue.owner!.id) ? [issue.owner, ...options.users] : options.users;
  const closing = state.status === "Decided" || state.status === "Dropped";
  return (
    <Sheet open={open} onClose={onClose} title={t(issue ? "Вопрос" : "Новый вопрос")} subtitle={issue ? issueNumber(issue.number) : undefined}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Что решить" wide>
          <input className={input} value={state.title} onChange={(e) => set({ title: e.target.value })} maxLength={300} required
            placeholder={t("Например: купить второй куттер или взять в лизинг")} />
        </Field>
        <Field label="Подробности" wide>
          <textarea className={area} rows={4} value={state.details} onChange={(e) => set({ details: e.target.value })} maxLength={4000} />
        </Field>
        <Field label="Срочность">
          <select className={input} value={state.urgency} onChange={(e) => set({ urgency: e.target.value as IssueUrgency })}>
            {issueUrgencies.map((u) => <option key={u} value={u}>{t(urgencyLabels[u])}</option>)}
          </select>
        </Field>
        <Field label="Сфера" hint="Выберите из списка или впишите свою">
          <input className={input} list="issue-areas" value={state.area} onChange={(e) => set({ area: e.target.value })} maxLength={60} />
          <datalist id="issue-areas">
            {options.areas.map((a) => <option key={a} value={a}>{t(a)}</option>)}
          </datalist>
        </Field>
        <Field label="Ответственный">
          <select className={input} value={state.ownerId} onChange={(e) => set({ ownerId: e.target.value })}>
            <option value="">{t("не назначен")}</option>
            {users.map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}
          </select>
        </Field>
        <Field label="Срок">
          <input type="date" className={input} value={state.dueDate} onChange={(e) => set({ dueDate: e.target.value })} />
        </Field>
        {issue && (
          <>
            <Field label="Состояние">
              <select className={input} value={state.status} onChange={(e) => set({ status: e.target.value as IssueStatus })}>
                {issueStatuses.map((s) => <option key={s} value={s}>{t(statusLabels[s])}</option>)}
              </select>
            </Field>
            <div />
            <Field label={state.status === "Dropped" ? "Почему снят" : "Решение"} wide
              hint={closing ? undefined : "Запишите, когда вопрос решён: что решили, кто и к какому сроку делает"}>
              <textarea className={area} rows={4} value={state.decision} onChange={(e) => set({ decision: e.target.value })} maxLength={4000}
                required={state.status === "Decided"} />
            </Field>
          </>
        )}
      </form>
    </Sheet>
  );
}

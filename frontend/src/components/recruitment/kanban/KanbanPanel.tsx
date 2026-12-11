"use client";

import { useCallback, useEffect, useState } from "react";
import { Bot, ExternalLink, History, Info, ListChecks, MessageSquare, MessagesSquare, Pencil, Trash2, UserRound, X } from "lucide-react";
import { button, danger, field, primary } from "@/components/ai/form";
import { Composer, Feed, type ChatActions } from "@/components/recruitment/dialogs/ChatPane";
import { Badge, ErrorText, textarea, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import { dialogsApi, type Dialog } from "@/lib/hr-dialogs";
import { recruitmentApi } from "@/lib/recruitment";
import { flowApi } from "@/lib/recruitment-flow";
import {
  kanbanApi,
  offerStatusLabel,
  requirementOf,
  type ColumnKey,
  type KanbanBoard,
  type KanbanComment,
  type KanbanDetail,
  type KanbanHistory,
} from "@/lib/recruitment-kanban";

/*
 * Карточка кандидата по заявке — боковая панель доски (на телефоне — во весь экран). Вкладки: информация, переписка Telegram (та же лента и
 * поле ввода, что в «Диалогах Telegram»), действия, внутренние комментарии HR, история. Данные — api/hr/recruitment/kanban/cards/{id}.
 */

type Tab = "info" | "chat" | "actions" | "comments" | "history";

const TABS: { key: Tab; label: string; icon: typeof Info }[] = [
  { key: "info", label: "Информация", icon: Info },
  { key: "chat", label: "Переписка", icon: MessagesSquare },
  { key: "actions", label: "Действия", icon: ListChecks },
  { key: "comments", label: "Комментарии", icon: MessageSquare },
  { key: "history", label: "История", icon: History },
];

const dt = (iso: string | null) =>
  iso ? new Date(iso).toLocaleString("ru-RU", { day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit", timeZone: "Asia/Tashkent" }) : "—";
const d = (iso: string | null) => (iso ? iso.slice(0, 10).split("-").reverse().join(".") : "—");

export type PanelAction = "reject" | "invite" | "offer" | "offerResponse" | "internship" | "internshipResult" | "reopen";

export function KanbanPanel({
  id,
  board,
  onClose,
  onChanged,
  onAction,
  onMove,
  onOpen,
  reloadKey,
}: {
  id: string;
  board: KanbanBoard;
  onClose: () => void;
  onChanged: () => void;
  onAction: (action: PanelAction, detail: KanbanDetail, preset?: { code: string; comment: string }) => void;
  onMove: (detail: KanbanDetail, to: ColumnKey) => void;
  onOpen: (id: string) => void;
  reloadKey: number;
}) {
  const t = useT();
  const [tab, setTab] = useState<Tab>("info");
  const [detail, setDetail] = useState<KanbanDetail | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setDetail(await kanbanApi.card(id));
      setError(null);
    } catch (e) {
      setError((e as Error).message);
    }
  }, [id]);

  useEffect(() => {
    setDetail(null);
    void load();
  }, [load, reloadKey]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === "Escape" && onClose();
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [onClose]);

  const card = detail?.card;
  const column = board.columns.find((c) => c.key === card?.column);
  return (
    <div className="fixed inset-0 z-40 flex justify-end bg-black/30" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <aside className="flex h-full w-full flex-col bg-page shadow-2xl sm:w-[760px]" role="dialog" aria-label={card?.name ?? t("Карточка кандидата")}>
        <header className="flex items-start gap-3 border-b border-line bg-surface px-4 py-3">
          <div className="flex size-11 shrink-0 items-center justify-center rounded-full bg-accent-soft text-sm font-semibold text-accent-strong">{initials(card?.name ?? "")}</div>
          <div className="min-w-0 flex-1">
            <div className="truncate text-base font-semibold text-ink">{card?.name ?? t("Загружаю…")}</div>
            {card && (
              <div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-ink-3">
                <span>{card.vacancy}</span>
                <span>·</span>
                <span>{t(board.sources.find((s) => s.key === card.source)?.label ?? card.source)}</span>
                {column && <Badge className="bg-muted text-ink-2">{t(column.title)}</Badge>}
                {card.score !== null && <Badge className={scoreTone(card.score)}>AI Match {card.score}%</Badge>}
              </div>
            )}
          </div>
          <button type="button" className="rounded-lg p-2 text-ink-3 hover:bg-muted" onClick={onClose} aria-label={t("Закрыть")}>
            <X className="size-5" />
          </button>
        </header>
        <nav className="flex gap-1 overflow-x-auto border-b border-line bg-surface px-2">
          {TABS.map(({ key, label, icon: Icon }) => (
            <button
              key={key}
              type="button"
              onClick={() => setTab(key)}
              className={`flex shrink-0 items-center gap-1.5 border-b-2 px-3 py-2.5 text-sm ${tab === key ? "border-accent font-semibold text-ink" : "border-transparent text-ink-3 hover:text-ink"}`}
            >
              <Icon className="size-4" />
              {t(label)}
              {key === "chat" && (card?.unread ?? 0) > 0 && <span className="rounded-full bg-accent px-1.5 text-[11px] font-semibold text-white">{card!.unread}</span>}
            </button>
          ))}
        </nav>
        <div className="min-h-0 flex-1 overflow-y-auto p-4">
          {error && <ErrorText error={error} />}
          {!detail ? (
            <div className="space-y-3">{[0, 1, 2].map((i) => <div key={i} className="h-20 animate-pulse rounded-xl bg-muted" />)}</div>
          ) : tab === "info" ? (
            <InfoTab detail={detail} board={board} onOpen={onOpen} />
          ) : tab === "chat" ? (
            <ChatTab detail={detail} onChanged={() => { void load(); onChanged(); }} />
          ) : tab === "actions" ? (
            <ActionsTab detail={detail} board={board} onChanged={() => { void load(); onChanged(); }} onAction={onAction} onMove={onMove} onChat={() => setTab("chat")} />
          ) : tab === "comments" ? (
            <CommentsTab id={id} />
          ) : (
            <HistoryTab id={id} reloadKey={reloadKey} />
          )}
        </div>
      </aside>
    </div>
  );
}

export function initials(name: string): string {
  const words = name.trim().split(/\s+/).filter((w) => /\p{L}/u.test(w));
  return words.slice(0, 2).map((w) => w.match(/\p{L}/u)![0].toUpperCase()).join("") || "?";
}

export const scoreTone = (score: number) => (score >= 70 ? "bg-ok-soft text-ok" : score >= 40 ? "bg-warn-soft text-warn" : "bg-bad-soft text-bad");

function Row({ label, children }: { label: string; children: React.ReactNode }) {
  const t = useT();
  return (
    <div className="grid grid-cols-[150px_1fr] gap-3 py-1.5 text-sm">
      <span className="text-ink-3">{t(label)}</span>
      <span className="min-w-0 break-words text-ink">{children}</span>
    </div>
  );
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  const t = useT();
  return (
    <section className="mb-4 rounded-xl border border-line bg-surface p-4">
      <h3 className="mb-2 text-sm font-semibold text-ink">{t(title)}</h3>
      {children}
    </section>
  );
}

function InfoTab({ detail, board, onOpen }: { detail: KanbanDetail; board: KanbanBoard; onOpen: (id: string) => void }) {
  const t = useT();
  const c = detail.card;
  const contact = (kind: string) => detail.contacts.filter((x) => x.kind === kind).map((x) => x.value).join(", ") || "—";
  const years = detail.experienceMonths ? Math.round((detail.experienceMonths / 12) * 10) / 10 : null;
  return (
    <>
      <Section title="Кандидат">
        <Row label="ФИО">{c.name}</Row>
        <Row label="Телефон">{contact("Phone")}</Row>
        <Row label="Email">{contact("Email")}</Row>
        <Row label="Telegram">{[contact("TelegramUsername"), contact("Telegram")].filter((v) => v !== "—").join(" · ") || "—"}</Row>
        <Row label="Город">{detail.city ?? "—"}</Row>
        <Row label="HeadHunter">
          {detail.hhUrl ? (
            <a className="inline-flex items-center gap-1 text-accent-strong hover:underline" href={detail.hhUrl} target="_blank" rel="noreferrer">
              {t("Резюме на hh.uz")} <ExternalLink className="size-3.5" />
            </a>
          ) : "—"}
        </Row>
        <Row label="Резюме">
          {detail.resumeId ? (
            <a className="inline-flex items-center gap-1 text-accent-strong hover:underline" href={recruitmentApi.previewUrl(detail.resumeId)} target="_blank" rel="noreferrer">
              {t("Открыть файл")} <ExternalLink className="size-3.5" />
            </a>
          ) : t("нет файла")}
        </Row>
        {detail.resumeSummary && <p className="mt-2 rounded-lg bg-muted px-3 py-2 text-sm text-ink-2">{detail.resumeSummary}</p>}
      </Section>
      <Section title="Опыт и ожидания">
        <Row label="Желаемая должность">{detail.desiredPosition ?? "—"}</Row>
        <Row label="Опыт работы">{years ? t("{n} лет", { n: years }) : "—"}{detail.lastJob ? ` · ${detail.lastJob}` : ""}</Row>
        <Row label="Образование">{detail.education ?? "—"}</Row>
        <Row label="Навыки">{detail.skills.length ? detail.skills.join(", ") : "—"}</Row>
        <Row label="Желаемая зарплата">{detail.salaryExpectation ?? "—"}</Row>
        {detail.notes && <Row label="Заметки">{detail.notes}</Row>}
      </Section>
      <Section title="Заявка">
        <Row label="Вакансия">{c.vacancy}</Row>
        <Row label="Источник">{t(board.sources.find((s) => s.key === c.source)?.label ?? c.source)}</Row>
        <Row label="Дата отклика">{dt(c.appliedAt)}</Row>
        <Row label="Ответственный HR">{c.assignedTo ?? t("не назначен")}</Row>
        <Row label="Статус">{t(board.columns.find((x) => x.key === c.column)?.title ?? c.column)}</Row>
        <Row label="Оценка AI">
          {detail.score ? (
            <span>
              <Badge className={scoreTone(detail.score.overall)}>{detail.score.overall}%</Badge>
              {detail.score.summary && <span className="ml-2 text-ink-2">{detail.score.summary}</span>}
            </span>
          ) : t("анализа ещё не было")}
        </Row>
        {c.reason && <Row label="Причина отказа">{c.reason}{detail.rejectReasonText && detail.rejectReasonText !== c.reason ? ` — ${detail.rejectReasonText}` : ""}{c.reasonSource === "ai" ? ` (${t("AI")})` : ""}</Row>}
      </Section>
      {detail.interviews.length > 0 && (
        <Section title="Собеседования">
          {detail.interviews.map((i) => (
            <div key={i.id} className="border-b border-line py-2 text-sm last:border-0">
              <div className="flex flex-wrap items-center gap-2">
                <span className="font-medium text-ink">{i.startsAt ? dt(i.startsAt) : t("варианты времени отправлены")}</span>
                <Badge>{t(interviewStatus(i.status))}</Badge>
                {i.confirmation === "Pending" && <Badge className="bg-warn-soft text-warn">{t("не подтвердил")}</Badge>}
                {i.interviewer && <span className="text-ink-3">{t("Интервьюер")}: {i.interviewer}</span>}
              </div>
              {i.feedback.map((f, n) => (
                <p key={n} className="mt-1 text-ink-2">{f.author}: {t(feedbackResult(f.result))}{f.comments ? ` — ${f.comments}` : ""}</p>
              ))}
            </div>
          ))}
        </Section>
      )}
      {detail.offers.length > 0 && (
        <Section title="Офферы">
          {detail.offers.map((o) => (
            <div key={o.id} className="border-b border-line py-2 text-sm last:border-0">
              <div className="flex flex-wrap items-center gap-2">
                <span className="font-medium text-ink">{o.position}</span>
                {o.salary !== null && <span>{o.salary.toLocaleString("ru-RU")} {o.currency}</span>}
                <Badge className={o.status === "Accepted" ? "bg-ok-soft text-ok" : o.status === "Declined" ? "bg-bad-soft text-bad" : "bg-warn-soft text-warn"}>{t(offerStatusLabel[o.status])}</Badge>
              </div>
              <p className="text-ink-3">{t("Отправлен {at}, ответ до {until}, утвердил {who}", { at: dt(o.sentAt), until: d(o.expiresOn), who: o.approvedBy })}</p>
              {o.responseNote && <p className="text-ink-2">{o.responseNote}</p>}
            </div>
          ))}
        </Section>
      )}
      {detail.internships.length > 0 && (
        <Section title="Стажировка">
          {detail.internships.map((i) => (
            <div key={i.id} className="text-sm">
              <Row label="Сроки">{d(i.startOn)} — {d(i.endOn)}</Row>
              <Row label="Руководитель">{i.supervisor ?? "—"}</Row>
              <Row label="Подразделение">{i.department ?? "—"}</Row>
              <Row label="Итог">{i.status === "Active" ? t("идёт") : i.status === "Passed" ? t("пройдена") : t("не пройдена")}{i.score ? ` · ${i.score}/5` : ""}</Row>
              {i.result && <Row label="Результаты">{i.result}</Row>}
              {i.supervisorComment && <Row label="Комментарий руководителя">{i.supervisorComment}</Row>}
            </div>
          ))}
        </Section>
      )}
      {detail.others.length > 0 && (
        <Section title="Другие заявки кандидата">
          {detail.others.map((o) => (
            <button key={o.applicationId} type="button" onClick={() => onOpen(o.applicationId)} className="flex w-full items-center justify-between rounded-lg px-2 py-1.5 text-left text-sm hover:bg-muted">
              <span className="text-ink">{o.vacancy}</span>
              <Badge>{t(board.columns.find((x) => x.key === o.column)?.title ?? o.column)}</Badge>
            </button>
          ))}
        </Section>
      )}
    </>
  );
}

const interviewStatus = (s: string) =>
  ({ Proposed: "предложено время", Awaiting: "ждёт подтверждения", Confirmed: "подтверждено", Completed: "прошло", Cancelled: "отменено", NoShow: "не пришёл", Rescheduled: "перенесено" })[s] ?? s;
const feedbackResult = (r: string) => ({ Passed: "прошёл", Rejected: "не прошёл", AdditionalInterview: "нужно ещё собеседование", WaitingDecision: "ждёт решения" })[r] ?? r;

function ChatTab({ detail, onChanged }: { detail: KanbanDetail; onChanged: () => void }) {
  const t = useT();
  const [dialogId, setDialogId] = useState(detail.dialogs[0]?.id ?? null);
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [loading, setLoading] = useState(false);
  const { busy, error, run } = useAction();
  const current = detail.dialogs.find((x) => x.id === dialogId);

  const load = useCallback(async () => {
    if (!dialogId) return;
    setLoading(true);
    try {
      setDialog(await dialogsApi.get(dialogId));
    } finally {
      setLoading(false);
    }
  }, [dialogId]);

  useEffect(() => {
    void load();
    const timer = setInterval(() => document.visibilityState === "visible" && void load(), 5000);
    return () => clearInterval(timer);
  }, [load]);

  if (!dialogId) {
    return (
      <div className="rounded-xl border border-dashed border-line p-6 text-center text-sm text-ink-3">
        {detail.card.source === "hh"
          ? t("Переписка HeadHunter через API недоступна (чтение и отправка сообщений откликов закрыты правилами операций HH) — общайтесь на hh.uz.")
          : t("У кандидата нет диалога в Telegram HR. Он появится, когда кандидат напишет на номер HR.")}
        {detail.hhUrl && (
          <a className="mt-3 flex items-center justify-center gap-1 text-accent-strong hover:underline" href={detail.hhUrl} target="_blank" rel="noreferrer">
            {t("Открыть на hh.uz")} <ExternalLink className="size-3.5" />
          </a>
        )}
      </div>
    );
  }

  const actions: ChatActions = {
    send: async (text, file) => {
      const key = crypto.randomUUID();
      if (file) await dialogsApi.sendFile(dialogId, file, text, key);
      else await dialogsApi.send(dialogId, text, key);
      await load();
      onChanged();
    },
    mode: async (mode) => {
      await kanbanApi.ai(detail.card.applicationId, mode === "Manual" ? "manual" : "ai");
      await load();
      onChanged();
    },
    retry: async (outgoingId) => setDialog(await dialogsApi.retry(dialogId, outgoingId)),
    draft: async () => (await dialogsApi.draft(dialogId)).text,
    refresh: () => void load(),
  };

  return (
    <div className="flex h-full min-h-[480px] flex-col rounded-xl border border-line bg-surface">
      <div className="flex flex-wrap items-center gap-2 border-b border-line px-3 py-2 text-sm">
        {detail.dialogs.length > 1 && (
          <select className={`${field} h-8 w-auto`} value={dialogId} onChange={(e) => setDialogId(e.target.value)}>
            {detail.dialogs.map((x, i) => (
              <option key={x.id} value={x.id}>{t("Диалог {n}", { n: i + 1 })}</option>
            ))}
          </select>
        )}
        <span className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-xs font-medium ${current?.mode === "Ai" ? "bg-violet-soft text-violet" : "bg-ok-soft text-ok"}`}>
          {current?.mode === "Ai" ? <Bot className="size-3.5" /> : <UserRound className="size-3.5" />}
          {current?.mode === "Ai" ? t("Ведёт AI-рекрутер") : current?.held ? t("Ведёт {who}", { who: current.heldBy ?? t("сотрудник") }) : t("Ведёт HR")}
        </span>
        {detail.canManage && (
          <button type="button" className={`${button} ml-auto h-8`} disabled={busy !== null}
            onClick={() => run("mode", () => actions.mode(current?.mode === "Ai" ? "Manual" : "Ai"))}>
            {current?.mode === "Ai" ? t("Взять под ручное управление") : t("Вернуть AI")}
          </button>
        )}
      </div>
      {error && <div className="px-3"><ErrorText error={error} /></div>}
      <div className="min-h-0 flex-1 overflow-hidden">
        <Feed dialog={dialog} loading={loading && !dialog} onRetry={(outgoing) => void actions.retry(outgoing)} />
      </div>
      {dialog && detail.canManage && <Composer dialog={dialog} actions={actions} />}
    </div>
  );
}

function ActionsTab({ detail, board, onChanged, onAction, onMove, onChat }: {
  detail: KanbanDetail;
  board: KanbanBoard;
  onChanged: () => void;
  onAction: (action: PanelAction, detail: KanbanDetail, preset?: { code: string; comment: string }) => void;
  onMove: (detail: KanbanDetail, to: ColumnKey) => void;
  onChat: () => void;
}) {
  const t = useT();
  const c = detail.card;
  const { busy, error, run } = useAction();
  const [vacancy, setVacancy] = useState(c.vacancyId);
  const closed = c.column === "rejected" || c.column === "closed";
  const liveInterview = detail.interviews.find((i) => ["Confirmed", "Rescheduled"].includes(i.status));
  const pendingOffer = detail.offers.find((o) => o.status === "Pending" || o.status === "Negotiation");
  const activeInternship = detail.internships.find((i) => i.status === "Active");
  const lowScore = detail.score && detail.score.overall < 40 && !closed;
  if (!detail.canManage && !detail.canOffer) {
    return <p className="text-sm text-ink-3">{t("Действия доступны HR (право «Подбор персонала: управление»).")}</p>;
  }

  const act = (what: string, fn: () => Promise<unknown>) => run(what, async () => {
    await fn();
    onChanged();
  });
  return (
    <div className="space-y-4">
      {lowScore && (
        <div className="rounded-xl border border-bad/30 bg-bad-soft p-3 text-sm">
          <p className="font-medium text-bad">{t("Рекомендация AI: отказать — соответствие {n}%", { n: detail.score!.overall })}</p>
          {detail.score!.summary && <p className="mt-1 text-ink-2">{detail.score!.summary}</p>}
          <button type="button" className={`${danger} mt-2`} onClick={() => onAction("reject", detail, { code: "REQUIREMENTS_MISMATCH", comment: `По рекомендации AI (${detail.score!.overall}%): ${detail.score!.summary ?? ""}`.trim() })}>
            {t("Подтвердить отказ")}
          </button>
        </div>
      )}
      <Section title="Этап">
        <div className="flex flex-wrap gap-2">
          {detail.canManage && !closed && c.moves.filter((m) => m !== "rejected").map((m) => (
            <button key={m} type="button" className={button} onClick={() => onMove(detail, m)}>
              {t("В «{column}»", { column: t(board.columns.find((x) => x.key === m)?.title ?? m) })}
            </button>
          ))}
          {detail.canManage && !closed && <button type="button" className={danger} onClick={() => onAction("reject", detail)}>{t("Отказать")}</button>}
          {detail.canManage && closed && <button type="button" className={primary} onClick={() => onAction("reopen", detail)}>{t("Повторно открыть заявку")}</button>}
        </div>
      </Section>
      {!closed && (
        <Section title="Найм">
          <div className="flex flex-wrap gap-2">
            {detail.canManage && (c.stage === "New" || c.stage === "Screening") && (
              <button type="button" className={button} onClick={() => onAction("invite", detail)}>{t("Пригласить на собеседование")}</button>
            )}
            {detail.canManage && liveInterview && c.stage === "Interview" && (
              <button type="button" className={button} disabled={busy !== null} onClick={() => act("done", () => flowApi.interviewStatus(liveInterview.id, "Completed"))}>
                {t("Собеседование прошло")}
              </button>
            )}
            {detail.canOffer && (c.stage === "Decision" || c.stage === "Offer") && (
              <button type="button" className={primary} onClick={() => onAction("offer", detail)}>{pendingOffer ? t("Новый оффер") : t("Отправить оффер")}</button>
            )}
            {(detail.canOffer || detail.canManage) && pendingOffer && (
              <button type="button" className={button} onClick={() => onAction("offerResponse", detail)}>{t("Ответ на оффер")}</button>
            )}
            {detail.canManage && c.stage === "Offer" && board.internshipAfterOffer && (
              <button type="button" className={button} onClick={() => onAction("internship", detail)}>{t("Перевести на стажировку")}</button>
            )}
            {detail.canManage && activeInternship && (
              <button type="button" className={primary} onClick={() => onAction("internshipResult", detail)}>{t("Итог стажировки")}</button>
            )}
            {detail.canManage && requirementOf(c, "closed") === null && c.moves.includes("closed") && (
              <button type="button" className={button} onClick={() => onMove(detail, "closed")}>{t("Закрыть заявку (принят)")}</button>
            )}
            {detail.canManage && (
              <button type="button" className={button} disabled={busy !== null || !detail.consent} title={detail.consent ? undefined : t("Нужно согласие кандидата на хранение данных")}
                onClick={() => act("reserve", () => kanbanApi.reserve(c.applicationId))}>
                {t("В кадровый резерв")}
              </button>
            )}
            <button type="button" className={button} onClick={onChat}>{t("Отправить сообщение")}</button>
          </div>
        </Section>
      )}
      {detail.canManage && (
        <Section title="Заявка">
          <div className="grid gap-3 sm:grid-cols-2">
            <label className="block text-sm">
              <span className="mb-1 block text-xs font-medium text-ink-2">{t("Ответственный HR")}</span>
              <select className={field} value={c.assignedToId ?? ""} disabled={busy !== null}
                onChange={(e) => act("assign", () => kanbanApi.assign(c.applicationId, e.target.value || null))}>
                <option value="">{t("Рекрутер вакансии")}</option>
                {board.recruiters.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
              </select>
            </label>
            <label className="block text-sm">
              <span className="mb-1 block text-xs font-medium text-ink-2">{t("Вакансия")}</span>
              <div className="flex gap-2">
                <select className={field} value={vacancy} onChange={(e) => setVacancy(e.target.value)}>
                  {board.vacancies.map((v) => <option key={v.id} value={v.id}>{v.name}</option>)}
                </select>
                <button type="button" className={button} disabled={busy !== null || vacancy === c.vacancyId} onClick={() => act("vacancy", () => kanbanApi.vacancy(c.applicationId, vacancy))}>
                  {t("Сменить")}
                </button>
              </div>
            </label>
          </div>
          <label className="mt-3 flex items-start gap-2 text-sm text-ink-2">
            <input type="checkbox" className="mt-0.5" checked={!c.autoMovesOff} disabled={busy !== null}
              onChange={(e) => act("automation", () => kanbanApi.automation(c.applicationId, !e.target.checked))} />
            <span>
              {t("Автопереходы по событиям")}
              <span className="block text-xs text-ink-3">{t("Оценка AI, приглашение и итог собеседования сами двигают карточку. Выключите — этапы меняет только человек.")}</span>
            </span>
          </label>
          {detail.dialogs.length > 0 && (
            <div className="mt-3 flex flex-wrap items-center gap-2 text-sm">
              <span className="text-ink-2">{detail.dialogs[0].mode === "Ai" ? t("Диалог ведёт AI-рекрутер.") : detail.dialogs[0].held ? t("Диалог держит {who} — AI молчит.", { who: detail.dialogs[0].heldBy ?? "HR" }) : t("Диалог у HR (вернётся к AI через час молчания).")}</span>
              <button type="button" className={button} disabled={busy !== null} onClick={() => act("ai", () => kanbanApi.ai(c.applicationId, detail.dialogs[0].mode === "Ai" ? "manual" : "ai"))}>
                {detail.dialogs[0].mode === "Ai" ? t("Остановить AI — веду сам") : t("Вернуть AI")}
              </button>
            </div>
          )}
        </Section>
      )}
      <ErrorText error={error} />
    </div>
  );
}

function CommentsTab({ id }: { id: string }) {
  const t = useT();
  const [rows, setRows] = useState<KanbanComment[] | null>(null);
  const [text, setText] = useState("");
  const [editing, setEditing] = useState<{ id: string; text: string } | null>(null);
  const { busy, error, setError, run } = useAction();
  useEffect(() => {
    kanbanApi.comments(id).then(setRows, (e: Error) => setError(e.message));
  }, [id, setError]);
  return (
    <div>
      <p className="mb-3 text-xs text-ink-3">{t("Внутренние заметки HR — кандидату не отправляются.")}</p>
      <div className="space-y-2">
        {rows?.map((c) => (
          <div key={c.id} className="rounded-xl border border-line bg-surface p-3 text-sm">
            <div className="mb-1 flex items-center gap-2 text-xs text-ink-3">
              <span className="font-medium text-ink-2">{c.author}</span>
              <span>{dt(c.createdAt)}</span>
              {c.edits > 0 && <span>· {t("изменён")}</span>}
              {c.canEdit && !editing && (
                <span className="ml-auto flex gap-1">
                  <button type="button" className="rounded p-1 hover:bg-muted" aria-label={t("Изменить")} onClick={() => setEditing({ id: c.id, text: c.text })}><Pencil className="size-3.5" /></button>
                  <button type="button" className="rounded p-1 hover:bg-muted" aria-label={t("Удалить")} onClick={() => run("delete", async () => setRows(await kanbanApi.deleteComment(c.id)))}><Trash2 className="size-3.5" /></button>
                </span>
              )}
            </div>
            {c.deleted ? (
              <p className="italic text-ink-3">{t("Комментарий удалён")}</p>
            ) : editing?.id === c.id ? (
              <div>
                <textarea className={textarea} rows={3} value={editing.text} onChange={(e) => setEditing({ id: c.id, text: e.target.value })} />
                <div className="mt-2 flex justify-end gap-2">
                  <button type="button" className={button} onClick={() => setEditing(null)}>{t("Отмена")}</button>
                  <button type="button" className={primary} disabled={busy !== null || !editing.text.trim()}
                    onClick={() => run("edit", async () => { setRows(await kanbanApi.editComment(c.id, editing.text)); setEditing(null); })}>{t("Сохранить")}</button>
                </div>
              </div>
            ) : (
              <p className="whitespace-pre-wrap text-ink">{c.text}</p>
            )}
          </div>
        ))}
        {rows?.length === 0 && <p className="text-sm text-ink-3">{t("Комментариев пока нет.")}</p>}
      </div>
      <div className="mt-4">
        <textarea className={textarea} rows={3} value={text} onChange={(e) => setText(e.target.value)} placeholder={t("Например: хорошо знает рынок кондитерских изделий")} />
        <div className="mt-2 flex justify-end">
          <button type="button" className={primary} disabled={busy !== null || !text.trim()}
            onClick={() => run("add", async () => { setRows(await kanbanApi.addComment(id, text)); setText(""); })}>
            {t("Добавить комментарий")}
          </button>
        </div>
      </div>
      <ErrorText error={error} />
    </div>
  );
}

const sourceTone: Record<string, string> = { ai: "bg-violet-soft text-violet", hr: "bg-accent-soft text-accent-strong", candidate: "bg-ok-soft text-ok", system: "bg-muted text-ink-2" };
const sourceName: Record<string, string> = { ai: "AI", hr: "HR", candidate: "Кандидат", system: "Система", hh: "HeadHunter", telegram: "Telegram", manual: "Вручную" };

function HistoryTab({ id, reloadKey }: { id: string; reloadKey: number }) {
  const t = useT();
  const [rows, setRows] = useState<KanbanHistory[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [all, setAll] = useState(false);
  useEffect(() => {
    kanbanApi.history(id).then(setRows, (e: Error) => setError(e.message));
  }, [id, reloadKey]);
  const shown = rows?.filter((r) => all || !r.kind.startsWith("message"));
  return (
    <div>
      <label className="mb-3 flex items-center gap-2 text-sm text-ink-2">
        <input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />
        {t("Показывать сообщения переписки")}
      </label>
      <ol className="relative space-y-3 border-l border-line pl-4">
        {shown?.map((r, i) => (
          <li key={i} className="text-sm">
            <span className="absolute -left-[5px] mt-1.5 size-2.5 rounded-full bg-line" />
            <div className="flex flex-wrap items-center gap-2 text-xs text-ink-3">
              <span>{dt(r.at)}</span>
              <Badge className={sourceTone[r.source] ?? "bg-muted text-ink-2"}>{t(sourceName[r.source] ?? r.source)}</Badge>
              {r.actor && <span className="text-ink-2">{r.actor}</span>}
            </div>
            <p className="mt-0.5 text-ink">{r.text}</p>
          </li>
        ))}
      </ol>
      {rows?.length === 0 && <p className="text-sm text-ink-3">{t("Событий пока нет.")}</p>}
      <ErrorText error={error} />
    </div>
  );
}


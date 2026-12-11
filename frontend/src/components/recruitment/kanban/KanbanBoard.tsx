"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { CalendarClock, ChartColumn, Filter, Hourglass, Inbox, MessageCircle, Plus, Search, Settings2, UserRound, X } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { Badge, ErrorText, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import {
  ago,
  authorLabel,
  columnTone,
  intentLabel,
  kanbanApi,
  offerStatusLabel,
  requirementOf,
  type ColumnKey,
  type KanbanBoard as Board,
  type KanbanCard,
  type KanbanDetail,
  type KanbanKpi,
  type KanbanQuery,
  type UnsortedItem,
} from "@/lib/recruitment-kanban";
import { InternshipDialog, InternshipResultDialog, InviteDialog, OfferDialog, OfferResponseDialog, RejectDialog, ReopenDialog } from "./KanbanForms";
import { KanbanPanel, initials, scoreTone, type PanelAction } from "./KanbanPanel";

/*
 * HR → Подбор → Kanban. Сверху — поиск, быстрые представления, фильтры, показатели и «Неразобранные»; ниже — девять колонок (горизонтальная
 * прокрутка). Карточку тянут мышью в другую колонку: сервер проверяет права и правила, а где нужно — сначала форма (причина отказа,
 * приглашение, оффер, стажировка). На телефоне — без перетаскивания: «Действия» в карточке. Доска обновляется сама раз в 20 секунд.
 */

const VIEWS: { key: string; label: string }[] = [
  { key: "all", label: "Все кандидаты" },
  { key: "mine", label: "Мои кандидаты" },
  { key: "new", label: "Новые отклики" },
  { key: "ai", label: "Ведёт AI-рекрутер" },
  { key: "attention", label: "Требуют внимания" },
  { key: "waiting", label: "Ожидают ответа" },
  { key: "today", label: "Собеседования сегодня" },
  { key: "hired", label: "Приняты" },
  { key: "rejected", label: "Отказы" },
];

type Pending =
  | { kind: "reject"; card: KanbanCard; preset?: { code: string; comment: string } }
  | { kind: "invite" | "offer" | "internship" | "reopen"; card: KanbanCard }
  | { kind: "offerResponse" | "internshipResult"; detail: KanbanDetail };

export function KanbanBoardView() {
  const t = useT();
  const router = useRouter();
  const params = useSearchParams();
  const [query, setQuery] = useState<KanbanQuery>({ view: "all" });
  const [search, setSearch] = useState("");
  const [board, setBoard] = useState<Board | null>(null);
  const [kpi, setKpi] = useState<KanbanKpi | null>(null);
  const [showFilters, setShowFilters] = useState(false);
  const [showKpi, setShowKpi] = useState(false);
  const [showUnsorted, setShowUnsorted] = useState(false);
  const [drag, setDrag] = useState<KanbanCard | null>(null);
  const [over, setOver] = useState<ColumnKey | null>(null);
  const [pending, setPending] = useState<Pending | null>(null);
  const [reloadKey, setReloadKey] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [extra, setExtra] = useState<Partial<Record<ColumnKey, KanbanCard[]>>>({});
  const opened = params.get("card");
  const cardId = opened && opened.length === 32 ? `${opened.slice(0, 8)}-${opened.slice(8, 12)}-${opened.slice(12, 16)}-${opened.slice(16, 20)}-${opened.slice(20)}` : opened;

  const load = useCallback(async () => {
    try {
      const [b, k] = await Promise.all([kanbanApi.board(query), kanbanApi.kpi(query)]);
      setBoard(b);
      setKpi(k);
      setExtra({});
      setError(null);
    } catch (e) {
      setError((e as Error).message);
    }
  }, [query]);

  useEffect(() => {
    void load();
    const timer = setInterval(() => document.visibilityState === "visible" && !drag && !pending && void load(), 20000);
    return () => clearInterval(timer);
  }, [load, drag, pending]);

  useEffect(() => {
    const id = setTimeout(() => setQuery((q) => (q.search === (search.trim() || undefined) ? q : { ...q, search: search.trim() || undefined })), 350);
    return () => clearTimeout(id);
  }, [search]);

  const open = (id: string | null) => {
    const next = new URLSearchParams(params.toString());
    if (id) next.set("card", id.replace(/-/g, ""));
    else next.delete("card");
    router.replace(`/hr/recruitment/kanban${next.toString() ? `?${next}` : ""}`, { scroll: false });
  };

  const refresh = () => {
    setReloadKey((k) => k + 1);
    void load();
  };

  const move = async (card: KanbanCard, to: ColumnKey) => {
    if (card.column === to) return;
    const need = requirementOf(card, to);
    if (need === "reopen") return setPending({ kind: "reopen", card });
    if (need === "reason") return setPending({ kind: "reject", card });
    if (need === "interview") return setPending({ kind: "invite", card });
    if (need === "offer") return setPending({ kind: "offer", card });
    if (need === "internship") return setPending({ kind: "internship", card });
    if (need === "offer_accepted") return setNotice(t("Сначала отметьте в карточке, что кандидат принял оффер."));
    if (need === "internship_result") {
      try {
        return setPending({ kind: "internshipResult", detail: await kanbanApi.card(card.applicationId) });
      } catch (e) {
        return setNotice((e as Error).message);
      }
    }
    try {
      await kanbanApi.move(card.applicationId, to, card.stage);
      refresh();
    } catch (e) {
      setNotice((e as Error).message);
      refresh();
    }
  };

  const onPanelAction = (action: PanelAction, detail: KanbanDetail, preset?: { code: string; comment: string }) => {
    if (action === "offerResponse" || action === "internshipResult") setPending({ kind: action, detail });
    else if (action === "reject") setPending({ kind: "reject", card: detail.card, preset });
    else setPending({ kind: action, card: detail.card });
  };

  const done = () => {
    setPending(null);
    refresh();
  };

  const more = async (key: ColumnKey, offset: number) => {
    try {
      const page = await kanbanApi.column(key, query, offset);
      setExtra((e) => ({ ...e, [key]: [...(e[key] ?? []), ...page.cards] }));
    } catch (e) {
      setNotice((e as Error).message);
    }
  };

  const filtersOn = [query.vacancyId, query.source, query.assignedTo, query.from, query.to, query.minScore, query.unread, query.reason, query.departmentId].filter(Boolean).length;

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-2">
        <div className="relative min-w-[220px] flex-1">
          <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" />
          <input className={`${field} pl-9`} value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t("ФИО, телефон, email, вакансия, ID HeadHunter")} />
        </div>
        <button type="button" className={button} onClick={() => setShowFilters((v) => !v)}>
          <Filter className="size-4" />
          {t("Фильтры")}
          {filtersOn > 0 && <span className="rounded-full bg-accent px-1.5 text-[11px] font-semibold text-white">{filtersOn}</span>}
        </button>
        <button type="button" className={button} onClick={() => setShowKpi((v) => !v)}>
          <ChartColumn className="size-4" />
          {t("Аналитика")}
        </button>
        <button type="button" className={button} onClick={() => setShowUnsorted(true)}>
          <Inbox className="size-4" />
          {t("Неразобранные")}
          {(board?.unsorted ?? 0) > 0 && <span className="rounded-full bg-warn px-1.5 text-[11px] font-semibold text-white">{board!.unsorted}</span>}
        </button>
        {board?.canManage && (
          <Link href="/hr/recruitment/candidates?new=1" className={primary}>
            <Plus className="size-4" />
            {t("Добавить кандидата")}
          </Link>
        )}
      </div>

      <div className="flex gap-1.5 overflow-x-auto pb-1">
        {VIEWS.map((v) => (
          <button key={v.key} type="button" onClick={() => setQuery((q) => ({ ...q, view: v.key }))}
            className={`shrink-0 rounded-full border px-3 py-1 text-sm ${(query.view ?? "all") === v.key ? "border-accent bg-accent-soft font-medium text-accent-strong" : "border-line bg-surface text-ink-2 hover:bg-muted"}`}>
            {t(v.label)}
          </button>
        ))}
      </div>

      {showFilters && board && <Filters board={board} query={query} onChange={setQuery} onSettings={refresh} />}

      {kpi && <KpiStrip kpi={kpi} board={board} expanded={showKpi} />}

      {error && <ErrorText error={error} />}
      {notice && (
        <div className="flex items-start gap-2 rounded-lg bg-warn-soft px-3 py-2 text-sm text-warn">
          <span className="flex-1">{t(notice)}</span>
          <button type="button" onClick={() => setNotice(null)} aria-label={t("Закрыть")}><X className="size-4" /></button>
        </div>
      )}

      {!board ? (
        <div className="flex gap-3 overflow-hidden">{[0, 1, 2, 3].map((i) => <div key={i} className="h-[420px] w-[280px] shrink-0 animate-pulse rounded-xl bg-muted" />)}</div>
      ) : (
        <div className="-mx-4 overflow-x-auto px-4 pb-4 sm:mx-0 sm:px-0">
          <div className="flex min-w-max gap-3">
            {board.columns.map((col) => {
              const cards = [...col.cards, ...(extra[col.key] ?? [])];
              const allowed = drag ? drag.moves.includes(col.key) && drag.column !== col.key : false;
              return (
                <section
                  key={col.key}
                  className={`flex w-[280px] shrink-0 flex-col rounded-xl border bg-muted/40 ${over === col.key && allowed ? "border-accent bg-accent-soft/40" : drag && !allowed && drag.column !== col.key ? "border-line opacity-60" : "border-line"}`}
                  onDragOver={(e) => {
                    if (!allowed) return;
                    e.preventDefault();
                    setOver(col.key);
                  }}
                  onDragLeave={() => setOver((o) => (o === col.key ? null : o))}
                  onDrop={(e) => {
                    e.preventDefault();
                    const card = drag;
                    setDrag(null);
                    setOver(null);
                    if (card && allowed) void move(card, col.key);
                  }}
                >
                  <header className="flex items-center gap-2 px-3 pb-2 pt-3">
                    <span className={`size-2 rounded-full ${columnTone[col.key]}`} />
                    <h2 className="flex-1 truncate text-sm font-semibold text-ink">{t(col.title)}</h2>
                    <span className="rounded-full bg-surface px-2 text-xs font-medium text-ink-2">{col.total}</span>
                  </header>
                  {col.key === "waiting" && <p className="px-3 pb-2 text-[11px] text-ink-3">{t("Сюда попадают сами: последнее сообщение наше, кандидат не ответил.")}</p>}
                  <div className="flex max-h-[calc(100vh-330px)] min-h-[120px] flex-col gap-2 overflow-y-auto px-2 pb-2">
                    {cards.map((card) => (
                      <CardView key={card.applicationId} card={card} draggable={board.canManage && card.moves.length > 0}
                        onOpen={() => open(card.applicationId)}
                        onDragStart={() => setDrag(card)} onDragEnd={() => { setDrag(null); setOver(null); }} />
                    ))}
                    {cards.length === 0 && <p className="px-2 py-6 text-center text-xs text-ink-3">{t("Пусто")}</p>}
                    {cards.length < col.total && (
                      <button type="button" className="rounded-lg py-1.5 text-xs font-medium text-accent-strong hover:bg-surface" onClick={() => void more(col.key, cards.length)}>
                        {t("Показать ещё ({n})", { n: col.total - cards.length })}
                      </button>
                    )}
                  </div>
                </section>
              );
            })}
          </div>
        </div>
      )}

      {cardId && board && (
        <KanbanPanel id={cardId} board={board} reloadKey={reloadKey} onClose={() => open(null)} onChanged={refresh} onAction={onPanelAction}
          onMove={(detail, to) => void move(detail.card, to)} onOpen={(id) => open(id)} />
      )}

      {showUnsorted && board && <UnsortedPanel board={board} onClose={() => setShowUnsorted(false)} onChanged={refresh} />}

      {pending && board && (
        pending.kind === "reject" ? <RejectDialog card={pending.card} reasons={board.reasons} preset={pending.preset} onClose={() => setPending(null)} onDone={done} />
        : pending.kind === "invite" ? <InviteDialog card={pending.card} onClose={() => setPending(null)} onDone={done} />
        : pending.kind === "offer" ? <OfferDialog card={pending.card} onClose={() => setPending(null)} onDone={done} />
        : pending.kind === "internship" ? <InternshipDialog card={pending.card} recruiters={board.recruiters} onClose={() => setPending(null)} onDone={done} />
        : pending.kind === "reopen" ? <ReopenDialog card={pending.card} onClose={() => setPending(null)} onDone={done} />
        : pending.kind === "offerResponse" ? <OfferResponseDialog detail={pending.detail} recruiters={board.recruiters} internshipAfterOffer={board.internshipAfterOffer} onClose={() => setPending(null)} onDone={done} />
        : pending.kind === "internshipResult" ? <InternshipResultDialog detail={pending.detail} onClose={() => setPending(null)} onDone={done} />
        : null
      )}
    </div>
  );
}

function CardView({ card, draggable, onOpen, onDragStart, onDragEnd }: { card: KanbanCard; draggable: boolean; onOpen: () => void; onDragStart: () => void; onDragEnd: () => void }) {
  const t = useT();
  const last = ago(card.lastActivityAt);
  const interviewAt = card.interview?.startsAt
    ? new Date(card.interview.startsAt).toLocaleString("ru-RU", { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit", timeZone: "Asia/Tashkent" })
    : null;
  return (
    <article
      draggable={draggable}
      onDragStart={(e) => {
        e.dataTransfer.setData("text/plain", card.applicationId);
        e.dataTransfer.effectAllowed = "move";
        onDragStart();
      }}
      onDragEnd={onDragEnd}
      onClick={onOpen}
      onKeyDown={(e) => (e.key === "Enter" || e.key === " ") && onOpen()}
      role="button"
      tabIndex={0}
      title={`${card.name} — ${card.vacancy}`}
      className={`group relative cursor-pointer rounded-lg border border-line bg-surface p-2.5 text-left shadow-sm transition hover:border-accent/50 hover:shadow ${draggable ? "active:cursor-grabbing" : ""}`}
    >
      <div className="flex items-start gap-2">
        <div className="flex size-8 shrink-0 items-center justify-center rounded-full bg-accent-soft text-xs font-semibold text-accent-strong">{initials(card.name)}</div>
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-1">
            <span className="truncate text-sm font-semibold text-ink">{card.name}</span>
            {card.unread > 0 && <span className="ml-auto inline-flex min-w-5 justify-center rounded-full bg-accent px-1 text-[11px] font-semibold text-white" title={t("Непрочитанные сообщения")}>{card.unread}</span>}
          </div>
          <div className="truncate text-xs text-ink-3">{card.vacancy} · {t(sourceShort[card.source] ?? card.source)}</div>
        </div>
      </div>
      <div className="mt-2 flex flex-wrap items-center gap-1">
        {card.score !== null && <Badge className={scoreTone(card.score)}>AI {card.score}%</Badge>}
        {card.interview && card.column === "interview" && (
          <Badge className={card.interview.confirmation === "Pending" ? "bg-warn-soft text-warn" : "bg-ok-soft text-ok"}>
            <CalendarClock className="mr-1 size-3" />
            {interviewAt ?? t("варианты")}{card.interview.confirmation === "Pending" ? ` · ${t("не подтв.")}` : ""}
          </Badge>
        )}
        {card.waiting && (
          <Badge className={new Date(card.waiting.followUpAt).getTime() < Date.now() ? "bg-bad-soft text-bad" : "bg-warn-soft text-warn"}>
            <Hourglass className="mr-1 size-3" />
            {t(authorLabel[card.waiting.author] ?? card.waiting.author)} · {t(ago(card.waiting.since).key, ago(card.waiting.since).vars)}
          </Badge>
        )}
        {card.offerStatus && card.column === "offer" && <Badge className="bg-accent-soft text-accent-strong">{t(offerStatusLabel[card.offerStatus] ?? card.offerStatus)}</Badge>}
        {card.internshipEnd && card.column === "internship" && <Badge>{t("до {date}", { date: card.internshipEnd.split("-").reverse().join(".") })}</Badge>}
        {card.reason && <Badge className="bg-bad-soft text-bad">{t(card.reason)}{card.reasonSource === "ai" ? " · AI" : ""}</Badge>}
        {card.needsHr && <Badge className="bg-bad-soft text-bad">{t("Нужен HR")}</Badge>}
        {card.autoMovesOff && <Badge>{t("вручную")}</Badge>}
      </div>
      <div className="mt-2 flex items-center gap-2 text-[11px] text-ink-3">
        <span>{t(last.key, last.vars)}</span>
        {card.messages > 0 && <span className="inline-flex items-center gap-0.5"><MessageCircle className="size-3" />{card.messages}</span>}
        {card.aiActive && <span className="rounded bg-violet-soft px-1 text-violet">AI</span>}
        {card.assignedTo && <span className="ml-auto inline-flex max-w-[110px] items-center gap-0.5 truncate"><UserRound className="size-3 shrink-0" />{card.assignedTo}</span>}
      </div>
    </article>
  );
}

const sourceShort: Record<string, string> = { hh: "HeadHunter", telegram: "Telegram", manual: "Вручную", referral: "Рекомендация", other: "Другое" };

function Filters({ board, query, onChange, onSettings }: { board: Board; query: KanbanQuery; onChange: (q: KanbanQuery) => void; onSettings: () => void }) {
  const t = useT();
  const set = (patch: Partial<KanbanQuery>) => onChange({ ...query, ...patch });
  const { busy, error, run } = useAction();
  return (
    <div className="rounded-xl border border-line bg-surface p-3">
      <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
        <select className={field} value={query.vacancyId ?? ""} onChange={(e) => set({ vacancyId: e.target.value || undefined })}>
          <option value="">{t("Все вакансии")}</option>
          {board.vacancies.map((v) => <option key={v.id} value={v.id}>{v.name}</option>)}
        </select>
        <select className={field} value={query.source ?? ""} onChange={(e) => set({ source: e.target.value || undefined })}>
          <option value="">{t("Все источники")}</option>
          {board.sources.map((s) => <option key={s.key} value={s.key}>{t(s.label)}</option>)}
        </select>
        <select className={field} value={query.assignedTo ?? ""} onChange={(e) => set({ assignedTo: e.target.value || undefined })}>
          <option value="">{t("Все ответственные")}</option>
          {board.recruiters.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
        </select>
        <select className={field} value={query.departmentId ?? ""} onChange={(e) => set({ departmentId: e.target.value || undefined })}>
          <option value="">{t("Все подразделения")}</option>
          {board.departments.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
        </select>
        <label className="flex items-center gap-2 text-sm text-ink-2">
          {t("с")}
          <input type="date" className={field} value={query.from ?? ""} onChange={(e) => set({ from: e.target.value || undefined })} />
        </label>
        <label className="flex items-center gap-2 text-sm text-ink-2">
          {t("по")}
          <input type="date" className={field} value={query.to ?? ""} onChange={(e) => set({ to: e.target.value || undefined })} />
        </label>
        <select className={field} value={query.minScore ?? ""} onChange={(e) => set({ minScore: e.target.value ? Number(e.target.value) : undefined })}>
          <option value="">{t("Оценка AI — любая")}</option>
          {[40, 60, 70, 80, 90].map((s) => <option key={s} value={s}>{t("AI от {n}%", { n: s })}</option>)}
        </select>
        <select className={field} value={query.reason ?? ""} onChange={(e) => set({ reason: e.target.value || undefined })}>
          <option value="">{t("Причина отказа — любая")}</option>
          {board.reasons.map((r) => <option key={r.code} value={r.code}>{t(r.label)}</option>)}
        </select>
      </div>
      <div className="mt-2 flex flex-wrap items-center gap-3 text-sm">
        <label className="flex items-center gap-2 text-ink-2">
          <input type="checkbox" checked={!!query.unread} onChange={(e) => set({ unread: e.target.checked || undefined })} />
          {t("Только с новыми сообщениями")}
        </label>
        <button type="button" className="text-accent-strong hover:underline" onClick={() => onChange({ view: query.view, search: query.search })}>{t("Сбросить фильтры")}</button>
        {board.canManage && (
          <span className="ml-auto flex flex-wrap items-center gap-3 text-ink-2">
            <Settings2 className="size-4" />
            <label className="flex items-center gap-1.5">
              <input type="checkbox" checked={board.automation} disabled={busy !== null}
                onChange={(e) => run("s", async () => { await kanbanApi.settings(e.target.checked, board.internshipAfterOffer); onSettings(); })} />
              {t("Автопереходы по событиям")}
            </label>
            <label className="flex items-center gap-1.5">
              <input type="checkbox" checked={board.internshipAfterOffer} disabled={busy !== null}
                onChange={(e) => run("s", async () => { await kanbanApi.settings(board.automation, e.target.checked); onSettings(); })} />
              {t("Принятый оффер — на стажировку")}
            </label>
          </span>
        )}
      </div>
      <ErrorText error={error} />
    </div>
  );
}

function KpiStrip({ kpi, board, expanded }: { kpi: KanbanKpi; board: Board | null; expanded: boolean }) {
  const t = useT();
  const pct = (v: number | null) => (v === null ? "—" : `${v.toLocaleString("ru-RU")}%`);
  const tiles: [string, string | number][] = [
    ["Всего", kpi.total],
    ["Новые отклики", kpi.columns.applications],
    ["Первичный отбор", kpi.columns.candidates],
    ["Ожидают ответа", kpi.columns.waiting],
    ["Собеседования", kpi.columns.interview],
    ["Ожидают решения", kpi.columns.decision],
    ["Офферы", kpi.columns.offer],
    ["На стажировке", kpi.columns.internship],
    ["Приняты", kpi.columns.closed],
    ["Отказы", kpi.columns.rejected],
  ];
  const sourceLabel = (s: string) => board?.sources.find((x) => x.key === s)?.label ?? s;
  return (
    <div className="rounded-xl border border-line bg-surface">
      <div className="flex divide-x divide-line overflow-x-auto">
        {tiles.map(([label, value]) => (
          <div key={label} className="min-w-[104px] flex-1 px-3 py-2">
            <div className="text-lg font-semibold text-ink">{value}</div>
            <div className="truncate text-[11px] text-ink-3">{t(label)}</div>
          </div>
        ))}
      </div>
      {expanded && (
        <div className="grid gap-4 border-t border-line p-3 text-sm lg:grid-cols-3">
          <div>
            <h3 className="mb-1 font-semibold text-ink">{t("Конверсии за период")}</h3>
            <p className="text-ink-2">{t("Отклик → собеседование")}: <b>{pct(kpi.toInterview)}</b> ({kpi.reachedInterview}/{kpi.received})</p>
            <p className="text-ink-2">{t("Собеседование → оффер")}: <b>{pct(kpi.interviewToOffer)}</b> ({kpi.reachedOffer}/{kpi.reachedInterview})</p>
            <p className="text-ink-2">{t("Оффер → найм")}: <b>{pct(kpi.offerToHire)}</b> ({kpi.hired}/{kpi.reachedOffer})</p>
            <p className="text-ink-2">{t("Доля отказов")}: <b>{pct(kpi.rejectShare)}</b></p>
            <p className="text-ink-2">{t("Дней до найма")}: <b>{kpi.daysToHire ?? "—"}</b> · {t("до закрытия вакансии")}: <b>{kpi.daysToCloseVacancy ?? "—"}</b></p>
            <h3 className="mb-1 mt-3 font-semibold text-ink">{t("AI-рекрутер")}</h3>
            <p className="text-ink-2">{t("Оценено {n}, подходят {s}, перевёл по доске {m}, пригласил {i}, из них наняты {h}", { n: kpi.ai.scored, s: kpi.ai.suitable, m: kpi.ai.movedByAi, i: kpi.ai.invitedByAi, h: kpi.ai.hiredAfterAi })}</p>
          </div>
          <div>
            <h3 className="mb-1 font-semibold text-ink">{t("Источники")}</h3>
            <table className="w-full text-left text-xs">
              <thead className="text-ink-3"><tr><th className="py-1">{t("Источник")}</th><th>{t("Отклики")}</th><th>{t("Собес.")}</th><th>{t("Наняты")}</th></tr></thead>
              <tbody>{kpi.sources.map((s) => <tr key={s.source} className="border-t border-line"><td className="py-1">{t(sourceLabel(s.source))}</td><td>{s.received}</td><td>{s.interviews}</td><td>{s.hired}</td></tr>)}</tbody>
            </table>
          </div>
          <div>
            <h3 className="mb-1 font-semibold text-ink">{t("HR-специалисты")}</h3>
            <table className="w-full text-left text-xs">
              <thead className="text-ink-3"><tr><th className="py-1">{t("Ответственный")}</th><th>{t("Заявки")}</th><th>{t("Собес.")}</th><th>{t("Офферы")}</th><th>{t("Наняты")}</th></tr></thead>
              <tbody>{kpi.recruiters.map((r) => <tr key={r.userId ?? "none"} className="border-t border-line"><td className="py-1">{t(r.name)}</td><td>{r.applications}</td><td>{r.interviews}</td><td>{r.offers}</td><td>{r.hired}</td></tr>)}</tbody>
            </table>
          </div>
        </div>
      )}
    </div>
  );
}

function UnsortedPanel({ board, onClose, onChanged }: { board: Board; onClose: () => void; onChanged: () => void }) {
  const t = useT();
  const [rows, setRows] = useState<UnsortedItem[] | null>(null);
  const [vacancy, setVacancy] = useState<Record<string, string>>({});
  const [linking, setLinking] = useState<string | null>(null);
  const [candidateSearch, setCandidateSearch] = useState("");
  const [matches, setMatches] = useState<KanbanCard[]>([]);
  const { busy, error, setError, run } = useAction();
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(() => {
    kanbanApi.unsorted().then(setRows, (e: Error) => setError(e.message));
  }, [setError]);

  useEffect(() => {
    if (timer.current) clearTimeout(timer.current);
    if (!linking || candidateSearch.trim().length < 2) return setMatches([]);
    timer.current = setTimeout(() => {
      kanbanApi.board({ search: candidateSearch.trim() }).then((b) => setMatches(dedupe(b.columns.flatMap((c) => c.cards))), () => setMatches([]));
    }, 300);
  }, [candidateSearch, linking]);

  const apply = (what: string, fn: () => Promise<UnsortedItem[]>) => run(what, async () => {
    setRows(await fn());
    setLinking(null);
    onChanged();
  });

  return (
    <div className="fixed inset-0 z-40 flex justify-end bg-black/30" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <aside className="flex h-full w-full flex-col bg-page shadow-2xl sm:w-[640px]">
        <header className="flex items-start gap-3 border-b border-line bg-surface px-4 py-3">
          <Inbox className="mt-0.5 size-5 text-warn" />
          <div className="flex-1">
            <h2 className="text-base font-semibold text-ink">{t("Неразобранные обращения")}</h2>
            <p className="text-xs text-ink-3">{t("Написали на номер HR, но заявки на вакансию ещё нет. С этапами найма не смешиваются.")}</p>
          </div>
          <button type="button" className="rounded-lg p-2 text-ink-3 hover:bg-muted" onClick={onClose} aria-label={t("Закрыть")}><X className="size-5" /></button>
        </header>
        <div className="min-h-0 flex-1 space-y-3 overflow-y-auto p-4">
          <ErrorText error={error} />
          {rows === null && <div className="h-24 animate-pulse rounded-xl bg-muted" />}
          {rows?.length === 0 && <p className="py-10 text-center text-sm text-ink-3">{t("Все обращения разобраны.")}</p>}
          {rows?.map((r) => (
            <div key={r.conversationId} className="rounded-xl border border-line bg-surface p-3">
              <div className="flex flex-wrap items-center gap-2">
                <span className="font-semibold text-ink">{r.name}</span>
                {r.username && <span className="text-xs text-ink-3">@{r.username}</span>}
                <Badge className={r.intent === "job" || r.intent === "vacancy" ? "bg-ok-soft text-ok" : r.intent === "question" ? "bg-accent-soft text-accent-strong" : "bg-muted text-ink-2"}>{t(intentLabel[r.intent])}</Badge>
                <span className="ml-auto text-xs text-ink-3">{r.lastAt ? t(ago(r.lastAt).key, ago(r.lastAt).vars) : ""}</span>
              </div>
              {r.lastText && <p className="mt-1 line-clamp-2 text-sm text-ink-2">{r.lastText}</p>}
              <p className="mt-1 text-[11px] text-ink-3">{t("Подсказка по словам сообщения, решает HR. Сообщений: {n}.", { n: r.messages })}</p>
              {board.canManage && (
                <div className="mt-2 flex flex-wrap items-center gap-2">
                  <select className={`${field} h-9 w-auto max-w-[240px]`} value={vacancy[r.conversationId] ?? r.suggestedVacancyId ?? ""} onChange={(e) => setVacancy((v) => ({ ...v, [r.conversationId]: e.target.value }))}>
                    <option value="">{t("— вакансия —")}</option>
                    {board.vacancies.map((v) => <option key={v.id} value={v.id}>{v.name}</option>)}
                  </select>
                  <button type="button" className={primary} disabled={busy !== null || !(vacancy[r.conversationId] ?? r.suggestedVacancyId)}
                    onClick={() => apply("v", () => kanbanApi.unsortedVacancy(r.conversationId, (vacancy[r.conversationId] ?? r.suggestedVacancyId)!))}>
                    {t("Перевести в подбор")}
                  </button>
                  <button type="button" className={button} onClick={() => { setLinking(r.conversationId); setCandidateSearch(""); }}>{t("Связать с кандидатом")}</button>
                  <Link href={`/hr/recruitment/candidates/${r.candidateId}`} className={button}>{t("Профиль")}</Link>
                  <Link href={`/hr/recruitment/telegram/${r.conversationId}`} className={button}>{t("Диалог")}</Link>
                  <button type="button" className={button} disabled={busy !== null} onClick={() => apply("c", () => kanbanApi.unsortedClose(r.conversationId))}>{t("Закрыть обращение")}</button>
                </div>
              )}
              {linking === r.conversationId && (
                <div className="mt-2 rounded-lg border border-line p-2">
                  <input className={field} autoFocus value={candidateSearch} onChange={(e) => setCandidateSearch(e.target.value)} placeholder={t("ФИО или телефон существующего кандидата")} />
                  <div className="mt-1 max-h-48 overflow-y-auto">
                    {matches.map((m) => (
                      <button key={m.candidateId} type="button" disabled={busy !== null} className="flex w-full items-center justify-between rounded px-2 py-1.5 text-left text-sm hover:bg-muted"
                        onClick={() => apply("l", () => kanbanApi.unsortedLink(r.conversationId, m.candidateId))}>
                        <span>{m.name}</span><span className="text-xs text-ink-3">{m.vacancy}</span>
                      </button>
                    ))}
                  </div>
                  <p className="mt-1 text-[11px] text-ink-3">{t("Переписка перейдёт к выбранному кандидату, лишний профиль обращения удалится.")}</p>
                </div>
              )}
            </div>
          ))}
        </div>
      </aside>
    </div>
  );
}

function dedupe(cards: KanbanCard[]): KanbanCard[] {
  const seen = new Set<string>();
  return cards.filter((c) => (seen.has(c.candidateId) ? false : (seen.add(c.candidateId), true))).slice(0, 20);
}


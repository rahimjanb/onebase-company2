"use client";

import Link from "next/link";
import { useEffect, useMemo, useRef, useState } from "react";
import { Loader2, RefreshCw, Send, Sparkles } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { Badge, Card, ErrorText, Label, textarea, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import { recruitmentApi, when, type RecruitmentContext, type VacancyRow } from "@/lib/recruitment";
import {
  flowApi,
  recruitmentTelegramApi as api,
  sourceCategoryLabel,
  type HrAccount,
  type Lead,
  type Publication,
  type PublicationChats,
  type Source,
} from "@/lib/recruitment-flow";

function AccountsBar({ accounts }: { accounts: HrAccount[] }) {
  const t = useT();
  if (accounts.length === 0) {
    return (
      <p className="rounded-lg bg-warn-soft px-3 py-2 text-sm text-warn">
        {t("Номер HR не подключён. Администратор подключает его в «Настройки → Telegram» и выбирает «Подразделения: HR».")}{" "}
        <Link className="underline" href="/settings/telegram">
          {t("Настройки → Telegram")}
        </Link>
      </p>
    );
  }

  return (
    <div className="flex flex-wrap gap-2">
      {accounts.map((a) => (
        <span key={a.id} className="rounded-lg border border-line bg-surface px-3 py-1.5 text-xs text-ink-2">
          <b className="text-ink">{a.name}</b>
          {a.username && ` @${a.username}`} ·{" "}
          {a.status !== "Connected" ? (
            <span className="text-bad">{t("не подключён")}</span>
          ) : a.pausedUntil && new Date(a.pausedUntil) > new Date() ? (
            <span className="text-bad">{t("отправка остановлена до {date}", { date: when(a.pausedUntil) })}</span>
          ) : (
            <span className={a.online ? "text-ok" : "text-warn"}>{a.online ? t("работает") : t("клиент не запущен")}</span>
          )}{" "}
          · {t("за сутки {n} из {limit}", { n: a.sentToday, limit: a.dailyLimit })}
        </span>
      ))}
    </div>
  );
}

/** Публикации вакансий в группы и каналы номера HR, источники поиска и лиды «ищу работу». */
export function PublicationsView({ ctx }: { ctx: RecruitmentContext }) {
  const t = useT();
  const [accounts, setAccounts] = useState<HrAccount[]>([]);
  const [vacancies, setVacancies] = useState<VacancyRow[]>([]);
  const [accountId, setAccountId] = useState("");
  const [vacancyId, setVacancyId] = useState("");
  const [chatList, setChatList] = useState<PublicationChats | null>(null);
  const [chatsError, setChatsError] = useState<string | null>(null);
  const [syncing, setSyncing] = useState(false);
  const autoSynced = useRef<string | null>(null);
  const [selected, setSelected] = useState<string[]>([]);
  const [text, setText] = useState("");
  const [audience, setAudience] = useState("jobs");
  const [scheduledAt, setScheduledAt] = useState("");
  const [publications, setPublications] = useState<Publication[]>([]);
  const [sources, setSources] = useState<Source[]>([]);
  const [leads, setLeads] = useState<Lead[]>([]);
  const [source, setSource] = useState({ chatId: "", category: "jobs" });
  const { busy, error, run } = useAction();

  useEffect(() => {
    run("load", async () => {
      const list = await api.accounts();
      setAccounts(list);
      setAccountId(list[0]?.id ?? "");
      setVacancies((await recruitmentApi.vacancies("Open")) ?? []);
      setPublications(await api.publications());
      setSources(await api.sources());
      setLeads(await api.leads("New"));
    });
  }, []); // eslint-disable-line react-hooks/exhaustive-deps
  // «Обновить список групп»: диалоги номера заново из Telegram. Ошибка — текстом над списком, прежний список остаётся.
  const syncChats = async (id: string) => {
    setSyncing(true);
    setChatsError(null);
    try {
      setChatList(await api.syncChats(id));
    } catch (e) {
      setChatsError((e as Error).message);
    } finally {
      setSyncing(false);
    }
  };
  useEffect(() => {
    if (!accountId) return;
    setChatList(null);
    setChatsError(null);
    api.chats(accountId).then(
      (list) => {
        setChatList(list);
        // Список ни разу не загружался — загрузить сразу (у кого есть право управлять подбором).
        if (list.syncedAt === null && ctx.canManage && autoSynced.current !== accountId) {
          autoSynced.current = accountId;
          void syncChats(accountId);
        }
      },
      (e: Error) => setChatsError(e.message),
    );
  }, [accountId]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    if (vacancyId && accountId) api.template(vacancyId, accountId).then((r) => setText(r.text), () => undefined);
  }, [vacancyId, accountId]);

  const groups = useMemo(() => (chatList?.chats ?? []).filter((c) => c.type !== "Private"), [chatList]);
  const writable = groups.filter((c) => c.canSend).length;

  return (
    <div className="space-y-4">
      {accounts.length === 0 && <AccountsBar accounts={accounts} />}
      {ctx.canManage && accounts.length > 0 && (
        <Card title="Опубликовать вакансию">
          <div className="grid gap-3 lg:grid-cols-2">
            <div className="space-y-3">
              <Label label="Номер HR">
                <select className={field} value={accountId} onChange={(e) => setAccountId(e.target.value)}>
                  {accounts.map((a) => (
                    <option key={a.id} value={a.id}>
                      {a.name} {a.username && `@${a.username}`}
                    </option>
                  ))}
                </select>
              </Label>
              <Label label="Вакансия (открытая)">
                <select className={field} value={vacancyId} onChange={(e) => setVacancyId(e.target.value)}>
                  <option value="">—</option>
                  {vacancies.map((v) => (
                    <option key={v.id} value={v.id}>
                      {v.title}
                    </option>
                  ))}
                </select>
              </Label>
              <div>
                <div className="mb-1 flex flex-wrap items-center justify-between gap-2">
                  <span className="text-xs font-medium text-ink-2">
                    {t("Группы и каналы")}
                    {chatList && groups.length > 0 && <span className="font-normal text-ink-3"> · {t("можно писать: {n} из {total}", { n: writable, total: groups.length })}</span>}
                  </span>
                  <button type="button" className="inline-flex items-center gap-1 text-xs text-accent-strong hover:underline disabled:opacity-50"
                    disabled={syncing || !accountId} onClick={() => syncChats(accountId)}>
                    {syncing ? <Loader2 className="size-3.5 animate-spin" /> : <RefreshCw className="size-3.5" />}
                    {t("Обновить список групп")}
                  </button>
                </div>
                {chatsError && <p className="mb-1 rounded-lg bg-bad-soft px-2 py-1.5 text-xs text-bad">{t(chatsError)}</p>}
                <ul className="max-h-56 space-y-1 overflow-y-auto rounded-lg border border-line p-2 text-sm">
                  {!chatList && !chatsError && <li className="text-ink-3">{t("Загрузка…")}</li>}
                  {chatList && groups.length === 0 && (
                    <li className="text-ink-3">
                      {syncing
                        ? t("Загружаем группы и каналы номера из Telegram…")
                        : chatList.syncedAt === null
                          ? t("Список групп номера ещё не загружался из Telegram — нажмите «Обновить список групп».")
                          : t("По данным Telegram на {when} номер HR не состоит ни в одной группе или канале. Вступили недавно — нажмите «Обновить список групп».", { when: when(chatList.syncedAt) })}
                    </li>
                  )}
                  {groups.map((c) => (
                    <li key={c.id}>
                      <label className={`flex items-center gap-2 ${c.canSend ? "" : "text-ink-3"}`}>
                        <input
                          type="checkbox"
                          className="size-4 accent-[var(--color-accent)]"
                          disabled={!c.canSend}
                          checked={selected.includes(c.id)}
                          onChange={(e) => setSelected(e.target.checked ? [...selected, c.id] : selected.filter((x) => x !== c.id))}
                        />
                        {c.title} {c.username && <span className="text-xs text-ink-3">@{c.username}</span>}
                        {!c.canSend && <span className="text-xs">— {t(c.reason ?? "писать нельзя")}</span>}
                      </label>
                    </li>
                  ))}
                </ul>
                {chatList && (
                  <p className="mt-1 text-xs text-ink-3">
                    {chatList.syncedAt ? t("Список загружен из Telegram {when}.", { when: when(chatList.syncedAt) }) : t("Список ещё не загружался из Telegram.")}
                    {!chatList.online && ` ${t("Клиент Telegram этого номера сейчас не запущен — обновить список и опубликовать можно, когда он подключится.")}`}
                  </p>
                )}
              </div>
              <Label label="Когда" hint="Пусто — сразу. Время Ташкента.">
                <input className={field} type="datetime-local" value={scheduledAt} onChange={(e) => setScheduledAt(e.target.value)} />
              </Label>
            </div>
            <div className="space-y-2">
              <Label label="Текст объявления" hint="Код вакансии в конце нужен, чтобы ответы попадали к этой вакансии.">
                <textarea className={`${textarea} min-h-64`} value={text} onChange={(e) => setText(e.target.value)} maxLength={4096} />
              </Label>
              <div className="flex flex-wrap items-center gap-2">
                <select className={`${field} w-56`} value={audience} onChange={(e) => setAudience(e.target.value)}>
                  {Object.entries(sourceCategoryLabel)
                    .filter(([k]) => k !== "other")
                    .map(([k, label]) => (
                      <option key={k} value={k}>
                        {t(label)}
                      </option>
                    ))}
                </select>
                <button
                  className={button}
                  disabled={!!busy || !vacancyId}
                  onClick={() => run("ai", async () => setText((await flowApi.postText(vacancyId, accountId, audience === "jobs" ? "jobs" : audience)).text))}
                >
                  {busy === "ai" ? <Loader2 className="size-4 animate-spin" /> : <Sparkles className="size-4" />}
                  {t("Переписать AI под аудиторию")}
                </button>
              </div>
              <button
                className={primary}
                disabled={!!busy || !vacancyId || selected.length === 0 || !text.trim()}
                onClick={() =>
                  run("publish", async () => {
                    const at = scheduledAt ? new Date(`${scheduledAt}:00+05:00`).toISOString() : null;
                    await api.publish({ vacancyId, accountId, chatIds: selected, text, scheduledAt: at });
                    setPublications(await api.publications());
                    setSelected([]);
                  })
                }
              >
                <Send className="size-4" />
                {scheduledAt ? t("Запланировать") : t("Опубликовать")}
              </button>
            </div>
          </div>
          <ErrorText error={error} />
        </Card>
      )}

      <Card title="Публикации">
        {publications.length === 0 ? (
          <p className="text-sm text-ink-3">{t("Публикаций пока нет.")}</p>
        ) : (
          <ul className="divide-y divide-line text-sm">
            {publications.map((p) => (
              <li key={p.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span>
                  <b>{p.vacancyTitle ?? t("вакансия")}</b> → {p.chatTitle} · {when(p.scheduledAt)}
                  {p.error && <span className="text-bad"> · {t(p.error)}</span>}
                </span>
                <span className="flex items-center gap-2">
                  <Badge className={p.status === "Sent" ? "bg-ok-soft text-ok" : p.status === "Failed" ? "bg-bad-soft text-bad" : "bg-muted text-ink-2"}>{t(p.status)}</Badge>
                  {p.link && (
                    <a href={p.link} target="_blank" rel="noreferrer" className="text-accent-strong hover:underline">
                      {t("открыть")}
                    </a>
                  )}
                  {ctx.canManage && p.status === "Scheduled" && (
                    <button className={button} onClick={() => run("cancel", async () => setPublications(await api.cancelPublication(p.id)))}>
                      {t("Отменить")}
                    </button>
                  )}
                </span>
              </li>
            ))}
          </ul>
        )}
      </Card>

      <div className="grid gap-4 lg:grid-cols-2">
        <Card title="Источники поиска">
          <p className="mb-2 text-xs text-ink-3">
            {t("Группы, где состоит номер HR: посты «ищу работу» становятся лидами. Участники групп не выгружаются, незнакомым OneBase сам не пишет.")}
          </p>
          <ul className="space-y-1 text-sm">
            {sources.map((s) => (
              <li key={s.id} className="flex items-center justify-between gap-2">
                <span>
                  {s.title} · {t(sourceCategoryLabel[s.category] ?? s.category)} · {t("лидов: {n}", { n: s.leads })}
                </span>
                {ctx.canManage && (
                  <button className="text-xs text-ink-3 hover:text-bad" onClick={() => run("source", async () => setSources(await api.removeSource(s.id)))}>
                    {t("убрать")}
                  </button>
                )}
              </li>
            ))}
          </ul>
          {ctx.canManage && accountId && (
            <div className="mt-3 flex flex-wrap gap-2">
              <select className={`${field} w-56`} value={source.chatId} onChange={(e) => setSource({ ...source, chatId: e.target.value })}>
                <option value="">{t("Группа или канал…")}</option>
                {groups.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.title}
                  </option>
                ))}
              </select>
              <select className={`${field} w-48`} value={source.category} onChange={(e) => setSource({ ...source, category: e.target.value })}>
                {Object.entries(sourceCategoryLabel).map(([k, label]) => (
                  <option key={k} value={k}>
                    {t(label)}
                  </option>
                ))}
              </select>
              <button
                className={button}
                disabled={!!busy || !source.chatId}
                onClick={() => run("source", async () => setSources(await api.addSource({ accountId, chatId: source.chatId, category: source.category, collectLeads: true, note: null })))}
              >
                {t("Добавить")}
              </button>
            </div>
          )}
        </Card>

        <Card title="Лиды из групп">
          {leads.length === 0 ? (
            <p className="text-sm text-ink-3">{t("Новых лидов нет.")}</p>
          ) : (
            <ul className="space-y-2 text-sm">
              {leads.map((l) => (
                <li key={l.id} className="rounded-lg border border-line p-2">
                  <div className="text-xs text-ink-3">
                    {l.chatTitle} · {when(l.createdAt)} · {l.keywords}
                  </div>
                  <p className="mt-1 whitespace-pre-line">{l.excerpt}</p>
                  <div className="mt-1 flex flex-wrap items-center gap-2 text-xs">
                    <span>
                      {l.fromName ?? "—"}{" "}
                      {l.fromUsername && (
                        <a className="text-accent-strong hover:underline" href={`https://t.me/${l.fromUsername}`} target="_blank" rel="noreferrer">
                          @{l.fromUsername}
                        </a>
                      )}
                    </span>
                    {ctx.canManage && (
                      <>
                        <button
                          className={button}
                          onClick={() =>
                            run("lead", async () => {
                              const r = await api.convertLead(l.id, vacancyId || null);
                              window.location.href = `/hr/recruitment/candidates/${r.candidateId}`;
                            })
                          }
                        >
                          {t("Завести кандидата")}
                        </button>
                        <button className={button} onClick={() => run("lead", async () => setLeads(await api.ignoreLead(l.id)))}>
                          {t("Не подходит")}
                        </button>
                      </>
                    )}
                  </div>
                </li>
              ))}
            </ul>
          )}
          <p className="mt-2 text-xs text-ink-3">{t("Написать человеку — ваше решение: откройте его @username в Telegram. Лиды без решения удаляются по сроку хранения.")}</p>
        </Card>
      </div>
    </div>
  );
}

"use client";

import { useEffect, useState } from "react";
import { Loader2, RotateCcw, Trash2 } from "lucide-react";
import { button, danger, field, primary } from "@/components/ai/form";
import { useT } from "@/i18n/client";
import {
  fileKinds,
  tashkentTime,
  webhookReady,
  type FileKind,
  type FinAgentBot,
  type FinAgentLinkedUser,
  type FinAgentUpdate,
} from "@/lib/finance-agent";
import { financeAgentApi } from "@/lib/finance-agent-api";

/** Бот: токен (хранится зашифрованным, показываются последние символы), режим приёма, ограничения файлов, привязки, журнал обновлений. */
export function BotSettings({ initial, users, updates }: { initial: FinAgentBot; users: FinAgentLinkedUser[]; updates: FinAgentUpdate[] }) {
  const t = useT();
  const [bot, setBot] = useState(initial);
  const [token, setToken] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const [origin, setOrigin] = useState("");
  const [maxMb, setMaxMb] = useState(String(initial.maxFileMb));
  const [kinds, setKinds] = useState<FileKind[]>(initial.allowedKinds);
  const [linked, setLinked] = useState(users);
  const [journal, setJournal] = useState(updates);

  useEffect(() => setOrigin(window.location.origin), []);

  async function run(action: () => Promise<void>, message?: string) {
    setBusy(true);
    setError(null);
    setDone(null);
    try {
      await action();
      if (message) setDone(message);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  }

  const canWebhook = webhookReady(origin);

  return (
    <div className="grid gap-4 xl:grid-cols-2">
      <section className="rounded-xl border border-line bg-surface p-4 sm:p-5">
        <h2 className="text-base font-semibold">{t("Бот Telegram")}</h2>
        <p className="mt-1 text-sm text-ink-2">
          {bot.configured
            ? t("Подключён: @{bot} ({hint}).", { bot: bot.username ?? "—", hint: bot.tokenHint ?? "" })
            : t("Создайте бота у @BotFather и вставьте его токен. Токен хранится зашифрованным и больше не показывается.")}
        </p>
        <form
          className="mt-3 flex flex-wrap gap-2"
          onSubmit={(e) => {
            e.preventDefault();
            void run(async () => {
              setBot(await financeAgentApi.setToken(token));
              setToken("");
            }, t("Токен сохранён."));
          }}
        >
          <input
            className={`${field} min-w-[240px] flex-1 font-mono`}
            type="password"
            autoComplete="off"
            value={token}
            onChange={(e) => setToken(e.target.value)}
            placeholder={bot.configured ? t("Новый токен — чтобы заменить") : "123456789:AA…"}
          />
          <button type="submit" className={primary} disabled={busy || token.trim().length < 20}>
            {busy && <Loader2 className="size-4 animate-spin" />}
            {t("Сохранить токен")}
          </button>
          {bot.configured && (
            <button
              type="button"
              className={danger}
              disabled={busy}
              onClick={() => {
                if (!window.confirm(t("Отключить бота и стереть токен? Документы и группы останутся."))) return;
                void run(async () => {
                  await financeAgentApi.removeToken();
                  setBot({ ...bot, configured: false, tokenHint: null, mode: "off", webhookUrl: null });
                });
              }}
            >
              <Trash2 className="size-4" />
              {t("Отключить")}
            </button>
          )}
        </form>

        <h3 className="mt-5 text-sm font-semibold">{t("Как бот получает сообщения")}</h3>
        <div className="mt-2 grid gap-2">
          <Mode
            active={bot.mode === "webhook"}
            disabled={busy || !bot.configured || !canWebhook}
            title={t("Webhook")}
            text={canWebhook ? t("Telegram сам присылает сообщения на {url} — быстро, нужен https.", { url: origin }) : t("Нужен адрес сайта по https, открытый из интернета.")}
            onClick={() => run(async () => setBot(await financeAgentApi.setMode("webhook", origin)), t("Webhook подключён."))}
          />
          <Mode
            active={bot.mode === "polling"}
            disabled={busy || !bot.configured}
            title={t("Опрос")}
            text={t("Сервер сам забирает сообщения у Telegram — работает без внешнего адреса.")}
            onClick={() => run(async () => setBot(await financeAgentApi.setMode("polling", null)), t("Опрос включён."))}
          />
          <Mode
            active={bot.mode === "off"}
            disabled={busy || !bot.configured}
            title={t("Выключен")}
            text={t("Бот не принимает сообщения.")}
            onClick={() => run(async () => setBot(await financeAgentApi.setMode("off", null)))}
          />
        </div>
        {bot.mode === "webhook" && bot.webhookUrl && <p className="mt-2 break-all text-xs text-ink-3">{bot.webhookUrl}</p>}
        <dl className="mt-4 grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
          <dt className="text-ink-3">{t("Последнее сообщение")}</dt>
          <dd>{tashkentTime(bot.lastUpdateAt)}</dd>
          <dt className="text-ink-3">{t("Видит все сообщения групп")}</dt>
          <dd>{bot.canReadAllGroupMessages ? t("да") : t("нет — сделайте бота администратором групп или выключите privacy mode в @BotFather")}</dd>
          {bot.lastError && (
            <>
              <dt className="text-bad">{t("Ошибка")}</dt>
              <dd className="text-bad">
                {bot.lastError} <span className="text-xs text-ink-3">{tashkentTime(bot.lastErrorAt)}</span>
              </dd>
            </>
          )}
        </dl>
        {error && <p className="mt-3 text-sm text-bad">{error}</p>}
        {done && <p className="mt-3 text-sm text-ok">{done}</p>}
      </section>

      <section className="rounded-xl border border-line bg-surface p-4 sm:p-5">
        <h2 className="text-base font-semibold">{t("Какие файлы принимать")}</h2>
        <p className="mt-1 text-sm text-ink-2">{t("Вид файла определяется по содержимому. Файлы с макросами, программы, архивы и PDF с JavaScript не принимаются никогда.")}</p>
        <div className="mt-3 flex flex-wrap gap-2">
          {fileKinds.map((k) => (
            <label key={k.key} className="inline-flex items-center gap-2 rounded-lg border border-line px-3 py-1.5 text-sm">
              <input type="checkbox" checked={kinds.includes(k.key)} onChange={(e) => setKinds(e.target.checked ? [...kinds, k.key] : kinds.filter((x) => x !== k.key))} />
              {t(k.label)}
            </label>
          ))}
        </div>
        <label className="mt-3 flex flex-wrap items-center gap-2 text-sm">
          {t("Размер файла до")}
          {/* Ширина — на обёртке: у общего класса поля w-full. */}
          <span className="w-20">
            <input className={field} inputMode="numeric" value={maxMb} onChange={(e) => setMaxMb(e.target.value.replace(/\D/g, ""))} />
          </span>
          {t("МБ (Telegram отдаёт ботам до 20 МБ)")}
        </label>
        <button
          type="button"
          className={`${button} mt-3`}
          disabled={busy || kinds.length === 0}
          onClick={() => run(async () => setBot(await financeAgentApi.setLimits(Number(maxMb) || 20, kinds.length === fileKinds.length ? null : kinds)), t("Сохранено."))}
        >
          {t("Сохранить")}
        </button>

        <h2 className="mt-6 text-base font-semibold">{t("Привязанные сотрудники")}</h2>
        {linked.length === 0 ? (
          <p className="mt-2 text-sm text-ink-3">{t("Пока никто не привязал Telegram.")}</p>
        ) : (
          <ul className="mt-2 divide-y divide-line">
            {linked.map((u) => (
              <li key={u.id} className="flex items-center gap-3 py-2 text-sm">
                <div className="min-w-0 flex-1">
                  <div className="truncate font-medium">
                    {u.employeeName}
                    {!u.userActive && <span className="ml-2 text-xs text-bad">{t("отключён")}</span>}
                  </div>
                  <div className="text-xs text-ink-3">
                    {u.username ? `@${u.username}` : u.telegramName ?? `id ${u.telegramUserId}`} · {tashkentTime(u.linkedAt)}
                  </div>
                </div>
                <button
                  type="button"
                  className="rounded-md p-1.5 text-ink-3 hover:bg-muted hover:text-bad"
                  title={t("Отвязать")}
                  onClick={() => {
                    if (!window.confirm(t("Отвязать Telegram сотрудника {name}?", { name: u.employeeName }))) return;
                    void run(async () => {
                      await financeAgentApi.unlink(u.id);
                      setLinked(linked.filter((x) => x.id !== u.id));
                    });
                  }}
                >
                  <Trash2 className="size-4" />
                </button>
              </li>
            ))}
          </ul>
        )}
      </section>

      <section className="rounded-xl border border-line bg-surface p-4 sm:p-5 xl:col-span-2">
        <div className="flex flex-wrap items-center gap-2">
          <h2 className="flex-1 text-base font-semibold">{t("Журнал сообщений бота")}</h2>
          {journal.some((u) => u.status === "failed") && (
            <button
              type="button"
              className={button}
              disabled={busy}
              onClick={() =>
                run(async () => {
                  const { count } = await financeAgentApi.retryUpdates();
                  setJournal(await financeAgentApi.updates());
                  setDone(t("Повторно в очереди: {n}", { n: count }));
                })
              }
            >
              <RotateCcw className="size-4" />
              {t("Повторить с ошибкой")}
            </button>
          )}
        </div>
        {journal.length === 0 ? (
          <p className="mt-2 text-sm text-ink-3">{t("Сообщений ещё не было.")}</p>
        ) : (
          <div className="mt-2 overflow-x-auto">
            <table className="w-full min-w-[640px] text-sm">
              <thead>
                <tr className="border-b border-line text-left text-xs text-ink-3">
                  <th className="py-2 pr-2 font-medium">update_id</th>
                  <th className="px-2 py-2 font-medium">{t("Вид")}</th>
                  <th className="px-2 py-2 font-medium">{t("Чат")}</th>
                  <th className="px-2 py-2 font-medium">{t("Статус")}</th>
                  <th className="px-2 py-2 font-medium">{t("Когда")}</th>
                  <th className="px-2 py-2 font-medium">{t("Ошибка")}</th>
                </tr>
              </thead>
              <tbody>
                {journal.map((u) => (
                  <tr key={u.updateId} className="border-b border-line last:border-0">
                    <td className="py-1.5 pr-2 font-mono text-xs">{u.updateId}</td>
                    <td className="px-2 py-1.5 text-xs">{u.kind}</td>
                    <td className="px-2 py-1.5 font-mono text-xs">{u.chatId ?? "—"}</td>
                    <td className={`px-2 py-1.5 text-xs ${u.status === "failed" ? "text-bad" : "text-ink-2"}`}>{u.status}</td>
                    <td className="whitespace-nowrap px-2 py-1.5 text-xs text-ink-3">{tashkentTime(u.createdAt)}</td>
                    <td className="px-2 py-1.5 text-xs text-ink-3">{u.error ?? ""}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  );
}

function Mode({ active, disabled, title, text, onClick }: { active: boolean; disabled: boolean; title: string; text: string; onClick: () => void }) {
  return (
    <button
      type="button"
      disabled={disabled || active}
      onClick={onClick}
      className={`rounded-lg border px-3 py-2 text-left text-sm transition-colors ${active ? "border-accent bg-accent/5" : "border-line hover:bg-muted"} disabled:cursor-default ${disabled && !active ? "opacity-60" : ""}`}
    >
      <span className="font-medium">{title}</span>
      {active && <span className="ml-2 text-xs text-accent">●</span>}
      <span className="mt-0.5 block text-xs text-ink-3">{text}</span>
    </button>
  );
}

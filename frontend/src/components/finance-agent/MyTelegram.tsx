"use client";

import { useState } from "react";
import { Check, Copy, ExternalLink, Link2, Loader2, Unlink } from "lucide-react";
import { button, primary } from "@/components/ai/form";
import { useT } from "@/i18n/client";
import { accessLevelLabel, tashkentTime, type FinAgentLinkCode, type FinAgentMe } from "@/lib/finance-agent";
import { financeAgentApi } from "@/lib/finance-agent-api";

/** «Мой Telegram»: привязка кодом (или ссылкой на бота), привязанные аккаунты, юрлица сотрудника. */
export function MyTelegram({ initial }: { initial: FinAgentMe }) {
  const t = useT();
  const [me, setMe] = useState(initial);
  const [code, setCode] = useState<FinAgentLinkCode | null>(null);
  const [busy, setBusy] = useState(false);
  const [copied, setCopied] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function run(action: () => Promise<void>) {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  }

  const newCode = () => run(async () => setCode(await financeAgentApi.linkCode()));
  const unlink = (id: string) =>
    run(async () => {
      if (!window.confirm(t("Отвязать этот Telegram? Документы из него перестанут приниматься."))) return;
      await financeAgentApi.unlink(id);
      setMe(await financeAgentApi.me());
    });
  const refresh = () => run(async () => setMe(await financeAgentApi.me()));

  return (
    <section className="rounded-xl border border-line bg-surface p-4 sm:p-5">
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start">
        <div className="min-w-0 flex-1">
          <h2 className="text-base font-semibold">{t("Мой Telegram")}</h2>
          <p className="mt-1 text-sm text-ink-2">
            {me.botUsername
              ? t("Документы присылайте боту @{bot} в личку или в рабочие группы.", { bot: me.botUsername })
              : t("Бот ещё не подключён — администратор подключает его в настройках раздела.")}
          </p>
        </div>
        <button type="button" className={`${primary} justify-center`} onClick={newCode} disabled={busy || !me.botReady}>
          {busy ? <Loader2 className="size-4 animate-spin" /> : <Link2 className="size-4" />}
          {me.links.length > 0 ? t("Привязать ещё телефон") : t("Привязать Telegram")}
        </button>
      </div>

      {code && (
        <div className="mt-4 rounded-lg border border-accent/30 bg-accent/5 p-3 text-sm">
          <p>{t("Отправьте этот код боту в личку (действует 15 минут, только один раз):")}</p>
          <div className="mt-2 flex flex-wrap items-center gap-2">
            <code className="rounded-md bg-surface px-3 py-1.5 font-mono text-base font-semibold tracking-wider">{code.code}</code>
            <button
              type="button"
              className={button}
              onClick={async () => {
                await navigator.clipboard.writeText(code.code);
                setCopied(true);
              }}
            >
              {copied ? <Check className="size-4" /> : <Copy className="size-4" />}
              {copied ? t("Скопирован") : t("Копировать")}
            </button>
            {code.deepLink && (
              <a className={primary} href={code.deepLink} target="_blank" rel="noopener noreferrer">
                <ExternalLink className="size-4" />
                {t("Открыть бота")}
              </a>
            )}
            <button type="button" className={button} onClick={refresh} disabled={busy}>
              {t("Я отправил код")}
            </button>
          </div>
          <p className="mt-2 text-xs text-ink-3">{t("Не пересылайте код в группы и другим людям: он привязывает Telegram к вашей учётной записи.")}</p>
        </div>
      )}

      {error && <p className="mt-3 text-sm text-bad">{error}</p>}

      <div className="mt-4 grid gap-4 md:grid-cols-2">
        <div>
          <h3 className="text-xs font-semibold uppercase tracking-wide text-ink-3">{t("Привязанные аккаунты")}</h3>
          {me.links.length === 0 ? (
            <p className="mt-2 text-sm text-ink-3">{t("Пока нет — без привязки бот не примет документы.")}</p>
          ) : (
            <ul className="mt-2 divide-y divide-line">
              {me.links.map((l) => (
                <li key={l.id} className="flex items-center gap-3 py-2 text-sm">
                  <div className="min-w-0 flex-1">
                    <div className="truncate font-medium">{l.name ?? (l.username ? `@${l.username}` : `id ${l.telegramUserId}`)}</div>
                    <div className="text-xs text-ink-3">
                      {l.username ? `@${l.username} · ` : ""}
                      {t("с {date}", { date: tashkentTime(l.linkedAt) })}
                    </div>
                  </div>
                  <button type="button" className="rounded-md p-1.5 text-ink-3 hover:bg-muted hover:text-bad" title={t("Отвязать")} onClick={() => unlink(l.id)}>
                    <Unlink className="size-4" />
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
        <div>
          <h3 className="text-xs font-semibold uppercase tracking-wide text-ink-3">{t("Мои юрлица")}</h3>
          {me.legalEntities.length === 0 ? (
            <p className="mt-2 text-sm text-ink-3">{t("Доступа к юрлицам нет — документы не сохраняются. Попросите администратора.")}</p>
          ) : (
            <ul className="mt-2 divide-y divide-line">
              {me.legalEntities.map((e) => (
                <li key={e.id} className="flex items-center justify-between gap-3 py-2 text-sm">
                  <span className="truncate font-medium">{e.name}</span>
                  <span className="shrink-0 text-xs text-ink-3">{t(accessLevelLabel[e.level])}</span>
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>
    </section>
  );
}

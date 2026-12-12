"use client";

import Link from "next/link";
import { useState } from "react";
import { Loader2, Send, TriangleAlert } from "lucide-react";
import { card, json, Panel, secondary, useCrmAction } from "@/components/crm/CrmKit";
import { LinkTelegramButton } from "@/components/telegram/LinkTelegramButton";
import { useT } from "@/i18n/client";
import { dateLabel, momentLabel } from "@/lib/crm";
import type { DigestState, ManagementSummary, SummaryItem } from "@/lib/manage";

/** Значение строки сводки: числа — как есть, «нет курса EUR» и «ошибка» — переводятся. */
function useValue() {
  const t = useT();
  return (item: SummaryItem) =>
    item.value.startsWith("нет курса ") ? t("нет курса {list}", { list: item.value.slice("нет курса ".length) }) : item.value === "ошибка" ? t("ошибка") : item.value;
}

/** «Управление → Сводка»: главное по каждому доступному разделу на сегодня; плохое — красным. То же уходит утром в Telegram. */
export function SummaryView({ data }: { data: ManagementSummary }) {
  const t = useT();
  const value = useValue();
  return (
    <div className="space-y-4">
      <DigestPanel state={data.digest} />
      {data.sections.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Нет разделов для сводки: доступ к ним даёт администратор.")}</p>
      ) : (
        <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
          {data.sections.map((s) => (
            <Panel key={s.key} title={s.title}
              action={<Link href={s.href} className="text-xs text-accent hover:underline">{t("Открыть")}</Link>}>
              <ul className="divide-y divide-line/60">
                {s.items.map((i) => {
                  const row = (
                    <>
                      <span className="min-w-0 flex-1 text-ink-2">{t(i.label)}</span>
                      <span className={`shrink-0 font-semibold tabular-nums ${i.bad ? "text-bad" : "text-ink"}`}>
                        {i.bad && <TriangleAlert aria-hidden className="mr-1 inline size-3.5 align-[-2px]" />}
                        {value(i)}
                      </span>
                    </>
                  );
                  return (
                    <li key={i.label}>
                      {i.href ? (
                        <Link href={i.href} className="flex items-center gap-3 py-2 text-sm hover:text-accent">{row}</Link>
                      ) : (
                        <div className="flex items-center gap-3 py-2 text-sm">{row}</div>
                      )}
                    </li>
                  );
                })}
              </ul>
            </Panel>
          ))}
        </div>
      )}
      <p className="text-xs text-ink-3">{t("Сводка на {date}. Подробности — в разделах; AI-консультант отвечает по этой же сводке («что горит сегодня?»).", { date: dateLabel(data.date) })}</p>
    </div>
  );
}

/** Утренняя сводка в Telegram: включить, отправить сейчас, когда ушла последняя и почему не ушла. */
function DigestPanel({ state }: { state: DigestState }) {
  const t = useT();
  const [run, busy, error] = useCrmAction();
  const [sent, setSent] = useState(false);
  const toggle = (enabled: boolean) => void run("manage/digest", json("PUT", { enabled }));
  const send = () => void run("manage/digest/send", json("POST"), () => setSent(true));
  return (
    <section className={`${card} p-4`}>
      <div className="flex flex-wrap items-center gap-3">
        <label className="inline-flex items-center gap-2 text-sm font-medium text-ink">
          <input type="checkbox" checked={state.enabled} disabled={busy} onChange={(e) => toggle(e.target.checked)} className="size-4 accent-[var(--color-accent)]" />
          {t("Присылать сводку в Telegram каждое утро (пн–сб, после 09:00)")}
        </label>
        {!state.telegramLinked && (
          <LinkTelegramButton trigger={(open) => (
            <button type="button" className={`${secondary} ml-auto`} onClick={open}>
              <Send aria-hidden className="size-4" />
              {t("Привязать Telegram")}
            </button>
          )} />
        )}
        <button type="button" className={`${secondary} ${state.telegramLinked ? "ml-auto" : ""}`} onClick={send} disabled={busy || !state.telegramLinked}>
          {busy ? <Loader2 aria-hidden className="size-4 animate-spin" /> : <Send aria-hidden className="size-4" />}
          {t("Отправить сейчас")}
        </button>
      </div>
      <div className="mt-2 space-y-1 text-xs text-ink-3">
        {!state.telegramLinked && (
          <p className="text-warn">{t("Telegram не привязан: меню пользователя → «Привязать Telegram», код — аккаунту OneBase в личные сообщения.")}</p>
        )}
        {state.lastSentAt && <p>{t("Последняя утренняя сводка: {date}", { date: momentLabel(state.lastSentAt) })}</p>}
        {state.enabled && state.lastError && <p className="text-bad">{t(state.lastError)}</p>}
        {sent && <p className="text-ok">{t("Сводка поставлена в очередь Telegram.")}</p>}
        {error && <p className="text-bad">{error}</p>}
      </div>
    </section>
  );
}

"use client";

import { useState } from "react";
import { Ban, PauseCircle } from "lucide-react";
import { button, danger, primary } from "@/components/ai/form";
import { Card, textarea } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import {
  day,
  intentActionLabel,
  intentDetectorLabel,
  intentResultLabel,
  recruitmentApi,
  when,
  type CandidateCard,
  type IntentEvent,
} from "@/lib/recruitment";

const sourceText: Record<string, string> = {
  candidate: "попросил сам",
  hr: "поставил HR",
  suppression: "раньше просил не писать — совпал контакт",
};

/**
 * Связь с кандидатом: запрет «не писать» (DO_NOT_CONTACT) — ни одного сообщения от HR, проверяется сервером перед каждой отправкой; снять — только
 * с основанием (явная просьба самого кандидата). Пауза по его просьбе — до даты без автоматических напоминаний. Ниже — журнал намерений.
 */
export function ContactControlCard({
  card,
  manage,
  busy,
  act,
}: {
  card: CandidateCard;
  manage: boolean;
  busy: string | null;
  act: (what: string, action: () => Promise<CandidateCard>) => void;
}) {
  const t = useT();
  const [form, setForm] = useState<{ kind: "block" | "lift"; text: string } | null>(null);
  const control = card.contactControl;
  const blocked = !!control?.doNotContact;
  const intents = card.intents ?? [];
  if (!manage && !blocked && !control?.pausedUntil && intents.length === 0) return null;

  return (
    <Card title="Связь с кандидатом">
      {blocked ? (
        <div className="rounded-lg border border-bad/30 bg-bad-soft px-3 py-2.5 text-sm">
          <p className="flex items-center gap-2 font-semibold text-bad">
            <Ban className="size-4 shrink-0" />
            {t("Не писать: кандидат просил больше не связываться")}
          </p>
          <p className="mt-1 text-ink-2">
            {t("С {date}", { date: when(control!.since) })}
            {control!.source ? ` · ${t(sourceText[control!.source] ?? control!.source)}` : ""}
          </p>
          {control!.reason && <p className="mt-1 text-ink-2">{control!.reason}</p>}
          <p className="mt-1 text-xs text-ink-3">
            {t("Сообщения кандидату не отправляются — ни AI, ни сотрудником, ни напоминаниями. Снять запрет можно только по явной просьбе самого кандидата.")}
          </p>
        </div>
      ) : control?.pausedUntil ? (
        <p className="flex items-center gap-2 rounded-lg bg-warn-soft px-3 py-2 text-sm text-warn">
          <PauseCircle className="size-4 shrink-0" />
          {t("Пауза до {date} — кандидат просил связаться позже. Автоматических напоминаний нет, затем одно повторное обращение.", {
            date: day(control.pausedUntil),
          })}
        </p>
      ) : (
        <p className="text-sm text-ink-3">{t("Связь разрешена.")}</p>
      )}

      {manage && !form && (
        <div className="mt-3">
          {blocked ? (
            <button className={button} disabled={!!busy} onClick={() => setForm({ kind: "lift", text: "" })}>
              {t("Снять запрет…")}
            </button>
          ) : (
            <button className={danger} disabled={!!busy} onClick={() => setForm({ kind: "block", text: "" })}>
              <Ban className="size-4" />
              {t("Не писать кандидату…")}
            </button>
          )}
        </div>
      )}

      {manage && form && (
        <div className="mt-3 space-y-2">
          <label className="block text-sm text-ink-2">
            {form.kind === "lift"
              ? t("Основание: когда и как кандидат сам попросил возобновить общение")
              : t("Почему: например, «попросил по телефону больше не звонить и не писать»")}
            <textarea className={`${textarea} mt-1`} value={form.text} onChange={(e) => setForm({ ...form, text: e.target.value })} />
          </label>
          <div className="flex gap-2">
            <button
              className={form.kind === "lift" ? primary : danger}
              disabled={!!busy || form.text.trim().length < (form.kind === "lift" ? 15 : 5)}
              onClick={() =>
                act(form.kind, async () => {
                  const next =
                    form.kind === "lift" ? await recruitmentApi.liftDoNotContact(card.id, form.text) : await recruitmentApi.doNotContact(card.id, form.text);
                  setForm(null);
                  return next;
                })
              }
            >
              {form.kind === "lift" ? t("Снять запрет") : t("Поставить запрет")}
            </button>
            <button className={button} onClick={() => setForm(null)}>
              {t("Отмена")}
            </button>
          </div>
        </div>
      )}

      {intents.length > 0 && <IntentJournal items={intents} />}
    </Card>
  );
}

/** Журнал намерений: сообщение кандидата, что распознано (кем и насколько уверенно), что сделано. */
function IntentJournal({ items }: { items: IntentEvent[] }) {
  const t = useT();
  return (
    <div className="mt-4">
      <h3 className="text-sm font-semibold text-ink">{t("Журнал намерений")}</h3>
      <ul className="mt-2 divide-y divide-line text-sm">
        {items.map((e) => (
          <li key={e.id} className="py-2">
            <div className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
              <span className="font-medium text-ink">
                {t(e.label)} <span className="font-mono text-[11px] text-ink-3">{e.intent}</span>
              </span>
              <span className="text-xs text-ink-3 tabular-nums">{when(e.at)}</span>
            </div>
            {e.text && <p className="mt-0.5 text-ink-2">«{e.text}»</p>}
            <p className="mt-0.5 text-xs text-ink-3">
              {[
                t(intentActionLabel[e.action] ?? e.action),
                t(intentResultLabel[e.result] ?? e.result),
                `${t(intentDetectorLabel[e.detector] ?? e.detector)}${e.detector === "rules" || e.detector === "model" ? ` ${Math.round(e.confidence * 100)}%` : ""}`,
                e.language,
                e.cancelledMessages > 0 ? t("отменено сообщений: {n}", { n: e.cancelledMessages }) : null,
                e.cancelledInterviews > 0 ? t("отменено собеседований: {n}", { n: e.cancelledInterviews }) : null,
                e.actor,
              ]
                .filter(Boolean)
                .join(" · ")}
            </p>
            {e.reason && <p className="mt-0.5 text-xs text-ink-3">{e.reason}</p>}
          </li>
        ))}
      </ul>
    </div>
  );
}

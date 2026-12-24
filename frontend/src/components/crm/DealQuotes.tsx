"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { FileText, Link2, Plus } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import { dateLabel, money, type ActivityRow, type Ref } from "@/lib/crm";
import { dealTimeline, eventDay, eventMove, eventReason, eventTime, eventTitle, eventTone } from "@/lib/deal-quotes";
import { quoteStatusLabels, quoteStatusTone, type DealQuoteEvent, type DealQuoteRow, type DealQuotes } from "@/lib/quotes";
import { Empty, FormFooter, json, Panel, useCrmAction } from "./CrmKit";
import { ActivityItem } from "./CrmLists";

const small = "inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-accent hover:bg-accent-soft";

/**
 * «КП по сделке» в карточке сделки: привязанные КП (номер, дата, статус, итог с НДС), «Новое КП» — сразу с этой сделкой, «Привязать КП» —
 * из КП клиента, «Отвязать». Менять привязку может тот, кто может менять КП клиента (его менеджер или руководитель).
 */
export function DealQuotesPanel({ dealId, client, data }: { dealId: string; client: Ref; data: DealQuotes | null }) {
  const t = useT();
  const [linking, setLinking] = useState(false);
  const [run, busy, error] = useCrmAction();
  if (!data) {
    return (
      <Panel title="КП по сделке">
        <Empty text="КП по сделке не загрузились — обновите страницу." />
      </Panel>
    );
  }
  const action = data.canLink ? (
    <div className="flex flex-wrap gap-1">
      {data.candidates.length > 0 && (
        <button type="button" onClick={() => setLinking(true)} className={small}>
          <Link2 className="size-3.5" aria-hidden /> {t("Привязать КП")}
        </button>
      )}
      <Link href={`/crm/quotes/new?client=${client.id}&deal=${dealId}`} className={small}>
        <Plus className="size-3.5" aria-hidden /> {t("Новое КП")}
      </Link>
    </div>
  ) : undefined;
  return (
    <Panel title="КП по сделке" action={action}>
      {error && <p role="alert" className="mb-2 rounded-lg bg-bad-soft px-3 py-2 text-sm text-bad">{error}</p>}
      {data.quotes.length === 0 ? (
        <Empty text={data.canLink ? "КП к сделке не привязаны: создайте КП из сделки или привяжите уже выставленное." : "КП к сделке не привязаны."} />
      ) : (
        <ul className="divide-y divide-line">
          {data.quotes.map((q) => (
            <li key={q.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-2.5">
              <QuoteSummary q={q} />
              {data.canLink && (
                <button type="button" disabled={busy}
                  onClick={() => {
                    if (window.confirm(t("Отвязать КП № {n} от сделки? КП останется у клиента, в истории сделки будет запись.", { n: q.number })))
                      void run(`crm/quotes/${q.id}/deal`, json("PUT", { dealId: null }));
                  }}
                  className="ml-auto text-xs text-ink-3 hover:text-bad disabled:opacity-50">
                  {t("Отвязать")}
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      <LinkQuoteSheet open={linking} onClose={() => setLinking(false)} dealId={dealId} candidates={data.candidates} />
    </Panel>
  );
}

/** Строка КП: номер (ссылка), дата, статус, «срок истёк», итог с НДС. */
function QuoteSummary({ q, note }: { q: DealQuoteRow; note?: string | null }) {
  const t = useT();
  return (
    <div className="min-w-0">
      <div className="flex flex-wrap items-center gap-2">
        <Link href={`/crm/quotes/${q.id}`} className="inline-flex items-center gap-1.5 text-sm font-medium text-ink hover:text-accent">
          <FileText className="size-4 text-ink-3" aria-hidden /> {t("КП № {n}", { n: q.number })}
        </Link>
        <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${quoteStatusTone[q.status]}`}>{t(quoteStatusLabels[q.status])}</span>
        {q.expired && <span className="text-xs text-warn">{t("срок истёк")}</span>}
      </div>
      <div className="mt-0.5 text-xs text-ink-3">
        {t("от {d}", { d: dateLabel(q.date) })} · {money(q.total, "UZS").replace("UZS", t("сум"))} {t("с НДС")}
        {note && <> · {note}</>}
      </div>
    </div>
  );
}

/** Выбор КП клиента для привязки: последние КП, кроме отменённых и уже привязанных к этой сделке; у привязанного к другой — пометка. */
function LinkQuoteSheet({ open, onClose, dealId, candidates }: { open: boolean; onClose: () => void; dealId: string; candidates: DealQuoteRow[] }) {
  const t = useT();
  const [pick, setPick] = useState<string | null>(null);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setPick(null);
      setError(null);
    }
  }, [open, setError]);
  const chosen = candidates.find((q) => q.id === pick) ?? null;
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!chosen) {
      setError(t("Выберите КП."));
      return;
    }
    void run(`crm/quotes/${chosen.id}/deal`, json("PUT", { dealId }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Привязать КП к сделке")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Привязать" />}>
      <form id="crm-form" onSubmit={submit}>
        <p className="mb-3 text-sm text-ink-2">{t("КП этого клиента. Привязанное к другой сделке перейдёт в эту — в истории обеих сделок будет запись.")}</p>
        <fieldset>
          <legend className="sr-only">{t("КП клиента")}</legend>
          <ul className="divide-y divide-line rounded-xl border border-line">
            {candidates.map((q) => (
              <li key={q.id}>
                <label className="flex cursor-pointer items-start gap-3 px-3 py-2.5 hover:bg-muted">
                  <input type="radio" name="quote" value={q.id} checked={pick === q.id} onChange={() => setPick(q.id)} className="mt-1 size-4 accent-[var(--accent)]" />
                  <QuoteSummary q={q} note={q.deal ? t("сейчас в сделке «{d}»", { d: q.deal.name }) : null} />
                </label>
              </li>
            ))}
          </ul>
        </fieldset>
      </form>
    </Sheet>
  );
}

/**
 * «История по сделке» одной лентой: записи о контактах (их можно править) и события КП из журнала КП — создано, выставлено, принято, отказ,
 * возврат в черновик, отменено, исправлено, привязано и отвязано; новые — выше.
 */
export function DealHistory({ activities, events, onEdit }: { activities: ActivityRow[]; events: DealQuoteEvent[]; onEdit: (a: ActivityRow) => void }) {
  const items = dealTimeline(activities, events);
  if (items.length === 0) return <Empty text="Записей пока нет." />;
  return (
    <ul className="divide-y divide-line">
      {items.map((x) => (x.type === "activity" ? <ActivityItem key={x.key} a={x.activity} onEdit={onEdit} /> : <QuoteEventItem key={x.key} e={x.event} />))}
    </ul>
  );
}

function QuoteEventItem({ e }: { e: DealQuoteEvent }) {
  const t = useT();
  const title = eventTitle(e);
  const move = eventMove(e);
  const reason = move ? t("Перенесено из сделки «{a}» в сделку «{b}»", move) : eventReason(e);
  const tone = eventTone(e.kind);
  return (
    <li className="py-3">
      <div className="text-xs text-ink-3">
        <span className="font-medium text-ink-2">{t("КП")}</span> · {dateLabel(eventDay(e.at))} {eventTime(e.at)}
        {e.actor && <> · {e.actor.name}</>}
      </div>
      <p className={`mt-0.5 flex items-center gap-1.5 text-sm ${tone === "ok" ? "text-ok" : tone === "bad" ? "text-bad" : "text-ink"}`}>
        <FileText className="size-4 shrink-0 text-ink-3" aria-hidden />
        <Link href={`/crm/quotes/${e.quoteId}`} className="hover:underline">
          {t(title.key, title.params)}
        </Link>
      </p>
      {reason && <p className="mt-0.5 whitespace-pre-line pl-[22px] text-sm text-ink-2">{reason}</p>}
    </li>
  );
}

"use client";

import { useCallback, useEffect, useState } from "react";
import { Link2, Loader2, Unlink } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import {
  categoryLabel,
  day,
  money,
  obligationStatusLabel,
  obligationStatusTone,
  parseNumber,
  type CashFlowOptions,
  type MatchCandidate,
  type ObligationCard,
} from "@/lib/cash-flow";
import { cashFlowApi } from "@/lib/cash-flow-api";
import { Badge, EntitySelect, ErrorText, errorText, ItemSelect, Labeled } from "./parts";

/**
 * Обязательство (плановый платёж): сумма, сверено, остаток; юрлицо, статья и ИНН для сверки (меняет планирующий); связанные оплаты и
 * подходящие подтверждённые операции. Связь закрывает обязательство на сумму оплаты — в отчёте остаток уменьшается, факт не задваивается.
 */
export function ObligationSheet({ id, options, onClose, onChanged }: { id: string; options: CashFlowOptions; onClose: () => void; onChanged: () => void }) {
  const t = useT();
  const [card, setCard] = useState<ObligationCard | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    setError(null);
    try {
      setCard(await cashFlowApi.obligation(id));
    } catch (err) {
      setError(errorText(err));
    }
  }, [id]);

  useEffect(() => {
    setCard(null);
    void load();
  }, [load]);

  async function run(action: () => Promise<unknown>, confirmText?: string) {
    if (confirmText && !window.confirm(confirmText)) return;
    setBusy(true);
    setError(null);
    try {
      await action();
      await load();
      onChanged();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  const o = card?.obligation;
  return (
    <Sheet open onClose={onClose} size="xl" title={o ? `${o.flow === "in" ? "+" : "−"}${money(o.amount)} ${o.currency}` : t("Обязательство")}
      subtitle={o ? `${day(o.date)} · ${o.flow === "in" ? t("К получению") : t("К оплате")} · ${t(categoryLabel[o.category] ?? o.category)}` : undefined}>
      {!o || !card ? (
        <div className="grid place-items-center p-8">{error ? <ErrorText error={error} /> : <Loader2 className="size-5 animate-spin text-ink-3" />}</div>
      ) : (
        <div className="grid grid-cols-[minmax(0,1fr)] gap-5 pb-2">
          <div className="flex flex-wrap items-center gap-2">
            <Badge tone={obligationStatusTone[o.status]}>{t(obligationStatusLabel[o.status])}</Badge>
            {o.overdue && <Badge tone="bg-bad-soft text-bad">{t("Просрочено")}</Badge>}
            {o.fromPurchaseOrder && <Badge tone="bg-muted text-ink-2">{t("Из заказа поставщику")}</Badge>}
          </div>
          <ErrorText error={error} />
          <dl className="grid grid-cols-3 gap-3 text-sm">
            <div><dt className="text-xs text-ink-3">{t("Сумма")}</dt><dd className="tabular-nums">{money(o.amount)} {o.currency}</dd></div>
            <div><dt className="text-xs text-ink-3">{t("Сверено оплатами")}</dt><dd className="tabular-nums text-ok">{money(o.matchedAmount)} {o.currency}</dd></div>
            <div><dt className="text-xs text-ink-3">{t("Остаток")}</dt><dd className="font-semibold tabular-nums">{money(o.remaining)} {o.currency}</dd></div>
          </dl>
          <dl className="grid gap-x-6 gap-y-2 text-sm sm:grid-cols-2">
            <div className="min-w-0"><dt className="text-xs text-ink-3">{t("Контрагент")}</dt><dd className="break-words">{o.counterparty ?? "—"}</dd></div>
            <div className="min-w-0"><dt className="text-xs text-ink-3">{t("Номер документа")}</dt><dd>{o.documentNumber ?? "—"}</dd></div>
            {o.note && <div className="min-w-0 sm:col-span-2"><dt className="text-xs text-ink-3">{t("Комментарий")}</dt><dd className="break-words">{o.note}</dd></div>}
            {o.paidOn && <div><dt className="text-xs text-ink-3">{t("Оплачено")}</dt><dd>{day(o.paidOn)}</dd></div>}
          </dl>

          {options.canPlan ? <Details card={card} options={options} busy={busy} run={run} /> : (
            <dl className="grid gap-x-6 gap-y-2 text-sm sm:grid-cols-3">
              <div><dt className="text-xs text-ink-3">{t("Юрлицо")}</dt><dd>{o.legalEntityName ?? "—"}</dd></div>
              <div><dt className="text-xs text-ink-3">{t("Статья ДДС")}</dt><dd>{o.itemName ?? "—"}</dd></div>
              <div><dt className="text-xs text-ink-3">{t("ИНН контрагента")}</dt><dd>{o.counterpartyInn ?? "—"}</dd></div>
            </dl>
          )}

          <section className="grid gap-2">
            <h3 className="text-sm font-semibold">{t("Оплаты")}</h3>
            {card.matches.length === 0 ? (
              <p className="text-sm text-ink-3">{t("С оплатами ещё не связано.")}</p>
            ) : (
              <ul className="divide-y divide-line rounded-lg border border-line">
                {card.matches.map((m) => (
                  <li key={m.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 px-3 py-2 text-sm">
                    <div className="min-w-0 flex-1">
                      <div className="font-medium tabular-nums">{money(m.amount)} {m.currency}{m.currency !== m.operationCurrency && <span className="text-ink-3"> ({money(m.operationAmount)} {m.operationCurrency})</span>}</div>
                      <div className="truncate text-xs text-ink-3">{t("Оплата {date}", { date: day(m.operationDate) })}{m.counterparty ? ` · ${m.counterparty}` : ""}{m.purpose ? ` · ${m.purpose}` : ""} · {m.createdByName ?? "—"}</div>
                    </div>
                    {options.canApprove && (
                      <button type="button" className={button} disabled={busy} onClick={() => run(() => cashFlowApi.unmatch(m.id), t("Снять сверку? Обязательство снова станет открытым на эту сумму."))}>
                        <Unlink className="size-4" />{t("Снять")}
                      </button>
                    )}
                  </li>
                ))}
              </ul>
            )}
          </section>

          {o.remaining > 0 && !o.paidOn && (
            <section className="grid gap-2">
              <h3 className="text-sm font-semibold">{t("Подходящие оплаты")}</h3>
              {card.candidates.length === 0 ? (
                <p className="text-sm text-ink-3">{t("Подтверждённых несверенных оплат с близкой суммой и контрагентом не нашлось.")}</p>
              ) : (
                <ul className="divide-y divide-line rounded-lg border border-line">
                  {card.candidates.map((c) => (
                    <Candidate key={c.operationId} candidate={c} card={card} busy={busy} canMatch={options.canApprove} run={run} />
                  ))}
                </ul>
              )}
            </section>
          )}
        </div>
      )}
    </Sheet>
  );
}

/** Юрлицо, статья и ИНН обязательства — нужны для сверки и строки отчёта; меняет сотрудник с правом планирования. */
function Details({ card, options, busy, run }: { card: ObligationCard; options: CashFlowOptions; busy: boolean; run: (action: () => Promise<unknown>) => Promise<void> }) {
  const t = useT();
  const o = card.obligation;
  const [entity, setEntity] = useState(o.legalEntityId ?? "");
  const [item, setItem] = useState(o.itemId ?? "");
  const [inn, setInn] = useState(o.counterpartyInn ?? "");
  const changed = entity !== (o.legalEntityId ?? "") || item !== (o.itemId ?? "") || inn.trim() !== (o.counterpartyInn ?? "");
  return (
    <section className="grid gap-2 rounded-xl border border-line p-3 sm:grid-cols-[1fr_1fr_12rem_auto] sm:items-end">
      <Labeled label={t("Юрлицо")}>
        <EntitySelect options={options} value={entity} all={t("Не указано")} disabled={o.matches > 0} onChange={(v) => { setEntity(v); setItem(""); }} />
      </Labeled>
      <Labeled label={t("Статья ДДС")}>
        <ItemSelect items={options.items} legalEntityId={entity || null} direction={o.flow} value={item} onChange={setItem} empty={t("Без статьи")} />
      </Labeled>
      <Labeled label={t("ИНН контрагента")}>
        <input className={field} inputMode="numeric" value={inn} onChange={(e) => setInn(e.target.value)} maxLength={20} />
      </Labeled>
      <button type="button" className={button} disabled={busy || !changed}
        onClick={() => run(() => cashFlowApi.setObligationDetails(o.id, { legalEntityId: entity || null, itemId: item || null, counterpartyInn: inn.trim() || null }))}>
        {t("Сохранить")}
      </button>
    </section>
  );
}

function Candidate({ candidate, card, busy, canMatch, run }: { candidate: MatchCandidate; card: ObligationCard; busy: boolean; canMatch: boolean; run: (action: () => Promise<unknown>) => Promise<void> }) {
  const t = useT();
  const o = card.obligation;
  const same = candidate.currency === o.currency;
  const [amount, setAmount] = useState(String(same ? Math.min(o.remaining, candidate.unmatched) : o.remaining));
  const [opAmount, setOpAmount] = useState(same ? "" : String(candidate.unmatched));
  const [error, setError] = useState<string | null>(null);

  function link() {
    const value = parseNumber(amount);
    const opValue = same ? null : parseNumber(opAmount);
    if (value === null || value <= 0 || (!same && (opValue === null || opValue <= 0))) return setError(t("Укажите суммы больше нуля."));
    setError(null);
    void run(() => cashFlowApi.match({ plannedPaymentId: o.id, operationId: candidate.operationId, amount: value, operationAmount: opValue }));
  }

  return (
    <li className="grid gap-2 px-3 py-2 text-sm">
      <div className="flex flex-wrap items-baseline gap-x-3">
        <span className="tabular-nums">{day(candidate.date)}</span>
        <span className="font-medium tabular-nums">{money(candidate.amount)} {candidate.currency}</span>
        {candidate.unmatched < candidate.amount && <span className="text-xs text-ink-3">{t("не сверено {sum}", { sum: money(candidate.unmatched) })}</span>}
        <span className="min-w-0 flex-1 truncate text-ink-2">{[candidate.counterparty, candidate.documentNumber && `№${candidate.documentNumber}`, candidate.purpose].filter(Boolean).join(" · ") || "—"}</span>
        <span className="text-xs text-ink-3">{candidate.legalEntityName} · {t("совпадение {n}", { n: candidate.score })}</span>
      </div>
      {canMatch && (
        <div className="flex flex-wrap items-center gap-2">
          <div className="w-36"><input className={field} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} aria-label={t("Сумма в валюте обязательства")} /></div>
          <span className="text-xs text-ink-3">{o.currency}</span>
          {!same && (
            <>
              <span className="text-xs text-ink-3">=</span>
              <div className="w-36"><input className={field} inputMode="decimal" value={opAmount} onChange={(e) => setOpAmount(e.target.value)} aria-label={t("Сумма в валюте оплаты")} /></div>
              <span className="text-xs text-ink-3">{candidate.currency}</span>
            </>
          )}
          <button type="button" className={primary} disabled={busy} onClick={link}><Link2 className="size-4" />{t("Связать")}</button>
          <ErrorText error={error} />
        </div>
      )}
      {candidate.reason && <p className="text-xs text-ink-3">{t(candidate.reason)}</p>}
    </li>
  );
}

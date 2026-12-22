"use client";

import { useCallback, useEffect, useState } from "react";
import { Check, Link2, Loader2, Pencil, RotateCcw, Sparkles, Trash2, Unlink, X } from "lucide-react";
import { button, danger, field, primary } from "@/components/ai/form";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import { tashkentTime } from "@/lib/finance-agent";
import {
  can,
  changeActionLabel,
  changeFieldLabel,
  classifiedByLabel,
  day,
  money,
  parseNumber,
  rateSourceLabel,
  signed,
  sourceLabel,
  statusLabel,
  statusTone,
  type CashFlowOptions,
  type ObligationCandidate,
  type OperationCard,
} from "@/lib/cash-flow";
import { cashFlowApi } from "@/lib/cash-flow-api";
import { OperationForm } from "./OperationForm";
import { Badge, ErrorText, errorText, ItemSelect, ProjectSelect } from "./parts";

/**
 * Карточка операции: реквизиты, разнесение (предложение AI или правила принимает человек), подтверждение, сверка с обязательствами,
 * возможные дубли, история изменений. Права — как на сервере: вносить (ждущую подтверждения), подтверждать (статус, сверка, подтверждённая).
 */
export function OperationSheet({ id, options, onClose, onChanged, onOpen }: { id: string; options: CashFlowOptions; onClose: () => void; onChanged: () => void; onOpen: (id: string) => void }) {
  const t = useT();
  const [card, setCard] = useState<OperationCard | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [editing, setEditing] = useState(false);

  const load = useCallback(async () => {
    setError(null);
    try {
      setCard(await cashFlowApi.operation(id));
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
      await load();
    } finally {
      setBusy(false);
    }
  }

  const op = card?.operation;
  const approve = !!op && options.canApprove && can(options.legalEntities, op.legalEntityId, "approve");

  if (editing && op) {
    return <OperationForm options={options} operation={op} onClose={() => setEditing(false)} onSaved={() => { setEditing(false); void load(); onChanged(); }} />;
  }

  return (
    <Sheet open onClose={onClose} size="xl" title={op ? `${signed(op.amount, op.direction)} ${op.currency}` : t("Операция")}
      subtitle={op ? `${day(op.date)} · ${op.legalEntityName}${op.accountName ? ` · ${op.accountName}` : ""}` : undefined}>
      {!op ? (
        <div className="grid place-items-center p-8">{error ? <ErrorText error={error} /> : <Loader2 className="size-5 animate-spin text-ink-3" />}</div>
      ) : (
        <div className="grid grid-cols-[minmax(0,1fr)] gap-5 pb-2">
          <div className="flex flex-wrap items-center gap-2">
            <Badge tone={statusTone[op.status]}>{t(statusLabel[op.status])}</Badge>
            <Badge tone="bg-muted text-ink-2">{t(sourceLabel[op.source])}</Badge>
            {op.matchedAmount > 0 && <Badge tone="bg-ok-soft text-ok">{op.matchedAmount >= op.amount ? t("Сверена полностью") : t("Сверено {sum}", { sum: `${money(op.matchedAmount)} ${op.currency}` })}</Badge>}
            {op.amountUzs === null && <Badge tone="bg-bad-soft text-bad">{t("Нет суммы в сумах")}</Badge>}
            <div className="ml-auto flex flex-wrap gap-2">
              {op.canEdit && (
                <button type="button" className={button} onClick={() => setEditing(true)} disabled={busy}><Pencil className="size-4" />{t("Изменить")}</button>
              )}
              {approve && op.status === "pending" && (
                <button type="button" className={primary} disabled={busy}
                  onClick={() => run(() => cashFlowApi.setStatus(op.id, "confirmed", op.version))}>
                  <Check className="size-4" />{t("Подтвердить")}
                </button>
              )}
              {approve && op.status !== "rejected" && op.matchedAmount === 0 && (
                <button type="button" className={button} disabled={busy} onClick={() => run(() => cashFlowApi.setStatus(op.id, "rejected", op.version), t("Отклонить операцию? Она не войдёт в ДДС (останется в истории)."))}>
                  <X className="size-4" />{t("Отклонить")}
                </button>
              )}
              {approve && op.status !== "pending" && op.matchedAmount === 0 && (
                <button type="button" className={button} disabled={busy} onClick={() => run(() => cashFlowApi.setStatus(op.id, "pending", op.version))}>
                  <RotateCcw className="size-4" />{t("На проверку")}
                </button>
              )}
              {op.canEdit && op.matchedAmount === 0 && (
                <button type="button" className={danger} disabled={busy} onClick={() => run(async () => { await cashFlowApi.deleteOperation(op.id, op.version); onClose(); }, t("Удалить операцию? Она пропадёт из списков и ДДС; запись об удалении останется в истории."))}>
                  <Trash2 className="size-4" />{t("Удалить")}
                </button>
              )}
            </div>
          </div>
          <ErrorText error={error} />

          <dl className="grid gap-x-6 gap-y-2 text-sm sm:grid-cols-2">
            <Detail label={t("Контрагент")} value={op.counterparty ? `${op.counterparty}${op.counterpartyInn ? ` · ${t("ИНН")} ${op.counterpartyInn}` : ""}` : null} />
            <Detail label={t("Сумма в сумах")} value={op.amountUzs === null ? null : `${money(op.amountUzs)} ${t("сум")}${op.rateSource ? ` (${t(rateSourceLabel[op.rateSource] ?? op.rateSource)})` : ""}`} />
            <Detail label={t("Назначение")} value={op.purpose} wide />
            <Detail label={t("Номер документа")} value={op.documentNumber} />
            <Detail label={t("Номер в банке")} value={op.bankReference} />
            <Detail label={t("Проект")} value={op.projectName} />
            <Detail label={t("Внёс")} value={`${op.createdByName ?? "—"} · ${tashkentTime(op.createdAt)}`} />
            {op.confirmedAt && <Detail label={t("Подтвердил")} value={`${op.confirmedByName ?? "—"} · ${tashkentTime(op.confirmedAt)}`} />}
          </dl>

          <Classify card={card} options={options} busy={busy} run={run} />

          {(card.matches.length > 0 || card.obligations.length > 0) && (
            <section className="grid gap-2">
              <h3 className="text-sm font-semibold">{t("Сверка с обязательствами")}</h3>
              {card.matches.length > 0 && (
                <ul className="divide-y divide-line rounded-lg border border-line">
                  {card.matches.map((m) => (
                    <li key={m.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 px-3 py-2 text-sm">
                      <div className="min-w-0 flex-1">
                        <div className="font-medium">{money(m.amount)} {m.currency}{m.currency !== m.operationCurrency && <span className="text-ink-3"> ({money(m.operationAmount)} {m.operationCurrency})</span>}</div>
                        <div className="truncate text-xs text-ink-3">
                          {t("Обязательство на {date}", { date: day(m.obligationDate) })}{m.counterparty ? ` · ${m.counterparty}` : ""}{m.documentNumber ? ` · №${m.documentNumber}` : ""} · {m.createdByName ?? "—"}
                        </div>
                      </div>
                      {approve && (
                        <button type="button" className={button} disabled={busy} onClick={() => run(() => cashFlowApi.unmatch(m.id), t("Снять сверку? Обязательство снова станет открытым на эту сумму."))}>
                          <Unlink className="size-4" />{t("Снять")}
                        </button>
                      )}
                    </li>
                  ))}
                </ul>
              )}
              {card.obligations.length > 0 && (
                <>
                  <p className="text-xs text-ink-3">{t("Подходящие открытые обязательства — свяжите оплату, чтобы закрыть их и не учесть деньги дважды (факт и обязательство).")}</p>
                  <ul className="divide-y divide-line rounded-lg border border-line">
                    {card.obligations.map((o) => (
                      <Candidate key={o.plannedPaymentId} candidate={o} operation={card.operation} busy={busy} run={run} />
                    ))}
                  </ul>
                </>
              )}
            </section>
          )}

          {card.possibleDuplicates.length > 0 && (
            <section className="grid gap-2">
              <h3 className="text-sm font-semibold text-warn">{t("Возможные дубли")}</h3>
              <ul className="divide-y divide-line rounded-lg border border-warn/30">
                {card.possibleDuplicates.map((d) => (
                  <li key={d.id}>
                    <button type="button" onClick={() => onOpen(d.id)} className="flex w-full flex-wrap items-baseline gap-x-3 px-3 py-2 text-left text-sm hover:bg-muted">
                      <span className="tabular-nums">{day(d.date)}</span>
                      <span className="font-medium tabular-nums">{signed(d.amount, d.direction)} {d.currency}</span>
                      <span className="min-w-0 flex-1 truncate text-ink-2">{d.counterparty ?? d.purpose ?? "—"}</span>
                      <Badge tone={statusTone[d.status]}>{t(statusLabel[d.status])}</Badge>
                    </button>
                  </li>
                ))}
              </ul>
              <p className="text-xs text-ink-3">{t("Та же сумма, валюта и направление в пределах трёх дней. Если это повтор — отклоните лишнюю операцию.")}</p>
            </section>
          )}

          {card.history.length > 0 && (
            <section className="grid gap-2">
              <h3 className="text-sm font-semibold">{t("История")}</h3>
              <ol className="grid gap-1.5 text-sm">
                {card.history.map((h, i) => (
                  <li key={i} className="flex flex-wrap gap-x-2 text-ink-2">
                    <span className="whitespace-nowrap text-xs text-ink-3">{tashkentTime(h.at)}</span>
                    <span>{h.userName ?? "—"}:</span>
                    <span className="font-medium text-ink">{t(changeActionLabel[h.action] ?? h.action)}</span>
                    {h.field && (
                      <span className="min-w-0 break-words">
                        {t(changeFieldLabel[h.field] ?? h.field)}: {h.before ?? "—"} → {h.after ?? "—"}
                      </span>
                    )}
                  </li>
                ))}
              </ol>
            </section>
          )}
        </div>
      )}
    </Sheet>
  );
}

function Detail({ label, value, wide }: { label: string; value: string | null; wide?: boolean }) {
  return (
    <div className={`min-w-0 ${wide ? "sm:col-span-2" : ""}`}>
      <dt className="text-xs text-ink-3">{label}</dt>
      <dd className="break-words">{value ?? "—"}</dd>
    </div>
  );
}

/** Разнесение: текущая статья и кто её поставил; предложение (правило, история, AI) — принять одним нажатием; выбор вручную с «запомнить». */
function Classify({ card, options, busy, run }: { card: OperationCard; options: CashFlowOptions; busy: boolean; run: (action: () => Promise<unknown>) => Promise<void> }) {
  const t = useT();
  const op = card.operation;
  const [item, setItem] = useState(op.itemId ?? op.suggestedItemId ?? "");
  const [project, setProject] = useState(op.projectId ?? "");
  const [remember, setRemember] = useState(false);
  const [words, setWords] = useState("");

  useEffect(() => {
    setItem(op.itemId ?? op.suggestedItemId ?? "");
    setProject(op.projectId ?? "");
  }, [op.itemId, op.suggestedItemId, op.projectId]);

  const classify = (itemId: string) =>
    run(() => cashFlowApi.classify(op.id, { itemId, projectId: project || null, version: op.version, remember: remember && options.canPlan, rememberWords: remember && words.trim() ? words.trim() : null }));

  return (
    <section className="grid gap-2 rounded-xl border border-line p-3">
      <div className="flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <h3 className="text-sm font-semibold">{t("Статья ДДС")}</h3>
        {op.itemName ? (
          <span className="text-sm">{op.itemName}</span>
        ) : (
          <span className="text-sm text-bad">{t("Не разнесена — в отчёте в строке «Без статьи»")}</span>
        )}
        <span className="text-xs text-ink-3">{t(classifiedByLabel[op.classifiedBy])}{op.confidence !== null && op.itemId ? ` · ${op.confidence}%` : ""}</span>
      </div>
      {!op.itemId && op.suggestedItemId && (
        <div className="flex flex-wrap items-center gap-2 rounded-lg bg-accent/5 px-3 py-2 text-sm">
          <Sparkles className="size-4 text-accent" />
          <span className="min-w-0 flex-1">
            {t("Предложение: {item}", { item: op.suggestedItemName ?? "—" })}
            {op.confidence !== null && <span className="text-ink-3"> · {t("уверенность {n}%", { n: op.confidence })}</span>}
            {op.classificationNote && <span className="block text-xs text-ink-3">{t(op.classificationNote)}</span>}
          </span>
          {op.canEdit && (
            <button type="button" className={primary} disabled={busy} onClick={() => classify(op.suggestedItemId!)}>{t("Принять")}</button>
          )}
        </div>
      )}
      {op.itemId && op.classificationNote && <p className="text-xs text-ink-3">{t(op.classificationNote)}</p>}
      {op.canEdit && (
        <div className="grid gap-2 sm:grid-cols-[1fr_14rem_auto] sm:items-end">
          <ItemSelect items={options.items} legalEntityId={op.legalEntityId} direction={op.direction} value={item} onChange={setItem} empty={t("Выберите статью…")} />
          <ProjectSelect options={options} value={project} onChange={setProject} />
          <button type="button" className={button} disabled={busy || !item} onClick={() => classify(item)}>{t("Разнести")}</button>
          {options.canPlan && op.counterparty && (
            <div className="grid gap-2 sm:col-span-3">
              <label className="flex items-center gap-2 text-sm text-ink-2">
                <input type="checkbox" className="size-4" checked={remember} onChange={(e) => setRemember(e.target.checked)} />
                {t("Запомнить правило для «{name}»", { name: op.counterparty })}
              </label>
              {remember && (
                <input className={field} value={words} onChange={(e) => setWords(e.target.value)} placeholder={t("Слова назначения через запятую — необязательно (например: аренда, склад)")} />
              )}
            </div>
          )}
        </div>
      )}
    </section>
  );
}

/** Открытое обязательство, подходящее к оплате: сумма к закрытию (в разных валютах — и сумма в валюте оплаты), «Связать». */
function Candidate({ candidate, operation, busy, run }: { candidate: ObligationCandidate; operation: OperationCard["operation"]; busy: boolean; run: (action: () => Promise<unknown>, confirmText?: string) => Promise<void> }) {
  const t = useT();
  const unmatched = operation.amount - operation.matchedAmount;
  const same = candidate.currency === operation.currency;
  const [amount, setAmount] = useState(String(same ? Math.min(candidate.remaining, unmatched) : candidate.remaining));
  const [opAmount, setOpAmount] = useState(same ? "" : String(unmatched));
  const [error, setError] = useState<string | null>(null);

  function link() {
    const value = parseNumber(amount);
    const opValue = same ? null : parseNumber(opAmount);
    if (value === null || value <= 0 || (!same && (opValue === null || opValue <= 0))) return setError(t("Укажите суммы больше нуля."));
    setError(null);
    void run(() => cashFlowApi.match({ plannedPaymentId: candidate.plannedPaymentId, operationId: operation.id, amount: value, operationAmount: opValue }));
  }

  return (
    <li className="grid gap-2 px-3 py-2 text-sm">
      <div className="flex flex-wrap items-baseline gap-x-3">
        <span className="tabular-nums">{day(candidate.date)}</span>
        <span className="font-medium tabular-nums">{t("остаток {sum}", { sum: `${money(candidate.remaining)} ${candidate.currency}` })}</span>
        <span className="min-w-0 flex-1 truncate text-ink-2">{[candidate.counterparty, candidate.documentNumber && `№${candidate.documentNumber}`, candidate.note].filter(Boolean).join(" · ") || "—"}</span>
        <span className="text-xs text-ink-3" title={candidate.reason}>{t("совпадение {n}", { n: candidate.score })}</span>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <div className="w-36"><input className={field} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} aria-label={t("Сумма в валюте обязательства")} /></div>
        <span className="text-xs text-ink-3">{candidate.currency}</span>
        {!same && (
          <>
            <span className="text-xs text-ink-3">=</span>
            <div className="w-36"><input className={field} inputMode="decimal" value={opAmount} onChange={(e) => setOpAmount(e.target.value)} aria-label={t("Сумма в валюте оплаты")} /></div>
            <span className="text-xs text-ink-3">{operation.currency}</span>
          </>
        )}
        <button type="button" className={button} disabled={busy} onClick={link}><Link2 className="size-4" />{t("Связать")}</button>
        <ErrorText error={error} />
      </div>
      {candidate.reason && <p className="text-xs text-ink-3">{t(candidate.reason)}</p>}
    </li>
  );
}

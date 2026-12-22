"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { BadgeCheck, CalendarPlus, Pencil, Plus, Wallet, X } from "lucide-react";
import { Labeled, NumberInput, Pick, iconButton, input, small, useBusy } from "@/components/procurement-setup/kit";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateRu, money } from "@/lib/procurement";
import {
  basesFor,
  canUnmark,
  confirmationLabel,
  partText,
  partsPercent,
  partsProblem,
  partyRows,
  partyTotals,
  shownParties,
  statusLook,
  type PaymentParty,
  type PaymentRow,
  type PaymentTerms,
  type RequestPayments,
} from "@/lib/procurement-payments";
import type { TermsPart } from "@/lib/procurement-process";

const card = "rounded-2xl border border-line bg-surface p-4 sm:p-5";
const primary = "inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-3.5 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50";
const secondary = "inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3.5 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50";
const currencies = [
  { value: "UZS", title: "UZS" },
  { value: "USD", title: "USD" },
  { value: "EUR", title: "EUR" },
];

type Dialog = { kind: "sale" } | { kind: "terms"; party: PaymentParty } | { kind: "mark"; row: PaymentRow };

/**
 * «Платежи» заявки по типу: условия оплаты сторон (закреплены при отправке), продажа клиенту, строки графика клиента и поставщику со
 * статусом и тем, чем подтверждена оплата (выписка или отметка финансов — не статус заявки), итоги по валютам. Кнопки — только те, что
 * разрешил сервер: сумма продажи, части индивидуальных условий, «Создать график», отметка оплаты (только «Финансы: план»).
 */
export function PaymentsPanel({ requestId, data }: { requestId: string; data: RequestPayments }) {
  const t = useT();
  const router = useRouter();
  const { busy, error, run } = useBusy();
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const base = `procurement/process/requests/${requestId}`;

  const schedule = (party: PaymentParty) =>
    run(async () => {
      const result = await bff<{ text: string }>(`${base}/payments/schedule/${party}`, { method: "POST" });
      setNote(result.text);
      router.refresh();
    });

  return (
    <section className={card} aria-labelledby="rq-payments">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <h2 id="rq-payments" className="flex items-center gap-2 text-base font-semibold text-ink">
          <Wallet className="size-4 text-accent-strong" aria-hidden /> {t("Платежи")}
        </h2>
        {data.pending && <span className="rounded-full bg-warn-soft px-2.5 py-0.5 text-xs font-medium text-warn">{t("часть графика — когда наступят события")}</span>}
      </div>

      {data.serviceNote && <p className="mb-3 rounded-lg border border-line bg-muted px-3 py-2 text-sm text-ink-2">{t(data.serviceNote)}</p>}
      {note && <p className="mb-3 rounded-lg border border-accent/30 bg-accent-soft px-3 py-2 text-sm text-ink">{note}</p>}
      <ErrorNote text={dialog ? null : error} />

      <div className="grid gap-4 lg:grid-cols-2">
        {shownParties(data).map((party) => (
          <PartyBlock
            key={party}
            party={party}
            data={data}
            busy={busy}
            onSchedule={() => schedule(party)}
            onTerms={() => setDialog({ kind: "terms", party })}
            onSale={() => setDialog({ kind: "sale" })}
            onMark={(row) => setDialog({ kind: "mark", row })}
          />
        ))}
      </div>

      {dialog?.kind === "sale" && <SaleSheet base={base} data={data} onClose={() => setDialog(null)} />}
      {dialog?.kind === "terms" && (
        <TermsSheet base={base} party={dialog.party} terms={(dialog.party === "client" ? data.clientTerms : data.supplierTerms)!} version={data.version} onClose={() => setDialog(null)} />
      )}
      {dialog?.kind === "mark" && <MarkSheet base={base} row={dialog.row} onClose={() => setDialog(null)} />}
    </section>
  );
}

function PartyBlock({
  party,
  data,
  busy,
  onSchedule,
  onTerms,
  onSale,
  onMark,
}: {
  party: PaymentParty;
  data: RequestPayments;
  busy: boolean;
  onSchedule: () => void;
  onTerms: () => void;
  onSale: () => void;
  onMark: (row: PaymentRow) => void;
}) {
  const t = useT();
  const terms = party === "client" ? data.clientTerms : data.supplierTerms;
  const rows = partyRows(data, party);
  const totals = partyTotals(data, party);
  const editableTerms = data.canEditTerms && terms?.individual && !rows.some((r) => r.scheduled);
  return (
    <div className="min-w-0 rounded-xl border border-line p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-sm font-semibold text-ink">{t(party === "client" ? "Оплата клиента" : "Оплата поставщику")}</h3>
        <div className="flex flex-wrap gap-1.5">
          {editableTerms && (
            <button type="button" className={small} onClick={onTerms}>
              <Pencil className="size-3.5" /> {t("Части условий")}
            </button>
          )}
          {data.canSchedule && terms && !(party === "client" && data.serviceNote) && (
            <button type="button" className={small} onClick={onSchedule} disabled={busy}>
              <CalendarPlus className="size-3.5" /> {t(rows.some((r) => r.scheduled) ? "Досоздать график" : "Создать график")}
            </button>
          )}
        </div>
      </div>

      <TermsLine terms={terms} />
      {party === "client" && (
        <dl className="mt-2 grid grid-cols-2 gap-2 text-sm">
          <div>
            <dt className="text-xs text-ink-3">{t("Продажа клиенту")}</dt>
            <dd className="flex items-center gap-1.5 tabular-nums text-ink">
              {data.clientAmount !== null ? `${money(data.clientAmount)} ${data.clientCurrency ?? data.clientTerms?.currency ?? "UZS"}` : "—"}
              {data.canEditSale && (
                <button type="button" className={iconButton} onClick={onSale} aria-label={t("Сумма продажи клиенту")}>
                  <Pencil className="size-3.5" />
                </button>
              )}
            </dd>
          </div>
          <div>
            <dt className="text-xs text-ink-3">{t("Предоплата клиента")}</dt>
            <dd className="text-ink">{data.prepaymentRequired ? t("нужна: {n} %", { n: data.prepaymentPercent }) : t("не требуется")}</dd>
          </div>
        </dl>
      )}

      {rows.length === 0 ? (
        <p className="mt-3 text-sm text-ink-3">
          {t(data.parties.includes(party) ? "Строк графика пока нет: даты появятся, когда наступят события условий." : "Графика пока нет.")}
        </p>
      ) : (
        <ul className="mt-3 divide-y divide-line">
          {rows.map((row) => (
            <li key={row.id} className="flex flex-wrap items-start justify-between gap-2 py-2 text-sm">
              <div className="min-w-0">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="tabular-nums text-ink">{dateRu(row.date)}</span>
                  <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${statusLook[row.status].tone}`}>{t(statusLook[row.status].label)}</span>
                  {row.orderNumber && <span className="text-xs text-ink-3">{row.orderNumber}</span>}
                </div>
                {row.note && <p className="mt-0.5 truncate text-xs text-ink-3">{row.note}</p>}
                {(row.paidOn || row.confirmation) && (
                  <p className="mt-0.5 flex items-center gap-1 text-xs text-ok">
                    <BadgeCheck className="size-3.5" aria-hidden />
                    {row.paidOn ? t("оплачено {date}", { date: dateRu(row.paidOn) }) : t("сверено {sum}", { sum: money(row.matched) })}
                    {row.confirmation && ` · ${t(confirmationLabel(row.confirmation)!)}`}
                  </p>
                )}
              </div>
              <div className="flex items-center gap-1.5">
                <span className="whitespace-nowrap font-medium tabular-nums text-ink">
                  {money(row.amount)} {row.currency}
                </span>
                {data.canMarkPaid && (row.paidOn === null ? row.matched < row.amount : canUnmark(row)) && (
                  <button type="button" className={small} onClick={() => onMark(row)}>
                    {t(row.paidOn === null ? "Отметить оплату" : "Снять отметку")}
                  </button>
                )}
              </div>
            </li>
          ))}
        </ul>
      )}

      {totals.length > 0 && (
        <dl className="mt-2 space-y-1 border-t border-line pt-2 text-xs">
          {totals.map((x) => (
            <div key={x.currency} className="flex flex-wrap justify-between gap-x-3 tabular-nums text-ink-2">
              <span>
                {t("всего")} {money(x.planned)} {x.currency}
              </span>
              <span className="text-ok">
                {t("оплачено")} {money(x.paid)}
              </span>
              {x.overdue > 0 && (
                <span className="font-semibold text-bad">
                  {t("просрочено")} {money(x.overdue)}
                </span>
              )}
              <span>
                {t("ожидается")} {money(x.expected)}
              </span>
            </div>
          ))}
        </dl>
      )}
    </div>
  );
}

function TermsLine({ terms }: { terms: PaymentTerms | null }) {
  const t = useT();
  if (!terms) return <p className="mt-1 text-xs text-ink-3">{t("Условия оплаты не закреплены.")}</p>;
  return (
    <div className="mt-1 text-xs text-ink-2">
      <span className="font-medium text-ink">{terms.name}</span>
      {terms.individual && <span className="ml-1.5 rounded-full bg-muted px-1.5 py-0.5 text-ink-3">{t("индивидуальные")}</span>}
      {terms.parts.length > 0 ? (
        <ul className="mt-0.5 space-y-0.5 text-ink-3">
          {terms.parts.map((p, i) => (
            <li key={i}>{t("часть {n}", { n: i + 1 })}: {partText(p, money)}</li>
          ))}
        </ul>
      ) : (
        <p className="text-ink-3">{t("Части не заданы — задайте их в сделке.")}</p>
      )}
    </div>
  );
}

function SaleSheet({ base, data, onClose }: { base: string; data: RequestPayments; onClose: () => void }) {
  const t = useT();
  const router = useRouter();
  const { busy, error, run } = useBusy();
  const [amount, setAmount] = useState<number | null>(data.clientAmount);
  const [currency, setCurrency] = useState<string | null>(data.clientCurrency ?? data.clientTerms?.currency ?? "UZS");
  const save = (value: number | null) =>
    run(async () => {
      await bff(`${base}/sale`, { method: "PUT", body: JSON.stringify({ amount: value, currency: value === null ? null : currency, version: data.version }) });
      onClose();
      router.refresh();
    });
  return (
    <Sheet open onClose={onClose} title={t("Продажа клиенту")}>
      <form
        className="space-y-3 p-4"
        onSubmit={(e) => {
          e.preventDefault();
          void save(amount);
        }}
      >
        <p className="text-sm text-ink-2">{t("Сумма продажи — основа графика оплаты клиента (проценты условий считаются от неё).")}</p>
        <div className="grid grid-cols-[1fr_110px] gap-2">
          <Labeled label="Сумма">
            <NumberInput label="Сумма" value={amount} min={0} step="any" onChange={setAmount} />
          </Labeled>
          <Labeled label="Валюта">
            <Pick label="Валюта" value={currency} options={currencies} onChange={setCurrency} translate={false} />
          </Labeled>
        </div>
        <ErrorNote text={error} />
        <div className="flex flex-wrap justify-end gap-2">
          {data.clientAmount !== null && (
            <button type="button" className={secondary} disabled={busy} onClick={() => void save(null)}>
              {t("Снять сумму")}
            </button>
          )}
          <button type="submit" className={primary} disabled={busy || amount === null || amount <= 0}>
            {t("Сохранить")}
          </button>
        </div>
      </form>
    </Sheet>
  );
}

function TermsSheet({ base, party, terms, version, onClose }: { base: string; party: PaymentParty; terms: PaymentTerms; version: number; onClose: () => void }) {
  const t = useT();
  const router = useRouter();
  const { busy, error, setError, run } = useBusy();
  const bases = basesFor(party);
  const [parts, setParts] = useState<TermsPart[]>(() =>
    terms.parts.length > 0 ? terms.parts.map((p) => ({ ...p })) : [{ percent: 100, amount: null, base: bases[0].value, offsetDays: 0, note: null }],
  );
  const setPart = (i: number, patch: Partial<TermsPart>) => setParts((list) => list.map((p, j) => (j === i ? { ...p, ...patch } : p)));
  const total = partsPercent(parts);
  return (
    <Sheet open onClose={onClose} title={t(party === "client" ? "Условия сделки с клиентом" : "Условия сделки с поставщиком")} size="xl">
      <form
        className="space-y-3 p-4"
        onSubmit={(e) => {
          e.preventDefault();
          const problem = partsProblem(parts);
          if (problem) {
            setError(t(problem));
            return;
          }
          void run(async () => {
            await bff(`${base}/terms/${party}`, { method: "PUT", body: JSON.stringify({ parts: parts.map((p) => ({ ...p, note: p.note?.trim() || null })), version }) });
            onClose();
            router.refresh();
          });
        }}
      >
        <p className="text-sm text-ink-2">
          {t("«{name}» — индивидуальные условия: части задаются в этой заявке и действуют только для неё. Шаблон в настройках не меняется.", { name: terms.name })}
        </p>
        {parts.map((p, i) => (
          <div key={i} className="grid grid-cols-[110px_1fr_100px_auto] items-end gap-2 rounded-lg border border-line p-2 max-sm:grid-cols-2">
            <Labeled label={p.amount !== null ? "Сумма" : "Процент"}>
              {p.amount !== null ? (
                <NumberInput label="Сумма" value={p.amount} min={0} step="any" onChange={(v) => setPart(i, { amount: v })} className="h-9" />
              ) : (
                <NumberInput label="Процент" value={p.percent} min={0} max={100} step="any" onChange={(v) => setPart(i, { percent: v })} className="h-9" />
              )}
            </Labeled>
            <Labeled label="От события">
              <Pick label="От события" value={p.base} options={bases} onChange={(v) => setPart(i, { base: v ?? bases[0].value })} className="h-9" />
            </Labeled>
            <Labeled label="Через, дней">
              <NumberInput label="Через, дней" value={p.offsetDays} min={-365} max={365} step={1} onChange={(v) => setPart(i, { offsetDays: v ?? 0 })} className="h-9" />
            </Labeled>
            <div className="flex items-center gap-1 pb-0.5">
              <button
                type="button"
                className={small}
                onClick={() => setPart(i, p.amount !== null ? { amount: null, percent: 0 } : { percent: null, amount: 0 })}
                title={t("Процент или сумма")}
              >
                {p.amount !== null ? "%" : "∑"}
              </button>
              <button type="button" className={iconButton} onClick={() => setParts((list) => list.filter((_, j) => j !== i))} aria-label={t("Убрать часть")}>
                <X className="size-4" />
              </button>
            </div>
            <input
              className={`${input} col-span-full h-9`}
              value={p.note ?? ""}
              maxLength={500}
              placeholder={t("Примечание к части")}
              onChange={(e) => setPart(i, { note: e.target.value })}
            />
          </div>
        ))}
        <div className="flex flex-wrap items-center justify-between gap-2">
          {parts.length < 12 && (
            <button
              type="button"
              className={small}
              onClick={() => setParts((list) => [...list, { percent: Math.max(0, 100 - total), amount: null, base: bases[0].value, offsetDays: 0, note: null }])}
            >
              <Plus className="size-3.5" /> {t("Добавить часть")}
            </button>
          )}
          {parts.every((p) => p.percent !== null) && (
            <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${total === 100 ? "bg-ok-soft text-ok" : "bg-warn-soft text-warn"}`}>
              {t("всего {n} %", { n: total })}
            </span>
          )}
        </div>
        <ErrorNote text={error} />
        <div className="flex justify-end">
          <button type="submit" className={primary} disabled={busy}>
            {t("Сохранить условия")}
          </button>
        </div>
      </form>
    </Sheet>
  );
}

function MarkSheet({ base, row, onClose }: { base: string; row: PaymentRow; onClose: () => void }) {
  const t = useT();
  const router = useRouter();
  const { busy, error, run } = useBusy();
  const today = new Date(Date.now() + 5 * 3600_000).toISOString().slice(0, 10);
  const [date, setDate] = useState(today);
  const paid = row.paidOn === null;
  return (
    <Sheet open onClose={onClose} title={t(paid ? "Отметить оплату" : "Снять отметку об оплате")}>
      <form
        className="space-y-3 p-4"
        onSubmit={(e) => {
          e.preventDefault();
          void run(async () => {
            await bff(`${base}/payments/${row.id}/mark`, { method: "POST", body: JSON.stringify({ paid, paidOn: paid ? date : null }) });
            onClose();
            router.refresh();
          });
        }}
      >
        <p className="text-sm text-ink">
          {t(row.party === "client" ? "Оплата клиента" : "Оплата поставщику")}: <span className="font-semibold tabular-nums">{money(row.amount)} {row.currency}</span>{" "}
          {t("от {date}", { date: dateRu(row.date) })}
        </p>
        {paid ? (
          <>
            <Labeled label="Дата оплаты" hint="Не в будущем. Отметка финансов; сверка с выпиской — в «AI-финансисте».">
              <input type="date" className={input} value={date} max={today} onChange={(e) => setDate(e.target.value)} required />
            </Labeled>
          </>
        ) : (
          <p className="text-sm text-ink-2">{t("Платёж снова станет «к оплате» (или просроченным), этапы оплаты в процессе будут ждать.")}</p>
        )}
        <ErrorNote text={error} />
        <div className="flex justify-end">
          <button type="submit" className={primary} disabled={busy || (paid && !date)}>
            {t(paid ? "Отметить оплату" : "Снять отметку")}
          </button>
        </div>
      </form>
    </Sheet>
  );
}

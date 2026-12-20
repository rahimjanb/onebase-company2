"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { Banknote, Landmark, Undo2, Wallet } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { Kpi } from "@/components/crm/CrmDashboard";
import { Empty, Field, FormFooter, input, json, notNumber, numOrNull, orNull, Panel, primary, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { dateLabel, momentLabel, sum, todayIso } from "@/lib/crm";
import { plural } from "@/lib/format";
import {
  clientToPay,
  isClosed,
  newKey,
  paymentMethodLabels,
  paymentStatusTone,
  saleKindLabels,
  serviceTicketHref,
  ticketNumber,
  type ServiceCard,
  type ServiceCashDesk,
  type ServiceMoneyInfo,
  type ServicePaymentMethod,
  type ServicePaymentRow,
} from "@/lib/service";
import { ReasonSheet } from "./ServiceQuote";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

/**
 * Блок «Оплаты»: КП и нужная до выдачи оплата, оплачено (наличные у инженера, проведено, возвращено), продано по заявке, остаток или
 * переплата; оплаты и возвраты — наличные и по счёту, частичные; продажи по заявке (запчасти — при выдаче, услуги — при выполнении).
 */
export function PaymentsPanel({ data, cash }: { data: ServiceCard; cash: boolean }) {
  const t = useT();
  const m = data.money;
  const [recording, setRecording] = useState<ServicePaymentMethod | null>(null);
  const [posting, setPosting] = useState<ServicePaymentRow | null>(null);
  const [refunding, setRefunding] = useState<ServicePaymentRow | null>(null);
  const [cancelling, setCancelling] = useState<ServicePaymentRow | null>(null);
  const [run, busy, error] = useCrmAction();
  if (!m) {
    return (
      <Panel title="Оплаты">
        <Empty text={data.details?.warranty ? "Гарантийный случай — бесплатно для клиента, оплат нет." : "Оплат и продаж по заявке нет."} />
      </Panel>
    );
  }
  const actions = (
    <div className="flex flex-wrap justify-end gap-2">
      {m.canRecordCash && (
        <button type="button" onClick={() => setRecording("Cash")} className={secondary}>
          <Banknote className="size-4" aria-hidden /> {t(cash ? "Наличные в кассу" : "Получил наличные")}
        </button>
      )}
      {m.canRecordBank && (
        <button type="button" onClick={() => setRecording("Bank")} className={secondary}>
          <Landmark className="size-4" aria-hidden /> {t("Поступление по счёту")}
        </button>
      )}
    </div>
  );
  const toPay = clientToPay(m, data.ticket.status === "Cancelled");
  const advance = Math.max(0, m.paid - m.sold);
  return (
    <Panel title="Оплаты" action={actions}>
      <div className="space-y-4">
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
          <Kpi label="КП с НДС, сум" value={m.quoteTotal !== null ? sum(m.quoteTotal) : "—"} note={m.required > 0 ? t("до выдачи {s}", { s: sum(m.required) }) : undefined} />
          <Kpi label="Оплачено, сум" value={sum(m.paid)} note={m.atEngineer > 0 ? t("у инженера {s}", { s: sum(m.atEngineer) }) : m.refunded > 0 ? t("возвращено {s}", { s: sum(m.refunded) }) : undefined} />
          <Kpi label="Продано, сум" value={sum(m.sold)} note={t("запчасти и услуги с НДС")} />
          {toPay < 0 ? (
            <Kpi label="Переплата, сум" value={sum(-toPay)} note={t("сверх КП и продаж")} />
          ) : (
            <Kpi label="Осталось оплатить, сум" value={sum(toPay)} tone={m.balance > 0 ? "bad" : undefined}
              note={m.balance > 0 ? t("долг в дебиторке {s}", { s: sum(m.balance) }) : advance > 0 ? t("аванс {s} — ещё не продано", { s: sum(advance) }) : undefined} />
          )}
          <Kpi label="Услуги при выполнении, сум" value={m.chargesTotal ? sum(m.chargesTotal) : "—"} note={m.charges.length ? t("{n} поз.", { n: m.charges.length }) : undefined} />
        </div>
        <ErrorNote text={error} />
        {m.cancelMoney === "Refund" && (
          <p className="rounded-lg bg-warn-soft px-3 py-2 text-sm text-warn">
            {m.toRefund > 0
              ? t("Заявка отменена, деньги решили вернуть: к возврату {s} сум — оформляет касса (кнопка «Вернуть» у оплаты).", { s: sum(m.toRefund) })
              : t("Заявка отменена, деньги клиенту возвращены.")}
          </p>
        )}
        {m.cancelMoney === "Advance" && <p className="rounded-lg bg-muted px-3 py-2 text-sm text-ink-2">{t("Заявка отменена, деньги клиента оставлены авансом.")}</p>}
        {m.charges.length > 0 && !isClosed(data.ticket.status) && (
          <div className="text-sm">
            <div className="mb-1 text-xs font-medium text-ink-3">{t("При выполнении будут проданы услуги (с НДС)")}</div>
            <ul className="space-y-0.5 text-ink-2">
              {m.charges.map((c, i) => (
                <li key={i} className="flex justify-between gap-3">
                  <span>{c.name}</span>
                  <span className="tabular-nums">{sum(c.amount)}</span>
                </li>
              ))}
            </ul>
          </div>
        )}
        <div>
          <h3 className="mb-1 text-xs font-medium text-ink-3">{t("Поступления и возвраты")}</h3>
          {m.payments.length === 0 ? (
            <Empty text="Оплат ещё не было." />
          ) : (
            <div className="-mx-4 overflow-x-auto">
              <table className="w-full min-w-[900px] border-collapse">
                <thead>
                  <tr>
                    <th className={th}>{t("Дата")}</th>
                    <th className={th}>{t("Способ")}</th>
                    <th className={numTh}>{t("Сумма, сум")}</th>
                    <th className={th}>{t("Статус")}</th>
                    <th className={th}>{t("Документ")}</th>
                    <th className={th}>{t("Принял · провёл")}</th>
                    <th className={th} />
                  </tr>
                </thead>
                <tbody>
                  {m.payments.map((p) => (
                    <tr key={p.id} className={p.status === "Cancelled" ? "text-ink-3" : undefined}>
                      <td className={`${td} whitespace-nowrap`}>{dateLabel(p.date)}</td>
                      <td className={td}>{p.amount < 0 ? t("Возврат") : t(paymentMethodLabels[p.method])}</td>
                      <td className={`${num} ${p.amount < 0 ? "text-bad" : ""}`}>
                        {sum(p.amount)}
                        {p.refunded > 0 && <div className="text-xs text-ink-3">{t("возвращено {s}", { s: sum(p.refunded) })}</div>}
                      </td>
                      <td className={td}>
                        <span className={`inline-flex whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${paymentStatusTone[p.status]}`}>{t(p.statusLabel)}</span>
                        {p.cancelReason && <div className="text-xs text-ink-3">{p.cancelReason}</div>}
                      </td>
                      <td className={`${td} text-ink-2`}>
                        {[p.documentNumber && `№ ${p.documentNumber}`, p.invoiceNumber && t("счёт № {n}", { n: p.invoiceNumber })].filter(Boolean).join(" · ") || "—"}
                        {p.note && <div className="text-xs text-ink-3">{p.note}</div>}
                      </td>
                      <td className={`${td} text-ink-2`}>
                        {p.receivedBy ?? "—"}
                        {p.postedBy && (
                          <div className="text-xs text-ink-3">
                            {p.postedBy}
                            {p.postedAt ? `, ${momentLabel(p.postedAt)}` : ""}
                          </div>
                        )}
                      </td>
                      <td className={`${td} whitespace-nowrap text-right`}>
                        <div className="flex justify-end gap-1.5">
                          {p.canPost && (
                            <button type="button" onClick={() => setPosting(p)} className={primary}>
                              {t("Принять в кассу")}
                            </button>
                          )}
                          {p.canRefund && (
                            <button type="button" onClick={() => setRefunding(p)} className={secondary}>
                              <Undo2 className="size-4" aria-hidden /> {t("Вернуть")}
                            </button>
                          )}
                          {p.canCancel && (
                            <button type="button" onClick={() => setCancelling(p)} className={secondary}>
                              {t("Отменить")}
                            </button>
                          )}
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
        {m.sales.length > 0 && (
          <div>
            <h3 className="mb-1 text-xs font-medium text-ink-3">{t("Продажи по заявке")}</h3>
            <div className="-mx-4 overflow-x-auto">
              <table className="w-full min-w-[760px] border-collapse">
                <thead>
                  <tr>
                    <th className={th}>{t("Продажа")}</th>
                    <th className={th}>{t("Дата")}</th>
                    <th className={th}>{t("Что продано")}</th>
                    <th className={th}>{t("Склад")}</th>
                    <th className={numTh}>{t("Сумма, сум")}</th>
                  </tr>
                </thead>
                <tbody>
                  {m.sales.map((s) => (
                    <tr key={s.id} className={s.status === "Cancelled" ? "text-ink-3 line-through decoration-ink-3/50" : undefined}>
                      <td className={`${td} whitespace-nowrap`}>
                        <span className="font-medium">{s.number}</span>
                        <div className="text-xs text-ink-3 no-underline">{t(saleKindLabels[s.kind])}</div>
                      </td>
                      <td className={`${td} whitespace-nowrap`}>{dateLabel(s.date)}</td>
                      <td className={`${td} text-ink-2`}>
                        {s.lines}
                        {s.cancelReason && <div className="text-xs text-ink-3">{t("отменена")}: {s.cancelReason}</div>}
                      </td>
                      <td className={`${td} whitespace-nowrap text-ink-2`}>{s.stockDocument ?? "—"}</td>
                      <td className={num}>{sum(s.amount)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        )}
      </div>
      <PaymentSheet ticketId={data.ticket.id} method={recording} money={m} cash={cash} onClose={() => setRecording(null)} />
      <PostSheet payment={posting} onClose={() => setPosting(null)} />
      <RefundSheet payment={refunding} money={m} onClose={() => setRefunding(null)} />
      <ReasonSheet open={cancelling !== null} title={cancelling && cancelling.amount < 0 ? "Отменить возврат" : "Отменить оплату"} label="Причина" busy={busy} error={error}
        submitLabel="Отменить запись" onClose={() => setCancelling(null)}
        onSubmit={(reason) => cancelling && void run(`service/payments/${cancelling.id}/cancel`, json("POST", { reason }), () => setCancelling(null))} />
    </Panel>
  );
}

/**
 * Записать оплату. Наличные: инженер — «получил» (у инженера, касса примет с ПКО), касса — сразу в кассу с номером ПКО или чека. По счёту —
 * касса по выписке, с номером платёжного поручения (счёт — по КП). Сумма по умолчанию — сколько не хватает до нужной до выдачи (или долг).
 */
function PaymentSheet({ ticketId, method, money, cash, onClose }: { ticketId: string; method: ServicePaymentMethod | null; money: ServiceMoneyInfo; cash: boolean; onClose: () => void }) {
  const t = useT();
  const [state, setState] = useState({ amount: "", date: todayIso(), document: "", invoice: "", note: "", posted: true, key: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (!method) return;
    const suggested = Math.max(0, money.required - money.paid) || Math.max(0, money.balance);
    setState({ amount: suggested > 0 ? String(suggested) : "", date: todayIso(), document: "", invoice: money.invoiceNumber ?? "", note: "", posted: cash, key: newKey() });
    // Только при открытии.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [method]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const bank = method === "Bank";
  const posted = bank || (cash && state.posted);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (notNumber([[t("Сумма, сум"), state.amount]])) {
      setError(t("{field} — не число.", { field: t("Сумма, сум") }));
      return;
    }
    await run(`service/tickets/${ticketId}/payments`, json("POST", {
      method,
      amount: numOrNull(state.amount),
      date: state.date || null,
      documentNumber: posted ? orNull(state.document) : null,
      invoiceNumber: bank ? orNull(state.invoice) : null,
      note: orNull(state.note),
      posted: bank ? true : cash ? state.posted : false,
      clientKey: state.key,
    }), onClose);
  };
  return (
    <Sheet open={method !== null} onClose={onClose} title={t(bank ? "Поступление по счёту" : cash ? "Наличные в кассу" : "Получил наличные от клиента")}
      subtitle={bank ? t("По выписке банка") : !cash ? t("Деньги у вас — сдайте их в кассу, бухгалтер проведёт с номером ПКО") : undefined}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Записать" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Сумма, сум">
          <input inputMode="decimal" className={input} value={state.amount} onChange={(e) => set({ amount: e.target.value })} required />
        </Field>
        <Field label={bank ? "Дата поступления" : "Дата получения"}>
          <input type="date" className={input} value={state.date} max={todayIso()} onChange={(e) => set({ date: e.target.value })} required />
        </Field>
        {!bank && cash && (
          <label className="flex items-center gap-2 text-sm text-ink-2 sm:col-span-2">
            <input type="checkbox" checked={state.posted} onChange={(e) => set({ posted: e.target.checked })} />
            {t("Принято в кассу сразу (иначе — деньги у инженера)")}
          </label>
        )}
        {posted && (
          <Field label={bank ? "Платёжное поручение №" : "ПКО или чек №"}>
            <input className={input} value={state.document} onChange={(e) => set({ document: e.target.value })} required maxLength={100} />
          </Field>
        )}
        {bank && (
          <Field label="Счёт на оплату №" hint="по умолчанию — счёт по КП">
            <input className={input} value={state.invoice} onChange={(e) => set({ invoice: e.target.value })} maxLength={100} />
          </Field>
        )}
        <Field label="Примечание" wide>
          <input className={input} value={state.note} onChange={(e) => set({ note: e.target.value })} maxLength={1000} />
        </Field>
      </form>
    </Sheet>
  );
}

/** Касса принимает наличные инженера: номер ПКО или чека — оплата проведена, в журнале оплат клиента появляется поступление. */
function PostSheet({ payment, onClose, subtitle }: { payment: { id: string; amount: number } | null; onClose: () => void; subtitle?: string }) {
  const t = useT();
  const [document, setDocument] = useState("");
  const [run, busy, error] = useCrmAction();
  useEffect(() => setDocument(""), [payment]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (payment) await run(`service/payments/${payment.id}/post`, json("POST", { documentNumber: orNull(document) }), onClose);
  };
  return (
    <Sheet open={payment !== null} onClose={onClose} title={t("Принять наличные в кассу: {s} сум", { s: sum(payment?.amount ?? 0) })} subtitle={subtitle}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Провести" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3">
        <Field label="ПКО или чек №">
          <input className={input} value={document} onChange={(e) => setDocument(e.target.value)} required maxLength={100} autoFocus />
        </Field>
      </form>
    </Sheet>
  );
}

/** Вернуть деньги по проведённой оплате: сумма (не больше свободных денег заявки), способ, дата, РКО или п/п, причина. */
function RefundSheet({ payment, money, onClose }: { payment: ServicePaymentRow | null; money: ServiceMoneyInfo; onClose: () => void }) {
  const t = useT();
  const [state, setState] = useState({ amount: "", method: "Cash" as ServicePaymentMethod, date: todayIso(), document: "", reason: "", key: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (!payment) return;
    const left = Math.min(payment.amount - payment.refunded, Math.max(0, money.posted - money.refunded - money.sold));
    setState({ amount: left > 0 ? String(left) : "", method: payment.method, date: todayIso(), document: "", reason: "", key: newKey() });
    // Только при открытии.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [payment]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!payment) return;
    if (notNumber([[t("Сумма, сум"), state.amount]])) {
      setError(t("{field} — не число.", { field: t("Сумма, сум") }));
      return;
    }
    await run(`service/payments/${payment.id}/refund`, json("POST", {
      amount: numOrNull(state.amount), method: state.method, date: state.date || null, documentNumber: orNull(state.document), reason: orNull(state.reason), clientKey: state.key,
    }), onClose);
  };
  return (
    <Sheet open={payment !== null} onClose={onClose} title={t("Вернуть деньги клиенту")}
      subtitle={payment ? t("По оплате {s} сум от {d}", { s: sum(payment.amount), d: dateLabel(payment.date) }) : undefined}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Вернуть" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Сумма, сум" hint="не больше свободных денег заявки: оплачено минус продано">
          <input inputMode="decimal" className={input} value={state.amount} onChange={(e) => set({ amount: e.target.value })} required />
        </Field>
        <Field label="Способ">
          <select className={input} value={state.method} onChange={(e) => set({ method: e.target.value as ServicePaymentMethod })}>
            <option value="Cash">{t("Наличными")}</option>
            <option value="Bank">{t("Перечислением")}</option>
          </select>
        </Field>
        <Field label="Дата">
          <input type="date" className={input} value={state.date} min={payment?.date} max={todayIso()} onChange={(e) => set({ date: e.target.value })} required />
        </Field>
        <Field label={state.method === "Cash" ? "РКО №" : "Платёжное поручение №"}>
          <input className={input} value={state.document} onChange={(e) => set({ document: e.target.value })} required maxLength={100} />
        </Field>
        <Field label="Причина" wide>
          <input className={input} value={state.reason} onChange={(e) => set({ reason: e.target.value })} required maxLength={1000} />
        </Field>
      </form>
    </Sheet>
  );
}

/** «Сервис → Касса»: наличные у инженеров (принять с ПКО) и деньги к возврату по отменённым заявкам (вернуть — в карточке заявки). */
export function CashDeskView({ data }: { data: ServiceCashDesk }) {
  const t = useT();
  const [posting, setPosting] = useState<{ id: string; amount: number; subtitle: string } | null>(null);
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2">
        <Kpi label="Наличные у инженеров, сум" value={sum(data.atEngineersTotal)} note={`${data.atEngineers.length} ${t(plural(data.atEngineers.length, ["оплата", "оплаты", "оплат"]))}`} />
        <Kpi label="К возврату клиентам, сум" value={sum(data.refundsTotal)} note={`${data.refunds.length} ${t(plural(data.refunds.length, ["заявка", "заявки", "заявок"]))}`} tone={data.refundsTotal > 0 ? "bad" : undefined} />
      </div>
      <Panel title="Наличные у инженеров">
        {data.atEngineers.length === 0 ? (
          <Empty text="Все наличные сданы в кассу." />
        ) : (
          <div className="-mx-4 overflow-x-auto">
            <table className="w-full min-w-[760px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Заявка")}</th>
                  <th className={th}>{t("Клиент")}</th>
                  <th className={th}>{t("Инженер")}</th>
                  <th className={th}>{t("Получено")}</th>
                  <th className={numTh}>{t("Сумма, сум")}</th>
                  <th className={th} />
                </tr>
              </thead>
              <tbody>
                {data.atEngineers.map((r) => (
                  <tr key={r.paymentId}>
                    <td className={`${td} whitespace-nowrap`}>
                      <Link href={serviceTicketHref(r.ticketId)} className="text-accent hover:underline">
                        {ticketNumber(r.ticketNumber)}
                      </Link>
                    </td>
                    <td className={td}>
                      {r.client}
                      {r.note && <div className="text-xs text-ink-3">{r.note}</div>}
                    </td>
                    <td className={`${td} text-ink-2`}>{r.receivedBy ?? "—"}</td>
                    <td className={`${td} whitespace-nowrap`}>
                      {dateLabel(r.date)}
                      {r.days > 0 && <div className={`text-xs ${r.days > 3 ? "text-bad" : "text-ink-3"}`}>{t("не сдано {n} дн.", { n: r.days })}</div>}
                    </td>
                    <td className={num}>{sum(r.amount)}</td>
                    <td className={`${td} text-right`}>
                      <button type="button" onClick={() => setPosting({ id: r.paymentId, amount: r.amount, subtitle: [ticketNumber(r.ticketNumber), r.client, r.receivedBy].filter(Boolean).join(" · ") })} className={primary}>
                        <Wallet className="size-4" aria-hidden /> {t("Принять в кассу")}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Panel>
      <Panel title="К возврату клиентам">
        {data.refunds.length === 0 ? (
          <Empty text="Возвращать некому." />
        ) : (
          <div className="-mx-4 overflow-x-auto">
            <table className="w-full min-w-[640px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Заявка")}</th>
                  <th className={th}>{t("Клиент")}</th>
                  <th className={th}>{t("Отменена")}</th>
                  <th className={numTh}>{t("Вернуть, сум")}</th>
                </tr>
              </thead>
              <tbody>
                {data.refunds.map((r) => (
                  <tr key={r.ticketId}>
                    <td className={`${td} whitespace-nowrap`}>
                      <Link href={serviceTicketHref(r.ticketId)} className="text-accent hover:underline">
                        {ticketNumber(r.ticketNumber)}
                      </Link>
                    </td>
                    <td className={td}>{r.client}</td>
                    <td className={`${td} whitespace-nowrap`}>{r.cancelledOn ? dateLabel(r.cancelledOn) : "—"}</td>
                    <td className={num}>{sum(r.amount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {data.refunds.length > 0 && <p className="mt-3 text-xs text-ink-3">{t("Вернуть — в карточке заявки, кнопкой «Вернуть» у проведённой оплаты.")}</p>}
      </Panel>
      <PostSheet payment={posting} subtitle={posting?.subtitle} onClose={() => setPosting(null)} />
    </div>
  );
}

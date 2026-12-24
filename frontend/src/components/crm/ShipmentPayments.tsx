"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { CalendarClock, Link2, Loader2, Plus, Search, Unlink } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, money, todayIso } from "@/lib/crm";
import {
  parseAmount,
  payProblem,
  remainderAfter,
  shipmentPaymentPath,
  shipmentPaymentsPath,
  supplierPaymentStatus,
  supplierStatusLabels,
  type LinkablePaymentRow,
  type ShipmentPaymentRow,
  type ShipmentPayments,
  type SupplierMoneyLine,
} from "@/lib/supplier-payments";
import { Field, FormFooter, input, json, Panel, secondary, td, th, useCrmAction } from "./CrmKit";

const small = "inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-accent hover:bg-accent-soft disabled:opacity-50";
const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;
const statusTone = { paid: "text-ok", overdue: "text-bad", partly: "text-warn", open: "text-ink-2" } as const;

/**
 * «Оплаты поставщику» в карточке поставки: график оплат заводу — срок, сумма, отметка об оплате; итоги (оплачено, осталось, просрочено) и
 * ближайший платёж. Каждая строка — строка «Финансы → Плановые платежи»: она же в платёжном календаре, и отметка об оплате одна на оба места.
 * Без права на суммы поставщика сервер отвечает 204 — панели нет. Вносить график — canPlan, отмечать оплату — canPay, привязывать уже
 * заведённые в календаре платежи — canLink.
 */
export function ShipmentPaymentsPanel({ shipmentId }: { shipmentId: string }) {
  const t = useT();
  const [data, setData] = useState<ShipmentPayments | null | undefined>(null);
  const [error, setError] = useState<string | null>(null);
  const [edit, setEdit] = useState<ShipmentPaymentRow | "new" | null>(null);
  const [pay, setPay] = useState<ShipmentPaymentRow | null>(null);
  const [linking, setLinking] = useState(false);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    try {
      setData(await bff<ShipmentPayments | undefined>(shipmentPaymentsPath(shipmentId)));
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  }, [shipmentId]);

  useEffect(() => {
    void load();
  }, [load]);

  if (data === undefined) return null;

  const act = async (path: string, init: RequestInit, confirm?: string) => {
    if (confirm && !window.confirm(confirm)) return;
    setBusy(true);
    setError(null);
    try {
      await bff<void>(path, init);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      await load();
      setBusy(false);
    }
  };

  const done = () => {
    setEdit(null);
    setPay(null);
    setLinking(false);
    void load();
  };

  return (
    <Panel title="Оплаты поставщику"
      action={data && (data.canPlan || data.canLink) ? (
        <div className="flex gap-1">
          {data.canLink && (
            <button type="button" className={small} onClick={() => setLinking(true)} disabled={busy}>
              <Link2 className="size-3.5" aria-hidden /> {t("Из календаря")}
            </button>
          )}
          {data.canPlan && (
            <button type="button" className={small} onClick={() => setEdit("new")} disabled={busy}>
              <Plus className="size-3.5" aria-hidden /> {t("Платёж")}
            </button>
          )}
        </div>
      ) : undefined}>
      {error && <p role="alert" className="mb-2 rounded-lg bg-bad-soft px-3 py-2 text-sm text-bad">{error}</p>}
      {data === null ? (
        <p className="py-6 text-center text-sm text-ink-3">{t("Загрузка…")}</p>
      ) : (
        <>
          {data.totals.length > 0 && <SupplierTotals lines={data.totals} />}
          {data.next && (
            <p className="mt-2 flex items-center gap-1.5 text-sm text-ink-2">
              <CalendarClock className="size-4 text-ink-3" aria-hidden />
              {t("Следующий платёж {date} — {amount}", { date: dateLabel(data.next.date), amount: money(data.next.amount, data.next.currency) })}
            </p>
          )}
          {data.items.length === 0 ? (
            <p className="py-6 text-center text-sm text-ink-3">
              {t(data.canPlan
                ? "График оплат поставщику не заведён. «Платёж» — срок и сумма по инвойсу; строки сразу попадают в «Финансы → Плановые платежи» и платёжный календарь."
                : "График оплат поставщику не заведён.")}
            </p>
          ) : (
            <div className="mt-3 overflow-x-auto">
              <table className="w-full min-w-[720px] border-collapse">
                <thead>
                  <tr>
                    <th className={th}>{t("Срок")}</th>
                    <th className={numTh}>{t("Сумма")}</th>
                    <th className={th}>{t("Статус")}</th>
                    <th className={th}>{t("Кому и документ")}</th>
                    <th className={th}><span className="sr-only">{t("Действия")}</span></th>
                  </tr>
                </thead>
                <tbody>
                  {data.items.map((p) => {
                    const status = supplierPaymentStatus(p);
                    const editable = p.paidOn ? data.canPay : data.canPlan;
                    return (
                      <tr key={p.id}>
                        <td className={`${td} whitespace-nowrap`}>
                          {editable ? <button type="button" className="text-accent hover:underline" onClick={() => setEdit(p)}>{dateLabel(p.date)}</button> : dateLabel(p.date)}
                        </td>
                        <td className={num}>{money(p.amount, p.currency)}</td>
                        <td className={`${td} whitespace-nowrap ${statusTone[status]}`}>
                          {t(supplierStatusLabels[status])}
                          {p.paidOn && <span className="text-ink-3"> · {dateLabel(p.paidOn)}</span>}
                          {!p.paidOn && p.matched > 0 && <div className="text-xs text-ink-3">{t("по выписке {amount}", { amount: money(p.matched, p.currency) })}</div>}
                          {p.paidOn && p.matched > 0 && p.matched < p.amount && (
                            <div className="text-xs text-ink-3">{t("по выписке {amount}", { amount: money(p.matched, p.currency) })}</div>
                          )}
                        </td>
                        <td className={`${td} text-sm text-ink-2`}>
                          {[p.counterparty, p.documentNumber, p.note].filter(Boolean).join(" · ") || "—"}
                        </td>
                        <td className={`${td} whitespace-nowrap`}>
                          {/* Колонка выровнена по центру строки текста: иконка «Отвязать» выше строки, без flex кнопки уезжают вниз */}
                          <div className="-my-1 flex items-center justify-end gap-1">
                          {data.canPay && !p.paidOn && (
                            <button type="button" className={small} onClick={() => setPay(p)} disabled={busy}>{t("Оплачено")}</button>
                          )}
                          {data.canPay && p.paidOn && (
                            <button type="button" className={small} disabled={busy}
                              onClick={() => void act(`${shipmentPaymentPath(p.id)}/unpay`, json("POST"), t("Снять отметку об оплате?"))}>
                              {t("Снять отметку")}
                            </button>
                          )}
                          {data.canLink && (
                            <button type="button" className="rounded-md p-1.5 text-ink-3 hover:bg-accent-soft hover:text-accent disabled:opacity-50" disabled={busy}
                              aria-label={t("Отвязать от поставки")} title={t("Отвязать от поставки — платёж останется в плановых платежах")}
                              onClick={() => void act(`${shipmentPaymentPath(p.id)}/link`, json("DELETE"), t("Отвязать платёж от поставки? Он останется в «Плановых платежах»."))}>
                              <Unlink className="size-4" aria-hidden />
                            </button>
                          )}
                          </div>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}
          <p className="mt-2 text-xs text-ink-3">
            {t("Это строки «Финансы → Плановые платежи»: отметка об оплате видна и здесь, и в платёжном календаре.")}{" "}
            <Link href="/finance/calendar/payments?status=open&flow=Out" className="text-accent hover:underline">{t("Плановые платежи")}</Link>
          </p>
        </>
      )}
      {data && (
        <>
          <PaymentSheet shipmentId={shipmentId} data={data} row={edit} onClose={() => setEdit(null)} onDone={done} />
          <PaySheet row={pay} onClose={() => setPay(null)} onDone={done} />
          <LinkSheet shipmentId={shipmentId} open={linking} supplier={data.supplier} onClose={() => setLinking(false)} onDone={done} />
        </>
      )}
    </Panel>
  );
}

/** Итоги по валютам: оплачено из всего, осталось, просрочено; расхождение графика с инвойсом. */
export function SupplierTotals({ lines }: { lines: SupplierMoneyLine[] }) {
  const t = useT();
  return (
    <div className="space-y-1.5">
      {lines.map((l) => (
        <div key={l.currency} className="text-sm">
          <div className="flex flex-wrap items-baseline gap-x-3 gap-y-0.5">
            <span className="font-semibold tabular-nums text-ink">{t("Оплачено {paid} из {total}", { paid: money(l.paid, l.currency), total: money(l.total, l.currency) })}</span>
            <span className="text-ink-2">{t("осталось {v}", { v: money(l.left, l.currency) })}</span>
            {l.overdue > 0 && <span className="text-bad">{t("просрочено {v}", { v: money(l.overdue, l.currency) })}</span>}
          </div>
          {l.unscheduled > 0 && <div className="text-xs text-warn">{t("Не распределено по графику: {v}", { v: money(l.unscheduled, l.currency) })}</div>}
          {l.unscheduled < 0 && <div className="text-xs text-warn">{t("В графике больше инвойса на {v}", { v: money(-l.unscheduled, l.currency) })}</div>}
        </div>
      ))}
    </div>
  );
}

const currencies = ["EUR", "USD", "UZS"];

/** Строка графика: срок, сумма и валюта, кому, документ, курс, примечание; новая — можно сразу отметить оплаченной (кто отмечает оплату). */
function PaymentSheet({ shipmentId, data, row, onClose, onDone }: {
  shipmentId: string;
  data: ShipmentPayments;
  row: ShipmentPaymentRow | "new" | null;
  onClose: () => void;
  onDone: () => void;
}) {
  const t = useT();
  const empty = { date: todayIso(), amount: "", currency: data.invoiceCurrency, counterparty: "", documentNumber: "", note: "", rate: "", paid: false, paidOn: todayIso() };
  const [state, setState] = useState(empty);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (row === "new") setState({ ...empty, currency: data.invoiceCurrency });
    else if (row) {
      setState({
        date: row.date, amount: String(row.amount), currency: row.currency, counterparty: row.counterparty ?? "", documentNumber: row.documentNumber ?? "",
        note: row.note ?? "", rate: row.rate == null ? "" : String(row.rate), paid: false, paidOn: todayIso(),
      });
    }
  }, [row]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const amount = parseAmount(state.amount);
    const rate = parseAmount(state.rate);
    if (amount === null || Number.isNaN(amount) || amount <= 0) {
      setError(t("Сумма — число больше нуля."));
      return;
    }
    if (rate !== null && (Number.isNaN(rate) || rate <= 0)) {
      setError(t("Курс к суму — число больше нуля."));
      return;
    }
    const body = {
      date: state.date || null, amount, currency: state.currency, counterparty: state.counterparty.trim() || null, documentNumber: state.documentNumber.trim() || null,
      note: state.note.trim() || null, rate: state.currency === "UZS" ? null : rate, paidOn: row === "new" && state.paid ? state.paidOn || null : null,
    };
    if (row === "new") await run(shipmentPaymentsPath(shipmentId), json("POST", body), onDone);
    else if (row) await run(shipmentPaymentPath(row.id), json("PUT", body), onDone);
  };
  const remove = async () => {
    if (row && row !== "new" && window.confirm(t("Удалить платёж из графика? Он пропадёт и из «Плановых платежей»."))) await run(shipmentPaymentPath(row.id), json("DELETE"), onDone);
  };
  const editingPaid = row !== null && row !== "new" && row.paidOn !== null;
  return (
    <Sheet open={row !== null} onClose={onClose} title={t(row === "new" ? "Оплата поставщику" : editingPaid ? "Оплаченный платёж" : "Платёж поставщику")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose}
        extra={row && row !== "new" && !row.paidOn && data.canPlan ? <button type="button" className="text-sm text-bad hover:underline" onClick={() => void remove()}>{t("Удалить")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Срок оплаты">
          <input type="date" className={input} value={state.date} onChange={(e) => set({ date: e.target.value })} required />
        </Field>
        <Field label="Сумма">
          <div className="flex gap-2">
            <input className={input} inputMode="decimal" value={state.amount} onChange={(e) => set({ amount: e.target.value })} required />
            <select className={`${input} w-24`} value={state.currency} onChange={(e) => set({ currency: e.target.value })} aria-label={t("Валюта")}>
              {currencies.map((c) => <option key={c} value={c}>{c}</option>)}
            </select>
          </div>
        </Field>
        <Field label="Кому">
          <input className={input} value={state.counterparty} onChange={(e) => set({ counterparty: e.target.value })} placeholder={data.supplier ?? t("Поставщик")} />
        </Field>
        <Field label="Номер документа">
          <input className={input} value={state.documentNumber} onChange={(e) => set({ documentNumber: e.target.value })} placeholder={data.invoiceNumber ?? t("Инвойс, проформа")} />
        </Field>
        {state.currency !== "UZS" && (
          <Field label="Курс к суму" hint="Для разницы «от клиента − поставщику» в сумах; пусто — курс сделки или плана.">
            <input className={input} inputMode="decimal" value={state.rate} onChange={(e) => set({ rate: e.target.value })} />
          </Field>
        )}
        <Field label="Примечание" wide={state.currency === "UZS"}>
          <input className={input} value={state.note} onChange={(e) => set({ note: e.target.value })} />
        </Field>
        {row === "new" && data.canPay && (
          <div className="sm:col-span-2 flex flex-wrap items-center gap-3 text-sm">
            <label className="inline-flex items-center gap-2">
              <input type="checkbox" checked={state.paid} onChange={(e) => set({ paid: e.target.checked })} />
              {t("Уже оплачено")}
            </label>
            {state.paid && <input type="date" className={`${input} w-44`} value={state.paidOn} max={todayIso()} onChange={(e) => set({ paidOn: e.target.value })} aria-label={t("Дата оплаты")} />}
          </div>
        )}
        {row === "new" && (
          <p className="sm:col-span-2 text-xs text-ink-3">{t("Платёж появится в «Финансы → Плановые платежи» и в платёжном календаре.")}</p>
        )}
      </form>
    </Sheet>
  );
}

/** Отметка об оплате: дата, оплаченная сумма (меньше — остаток остаётся к оплате тем же сроком), курс к суму. */
function PaySheet({ row, onClose, onDone }: { row: ShipmentPaymentRow | null; onClose: () => void; onDone: () => void }) {
  const t = useT();
  const [state, setState] = useState({ paidOn: todayIso(), amount: "", rate: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (row) setState({ paidOn: todayIso(), amount: String(row.amount), rate: row.rate == null ? "" : String(row.rate) });
  }, [row]);
  if (!row) return null;
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const rest = remainderAfter(state.amount, row.amount);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const problem = payProblem(state.amount, row);
    if (problem) {
      const values = Object.fromEntries(Object.entries(problem.values ?? {}).map(([k, v]) => [k, typeof v === "number" ? money(v, row.currency) : v]));
      setError(t(problem.message, values));
      return;
    }
    const rate = parseAmount(state.rate);
    if (rate !== null && (Number.isNaN(rate) || rate <= 0)) {
      setError(t("Курс к суму — число больше нуля."));
      return;
    }
    await run(`${shipmentPaymentPath(row.id)}/pay`, json("POST", { paidOn: state.paidOn || null, amount: parseAmount(state.amount), rate: row.currency === "UZS" ? null : rate }), onDone);
  };
  return (
    <Sheet open onClose={onClose} title={t("Отметить оплату")} footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Отметить" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <p className="sm:col-span-2 text-sm text-ink-2">
          {t("Платёж {amount} со сроком {date}", { amount: money(row.amount, row.currency), date: dateLabel(row.date) })}
        </p>
        <Field label="Дата оплаты">
          <input type="date" className={input} value={state.paidOn} max={todayIso()} onChange={(e) => set({ paidOn: e.target.value })} required />
        </Field>
        <Field label="Оплачено" hint={rest > 0 ? t("Остаток {amount} останется к оплате со сроком {date}.", { amount: money(rest, row.currency), date: dateLabel(row.date) }) : undefined}>
          <div className="flex items-center gap-2">
            <input className={input} inputMode="decimal" value={state.amount} onChange={(e) => set({ amount: e.target.value })} />
            <span className="text-sm text-ink-3">{row.currency}</span>
          </div>
        </Field>
        {row.currency !== "UZS" && (
          <Field label="Курс к суму" hint="Курс оплаты — для разницы «от клиента − поставщику» в сумах.">
            <input className={input} inputMode="decimal" value={state.rate} onChange={(e) => set({ rate: e.target.value })} />
          </Field>
        )}
      </form>
    </Sheet>
  );
}

/** Привязать уже заведённый плановый платёж (выплату) к поставке: поиск по контрагенту, номеру, примечанию; платежи этому поставщику — первыми. */
function LinkSheet({ shipmentId, open, supplier, onClose, onDone }: { shipmentId: string; open: boolean; supplier: string | null; onClose: () => void; onDone: () => void }) {
  const t = useT();
  const [query, setQuery] = useState("");
  const [rows, setRows] = useState<LinkablePaymentRow[] | null>(null);
  const [run, busy, error] = useCrmAction();
  useEffect(() => {
    if (!open) return;
    let stale = false;
    const timer = setTimeout(async () => {
      try {
        const found = await bff<LinkablePaymentRow[]>(`${shipmentPaymentsPath(shipmentId)}/linkable${query.trim() ? `?q=${encodeURIComponent(query.trim())}` : ""}`);
        if (!stale) setRows(found);
      } catch {
        if (!stale) setRows([]);
      }
    }, 250);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  }, [open, query, shipmentId]);
  if (!open) return null;
  return (
    <Sheet open onClose={onClose} title={t("Привязать платёж из календаря")}
      footer={<div className="space-y-2">{error && <p className="text-sm text-bad">{error}</p>}<div className="flex justify-end"><button type="button" className={secondary} onClick={onClose}>{t("Закрыть")}</button></div></div>}>
      <p className="mb-3 text-sm text-ink-2">
        {t("Выплаты из «Плановых платежей» без заказа и без поставки. Привязанный платёж считается в оплатах этой поставки; в календаре он остаётся как был.")}
      </p>
      <label className="relative mb-3 block">
        <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
        <input className={`${input} pl-9`} value={query} onChange={(e) => setQuery(e.target.value)} placeholder={supplier ?? t("Контрагент, номер, примечание")} autoFocus />
      </label>
      {rows === null ? (
        <p className="py-6 text-center text-sm text-ink-3"><Loader2 className="mx-auto size-4 animate-spin" aria-hidden /></p>
      ) : rows.length === 0 ? (
        <p className="py-6 text-center text-sm text-ink-3">{t("Подходящих плановых выплат нет.")}</p>
      ) : (
        <ul className="divide-y divide-line">
          {rows.map((r) => (
            <li key={r.id} className="flex items-center gap-3 py-2">
              <div className="min-w-0 flex-1 text-sm">
                <div className="font-medium tabular-nums text-ink">
                  {money(r.amount, r.currency)} · {dateLabel(r.date)}
                  {r.paidOn && <span className="ml-2 text-xs font-normal text-ok">{t("оплачено {date}", { date: dateLabel(r.paidOn) })}</span>}
                </div>
                <div className="truncate text-xs text-ink-3">{[r.counterparty, r.documentNumber, r.note].filter(Boolean).join(" · ") || "—"}</div>
              </div>
              <button type="button" className={small} disabled={busy}
                onClick={() => void run(`${shipmentPaymentsPath(shipmentId)}/link`, json("POST", { paymentId: r.id }), onDone)}>
                <Link2 className="size-3.5" aria-hidden /> {t("Привязать")}
              </button>
            </li>
          ))}
        </ul>
      )}
    </Sheet>
  );
}

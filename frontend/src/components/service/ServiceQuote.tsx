"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { Check, ExternalLink, FileDown, FileText, Receipt, Send, Undo2, X } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { QuoteStatusBadge } from "@/components/crm/CrmQuotes";
import { area, Empty, Field, FormFooter, input, json, notNumber, numOrNull, orNull, Panel, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, qty, sum, todayIso } from "@/lib/crm";
import { openQuotePdf } from "@/lib/quotePdfRender";
import { currencies, lineSourceLabels, type Currency, type Quote, type QuoteStatus } from "@/lib/quotes";
import { isStockPart, type ServiceCard } from "@/lib/service";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

/**
 * Блок «Коммерческое предложение» платной заявки: редакции КП; действующее — работы (выезд, диагностика, ремонт) и запчасти с ценами, итог с
 * НДС, предоплата, условия; собрать или пересобрать из заявки, выставить клиенту, согласовано или отказ, счёт на оплату, документ КП (PDF).
 */
export function QuotePanel({ data, editable, cash }: { data: ServiceCard; editable: boolean; cash: boolean }) {
  const t = useT();
  const r = data.ticket;
  const warranty = data.details?.warranty;
  const quotes = data.quotes ?? [];
  const active = quotes.filter((q) => q.active).at(-1) ?? null;
  const [quote, setQuote] = useState<Quote | null>(null);
  const [building, setBuilding] = useState(false);
  const [rejecting, setRejecting] = useState(false);
  const [invoicing, setInvoicing] = useState(false);
  const [pdfError, setPdfError] = useState<string | null>(null);
  const [run, busy, error] = useCrmAction();
  // Строки действующего КП — из CRM (то же КП, что и в разделе «КП»); перечитываются, когда меняется редакция или её статус.
  const activeKey = active ? `${active.id}:${active.status}:${active.total}` : "";
  useEffect(() => {
    if (!activeKey) {
      setQuote(null);
      return;
    }
    let live = true;
    bff<Quote | undefined>(`service/tickets/${r.id}/quote`)
      .then((q) => live && setQuote(q ?? null))
      .catch(() => live && setQuote(null));
    return () => {
      live = false;
    };
  }, [activeKey, r.id]);
  const status = (target: QuoteStatus, reason?: string) =>
    run(`service/tickets/${r.id}/quote/status`, json("POST", { status: target, reason: reason ?? null }), () => setRejecting(false));
  const pdf = async () => {
    if (!quote) return;
    // Вкладку — сразу по нажатию, до загрузки pdfmake: иначе браузер посчитает её всплывающим окном и заблокирует.
    const win = window.open("", "_blank");
    if (!win) {
      setPdfError(t("Браузер заблокировал новую вкладку. Разрешите всплывающие окна для этого сайта."));
      return;
    }
    setPdfError(null);
    try {
      await openQuotePdf(quote, win);
    } catch (e) {
      win.close();
      setPdfError(t("Не удалось сформировать PDF: {error}", { error: e instanceof Error ? e.message : String(e) }));
    }
  };
  const canInvoice = Boolean(data.money?.canInvoice) && (editable || cash);
  const actions =
    warranty === false && editable ? (
      <div className="flex flex-wrap justify-end gap-2">
        {active?.status === "Draft" && !active.outdated && (
          <button type="button" onClick={() => void status("Sent")} disabled={busy} className={secondary}>
            <Send className="size-4" aria-hidden /> {t("Выставить клиенту")}
          </button>
        )}
        {active?.status === "Sent" && !active.outdated && (
          <>
            <button type="button" onClick={() => void status("Accepted")} disabled={busy} className={secondary}>
              <Check className="size-4" aria-hidden /> {t("Клиент согласовал")}
            </button>
            <button type="button" onClick={() => setRejecting(true)} disabled={busy} className={secondary}>
              <X className="size-4" aria-hidden /> {t("Отказ")}
            </button>
            <button type="button" onClick={() => void status("Draft")} disabled={busy} className={secondary}>
              <Undo2 className="size-4" aria-hidden /> {t("В черновик")}
            </button>
          </>
        )}
        <button type="button" onClick={() => setBuilding(true)} disabled={busy} className={secondary}>
          <FileText className="size-4" aria-hidden /> {t(active ? "Собрать заново" : "Собрать КП")}
        </button>
      </div>
    ) : undefined;
  return (
    <Panel title="Коммерческое предложение" action={actions}>
      <ErrorNote text={error ?? pdfError} />
      {warranty === true ? (
        <Empty text="Гарантийный случай — бесплатно для клиента, КП не нужно." />
      ) : warranty !== false ? (
        <Empty text="КП собирается после диагноза с решением «платный ремонт»." />
      ) : !active ? (
        <Empty text="КП ещё не собрано: выезд, диагностика, работы по ремонту и запчасти войдут в него из заявки." />
      ) : (
        <div className="space-y-3">
          <div className="flex flex-wrap items-center gap-2 text-sm">
            <span className="font-semibold text-ink">{t("КП № {n}", { n: active.number })}</span>
            <span className="text-ink-3">{t("от {d}", { d: dateLabel(active.date) })}</span>
            <QuoteStatusBadge status={active.status} />
            {active.outdated && <span className="rounded-full bg-warn-soft px-2 py-0.5 text-xs font-medium text-warn">{t("Устарело — запчасти изменились, соберите заново")}</span>}
            <div className="ml-auto flex flex-wrap gap-2">
              {canInvoice && (
                <button type="button" onClick={() => setInvoicing(true)} className={secondary}>
                  <Receipt className="size-4" aria-hidden /> {t(data.money?.invoiceNumber ? "Счёт № {n}" : "Счёт на оплату", { n: data.money?.invoiceNumber ?? "" })}
                </button>
              )}
              <button type="button" onClick={() => void pdf()} disabled={!quote} className={secondary}>
                <FileDown className="size-4" aria-hidden /> {t("Документ КП")}
              </button>
              <Link href={`/crm/quotes/${active.id}`} className={secondary}>
                <ExternalLink className="size-4" aria-hidden /> {t("В CRM")}
              </Link>
            </div>
          </div>
          {quote && (
            <div className="-mx-4 overflow-x-auto">
              <table className="w-full min-w-[640px] border-collapse">
                <thead>
                  <tr>
                    <th className={th}>{t("Работы и запчасти")}</th>
                    <th className={th}>{t("Источник")}</th>
                    <th className={numTh}>{t("Кол-во")}</th>
                    <th className={numTh}>{t("Цена, сум")}</th>
                    <th className={numTh}>{t("Сумма, сум")}</th>
                  </tr>
                </thead>
                <tbody>
                  {quote.lines.map((l) => (
                    <tr key={l.id}>
                      <td className={td}>
                        <div className="text-ink">{l.name}</div>
                        {l.article && <div className="text-xs text-ink-3">{l.article}</div>}
                      </td>
                      <td className={`${td} text-ink-2`}>{t(lineSourceLabels[l.source])}</td>
                      <td className={num}>
                        {qty(l.quantity)} {l.unit}
                      </td>
                      <td className={num}>{sum(l.price)}</td>
                      <td className={num}>{sum(l.amount)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <dl className="grid gap-x-6 text-sm sm:grid-cols-2">
            <Row label="Без НДС" value={`${sum(active.subtotal)} ${t("сум")}`} />
            <Row label="Итого с НДС" value={`${sum(active.total)} ${t("сум")}`} strong />
            <Row label="Предоплата до выдачи" value={`${active.prepaymentPercent}% — ${sum(active.prepayment)} ${t("сум")}`} />
            {data.money?.invoiceNumber && (
              <Row label="Счёт на оплату" value={`№ ${data.money.invoiceNumber}${data.money.invoicedOn ? ` ${t("от {d}", { d: dateLabel(data.money.invoicedOn) })}` : ""}`} />
            )}
            {quote?.paymentTerms && <Row label="Условия оплаты" value={quote.paymentTerms} />}
            {quote?.deliveryTime && <Row label="Срок поставки" value={quote.deliveryTime} />}
          </dl>
          {quotes.length > 1 && (
            <div className="border-t border-line pt-2 text-xs text-ink-3">
              {t("Прежние редакции")}:{" "}
              {quotes
                .filter((q) => q.id !== active.id)
                .map((q) => `№ ${q.number} (${t(quoteStatusText(q.status))}${q.cancelReason ? `: ${q.cancelReason}` : ""})`)
                .join("; ")}
            </div>
          )}
        </div>
      )}
      <BuildQuoteSheet data={data} open={building} onClose={() => setBuilding(false)} />
      <ReasonSheet open={rejecting} title="Клиент отказался от КП" label="Причина отказа" busy={busy} error={error} onClose={() => setRejecting(false)}
        onSubmit={(reason) => void status("Rejected", reason)} />
      <InvoiceSheet ticketId={r.id} open={invoicing} number={data.money?.invoiceNumber ?? null} date={data.money?.invoicedOn ?? null} minDate={active?.date ?? null}
        onClose={() => setInvoicing(false)} />
    </Panel>
  );
}

const quoteStatusText = (s: QuoteStatus) => ({ Draft: "черновик", Sent: "выставлено", Accepted: "принято", Rejected: "отказ", Cancelled: "отменено" })[s];

function Row({ label, value, strong = false }: { label: string; value: string; strong?: boolean }) {
  const t = useT();
  return (
    <div className="flex justify-between gap-3 border-b border-line/60 py-1.5">
      <dt className="text-ink-3">{t(label)}</dt>
      <dd className={`text-right tabular-nums ${strong ? "font-semibold text-ink" : "text-ink"}`}>{value}</dd>
    </div>
  );
}

/**
 * Собрать КП из заявки: предоплата до выдачи, маржа, пошлина, НДС (пусто — как в прежней редакции или в настройках КП), условия; своя
 * закупка по запчастям без цены склада и поставщика. Если прежнее КП уже выставлено клиенту — причина новой редакции.
 */
function BuildQuoteSheet({ data, open, onClose }: { data: ServiceCard; open: boolean; onClose: () => void }) {
  const t = useT();
  const active = (data.quotes ?? []).filter((q) => q.active).at(-1) ?? null;
  const needReason = active?.status === "Sent" || active?.status === "Accepted";
  const parts = data.partLines.filter((p) => isStockPart(p) && !p.cancelled);
  const [state, setState] = useState({ prepayment: "100", margin: "", duty: "", vat: "", terms: "", delivery: "", reason: "" });
  const [costs, setCosts] = useState<Record<string, { cost: string; currency: Currency }>>({});
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (!open) return;
    setState({ prepayment: String(active?.prepaymentPercent ?? 100), margin: "", duty: "", vat: "", terms: "", delivery: "", reason: "" });
    setCosts({});
    // Только при открытии.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([
      [t("Предоплата, %"), state.prepayment],
      [t("Маржа, %"), state.margin],
      [t("Пошлина, %"), state.duty],
      [t("НДС, %"), state.vat],
      ...Object.values(costs).map((c): [string, string] => [t("Своя закупка"), c.cost]),
    ]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const manual = Object.entries(costs)
      .filter(([, c]) => c.cost.trim() !== "")
      .map(([partId, c]) => ({ partId, unitCost: numOrNull(c.cost), currency: c.currency }));
    await run(`service/tickets/${data.ticket.id}/quote`, json("POST", {
      prepaymentPercent: numOrNull(state.prepayment),
      marginPercent: numOrNull(state.margin),
      dutyPercent: numOrNull(state.duty),
      vatPercent: numOrNull(state.vat),
      paymentTerms: orNull(state.terms),
      deliveryTime: orNull(state.delivery),
      costs: manual,
      reason: orNull(state.reason),
    }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t(active ? "Новая редакция КП" : "Собрать КП")} subtitle={t("Выезд, диагностика, работы по ремонту и запчасти — из заявки")} size="xl"
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Собрать" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Предоплата, %" hint="сколько оплатить до заказа и выдачи запчастей; 0 — оплата после работ">
          <input inputMode="decimal" className={input} value={state.prepayment} onChange={(e) => set({ prepayment: e.target.value })} required />
        </Field>
        <Field label="НДС, %" hint="пусто — как в настройках КП">
          <input inputMode="decimal" className={input} value={state.vat} onChange={(e) => set({ vat: e.target.value })} />
        </Field>
        <Field label="Маржа, %" hint="на запчасти; пусто — как в прежней редакции или настройках">
          <input inputMode="decimal" className={input} value={state.margin} onChange={(e) => set({ margin: e.target.value })} />
        </Field>
        <Field label="Пошлина, %" hint="на запчасти под заказ">
          <input inputMode="decimal" className={input} value={state.duty} onChange={(e) => set({ duty: e.target.value })} />
        </Field>
        <Field label="Условия оплаты" hint="пусто — по предоплате">
          <input className={input} value={state.terms} onChange={(e) => set({ terms: e.target.value })} maxLength={500} />
        </Field>
        <Field label="Срок поставки" hint="пусто — по наличию и срокам поставщика">
          <input className={input} value={state.delivery} onChange={(e) => set({ delivery: e.target.value })} maxLength={500} />
        </Field>
        {parts.length > 0 && (
          <div className="sm:col-span-2">
            <div className="mb-1 text-xs font-medium text-ink-2">{t("Своя закупка за единицу")}</div>
            <p className="mb-2 text-xs text-ink-3">{t("Только если запчасти нет на складе и нет цены поставщика (или цена другая). Иначе цена — со склада или из инвойса.")}</p>
            <table className="w-full border-collapse">
              <tbody>
                {parts.map((p) => {
                  const c = costs[p.id] ?? { cost: "", currency: "UZS" as Currency };
                  return (
                    <tr key={p.id}>
                      <td className={td}>
                        <div className="text-ink">{p.name}</div>
                        <div className="text-xs text-ink-3">
                          {p.article} · {qty(p.quantity)} {p.unit ?? ""}
                          {p.unitCost != null ? ` · ${t("склад {s}", { s: sum(p.unitCost) })}` : ""}
                          {p.invoiceCost != null ? ` · ${t("инвойс {s}", { s: sum(p.invoiceCost) })}` : ""}
                        </div>
                      </td>
                      <td className={`${td} w-36`}>
                        <input inputMode="decimal" className={`${input} text-right`} value={c.cost} onChange={(e) => setCosts((x) => ({ ...x, [p.id]: { ...c, cost: e.target.value } }))} />
                      </td>
                      <td className={`${td} w-24`}>
                        <select className={input} value={c.currency} onChange={(e) => setCosts((x) => ({ ...x, [p.id]: { ...c, currency: e.target.value as Currency } }))}>
                          {currencies.map((x) => (
                            <option key={x} value={x}>
                              {x}
                            </option>
                          ))}
                        </select>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
        {needReason && (
          <Field label="Причина новой редакции" wide hint="прежнее КП уже у клиента — оно будет отменено">
            <textarea className={area} rows={2} value={state.reason} onChange={(e) => set({ reason: e.target.value })} required maxLength={1000} />
          </Field>
        )}
      </form>
    </Sheet>
  );
}

/** Счёт на оплату по выставленному или согласованному КП: номер и дата; безналичная оплата по заявке — по этому счёту. */
function InvoiceSheet({ ticketId, open, number, date, minDate, onClose }: { ticketId: string; open: boolean; number: string | null; date: string | null; minDate: string | null; onClose: () => void }) {
  const t = useT();
  const [state, setState] = useState({ number: "", date: todayIso() });
  const [run, busy, error] = useCrmAction();
  useEffect(() => {
    if (open) setState({ number: number ?? "", date: date ?? todayIso() });
  }, [open, number, date]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    await run(`service/tickets/${ticketId}/quote/invoice`, json("POST", { number: orNull(state.number), date: state.date || null }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Счёт на оплату")} footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Номер счёта">
          <input className={input} value={state.number} onChange={(e) => setState((s) => ({ ...s, number: e.target.value }))} required maxLength={100} />
        </Field>
        <Field label="Дата счёта">
          <input type="date" className={input} value={state.date} min={minDate ?? undefined} max={todayIso()} onChange={(e) => setState((s) => ({ ...s, date: e.target.value }))} required />
        </Field>
      </form>
    </Sheet>
  );
}

/** Окно с одной причиной (отказ клиента, отмена записи). */
export function ReasonSheet({ open, title, label, busy, error, onClose, onSubmit, submitLabel = "Сохранить" }: {
  open: boolean;
  title: string;
  label: string;
  busy: boolean;
  error: string | null;
  onClose: () => void;
  onSubmit: (reason: string) => void;
  submitLabel?: string;
}) {
  const t = useT();
  const [reason, setReason] = useState("");
  useEffect(() => {
    if (open) setReason("");
  }, [open]);
  return (
    <Sheet open={open} onClose={onClose} title={t(title)} footer={<FormFooter busy={busy} error={error} onCancel={onClose} label={submitLabel} />}>
      <form id="crm-form" onSubmit={(e) => {
        e.preventDefault();
        onSubmit(reason.trim());
      }} className="grid gap-3">
        <Field label={label}>
          <textarea className={area} rows={3} value={reason} onChange={(e) => setReason(e.target.value)} required maxLength={1000} />
        </Field>
      </form>
    </Sheet>
  );
}

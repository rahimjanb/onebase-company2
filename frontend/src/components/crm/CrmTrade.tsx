"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Check, Loader2, Pencil, Plus, Trash2, TriangleAlert, X } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { area, card, ClientPicker, danger, Field, FormFooter, input, json, notNumber, numOrNull, orNull, Panel, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { FilterSelect, Pager, SearchBox, Toggle, useFilters } from "@/components/crm/CrmLists";
import { ShipmentPaymentsPanel } from "@/components/crm/ShipmentPayments";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { clientHref, dateLabel, dealHref, defaultManager, money, moneyList, options, sum, todayIso, type DealRow, type FormData, type Page, type Ref } from "@/lib/crm";
import {
  costKindLabels,
  costKinds,
  kgNumber,
  lotHref,
  lotNumber,
  shipmentHref,
  shipmentStageLabels,
  shipmentStages,
  shipmentStageTone,
  shipmentSteps,
  type LotCard,
  type LotPage,
  type LotRow,
  type LotTruck,
  type ShipmentCard,
  type ShipmentCost,
  type ShipmentPage,
  type ShipmentRow,
  type ShipmentStage,
} from "@/lib/trade";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

function useKg() {
  const t = useT();
  return (value: number) => t("{n} кг", { n: kgNumber(value) });
}

export function ShipmentStageBadge({ stage }: { stage: ShipmentStage }) {
  const t = useT();
  return <span className={`inline-flex rounded-full px-2 py-0.5 text-xs font-medium whitespace-nowrap ${shipmentStageTone[stage]}`}>{t(shipmentStageLabels[stage])}</span>;
}

// ---------- Поставки ----------

/** «CRM → ВЭД»: поставки оборудования по сделкам — где груз, что опаздывает, затраты. */
export function ShipmentsView({ data, deal }: { data: ShipmentPage; deal: Ref | null }) {
  const t = useT();
  const { apply } = useFilters();
  const [creating, setCreating] = useState(false);
  const k = data.totals;
  // Инвойс завода и затраты — только с правом «CRM: себестоимость, маржа и закупка».
  const seesCost = data.seesCost !== false;
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Kpi label="Заказано у завода" value={String(k.ordered)} />
        <Kpi label="В пути" value={String(k.transit)} />
        <Kpi label="На таможне" value={String(k.customs)} note={k.cleared ? t("растаможено, ждёт доставки: {n}", { n: k.cleared }) : undefined} />
        <Kpi label="Опаздывают" value={String(k.late)} tone={k.late > 0 ? "bad" : undefined} />
        <Kpi label="Доставлено в этом месяце" value={String(k.deliveredThisMonth)} />
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Сделка, клиент, инвойс, CMR, ГТД" />
        <FilterSelect name="stage" label="Этап" all="В работе"
          items={[...shipmentStages.map((s) => ({ value: s, label: t(shipmentStageLabels[s]) })), { value: "all", label: t("Все поставки") }]} />
        <Toggle name="late" label="Опаздывают" />
        <Toggle name="mine" label="Мои сделки" />
        {deal && (
          <button type="button" onClick={() => apply({ deal: null })} className="inline-flex h-9 items-center gap-1.5 rounded-lg bg-accent-soft px-3 text-sm text-accent-strong">
            {t("Сделка: {name}", { name: deal.name })}
            <X aria-hidden className="size-3.5" />
          </button>
        )}
        <button type="button" className={secondary} onClick={() => setCreating(true)}>
          <Plus aria-hidden className="size-4" />
          {t("Поставка")}
        </button>
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Поставок нет. Поставка заводится по сделке: даты завода, прибытия, растаможки и доставки, затраты.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[1040px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Поставка")}</th>
                <th className={th}>{t("Сделка и клиент")}</th>
                <th className={th}>{t("Этап")}</th>
                <th className={th}>{t("Следующая дата")}</th>
                <th className={th}>{t("Отгрузка с завода")}</th>
                <th className={th}>{t("Прибытие")}</th>
                {seesCost && <th className={numTh}>{t("Инвойс")}</th>}
                {seesCost && <th className={numTh}>{t("Затраты, сум")}</th>}
              </tr>
            </thead>
            <tbody>
              {data.items.map((s) => (
                <tr key={s.id}>
                  <td className={td}>
                    <Link href={shipmentHref(s.id)} className="font-medium text-accent hover:underline">{s.title}</Link>
                    {s.manufacturer && <div className="text-xs text-ink-3">{s.manufacturer.name}</div>}
                  </td>
                  <td className={td}>
                    <Link href={dealHref(s.deal.id)} className="hover:underline">{s.deal.name}</Link>
                    <div className="text-xs text-ink-3">{s.client.name}</div>
                  </td>
                  <td className={td}><ShipmentStageBadge stage={s.stage} /></td>
                  <td className={`${td} whitespace-nowrap ${s.late ? "text-bad" : ""}`}>
                    {dateLabel(s.nextDate)}
                    {s.late && <div className="text-xs">{t("опаздывает на {n} дн.", { n: s.lateDays ?? 0 })}</div>}
                  </td>
                  <td className={`${td} whitespace-nowrap`}>{s.shippedOn ? dateLabel(s.shippedOn) : <span className="text-ink-3">{t("план {date}", { date: dateLabel(s.shipPlanned) })}</span>}</td>
                  <td className={`${td} whitespace-nowrap`}>{s.arrivedOn ? dateLabel(s.arrivedOn) : <span className="text-ink-3">{t("план {date}", { date: dateLabel(s.arrivalPlanned) })}</span>}</td>
                  {seesCost && <td className={num}>{s.invoiceAmount == null ? "—" : money(s.invoiceAmount, s.invoiceCurrency)}</td>}
                  {seesCost && <td className={num}>{s.costsUzs == null ? moneyList(s.costs) : s.costsUzs ? sum(s.costsUzs) : "—"}</td>}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
      <ShipmentSheet open={creating} shipment={null} deal={deal} seesCost={seesCost} onClose={() => setCreating(false)} />
    </div>
  );
}

/** Карточка поставки: шкала этапов, номера, затраты, экономика сделки. */
export function ShipmentCardView({ data }: { data: ShipmentCard }) {
  const t = useT();
  const router = useRouter();
  const s = data.shipment;
  const [editing, setEditing] = useState(false);
  const [cost, setCost] = useState<ShipmentCost | "new" | null>(null);
  const [run, busy, error] = useCrmAction();
  const seesCost = data.seesCost !== false;
  const remove = () => {
    if (window.confirm(t("Удалить поставку «{name}» вместе с затратами? Оплаты поставщику останутся в «Плановых платежах» без привязки.", { name: s.title }))) {
      void run(`crm/shipments/${s.id}`, json("DELETE"), () => router.push("/crm/shipments"));
    }
  };
  const steps = shipmentSteps(s);
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <ShipmentStageBadge stage={s.stage} />
        {s.late && <span className="inline-flex items-center gap-1 text-sm text-bad"><TriangleAlert aria-hidden className="size-4" />{t("опаздывает на {n} дн.", { n: s.lateDays ?? 0 })}</span>}
        {s.canEdit && (
          <div className="ml-auto flex flex-wrap gap-2">
            <button type="button" className={secondary} onClick={() => setEditing(true)}><Pencil aria-hidden className="size-4" />{t("Изменить")}</button>
            <button type="button" className={danger} onClick={remove} disabled={busy}><Trash2 aria-hidden className="size-4" />{t("Удалить")}</button>
          </div>
        )}
      </div>
      {error && <p className="text-sm text-bad">{error}</p>}
      <ol className={`${card} grid gap-3 p-4 sm:grid-cols-5`}>
        {steps.map((step) => (
          <li key={step.key} className="flex items-start gap-2">
            <span className={`mt-0.5 inline-flex size-5 shrink-0 items-center justify-center rounded-full ${step.done ? "bg-ok text-white" : "border border-line"}`}>
              {step.done && <Check aria-hidden className="size-3.5" />}
            </span>
            <span className="text-sm">
              <span className="block font-medium">{t(step.label)}</span>
              <span className="block text-xs text-ink-3">
                {step.done ? dateLabel(step.done) : step.plan ? t("план {date}", { date: dateLabel(step.plan) }) : "—"}
              </span>
            </span>
          </li>
        ))}
      </ol>
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Kpi label="Сумма сделки" value={money(data.dealAmount.amount, data.dealAmount.currency)} note={data.dealUzs == null ? undefined : sum(data.dealUzs)} />
        {seesCost && (
          <>
            <Kpi label="Инвойс завода" value={s.invoiceAmount == null ? "—" : money(s.invoiceAmount, s.invoiceCurrency)} note={data.invoiceUzs == null ? undefined : sum(data.invoiceUzs)} />
            <Kpi label="Затраты поставки, сум" value={data.costsUzs == null ? moneyList(s.costs) : sum(data.costsUzs)} note={data.landedUzs == null ? undefined : t("себестоимость: {sum}", { sum: sum(data.landedUzs) })} />
            <Kpi label="Маржа сделки, сум" value={data.marginUzs == null ? "—" : sum(data.marginUzs)} tone={data.marginUzs != null && data.marginUzs < 0 ? "bad" : undefined}
              note={data.missingRates.length ? t("нет курса: {list}", { list: data.missingRates.join(", ") }) : t("сделка − инвойс − затраты")} />
          </>
        )}
      </div>
      <Panel title="Документы и перевозка">
        <dl className="grid gap-3 text-sm sm:grid-cols-3">
          {[
            ["Сделка", <Link key="d" href={dealHref(s.deal.id)} className="text-accent hover:underline">{s.deal.name}</Link>],
            ["Клиент", <Link key="c" href={clientHref(s.client.id)} className="text-accent hover:underline">{s.client.name}</Link>],
            ["Производитель", s.manufacturer?.name ?? "—"],
            ["Номер инвойса", s.invoiceNumber ?? "—"],
            ["Условия поставки", s.incoterms ?? "—"],
            ["Перевозчик", s.carrier ?? "—"],
            ["CMR, коносамент, трек-номер", s.trackingNumber ?? "—"],
            ["Номер ГТД", s.customsDeclaration ?? "—"],
            ["Дней в пути", s.transitDays == null ? "—" : String(s.transitDays)],
          ].map(([label, value]) => (
            <div key={label as string}>
              <dt className="text-xs text-ink-3">{t(label as string)}</dt>
              <dd className="mt-0.5">{value}</dd>
            </div>
          ))}
        </dl>
        {s.notes && <p className="mt-3 whitespace-pre-line text-sm text-ink-2">{s.notes}</p>}
        {data.otherShipments.length > 0 && (
          <p className="mt-3 text-sm text-ink-3">
            {t("Другие поставки по сделке:")}{" "}
            {data.otherShipments.map((o, i) => (
              <span key={o.id}>{i > 0 && ", "}<Link href={shipmentHref(o.id)} className="text-accent hover:underline">{o.name}</Link></span>
            ))}
          </p>
        )}
      </Panel>
      <ShipmentPaymentsPanel shipmentId={s.id} />
      {seesCost && (
        <Panel title="Затраты" action={s.canEdit ? <button type="button" className={secondary} onClick={() => setCost("new")}><Plus aria-hidden className="size-4" />{t("Затрата")}</button> : undefined}>
          {data.costs.length === 0 ? (
            <p className="py-6 text-center text-sm text-ink-3">{t("Затрат нет: фрахт, пошлина, НДС, брокер, хранение — добавляются по мере оплаты.")}</p>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[640px] border-collapse">
                <thead>
                  <tr>
                    <th className={th}>{t("Статья")}</th>
                    <th className={th}>{t("Дата")}</th>
                    <th className={th}>{t("Примечание")}</th>
                    <th className={numTh}>{t("Сумма")}</th>
                    <th className={numTh}>{t("В сумах")}</th>
                  </tr>
                </thead>
                <tbody>
                  {data.costs.map((c) => (
                    <tr key={c.id}>
                      <td className={td}>
                        {s.canEdit ? <button type="button" className="text-accent hover:underline" onClick={() => setCost(c)}>{t(costKindLabels[c.kind])}</button> : t(costKindLabels[c.kind])}
                      </td>
                      <td className={`${td} whitespace-nowrap`}>{dateLabel(c.date)}</td>
                      <td className={`${td} text-ink-2`}>{c.note ?? ""}</td>
                      <td className={num}>{money(c.amount, c.currency)}</td>
                      <td className={num}>{c.amountUzs == null ? <span className="text-warn">{t("нет курса")}</span> : sum(c.amountUzs)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Panel>
      )}
      <ShipmentSheet open={editing} shipment={s} seesCost={seesCost} onClose={() => setEditing(false)} />
      {seesCost && <CostSheet shipmentId={s.id} cost={cost} onClose={() => setCost(null)} />}
    </div>
  );
}

/** Выбор сделки для поставки: поиск по названию и клиенту среди открытых и выигранных сделок. */
function DealPicker({ value, onChange }: { value: Ref | null; onChange: (deal: Ref | null) => void }) {
  const t = useT();
  const [query, setQuery] = useState("");
  const [found, setFound] = useState<DealRow[] | null>(null);
  useEffect(() => {
    if (value) return;
    let stale = false;
    const timer = setTimeout(() => {
      bff<Page<DealRow>>(`crm/deals?${new URLSearchParams({ q: query.trim(), pageSize: "20" })}`)
        .then((page) => !stale && setFound(page.items.filter((d) => d.stage !== "Lost")))
        .catch(() => !stale && setFound([]));
    }, 250);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  }, [query, value]);
  if (value) {
    return (
      <div className="flex items-center gap-2">
        <div className={`${input} flex items-center truncate`}>{value.name}</div>
        <button type="button" onClick={() => onChange(null)} className={secondary}>{t("Другая")}</button>
      </div>
    );
  }
  return (
    <div className="space-y-1.5">
      <input value={query} onChange={(e) => setQuery(e.target.value)} className={input} placeholder={t("Сделка или клиент")} />
      <ul className="max-h-56 overflow-y-auto rounded-lg border border-line">
        {found === null ? (
          <li className="flex items-center gap-2 px-3 py-2 text-sm text-ink-3"><Loader2 className="size-3.5 animate-spin" aria-hidden /> {t("Поиск…")}</li>
        ) : found.length === 0 ? (
          <li className="px-3 py-2 text-sm text-ink-3">{t("Сделка не найдена")}</li>
        ) : (
          found.map((d) => (
            <li key={d.id}>
              <button type="button" onClick={() => onChange({ id: d.id, name: d.title })} className="block w-full px-3 py-2 text-left text-sm text-ink hover:bg-muted">
                {d.title}
                <span className="block text-xs text-ink-3">{d.client.name} · {money(d.amount, d.currency)}</span>
              </button>
            </li>
          ))
        )}
      </ul>
    </div>
  );
}

const emptyShipment = {
  title: "", invoiceNumber: "", invoiceAmount: "", invoiceCurrency: "EUR", incoterms: "", carrier: "", trackingNumber: "", customsDeclaration: "", orderedOn: "",
  shipPlanned: "", shippedOn: "", arrivalPlanned: "", arrivedOn: "", clearedOn: "", deliveryPlanned: "", deliveredOn: "", cancelled: false, notes: "",
};

function ShipmentSheet({ open, shipment, deal: preset = null, seesCost = true, onClose }: {
  open: boolean;
  shipment: ShipmentRow | null;
  deal?: Ref | null;
  seesCost?: boolean;
  onClose: () => void;
}) {
  const t = useT();
  const router = useRouter();
  const [deal, setDeal] = useState<Ref | null>(null);
  const [state, setState] = useState(emptyShipment);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (!open) return;
    if (shipment) {
      setDeal(shipment.deal);
      setState({
        title: shipment.title, invoiceNumber: shipment.invoiceNumber ?? "", invoiceAmount: shipment.invoiceAmount == null ? "" : String(shipment.invoiceAmount),
        invoiceCurrency: shipment.invoiceCurrency, incoterms: shipment.incoterms ?? "", carrier: shipment.carrier ?? "", trackingNumber: shipment.trackingNumber ?? "",
        customsDeclaration: shipment.customsDeclaration ?? "", orderedOn: shipment.orderedOn ?? "", shipPlanned: shipment.shipPlanned ?? "", shippedOn: shipment.shippedOn ?? "",
        arrivalPlanned: shipment.arrivalPlanned ?? "", arrivedOn: shipment.arrivedOn ?? "", clearedOn: shipment.clearedOn ?? "", deliveryPlanned: shipment.deliveryPlanned ?? "",
        deliveredOn: shipment.deliveredOn ?? "", cancelled: shipment.cancelled, notes: shipment.notes ?? "",
      });
    } else {
      setDeal(preset);
      setState({ ...emptyShipment, orderedOn: todayIso() });
    }
  }, [open, shipment, preset]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!deal) {
      setError(t("Выберите сделку."));
      return;
    }
    const bad = notNumber([[t("Сумма инвойса"), state.invoiceAmount]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const d = (v: string) => v || null;
    const body = {
      dealId: deal.id, title: state.title, invoiceNumber: orNull(state.invoiceNumber), invoiceAmount: numOrNull(state.invoiceAmount), invoiceCurrency: state.invoiceCurrency,
      incoterms: orNull(state.incoterms), carrier: orNull(state.carrier), trackingNumber: orNull(state.trackingNumber), customsDeclaration: orNull(state.customsDeclaration),
      orderedOn: d(state.orderedOn), shipPlanned: d(state.shipPlanned), shippedOn: d(state.shippedOn), arrivalPlanned: d(state.arrivalPlanned), arrivedOn: d(state.arrivedOn),
      clearedOn: d(state.clearedOn), deliveryPlanned: d(state.deliveryPlanned), deliveredOn: d(state.deliveredOn), cancelled: state.cancelled, notes: orNull(state.notes),
    };
    if (shipment) await run(`crm/shipments/${shipment.id}`, json("PUT", body), onClose);
    else await run<{ id: string }>("crm/shipments", json("POST", body), (r) => router.push(shipmentHref(r.id)));
  };
  const today = todayIso();
  const date = (key: keyof typeof state, label: string, actual: boolean) => (
    <Field label={label}>
      <input type="date" className={input} value={state[key] as string} max={actual ? today : undefined} onChange={(e) => set({ [key]: e.target.value } as Partial<typeof state>)} />
    </Field>
  );
  return (
    <Sheet open={open} onClose={onClose} size="xl" title={t(shipment ? "Поставка" : "Новая поставка")} footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Сделка" wide>
          {shipment ? <div className={`${input} flex items-center truncate`}>{shipment.deal.name}</div> : <DealPicker value={deal} onChange={setDeal} />}
        </Field>
        <Field label="Что везём" wide>
          <input className={input} value={state.title} onChange={(e) => set({ title: e.target.value })} placeholder={t("Линия, машина, запчасти по проформе")} required />
        </Field>
        <Field label="Номер инвойса">
          <input className={input} value={state.invoiceNumber} onChange={(e) => set({ invoiceNumber: e.target.value })} />
        </Field>
        {/* Сумма инвойса — закупочная цена: без права «Себестоимость, маржа и закупка» поля нет, сервер её не меняет. */}
        {seesCost && (
          <Field label="Сумма инвойса">
            <div className="flex gap-2">
              <input className={input} inputMode="decimal" value={state.invoiceAmount} onChange={(e) => set({ invoiceAmount: e.target.value })} />
              <select className={`${input} w-24`} value={state.invoiceCurrency} onChange={(e) => set({ invoiceCurrency: e.target.value })} aria-label={t("Валюта")}>
                {["EUR", "USD", "UZS"].map((c) => <option key={c} value={c}>{c}</option>)}
              </select>
            </div>
          </Field>
        )}
        <Field label="Условия поставки" hint="EXW, FCA, CPT, DAP">
          <input className={input} value={state.incoterms} onChange={(e) => set({ incoterms: e.target.value })} />
        </Field>
        <Field label="Перевозчик">
          <input className={input} value={state.carrier} onChange={(e) => set({ carrier: e.target.value })} />
        </Field>
        <Field label="CMR, коносамент, трек-номер">
          <input className={input} value={state.trackingNumber} onChange={(e) => set({ trackingNumber: e.target.value })} />
        </Field>
        <Field label="Номер ГТД">
          <input className={input} value={state.customsDeclaration} onChange={(e) => set({ customsDeclaration: e.target.value })} />
        </Field>
        {date("orderedOn", "Дата заказа у завода", true)}
        <div />
        {date("shipPlanned", "Отгрузка с завода — план", false)}
        {date("shippedOn", "Отгрузка с завода — факт", true)}
        {date("arrivalPlanned", "Прибытие — план", false)}
        {date("arrivedOn", "Прибытие — факт", true)}
        {date("clearedOn", "Растаможено", true)}
        <div />
        {date("deliveryPlanned", "Доставка клиенту — план", false)}
        {date("deliveredOn", "Доставка клиенту — факт", true)}
        <Field label="Примечание" wide>
          <textarea className={area} rows={3} value={state.notes} onChange={(e) => set({ notes: e.target.value })} />
        </Field>
        {shipment && (
          <label className="inline-flex items-center gap-2 text-sm text-ink-2 sm:col-span-2">
            <input type="checkbox" checked={state.cancelled} onChange={(e) => set({ cancelled: e.target.checked })} className="size-4 accent-[var(--color-accent)]" />
            {t("Поставка отменена")}
          </label>
        )}
      </form>
    </Sheet>
  );
}

function CostSheet({ shipmentId, cost, onClose }: { shipmentId: string; cost: ShipmentCost | "new" | null; onClose: () => void }) {
  const t = useT();
  const [state, setState] = useState({ kind: "Freight", amount: "", currency: "UZS", date: todayIso(), note: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (cost === "new") setState({ kind: "Freight", amount: "", currency: "UZS", date: todayIso(), note: "" });
    else if (cost) setState({ kind: cost.kind, amount: String(cost.amount), currency: cost.currency, date: cost.date ?? "", note: cost.note ?? "" });
  }, [cost]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([[t("Сумма"), state.amount]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const body = { kind: state.kind, amount: numOrNull(state.amount), currency: state.currency, date: state.date || null, note: orNull(state.note) };
    if (cost === "new") await run(`crm/shipments/${shipmentId}/costs`, json("POST", body), onClose);
    else if (cost) await run(`crm/shipment-costs/${cost.id}`, json("PUT", body), onClose);
  };
  const remove = async () => {
    if (cost && cost !== "new" && window.confirm(t("Удалить затрату?"))) await run(`crm/shipment-costs/${cost.id}`, json("DELETE"), onClose);
  };
  return (
    <Sheet open={cost !== null} onClose={onClose} title={t(cost === "new" ? "Новая затрата" : "Затрата")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose}
        extra={cost && cost !== "new" ? <button type="button" className="text-sm text-bad hover:underline" onClick={() => void remove()}>{t("Удалить")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Статья">
          <select className={input} value={state.kind} onChange={(e) => set({ kind: e.target.value })}>
            {costKinds.map((k) => <option key={k} value={k}>{t(costKindLabels[k])}</option>)}
          </select>
        </Field>
        <Field label="Сумма">
          <div className="flex gap-2">
            <input className={input} inputMode="decimal" value={state.amount} onChange={(e) => set({ amount: e.target.value })} required />
            <select className={`${input} w-24`} value={state.currency} onChange={(e) => set({ currency: e.target.value })} aria-label={t("Валюта")}>
              {["UZS", "USD", "EUR"].map((c) => <option key={c} value={c}>{c}</option>)}
            </select>
          </div>
        </Field>
        <Field label="Дата">
          <input type="date" className={input} value={state.date} onChange={(e) => set({ date: e.target.value })} />
        </Field>
        <Field label="Примечание">
          <input className={input} value={state.note} onChange={(e) => set({ note: e.target.value })} />
        </Field>
      </form>
    </Sheet>
  );
}

// ---------- Партии сырья ----------

/** «CRM → Партии»: партии сырья — в пути, на складе, продано, себестоимость кг, долги покупателей. */
export function LotsView({ data, form }: { data: LotPage; form: FormData }) {
  const t = useT();
  const kgLabel = useKg();
  const [creating, setCreating] = useState(false);
  const k = data.totals;
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Kpi label="Открытых партий" value={String(k.open)} />
        <Kpi label="В пути" value={kgLabel(k.inTransitKg)} />
        <Kpi label="На складе" value={kgLabel(k.stockKg)} />
        <Kpi label="Продано в этом месяце" value={kgLabel(k.soldKgThisMonth)} />
        <Kpi label="Долг покупателей" value={sum(k.debt)} tone={k.overdue > 0 ? "bad" : undefined} note={k.overdue ? t("просрочено: {sum}", { sum: sum(k.overdue) }) : undefined} />
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="№ партии, продукт, поставщик, договор" />
        <FilterSelect name="status" label="Статус" all="Открытые" items={[{ value: "closed", label: t("Закрытые") }, { value: "all", label: t("Все партии") }]} />
        <FilterSelect name="direction" label="Направление" all="Все направления" items={options(form, "direction").map((d) => ({ value: d.id, label: d.name }))} />
        <button type="button" className={secondary} onClick={() => setCreating(true)}>
          <Plus aria-hidden className="size-4" />
          {t("Партия")}
        </button>
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Партий нет. Партия — договор на сырьё: цена за кг, фуры, продажи покупателям.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[1080px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Партия")}</th>
                <th className={th}>{t("Поставщик")}</th>
                <th className={numTh}>{t("Цена за кг")}</th>
                <th className={numTh}>{t("В пути")}</th>
                <th className={numTh}>{t("На складе")}</th>
                <th className={numTh}>{t("Продано")}</th>
                <th className={numTh}>{t("Себестоимость кг")}</th>
                <th className={numTh}>{t("Валовая прибыль")}</th>
                <th className={numTh}>{t("Долг покупателей")}</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((l) => (
                <tr key={l.id} className={l.closed ? "text-ink-3" : undefined}>
                  <td className={td}>
                    <Link href={lotHref(l.id)} className="font-medium text-accent hover:underline">{lotNumber(l.number)} · {l.product}</Link>
                    <div className="text-xs text-ink-3">{dateLabel(l.orderedOn)}{l.closed && ` · ${t("закрыта")}`}</div>
                  </td>
                  <td className={td}>{l.supplier ?? "—"}{l.country && <div className="text-xs text-ink-3">{l.country}</div>}</td>
                  <td className={num}>{money(l.pricePerKg, l.currency)}</td>
                  <td className={num}>{l.inTransitKg ? kgLabel(l.inTransitKg) : "—"}</td>
                  <td className={num}>{kgLabel(l.stockKg)}</td>
                  <td className={num}>{kgLabel(l.soldKg)}</td>
                  <td className={num}>{l.costPerKg == null ? "—" : sum(l.costPerKg)}</td>
                  <td className={`${num} ${l.gross != null && l.gross < 0 ? "text-bad" : ""}`}>{l.gross == null ? "—" : sum(l.gross)}</td>
                  <td className={`${num} ${l.overdue > 0 ? "text-bad" : ""}`}>{l.debt ? sum(l.debt) : "—"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
      <LotSheet open={creating} lot={null} form={form} onClose={() => setCreating(false)} />
    </div>
  );
}

/** Карточка партии: вес и остаток, экономика, фуры, продажи покупателям. */
export function LotCardView({ data, form }: { data: LotCard; form: FormData }) {
  const t = useT();
  const router = useRouter();
  const kgLabel = useKg();
  const l = data.lot;
  const [editing, setEditing] = useState(false);
  const [truck, setTruck] = useState<LotTruck | "new" | null>(null);
  const [selling, setSelling] = useState(false);
  const [run, busy, error] = useCrmAction();
  const remove = () => {
    if (window.confirm(t("Удалить партию {n} вместе с фурами?", { n: lotNumber(l.number) }))) void run(`crm/lots/${l.id}`, json("DELETE"), () => router.push("/crm/lots"));
  };
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap gap-2">
        {!l.closed && l.availableKg > 0 && (
          <button type="button" className={secondary} onClick={() => setSelling(true)}><Plus aria-hidden className="size-4" />{t("Продать")}</button>
        )}
        {l.canEdit && (
          <>
            <button type="button" className={secondary} onClick={() => setTruck("new")}><Plus aria-hidden className="size-4" />{t("Фура")}</button>
            <button type="button" className={secondary} onClick={() => setEditing(true)}><Pencil aria-hidden className="size-4" />{t("Изменить")}</button>
            <button type="button" className={danger} onClick={remove} disabled={busy}><Trash2 aria-hidden className="size-4" />{t("Удалить")}</button>
          </>
        )}
      </div>
      {error && <p className="text-sm text-bad">{error}</p>}
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Kpi label="По договору" value={kgLabel(l.contractKg)} note={l.truckKg ? t("по фурам: {kg}", { kg: kgLabel(l.truckKg) }) : undefined} />
        <Kpi label="На складе" value={kgLabel(l.stockKg)} note={l.inTransitKg ? t("в пути: {kg}", { kg: kgLabel(l.inTransitKg) }) : undefined} />
        <Kpi label="Продано" value={kgLabel(l.soldKg)} note={t("можно продать: {kg}", { kg: kgLabel(l.availableKg) })} />
        <Kpi label="Долг покупателей" value={sum(l.debt)} tone={l.overdue > 0 ? "bad" : undefined} note={l.overdue ? t("просрочено: {sum}", { sum: sum(l.overdue) }) : undefined} />
        <Kpi label="Закупка, сум" value={l.purchaseUzs == null ? "—" : sum(l.purchaseUzs)}
          note={l.rate == null ? t("нет курса {currency}", { currency: l.currency }) : t("{price} за кг · курс {rate}{plan}", { price: money(l.pricePerKg, l.currency), rate: sum(l.rate), plan: l.rateFromPlan ? t(" (план)") : "" })} />
        <Kpi label="Логистика, сум" value={sum(l.logistics)} />
        <Kpi label="Себестоимость кг" value={l.costPerKg == null ? "—" : sum(l.costPerKg)} />
        <Kpi label="Выручка и валовая прибыль" value={sum(l.revenue)} note={l.gross == null ? undefined : t("валовая прибыль: {sum}", { sum: sum(l.gross) })} />
      </div>
      <Panel title="Фуры">
        {data.trucks.length === 0 ? (
          <p className="py-6 text-center text-sm text-ink-3">{t("Фур нет — пока считается вес по договору.")}</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[760px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Госномер")}</th>
                  <th className={numTh}>{t("Вес")}</th>
                  <th className={th}>{t("Отправлена")}</th>
                  <th className={th}>{t("Прибыла")}</th>
                  <th className={numTh}>{t("Фрахт")}</th>
                  <th className={numTh}>{t("Таможня")}</th>
                  <th className={numTh}>{t("Прочее")}</th>
                </tr>
              </thead>
              <tbody>
                {data.trucks.map((x) => (
                  <tr key={x.id}>
                    <td className={td}>{l.canEdit ? <button type="button" className="text-accent hover:underline" onClick={() => setTruck(x)}>{x.plate}</button> : x.plate}
                      {x.note && <div className="text-xs text-ink-3">{x.note}</div>}</td>
                    <td className={num}>{kgLabel(x.kg)}</td>
                    <td className={`${td} whitespace-nowrap`}>{dateLabel(x.departedOn)}</td>
                    <td className={`${td} whitespace-nowrap`}>{x.arrivedOn ? dateLabel(x.arrivedOn) : <span className="text-ink-3">{t("в пути")}</span>}</td>
                    <td className={num}>{x.freight ? sum(x.freight) : "—"}</td>
                    <td className={num}>{x.customs ? sum(x.customs) : "—"}</td>
                    <td className={num}>{x.otherCosts ? sum(x.otherCosts) : "—"}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Panel>
      <Panel title="Продажи покупателям">
        {data.sales.length === 0 ? (
          <p className="py-6 text-center text-sm text-ink-3">{t("Продаж нет. Продажа попадает в журнал продаж — оттуда долг и оплаты покупателя.")}</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[820px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Дата")}</th>
                  <th className={th}>{t("Покупатель")}</th>
                  <th className={numTh}>{t("Вес")}</th>
                  <th className={numTh}>{t("Цена за кг")}</th>
                  <th className={numTh}>{t("Сумма")}</th>
                  <th className={th}>{t("Срок оплаты")}</th>
                  <th className={numTh}>{t("Долг")}</th>
                </tr>
              </thead>
              <tbody>
                {data.sales.map((x) => (
                  <tr key={x.id}>
                    <td className={`${td} whitespace-nowrap`}>{dateLabel(x.date)}{x.documentNumber && <div className="text-xs text-ink-3">{x.documentNumber}</div>}</td>
                    <td className={td}><Link href={clientHref(x.client.id)} className="text-accent hover:underline">{x.client.name}</Link></td>
                    <td className={num}>{kgLabel(x.kg)}</td>
                    <td className={num}>{x.price == null ? "—" : sum(x.price)}</td>
                    <td className={num}>{sum(x.amount)}</td>
                    <td className={`${td} whitespace-nowrap ${x.overdue ? "text-bad" : ""}`}>{dateLabel(x.dueDate)}</td>
                    <td className={`${num} ${x.overdue ? "text-bad" : ""}`}>{x.debt ? sum(x.debt) : <span className="text-ok">{t("оплачено")}</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <p className="mt-2 text-xs text-ink-3">{t("Изменить или удалить продажу — в «CRM → Продажи»; оплаты покупателя — там же.")}</p>
      </Panel>
      {l.notes && <p className={`${card} whitespace-pre-line px-4 py-3 text-sm text-ink-2`}>{l.notes}</p>}
      <LotSheet open={editing} lot={l} form={form} onClose={() => setEditing(false)} />
      <TruckSheet lotId={l.id} truck={truck} onClose={() => setTruck(null)} />
      <LotSaleSheet open={selling} lot={l} onClose={() => setSelling(false)} />
    </div>
  );
}

function LotSheet({ open, lot, form, onClose }: { open: boolean; lot: LotRow | null; form: FormData; onClose: () => void }) {
  const t = useT();
  const router = useRouter();
  const empty = { product: "", supplier: "", country: "", contractNumber: "", directionId: "", managerId: "", currency: "USD", pricePerKg: "", exchangeRate: "", contractKg: "", orderedOn: todayIso(), closed: false, notes: "" };
  const [state, setState] = useState(empty);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (!open) return;
    setState(lot
      ? { product: lot.product, supplier: lot.supplier ?? "", country: lot.country ?? "", contractNumber: lot.contractNumber ?? "", directionId: lot.direction?.id ?? "",
          managerId: lot.manager?.id ?? "", currency: lot.currency, pricePerKg: String(lot.pricePerKg), exchangeRate: lot.rateFromPlan || lot.rate == null || lot.currency === "UZS" ? "" : String(lot.rate),
          contractKg: String(lot.contractKg), orderedOn: lot.orderedOn, closed: lot.closed, notes: lot.notes ?? "" }
      : { ...empty, managerId: defaultManager(form) ?? "", orderedOn: todayIso() });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, lot, form.userId]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([[t("Цена за кг"), state.pricePerKg], [t("Курс"), state.exchangeRate], [t("Вес по договору, кг"), state.contractKg]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const body = {
      product: state.product, supplier: orNull(state.supplier), country: orNull(state.country), contractNumber: orNull(state.contractNumber), directionId: state.directionId || null,
      managerId: state.managerId || null, currency: state.currency, pricePerKg: numOrNull(state.pricePerKg), exchangeRate: numOrNull(state.exchangeRate),
      contractKg: numOrNull(state.contractKg), orderedOn: state.orderedOn || null, closed: state.closed, notes: orNull(state.notes),
    };
    if (lot) await run(`crm/lots/${lot.id}`, json("PUT", body), onClose);
    else await run<{ id: string }>("crm/lots", json("POST", body), (r) => router.push(lotHref(r.id)));
  };
  return (
    <Sheet open={open} onClose={onClose} size="xl" title={lot ? t("Партия {n}", { n: lotNumber(lot.number) }) : t("Новая партия")} subtitle={lot?.product} footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Продукт" wide>
          <input className={input} value={state.product} onChange={(e) => set({ product: e.target.value })} placeholder={t("Тушка, МДМ, филе…")} required />
        </Field>
        <Field label="Поставщик">
          <input className={input} value={state.supplier} onChange={(e) => set({ supplier: e.target.value })} />
        </Field>
        <Field label="Страна">
          <input className={input} value={state.country} onChange={(e) => set({ country: e.target.value })} />
        </Field>
        <Field label="Номер договора">
          <input className={input} value={state.contractNumber} onChange={(e) => set({ contractNumber: e.target.value })} />
        </Field>
        <Field label="Дата договора">
          <input type="date" className={input} value={state.orderedOn} onChange={(e) => set({ orderedOn: e.target.value })} required />
        </Field>
        <Field label="Цена за кг">
          <div className="flex gap-2">
            <input className={input} inputMode="decimal" value={state.pricePerKg} onChange={(e) => set({ pricePerKg: e.target.value })} required />
            <select className={`${input} w-24`} value={state.currency} onChange={(e) => set({ currency: e.target.value })} aria-label={t("Валюта")}>
              {form.currencies.map((c) => <option key={c} value={c}>{c}</option>)}
            </select>
          </div>
        </Field>
        <Field label="Курс к суму" hint="пусто — курс плана из «Финансов»">
          <input className={input} inputMode="decimal" value={state.exchangeRate} disabled={state.currency === "UZS"} onChange={(e) => set({ exchangeRate: e.target.value })} />
        </Field>
        <Field label="Вес по договору, кг">
          <input className={input} inputMode="decimal" value={state.contractKg} onChange={(e) => set({ contractKg: e.target.value })} required />
        </Field>
        <Field label="Направление">
          <select className={input} value={state.directionId} onChange={(e) => set({ directionId: e.target.value })}>
            <option value="">{t("— не указано —")}</option>
            {options(form, "direction", state.directionId).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
          </select>
        </Field>
        <Field label="Ответственный">
          <select className={input} value={state.managerId} disabled={!form.manages} onChange={(e) => set({ managerId: e.target.value })}>
            <option value="">{t("— не указан —")}</option>
            {form.managers.map((m) => <option key={m.id} value={m.id}>{m.name}</option>)}
          </select>
        </Field>
        <Field label="Примечание" wide>
          <textarea className={area} rows={3} value={state.notes} onChange={(e) => set({ notes: e.target.value })} />
        </Field>
        {lot && (
          <label className="inline-flex items-center gap-2 text-sm text-ink-2 sm:col-span-2">
            <input type="checkbox" checked={state.closed} onChange={(e) => set({ closed: e.target.checked })} className="size-4 accent-[var(--color-accent)]" />
            {t("Партия закрыта (продана или списана)")}
          </label>
        )}
      </form>
    </Sheet>
  );
}

function TruckSheet({ lotId, truck, onClose }: { lotId: string; truck: LotTruck | "new" | null; onClose: () => void }) {
  const t = useT();
  const empty = { plate: "", kg: "", departedOn: todayIso(), arrivedOn: "", freight: "", customs: "", otherCosts: "", note: "" };
  const [state, setState] = useState(empty);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (truck === "new") setState({ ...empty, departedOn: todayIso() });
    else if (truck)
      setState({ plate: truck.plate, kg: String(truck.kg), departedOn: truck.departedOn ?? "", arrivedOn: truck.arrivedOn ?? "", freight: truck.freight ? String(truck.freight) : "",
        customs: truck.customs ? String(truck.customs) : "", otherCosts: truck.otherCosts ? String(truck.otherCosts) : "", note: truck.note ?? "" });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [truck]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([[t("Вес, кг"), state.kg], [t("Фрахт"), state.freight], [t("Таможня"), state.customs], [t("Прочее"), state.otherCosts]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const body = { plate: state.plate, kg: numOrNull(state.kg), departedOn: state.departedOn || null, arrivedOn: state.arrivedOn || null, freight: numOrNull(state.freight),
      customs: numOrNull(state.customs), otherCosts: numOrNull(state.otherCosts), note: orNull(state.note) };
    if (truck === "new") await run(`crm/lots/${lotId}/trucks`, json("POST", body), onClose);
    else if (truck) await run(`crm/lot-trucks/${truck.id}`, json("PUT", body), onClose);
  };
  const remove = async () => {
    if (truck && truck !== "new" && window.confirm(t("Удалить фуру?"))) await run(`crm/lot-trucks/${truck.id}`, json("DELETE"), onClose);
  };
  return (
    <Sheet open={truck !== null} onClose={onClose} title={t(truck === "new" ? "Новая фура" : "Фура")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose}
        extra={truck && truck !== "new" ? <button type="button" className="text-sm text-bad hover:underline" onClick={() => void remove()}>{t("Удалить")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Госномер">
          <input className={input} value={state.plate} onChange={(e) => set({ plate: e.target.value })} required />
        </Field>
        <Field label="Вес, кг">
          <input className={input} inputMode="decimal" value={state.kg} onChange={(e) => set({ kg: e.target.value })} required />
        </Field>
        <Field label="Отправлена">
          <input type="date" className={input} value={state.departedOn} onChange={(e) => set({ departedOn: e.target.value })} />
        </Field>
        <Field label="Прибыла" hint="пусто — в пути">
          <input type="date" className={input} value={state.arrivedOn} max={todayIso()} onChange={(e) => set({ arrivedOn: e.target.value })} />
        </Field>
        <Field label="Фрахт, сум">
          <input className={input} inputMode="decimal" value={state.freight} onChange={(e) => set({ freight: e.target.value })} />
        </Field>
        <Field label="Таможня, сум">
          <input className={input} inputMode="decimal" value={state.customs} onChange={(e) => set({ customs: e.target.value })} />
        </Field>
        <Field label="Прочие расходы, сум">
          <input className={input} inputMode="decimal" value={state.otherCosts} onChange={(e) => set({ otherCosts: e.target.value })} />
        </Field>
        <Field label="Примечание">
          <input className={input} value={state.note} onChange={(e) => set({ note: e.target.value })} />
        </Field>
      </form>
    </Sheet>
  );
}

function LotSaleSheet({ open, lot, onClose }: { open: boolean; lot: LotRow; onClose: () => void }) {
  const t = useT();
  const kgLabel = useKg();
  const [client, setClient] = useState<Ref | null>(null);
  const [state, setState] = useState({ date: todayIso(), kg: "", price: "", dueDate: "", documentNumber: "", notes: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setClient(null);
      setState({ date: todayIso(), kg: "", price: "", dueDate: "", documentNumber: "", notes: "" });
    }
  }, [open]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const amount = (numOrNull(state.kg) ?? 0) * (numOrNull(state.price) ?? 0);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!client) {
      setError(t("Выберите клиента."));
      return;
    }
    const bad = notNumber([[t("Вес, кг"), state.kg], [t("Цена за кг, сум"), state.price]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    await run(`crm/lots/${lot.id}/sales`, json("POST", { clientId: client.id, date: state.date || null, kg: numOrNull(state.kg), pricePerKg: numOrNull(state.price),
      dueDate: state.dueDate || null, documentNumber: orNull(state.documentNumber), notes: orNull(state.notes) }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Продать из партии {n}", { n: lotNumber(lot.number) })} subtitle={t("можно продать: {kg}", { kg: kgLabel(lot.availableKg) })}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Продать" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Покупатель" wide>
          <ClientPicker value={client} onChange={setClient} />
        </Field>
        <Field label="Дата отгрузки">
          <input type="date" className={input} value={state.date} onChange={(e) => set({ date: e.target.value })} required />
        </Field>
        <Field label="Срок оплаты" hint="пусто — отсрочка клиента">
          <input type="date" className={input} value={state.dueDate} min={state.date} onChange={(e) => set({ dueDate: e.target.value })} />
        </Field>
        <Field label="Вес, кг">
          <input className={input} inputMode="decimal" value={state.kg} onChange={(e) => set({ kg: e.target.value })} required />
        </Field>
        <Field label="Цена за кг, сум">
          <input className={input} inputMode="decimal" value={state.price} onChange={(e) => set({ price: e.target.value })} required />
        </Field>
        {amount > 0 && <p className="text-sm text-ink-2 sm:col-span-2">{t("Сумма продажи: {sum}", { sum: sum(amount) })}</p>}
        <Field label="Номер накладной">
          <input className={input} value={state.documentNumber} onChange={(e) => set({ documentNumber: e.target.value })} />
        </Field>
        <Field label="Примечание">
          <input className={input} value={state.notes} onChange={(e) => set({ notes: e.target.value })} />
        </Field>
      </form>
    </Sheet>
  );
}

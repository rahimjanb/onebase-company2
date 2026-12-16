"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useMemo, useState } from "react";
import { Ban, Copy, ExternalLink, FileDown, Plus, Send, Trash2, Undo2, Check, X } from "lucide-react";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, momentLabel, type FormData, type Page, type Ref, type StockItem } from "@/lib/crm";
import {
  calcQuote,
  currencies,
  lineSourceLabels,
  lineSources,
  qtyText,
  quoteStatusLabels,
  quoteStatuses,
  quoteStatusTone,
  sumText,
  type Currency,
  type LineSource,
  type Quote,
  type QuoteDraft,
  type QuoteEquipment,
  type QuoteRow,
  type QuoteSettings,
  type QuoteStatus,
} from "@/lib/quotes";
import { downloadQuotePdf, openQuotePdf } from "@/lib/quotePdfRender";
import { area, card, ClientPicker, Empty, Field, input, json, notNumber, numOrNull, Panel, primary, secondary, td, th, useCrmAction } from "./CrmKit";
import { FilterSelect, Pager, SearchBox, Toggle } from "./CrmLists";
import { StockItemPicker } from "./CrmSalesForms";

export function QuoteStatusBadge({ status, expired = false }: { status: QuoteStatus; expired?: boolean }) {
  const t = useT();
  return (
    <span className={`inline-flex whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${expired ? "bg-warn-soft text-warn" : quoteStatusTone[status]}`}>
      {expired ? t("Срок истёк") : t(quoteStatusLabels[status])}
    </span>
  );
}

const sum = (value: number) => sumText(value).replace(/ /g, " ");

// ---------- Список ----------

/** «CRM → КП»: поиск по номеру, клиенту, оборудованию и позициям; статус, свои. */
export function QuotesView({ data, form }: { data: Page<QuoteRow>; form: FormData }) {
  const t = useT();
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Номер, клиент, оборудование, артикул" />
        <FilterSelect name="status" label="Статус" all="Все статусы" items={quoteStatuses.map((s) => ({ value: s, label: t(quoteStatusLabels[s]) }))} />
        {form.manages && <FilterSelect name="manager" label="Менеджер" all="Все менеджеры" items={form.managers.map((m) => ({ value: m.id, label: m.name }))} />}
        <Toggle name="mine" label="Мои" />
      </div>
      <div className={`${card} overflow-x-auto`}>
        {data.items.length === 0 ? (
          <Empty text="КП пока нет." />
        ) : (
          <table className="w-full min-w-[760px]">
            <thead>
              <tr>
                <th className={th}>{t("№")}</th>
                <th className={th}>{t("Дата")}</th>
                <th className={th}>{t("Клиент")}</th>
                <th className={th}>{t("Оборудование")}</th>
                <th className={`${th} text-right`}>{t("Итого с НДС, сум")}</th>
                <th className={th}>{t("Действительно до")}</th>
                <th className={th}>{t("Статус")}</th>
                <th className={th}>{t("Менеджер")}</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((q) => (
                <tr key={q.id} className="hover:bg-muted/50">
                  <td className={td}>
                    <Link href={`/crm/quotes/${q.id}`} className="font-medium text-accent hover:underline">
                      {q.number}
                    </Link>
                  </td>
                  <td className={td}>{dateLabel(q.date)}</td>
                  <td className={td}>
                    <Link href={`/crm/clients/${q.client.id}`} className="hover:text-accent">
                      {q.client.name}
                    </Link>
                  </td>
                  <td className={`${td} text-ink-2`}>{q.equipmentText ?? "—"}</td>
                  <td className={`${td} text-right tabular-nums`}>{sum(q.total)}</td>
                  <td className={td}>{dateLabel(q.validUntil)}</td>
                  <td className={td}>
                    <QuoteStatusBadge status={q.status} expired={q.expired} />
                  </td>
                  <td className={`${td} text-ink-2`}>{q.manager?.name ?? "—"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
    </div>
  );
}

/** КП клиента в его карточке: последние, ссылка на все и «Новое КП». */
export function ClientQuotesPanel({ client }: { client: Ref }) {
  const t = useT();
  const [items, setItems] = useState<QuoteRow[] | null>(null);
  useEffect(() => {
    let stale = false;
    bff<Page<QuoteRow>>(`crm/quotes?client=${client.id}&pageSize=5`)
      .then((page) => !stale && setItems(page.items))
      .catch(() => !stale && setItems([]));
    return () => {
      stale = true;
    };
  }, [client.id]);
  return (
    <Panel
      title="Коммерческие предложения"
      action={
        <Link href={`/crm/quotes/new?client=${client.id}`} className={secondary}>
          <Plus className="size-4" aria-hidden /> {t("Новое КП")}
        </Link>
      }>
      {items === null ? (
        <p className="text-sm text-ink-3">{t("Загрузка…")}</p>
      ) : items.length === 0 ? (
        <Empty text="КП клиенту ещё не выставляли." />
      ) : (
        <ul className="divide-y divide-line">
          {items.map((q) => (
            <li key={q.id} className="flex flex-wrap items-center gap-2 py-2 text-sm">
              <Link href={`/crm/quotes/${q.id}`} className="font-medium text-accent hover:underline">
                {t("КП № {n}", { n: q.number })}
              </Link>
              <span className="text-ink-3">{dateLabel(q.date)}</span>
              <span className="min-w-0 flex-1 truncate text-ink-2">{q.equipmentText}</span>
              <span className="tabular-nums">{sum(q.total)}</span>
              <QuoteStatusBadge status={q.status} expired={q.expired} />
            </li>
          ))}
          <li className="pt-2 text-sm">
            <Link href={`/crm/quotes?client=${client.id}`} className="text-accent hover:underline">
              {t("Все КП клиента")}
            </Link>
          </li>
        </ul>
      )}
    </Panel>
  );
}

// ---------- Редактор ----------

type LineState = {
  key: string;
  source: LineSource;
  itemId: string | null;
  sku: string | null;
  available: number | null;
  article: string;
  name: string;
  quantity: string;
  unit: string;
  unitCost: string;
  costCurrency: Currency;
  margin: string;
  price: string;
};

type State = {
  client: Ref | null;
  number: string;
  date: string;
  validUntil: string;
  buyerName: string;
  buyerCity: string;
  equipmentId: string | null;
  equipmentText: string;
  vat: string;
  margin: string;
  duty: string;
  roundTo: string;
  eur: string;
  usd: string;
  overhead: string;
  overheadCurrency: Currency;
  paymentTerms: string;
  deliveryTime: string;
  deliveryTerms: string;
  notes: string;
  reason: string;
  lines: LineState[];
};

const text = (value: number | null | undefined) => (value === null || value === undefined ? "" : String(value).replace(".", ","));
let seq = 0;
const key = () => `l${++seq}`;

function blankLine(source: LineSource): LineState {
  return {
    key: key(),
    source,
    itemId: null,
    sku: null,
    available: null,
    article: "",
    name: source === "Manual" ? "Выезд инженера" : "",
    quantity: "1",
    unit: source === "Manual" ? "ч" : "шт.",
    unitCost: "",
    costCurrency: source === "Order" ? "EUR" : "UZS",
    margin: "",
    price: "",
  };
}

function fromQuote(q: Quote): State {
  return {
    client: q.client,
    number: q.number,
    date: q.date,
    validUntil: q.validUntil,
    buyerName: q.buyerName,
    buyerCity: q.buyerCity ?? "",
    equipmentId: q.equipmentId,
    equipmentText: q.equipmentText ?? "",
    vat: text(q.vatPercent),
    margin: text(q.marginPercent),
    duty: text(q.dutyPercent),
    roundTo: text(q.roundTo),
    eur: text(q.eurRate),
    usd: text(q.usdRate),
    overhead: q.orderOverhead ? text(q.orderOverhead) : "",
    overheadCurrency: q.overheadCurrency,
    paymentTerms: q.paymentTerms ?? "",
    deliveryTime: q.deliveryTime ?? "",
    deliveryTerms: q.deliveryTerms ?? "",
    notes: q.notes ?? "",
    reason: "",
    lines: q.lines.map((l) => ({
      key: key(),
      source: l.source,
      itemId: l.itemId,
      sku: l.sku,
      available: null,
      article: l.article ?? "",
      name: l.name,
      quantity: text(l.quantity),
      unit: l.unit,
      unitCost: text(l.unitCost),
      costCurrency: l.costCurrency,
      margin: text(l.marginPercent),
      price: text(l.priceOverride),
    })),
  };
}

function fromDraft(d: QuoteDraft): State {
  const s = d.settings;
  const equipment = d.equipment[0] ?? null;
  return {
    client: d.client,
    number: "",
    date: d.date,
    validUntil: d.validUntil,
    buyerName: d.buyerName ?? "",
    buyerCity: d.buyerCity ?? "",
    equipmentId: equipment?.id ?? null,
    equipmentText: equipment?.text ?? "",
    vat: text(s.vatPercent),
    margin: text(s.marginPercent),
    duty: text(s.dutyPercent),
    roundTo: text(s.roundTo),
    eur: text(s.eurRate),
    usd: text(s.usdRate),
    overhead: "",
    overheadCurrency: "EUR",
    paymentTerms: s.paymentTerms ?? "",
    deliveryTime: s.deliveryTime ?? "",
    deliveryTerms: s.deliveryTerms ?? "",
    notes: "",
    reason: "",
    lines: [],
  };
}

const n = (value: string) => numOrNull(value);

/** Форма для сравнения с сохранённым КП: без ключей строк, остатка со склада и причины правки. */
const snapshot = (s: State) => JSON.stringify({ ...s, reason: "", lines: s.lines.map((l) => ({ ...l, key: "", available: null })) });

/**
 * КП: покупатель и оборудование, параметры цены, позиции «в наличии», «под заказ» и работы с пересчётом на лету (как на сервере), итоги,
 * условия, статус и журнал исправлений. Черновик правится свободно, выставленное — с причиной; удаления нет — отмена с причиной.
 */
export function QuoteEditor({ quote, draft }: { quote: Quote | null; draft: QuoteDraft | null }) {
  const t = useT();
  const router = useRouter();
  const [state, setState] = useState<State>(() => (quote ? fromQuote(quote) : fromDraft(draft!)));
  const [equipment, setEquipment] = useState<QuoteEquipment[]>(draft?.equipment ?? []);
  const [picking, setPicking] = useState(false);
  const [cancelReason, setCancelReason] = useState("");
  const [statusReason, setStatusReason] = useState("");
  const [run, busy, error, setError] = useCrmAction();
  const [pdfBusy, setPdfBusy] = useState(false);
  const [pdfError, setPdfError] = useState<string | null>(null);
  const editable = quote ? quote.canEdit : true;
  const issued = quote !== null && quote.status !== "Draft";
  const set = (patch: Partial<State>) => setState((s) => ({ ...s, ...patch }));
  const setLine = (k: string, patch: Partial<LineState>) => setState((s) => ({ ...s, lines: s.lines.map((l) => (l.key === k ? { ...l, ...patch } : l)) }));

  useEffect(() => {
    if (quote) setState(fromQuote(quote));
  }, [quote]);

  const clientId = state.client?.id ?? null;
  useEffect(() => {
    if (!clientId || (draft && draft.client?.id === clientId)) return;
    let stale = false;
    bff<QuoteEquipment[]>(`crm/quotes/equipment?client=${clientId}`)
      .then((list) => !stale && setEquipment(list))
      .catch(() => !stale && setEquipment([]));
    return () => {
      stale = true;
    };
  }, [clientId, draft]);

  const calc = useMemo(
    () =>
      calcQuote(
        {
          marginPercent: n(state.margin) ?? 0,
          dutyPercent: n(state.duty) ?? 0,
          roundTo: n(state.roundTo) ?? 0,
          vatPercent: n(state.vat) ?? 0,
          eurRate: n(state.eur),
          usdRate: n(state.usd),
          orderOverhead: n(state.overhead) ?? 0,
          overheadCurrency: state.overheadCurrency,
        },
        state.lines.map((l) => ({
          source: l.source,
          quantity: n(l.quantity) ?? 0,
          unitCost: n(l.unitCost),
          costCurrency: l.costCurrency,
          marginPercent: n(l.margin),
          priceOverride: n(l.price),
        })),
      ),
    [state],
  );

  const pickItem = (item: StockItem) => {
    setPicking(false);
    setState((s) => ({
      ...s,
      lines: [
        ...s.lines,
        {
          ...blankLine("Stock"),
          itemId: item.id,
          sku: item.sku,
          available: item.available,
          article: item.sku,
          name: item.name,
          unit: item.unit,
          unitCost: text(item.unitCost ?? null),
        },
      ],
    }));
  };

  const applyMarginToAll = () => setState((s) => ({ ...s, lines: s.lines.map((l) => ({ ...l, margin: "", price: "" })) }));

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([
      ["НДС", state.vat],
      ["Маржа", state.margin],
      ["Пошлина", state.duty],
      ["Округление", state.roundTo],
      ["Курс EUR", state.eur],
      ["Курс USD", state.usd],
      ["Сертификат и логистика", state.overhead],
      ...state.lines.flatMap((l, i): [string, string][] => [
        [`Строка ${i + 1}: количество`, l.quantity],
        [`Строка ${i + 1}: закупка`, l.unitCost],
        [`Строка ${i + 1}: маржа`, l.margin],
        [`Строка ${i + 1}: цена`, l.price],
      ]),
    ]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    if (!state.client) {
      setError(t("Выберите клиента."));
      return;
    }
    const body = {
      clientId: state.client.id,
      equipmentId: state.equipmentId,
      number: state.number.trim() || null,
      date: state.date,
      validUntil: state.validUntil,
      buyerName: state.buyerName,
      buyerCity: state.buyerCity,
      equipmentText: state.equipmentText,
      vatPercent: n(state.vat),
      marginPercent: n(state.margin),
      dutyPercent: n(state.duty),
      roundTo: n(state.roundTo),
      eurRate: n(state.eur),
      usdRate: n(state.usd),
      orderOverhead: n(state.overhead),
      overheadCurrency: state.overheadCurrency,
      paymentTerms: state.paymentTerms,
      deliveryTime: state.deliveryTime,
      deliveryTerms: state.deliveryTerms,
      notes: state.notes,
      reason: state.reason.trim() || null,
      lines: state.lines.map((l) => ({
        itemId: l.itemId,
        source: l.source,
        article: l.article,
        name: l.name,
        quantity: n(l.quantity),
        unit: l.unit,
        unitCost: n(l.unitCost),
        costCurrency: l.costCurrency,
        marginPercent: n(l.margin),
        priceOverride: n(l.price),
      })),
    };
    if (quote) void run(`crm/quotes/${quote.id}`, json("PUT", body), () => set({ reason: "" }));
    else void run<{ id: string }>("crm/quotes", json("POST", body), (r) => router.push(`/crm/quotes/${r.id}`));
  };

  // PDF — из сохранённого КП (суммы и реквизиты с сервера), поэтому при несохранённых правках кнопки недоступны.
  const savedSnapshot = useMemo(() => (quote ? snapshot(fromQuote(quote)) : null), [quote]);
  const unsaved = savedSnapshot !== null && snapshot(state) !== savedSnapshot;
  const noSupplier = quote !== null && !quote.supplier.name?.trim();
  const pdfBlocked = unsaved ? t("Сначала сохраните изменения: в PDF попадает сохранённое КП.") : noSupplier ? t("Заполните реквизиты поставщика: CRM → Настройки → «Коммерческие предложения (КП)».") : null;
  const pdf = async (open: boolean) => {
    if (!quote) return;
    // Вкладку — сразу по нажатию, до загрузки pdfmake: иначе браузер посчитает её всплывающим окном и заблокирует.
    const win = open ? window.open("", "_blank") : null;
    if (open && !win) {
      setPdfError(t("Браузер заблокировал новую вкладку. Разрешите всплывающие окна для этого сайта или нажмите «Скачать PDF»."));
      return;
    }
    setPdfBusy(true);
    setPdfError(null);
    try {
      if (win) await openQuotePdf(quote, win);
      else await downloadQuotePdf(quote);
    } catch (e) {
      win?.close();
      setPdfError(t("Не удалось сформировать PDF: {error}", { error: e instanceof Error ? e.message : String(e) }));
    } finally {
      setPdfBusy(false);
    }
  };

  const status = (target: QuoteStatus, reason?: string) => quote && void run(`crm/quotes/${quote.id}/status`, json("POST", { status: target, reason: reason ?? null }), () => setStatusReason(""));

  return (
    <form onSubmit={submit} className="space-y-4">
      {quote && (
        <div className="flex flex-wrap items-center gap-2">
          <QuoteStatusBadge status={quote.status} />
          {quote.copiedFrom && (
            <Link href={`/crm/quotes/${quote.copiedFrom.id}`} className="text-sm text-ink-3 hover:text-accent">
              {t("копия КП № {n}", { n: quote.copiedFrom.name })}
            </Link>
          )}
          {quote.status === "Cancelled" && (
            <span className="text-sm text-bad">
              {t("Отменено {when}: {reason}", { when: momentLabel(quote.cancelledAt), reason: quote.cancelReason ?? "" })}
            </span>
          )}
          <div className="ml-auto flex flex-wrap gap-2">
            {quote.canEdit && quote.status === "Draft" && (
              <button type="button" disabled={busy} onClick={() => status("Sent")} className={secondary}>
                <Send className="size-4" aria-hidden /> {t("Выставлено клиенту")}
              </button>
            )}
            {quote.canEdit && quote.status === "Sent" && (
              <>
                <button type="button" disabled={busy} onClick={() => status("Accepted")} className={secondary}>
                  <Check className="size-4" aria-hidden /> {t("Принято")}
                </button>
                <button type="button" disabled={busy || !statusReason.trim()} onClick={() => status("Rejected", statusReason)} className={secondary}
                  title={t("Укажите причину отказа")}>
                  <X className="size-4" aria-hidden /> {t("Отказ")}
                </button>
              </>
            )}
            {quote.canEdit && issued && (
              <button type="button" disabled={busy || !statusReason.trim()} onClick={() => status("Draft", statusReason)} className={secondary}
                title={t("Укажите причину возврата")}>
                <Undo2 className="size-4" aria-hidden /> {t("В черновик")}
              </button>
            )}
            <button type="button" disabled={pdfBusy || pdfBlocked !== null} onClick={() => void pdf(false)} className={secondary} title={pdfBlocked ?? undefined}>
              <FileDown className="size-4" aria-hidden /> {pdfBusy ? t("Готовим PDF…") : t("Скачать PDF")}
            </button>
            <button type="button" disabled={pdfBusy || pdfBlocked !== null} onClick={() => void pdf(true)} className={secondary} title={pdfBlocked ?? t("Открыть в новой вкладке: просмотр и печать")}>
              <ExternalLink className="size-4" aria-hidden /> {t("Открыть PDF")}
            </button>
            <button type="button" disabled={busy} onClick={() => void run<{ id: string }>(`crm/quotes/${quote.id}/copy`, json("POST"), (r) => router.push(`/crm/quotes/${r.id}`))}
              className={secondary}>
              <Copy className="size-4" aria-hidden /> {t("Копия")}
            </button>
          </div>
          {pdfBlocked && <p className="basis-full text-right text-xs text-ink-3">{pdfBlocked}</p>}
          {pdfError && (
            <div className="basis-full">
              <ErrorNote text={pdfError} />
            </div>
          )}
          {quote.canEdit && (quote.status === "Sent" || issued) && (
            <input value={statusReason} onChange={(e) => setStatusReason(e.target.value)} className={`${input} basis-full sm:basis-auto sm:max-w-md`} maxLength={1000}
              placeholder={t("Причина отказа или возврата в черновик")} />
          )}
        </div>
      )}

      <div className="grid gap-4 lg:grid-cols-2">
        <Panel title="Покупатель">
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Клиент" wide>
              {quote ? (
                <Link href={`/crm/clients/${quote.client.id}`} className={`${input} flex items-center text-accent`}>
                  {quote.client.name}
                </Link>
              ) : (
                <ClientPicker
                  value={state.client}
                  onChange={(c) => set({ client: c, buyerName: c?.name ?? "", equipmentId: null, equipmentText: "" })}
                />
              )}
            </Field>
            <Field label="Покупатель в КП">
              <input value={state.buyerName} onChange={(e) => set({ buyerName: e.target.value })} className={input} maxLength={300} disabled={!editable} />
            </Field>
            <Field label="Город">
              <input value={state.buyerCity} onChange={(e) => set({ buyerCity: e.target.value })} className={input} maxLength={300} placeholder="г. Ташкент" disabled={!editable} />
            </Field>
            <Field label="Оборудование клиента" wide>
              <select
                value={state.equipmentId ?? ""}
                disabled={!editable}
                onChange={(e) => {
                  const found = equipment.find((x) => x.id === e.target.value) ?? null;
                  set({ equipmentId: found?.id ?? null, equipmentText: found?.text ?? state.equipmentText });
                }}
                className={input}>
                <option value="">{t("Не выбрано")}</option>
                {equipment.map((x) => (
                  <option key={x.id} value={x.id}>
                    {x.text}
                    {x.warrantyUntil ? ` · ${t("гарантия до {d}", { d: dateLabel(x.warrantyUntil) })}` : ""}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Оборудование в КП" wide hint="Печатается после «Оборудование:».">
              <input value={state.equipmentText} onChange={(e) => set({ equipmentText: e.target.value })} className={input} maxLength={500} disabled={!editable} />
            </Field>
          </div>
        </Panel>

        <Panel title="КП">
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Номер" hint={quote ? undefined : "Пусто — следующий за день"}>
              <input value={state.number} onChange={(e) => set({ number: e.target.value })} className={input} maxLength={32} placeholder={draft?.number} disabled={!editable} />
            </Field>
            <Field label="Дата">
              <input type="date" value={state.date} onChange={(e) => set({ date: e.target.value })} className={input} disabled={!editable} />
            </Field>
            <Field label="Действительно до">
              <input type="date" value={state.validUntil} onChange={(e) => set({ validUntil: e.target.value })} className={input} disabled={!editable} />
            </Field>
            <Field label="Маржа КП, %" hint="Цена = себестоимость ÷ (1 − маржа)">
              <input value={state.margin} onChange={(e) => set({ margin: e.target.value })} className={input} inputMode="decimal" disabled={!editable} />
            </Field>
            <Field label="НДС, %">
              <input value={state.vat} onChange={(e) => set({ vat: e.target.value })} className={input} inputMode="decimal" disabled={!editable} />
            </Field>
            <Field label="Пошлина под заказ, %">
              <input value={state.duty} onChange={(e) => set({ duty: e.target.value })} className={input} inputMode="decimal" disabled={!editable} />
            </Field>
            <Field label="Курс EUR, сум" hint="На дату КП">
              <input value={state.eur} onChange={(e) => set({ eur: e.target.value })} className={input} inputMode="decimal" disabled={!editable} />
            </Field>
            <Field label="Курс USD, сум">
              <input value={state.usd} onChange={(e) => set({ usd: e.target.value })} className={input} inputMode="decimal" disabled={!editable} />
            </Field>
            <Field label="Округление цены, сум" hint="Вверх; 0 — без округления">
              <input value={state.roundTo} onChange={(e) => set({ roundTo: e.target.value })} className={input} inputMode="decimal" disabled={!editable} />
            </Field>
            <Field label="Сертификат и логистика" wide hint="Делятся на позиции под заказ пропорционально закупке">
              <div className="flex gap-2">
                <input value={state.overhead} onChange={(e) => set({ overhead: e.target.value })} className={input} inputMode="decimal" disabled={!editable} />
                <select value={state.overheadCurrency} onChange={(e) => set({ overheadCurrency: e.target.value as Currency })} className={`${input} w-24`} disabled={!editable}>
                  {currencies.map((c) => (
                    <option key={c}>{c}</option>
                  ))}
                </select>
              </div>
            </Field>
          </div>
        </Panel>
      </div>

      <Panel
        title="Спецификация цен"
        action={
          editable && state.lines.length > 0 ? (
            <button type="button" onClick={applyMarginToAll} className="text-xs text-ink-3 hover:text-accent">
              {t("Маржу КП — всем строкам")}
            </button>
          ) : undefined
        }>
        {state.lines.length === 0 && <Empty text="Добавьте позиции: со склада, под заказ или работу." />}
        <ol className="space-y-3">
          {state.lines.map((l, i) => {
            const r = calc.lines[i];
            const lineError = calc.errors[i];
            return (
              <li key={l.key} className="rounded-lg border border-line p-3">
                <div className="grid gap-2 sm:grid-cols-12">
                  <div className="flex items-center gap-2 sm:col-span-2">
                    <span className="w-5 text-sm text-ink-3">{i + 1}</span>
                    <select value={l.source} onChange={(e) => setLine(l.key, { source: e.target.value as LineSource })} className={input} disabled={!editable}
                      aria-label={t("Откуда")}>
                      {lineSources.map((s) => (
                        <option key={s} value={s}>
                          {t(lineSourceLabels[s])}
                        </option>
                      ))}
                    </select>
                  </div>
                  <input value={l.article} onChange={(e) => setLine(l.key, { article: e.target.value })} className={`${input} sm:col-span-2`} maxLength={100}
                    placeholder={t("Артикул")} aria-label={t("Артикул")} disabled={!editable} />
                  <input value={l.name} onChange={(e) => setLine(l.key, { name: e.target.value })} className={`${input} sm:col-span-5`} maxLength={500}
                    placeholder={t("Наименование")} aria-label={t("Наименование")} disabled={!editable} />
                  <input value={l.quantity} onChange={(e) => setLine(l.key, { quantity: e.target.value })} className={`${input} sm:col-span-1`} inputMode="decimal"
                    aria-label={t("Количество")} title={t("Количество")} disabled={!editable} />
                  <input value={l.unit} onChange={(e) => setLine(l.key, { unit: e.target.value })} className={`${input} sm:col-span-1`} maxLength={16}
                    aria-label={t("Единица")} title={t("Единица")} disabled={!editable} />
                  {editable && (
                    <button type="button" onClick={() => setState((s) => ({ ...s, lines: s.lines.filter((x) => x.key !== l.key) }))}
                      className="inline-flex h-10 items-center justify-center rounded-lg text-ink-3 hover:bg-muted hover:text-bad sm:col-span-1" aria-label={t("Убрать строку")}>
                      <Trash2 className="size-4" aria-hidden />
                    </button>
                  )}
                </div>
                <div className="mt-2 grid gap-2 sm:grid-cols-12">
                  <div className="flex gap-2 sm:col-span-3">
                    <input value={l.unitCost} onChange={(e) => setLine(l.key, { unitCost: e.target.value })} className={input} inputMode="decimal"
                      placeholder={t("Закупка за ед.")} aria-label={t("Закупка за ед.")} disabled={!editable} />
                    <select value={l.costCurrency} onChange={(e) => setLine(l.key, { costCurrency: e.target.value as Currency })} className={`${input} w-24`}
                      aria-label={t("Валюта закупки")} disabled={!editable}>
                      {currencies.map((c) => (
                        <option key={c}>{c}</option>
                      ))}
                    </select>
                  </div>
                  <input value={l.margin} onChange={(e) => setLine(l.key, { margin: e.target.value })} className={`${input} sm:col-span-2`} inputMode="decimal"
                    placeholder={t("Маржа {m} %", { m: state.margin || "0" })} aria-label={t("Маржа строки, %")} disabled={!editable} />
                  <input value={l.price} onChange={(e) => setLine(l.key, { price: e.target.value })} className={`${input} sm:col-span-2`} inputMode="decimal"
                    placeholder={t("Цена вручную")} aria-label={t("Цена вручную, сум")} disabled={!editable} />
                  <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-sm sm:col-span-5 sm:justify-end">
                    {lineError ? (
                      <span className="text-bad">{t(lineError)}</span>
                    ) : r ? (
                      <>
                        {r.landedCost !== null && (
                          <span className="text-ink-3" title={t("Себестоимость единицы: закупка по курсу, под заказ — с долей сертификата и логистики и пошлиной")}>
                            {t("себест. {v}", { v: sum(r.landedCost) })}
                          </span>
                        )}
                        <span>{t("цена {v}", { v: sum(r.price) })}</span>
                        <span className="font-semibold">{sum(r.amount)}</span>
                        {r.margin !== null && <span className={r.margin < 0 ? "text-bad" : "text-ink-3"}>{t("маржа {m} %", { m: qtyText(r.margin) })}</span>}
                      </>
                    ) : null}
                    {l.available !== null && l.source === "Stock" && (
                      <span className={l.available >= (n(l.quantity) ?? 0) ? "text-ink-3" : "text-bad"}>{t("на складе {n}", { n: qtyText(l.available) })}</span>
                    )}
                  </div>
                </div>
              </li>
            );
          })}
        </ol>
        {editable && (
          <div className="mt-3 space-y-2">
            <div className="flex flex-wrap gap-2">
              <button type="button" onClick={() => setPicking((v) => !v)} className={secondary}>
                <Plus className="size-4" aria-hidden /> {t("Со склада")}
              </button>
              <button type="button" onClick={() => set({ lines: [...state.lines, blankLine("Order")] })} className={secondary}>
                <Plus className="size-4" aria-hidden /> {t("Под заказ")}
              </button>
              <button type="button" onClick={() => set({ lines: [...state.lines, blankLine("Manual")] })} className={secondary}>
                <Plus className="size-4" aria-hidden /> {t("Работа, услуга")}
              </button>
            </div>
            {picking && <StockItemPicker onPick={pickItem} />}
          </div>
        )}
        {calc.error && <p className="mt-3 text-sm text-bad">{t(calc.error)}</p>}
        <dl className="mt-4 ml-auto max-w-sm space-y-1 text-sm">
          <div className="flex justify-between">
            <dt className="text-ink-3">{t("Сумма без НДС")}</dt>
            <dd className="tabular-nums">{sum(calc.subtotal)}</dd>
          </div>
          <div className="flex justify-between">
            <dt className="text-ink-3">{t("НДС {p} %", { p: state.vat || "0" })}</dt>
            <dd className="tabular-nums">{sum(calc.vatAmount)}</dd>
          </div>
          <div className="flex justify-between font-semibold">
            <dt>{t("Итого с НДС")}</dt>
            <dd className="tabular-nums">{t("{v} сум", { v: sum(calc.total) })}</dd>
          </div>
          {calc.margin !== null && (
            <div className="flex justify-between text-ink-3">
              <dt>{t("Себестоимость · маржа")}</dt>
              <dd className="tabular-nums">
                {sum(calc.costTotal)} · {qtyText(calc.margin)} %
              </dd>
            </div>
          )}
        </dl>
      </Panel>

      <Panel title="Условия">
        <div className="grid gap-3 sm:grid-cols-3">
          <Field label="Условия оплаты">
            <input value={state.paymentTerms} onChange={(e) => set({ paymentTerms: e.target.value })} className={input} maxLength={500} disabled={!editable} />
          </Field>
          <Field label="Срок поставки">
            <input value={state.deliveryTime} onChange={(e) => set({ deliveryTime: e.target.value })} className={input} maxLength={500} disabled={!editable} />
          </Field>
          <Field label="Условия поставки">
            <input value={state.deliveryTerms} onChange={(e) => set({ deliveryTerms: e.target.value })} className={input} maxLength={500} disabled={!editable} />
          </Field>
          <label className="block sm:col-span-3">
            <span className="mb-1 block text-xs font-medium text-ink-2">{t("Заметка для своих (в КП не печатается)")}</span>
            <textarea value={state.notes} onChange={(e) => set({ notes: e.target.value })} className={area} maxLength={2000} disabled={!editable} />
          </label>
        </div>
      </Panel>

      {editable && (
        <div className="space-y-3">
          {issued && (
            <Field label="Причина исправления" hint="КП уже выставлено: изменения попадут в журнал «было → стало».">
              <input value={state.reason} onChange={(e) => set({ reason: e.target.value })} className={input} maxLength={1000} />
            </Field>
          )}
          <ErrorNote text={error} />
          <div className="flex flex-wrap items-center gap-2">
            <button type="submit" disabled={busy || (issued && !state.reason.trim())} className={primary}>
              {t(quote ? "Сохранить" : "Создать КП")}
            </button>
            {quote && quote.status !== "Cancelled" && (
              <span className="ml-auto flex flex-wrap items-center gap-2">
                <input value={cancelReason} onChange={(e) => setCancelReason(e.target.value)} className={`${input} w-64`} maxLength={1000} placeholder={t("Причина отмены")} />
                <button type="button" disabled={busy || !cancelReason.trim()}
                  onClick={() => {
                    if (window.confirm(t("Отменить КП № {n}? Оно останется в списке с пометкой «Отменено».", { n: quote.number })))
                      void run(`crm/quotes/${quote.id}/cancel`, json("POST", { reason: cancelReason }), () => setCancelReason(""));
                  }}
                  className={secondary}>
                  <Ban className="size-4" aria-hidden /> {t("Отменить КП")}
                </button>
              </span>
            )}
          </div>
        </div>
      )}
      {!editable && <ErrorNote text={error} />}

      {quote && quote.changes.length > 0 && (
        <Panel title="Журнал исправлений">
          <ul className="divide-y divide-line text-sm">
            {quote.changes.map((c) => (
              <li key={c.id} className="py-2">
                <span className="text-ink-3">{momentLabel(c.at)}</span> · {c.actor?.name ?? "—"} · {t(changeLabels[c.action] ?? c.action)}: {c.reason}
              </li>
            ))}
          </ul>
        </Panel>
      )}
      {quote && (
        <p className="text-xs text-ink-3">
          {t("Создал {who} {when}", { who: quote.createdBy?.name ?? "—", when: momentLabel(quote.createdAt) })}
          {quote.sentAt ? ` · ${t("выставлено {when}", { when: momentLabel(quote.sentAt) })}` : ""}
        </p>
      )}
    </form>
  );
}

const changeLabels: Record<string, string> = { update: "исправление", status: "статус", cancel: "отмена" };

// ---------- Настройки КП ----------

type SettingsState = Record<
  | "supplierName"
  | "inn"
  | "legalAddress"
  | "bankAccount"
  | "bankName"
  | "mfo"
  | "officeAddress"
  | "phone"
  | "email"
  | "website"
  | "signerName"
  | "signerTitle"
  | "accentColor"
  | "vat"
  | "margin"
  | "duty"
  | "roundTo"
  | "paymentTerms"
  | "deliveryTime"
  | "deliveryTerms"
  | "validDays",
  string
> & { logo: string | null };

function settingsState(s: QuoteSettings): SettingsState {
  const p = s.supplier;
  return {
    supplierName: p.name ?? "",
    inn: p.inn ?? "",
    legalAddress: p.legalAddress ?? "",
    bankAccount: p.bankAccount ?? "",
    bankName: p.bankName ?? "",
    mfo: p.mfo ?? "",
    officeAddress: p.officeAddress ?? "",
    phone: p.phone ?? "",
    email: p.email ?? "",
    website: p.website ?? "",
    signerName: p.signerName ?? "",
    signerTitle: p.signerTitle ?? "",
    accentColor: p.accentColor,
    logo: p.logo,
    vat: text(s.vatPercent),
    margin: text(s.marginPercent),
    duty: text(s.dutyPercent),
    roundTo: text(s.roundTo),
    paymentTerms: s.paymentTerms ?? "",
    deliveryTime: s.deliveryTime ?? "",
    deliveryTerms: s.deliveryTerms ?? "",
    validDays: s.validDays ? String(s.validDays) : "",
  };
}

const supplierFields: [keyof SettingsState, string, string?][] = [
  ["supplierName", "Поставщик", "ООО «…»"],
  ["inn", "ИНН"],
  ["legalAddress", "Юридический адрес"],
  ["officeAddress", "Адрес офиса"],
  ["bankAccount", "Расчётный счёт"],
  ["bankName", "Банк"],
  ["mfo", "МФО"],
  ["phone", "Телефон"],
  ["email", "Почта"],
  ["website", "Сайт"],
  ["signerName", "Кто подписывает", "Иванов И. И."],
  ["signerTitle", "Должность", "Директор"],
];

/** «CRM → Настройки → КП» (руководитель продаж): реквизиты для шапки, блока «Поставщик», подписи и подвала; логотип; значения по умолчанию. */
export function QuoteSettingsPanel({ settings }: { settings: QuoteSettings }) {
  const t = useT();
  const [state, setState] = useState(() => settingsState(settings));
  const [run, busy, error, setError] = useCrmAction();
  const [saved, setSaved] = useState(false);
  const set = (patch: Partial<SettingsState>) => {
    setSaved(false);
    setState((s) => ({ ...s, ...patch }));
  };
  const pickLogo = (file: File | undefined) => {
    if (!file) return;
    if (!/^image\/(png|jpeg)$/.test(file.type) || file.size > 400_000) {
      setError(t("Логотип — картинка PNG или JPEG до 400 КБ."));
      return;
    }
    const reader = new FileReader();
    reader.onload = () => set({ logo: String(reader.result) });
    reader.readAsDataURL(file);
  };
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([
      ["НДС", state.vat],
      ["Маржа", state.margin],
      ["Пошлина", state.duty],
      ["Округление", state.roundTo],
      ["Срок действия", state.validDays],
    ]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    void run(
      "crm/quote-settings",
      json("PUT", {
        supplierName: state.supplierName,
        inn: state.inn,
        legalAddress: state.legalAddress,
        bankAccount: state.bankAccount,
        bankName: state.bankName,
        mfo: state.mfo,
        officeAddress: state.officeAddress,
        phone: state.phone,
        email: state.email,
        website: state.website,
        signerName: state.signerName,
        signerTitle: state.signerTitle,
        logo: state.logo,
        accentColor: state.accentColor,
        vatPercent: n(state.vat),
        marginPercent: n(state.margin),
        dutyPercent: n(state.duty),
        roundTo: n(state.roundTo),
        paymentTerms: state.paymentTerms,
        deliveryTime: state.deliveryTime,
        deliveryTerms: state.deliveryTerms,
        validDays: n(state.validDays),
      }),
      () => setSaved(true),
    );
  };
  return (
    <Panel title="Коммерческие предложения (КП)">
      <form onSubmit={submit} className="space-y-4">
        <p className="text-sm text-ink-2">
          {t("Реквизиты печатаются в шапке, блоке «Поставщик», подписи и подвале КП. В выставленном КП сохраняются реквизиты на момент выставления.")}
        </p>
        <div className="grid gap-3 sm:grid-cols-2">
          {supplierFields.map(([name, label, placeholder]) => (
            <Field key={name} label={label} wide={name === "supplierName" || name === "legalAddress" || name === "officeAddress"}>
              <input value={state[name] as string} onChange={(e) => set({ [name]: e.target.value })} className={input} placeholder={placeholder} />
            </Field>
          ))}
          <Field label="Логотип" hint="PNG или JPEG до 400 КБ; печатается шириной 112 pt (≈ 4 см).">
            <div className="flex items-center gap-3">
              {state.logo ? (
                // eslint-disable-next-line @next/next/no-img-element -- data URL из настроек, не картинка сайта
                <img src={state.logo} alt={t("Логотип")} className="h-10 max-w-48 object-contain" />
              ) : (
                <span className="text-sm text-ink-3">{t("Нет — в шапке будет название")}</span>
              )}
              <label className={`${secondary} cursor-pointer`}>
                {t("Выбрать файл")}
                <input type="file" accept="image/png,image/jpeg" className="sr-only" onChange={(e) => pickLogo(e.target.files?.[0])} />
              </label>
              {state.logo && (
                <button type="button" onClick={() => set({ logo: null })} className="text-xs text-ink-3 hover:text-bad">
                  {t("Убрать")}
                </button>
              )}
            </div>
          </Field>
          <Field label="Цвет КП" hint="Заголовки, шапка таблицы, итог.">
            <div className="flex items-center gap-2">
              <input type="color" value={state.accentColor} onChange={(e) => set({ accentColor: e.target.value })} className="h-10 w-14 rounded border border-line" />
              <input value={state.accentColor} onChange={(e) => set({ accentColor: e.target.value })} className={`${input} w-28`} maxLength={7} />
            </div>
          </Field>
        </div>
        <h3 className="text-sm font-semibold text-ink">{t("Для нового КП")}</h3>
        <div className="grid gap-3 sm:grid-cols-3">
          <Field label="Маржа, %" hint="Цена = себестоимость ÷ (1 − маржа)">
            <input value={state.margin} onChange={(e) => set({ margin: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="НДС, %">
            <input value={state.vat} onChange={(e) => set({ vat: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Пошлина под заказ, %">
            <input value={state.duty} onChange={(e) => set({ duty: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Округление цены, сум">
            <input value={state.roundTo} onChange={(e) => set({ roundTo: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Срок действия, дней" hint="Пусто — до конца месяца">
            <input value={state.validDays} onChange={(e) => set({ validDays: e.target.value })} className={input} inputMode="numeric" />
          </Field>
          <div />
          <Field label="Условия оплаты">
            <input value={state.paymentTerms} onChange={(e) => set({ paymentTerms: e.target.value })} className={input} maxLength={500} />
          </Field>
          <Field label="Срок поставки">
            <input value={state.deliveryTime} onChange={(e) => set({ deliveryTime: e.target.value })} className={input} maxLength={500} />
          </Field>
          <Field label="Условия поставки">
            <input value={state.deliveryTerms} onChange={(e) => set({ deliveryTerms: e.target.value })} className={input} maxLength={500} />
          </Field>
        </div>
        <p className="text-xs text-ink-3">
          {t("Курсы EUR и USD для нового КП берутся из «Финансы → Платёжный календарь → Курсы плана»: сейчас EUR {eur}, USD {usd}. В КП курс можно поправить.", {
            eur: settings.eurRate ? sum(settings.eurRate) : "—",
            usd: settings.usdRate ? sum(settings.usdRate) : "—",
          })}
        </p>
        <ErrorNote text={error} />
        <div className="flex items-center gap-3">
          <button type="submit" disabled={busy} className={primary}>
            {t("Сохранить")}
          </button>
          {saved && <span className="text-sm text-ok">{t("Сохранено")}</span>}
        </div>
      </form>
    </Panel>
  );
}

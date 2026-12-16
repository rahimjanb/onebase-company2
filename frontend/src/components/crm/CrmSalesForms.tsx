"use client";

import { useEffect, useMemo, useState } from "react";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import {
  addDays,
  dateLabel,
  qty,
  receiptMethodLabels,
  requestStatusLabels,
  requestStatusOrder,
  sum,
  todayIso,
  defaultManager,
  type FormData,
  type ReceiptMethod,
  type ReceiptRow,
  type Ref,
  type RequestRow,
  type RequestStatus,
  type SaleForm,
  type SaleRow,
  type StockItem,
  formKey,
} from "@/lib/crm";
import { area, ClientPicker, danger, DictSelect, Field, FormFooter, input, json, ManagerSelect, notNumber, numOrNull, orNull, useCrmAction } from "./CrmKit";

const grid = "grid gap-3 sm:grid-cols-2";
const notNumberText = "«{field}» — не число. Пишите цифрами: 1 200 000 или 1200000,50.";

// ---------- Отгрузка ----------

type SaleState = {
  client: Ref | null;
  directionId: string | null;
  date: string;
  item: StockItem | null;
  article: string;
  quantity: string;
  unit: string;
  price: string;
  amount: string;
  dueDate: string;
  documentNumber: string;
  managerId: string | null;
  notes: string;
  reason: string;
  key: string;
};

const saleState = (s: SaleRow | null, client: Ref | null): SaleState => ({
  client: s?.client ?? client,
  directionId: s?.direction?.id ?? null,
  date: s?.date ?? todayIso(),
  item: null,
  article: s?.article ?? "",
  quantity: s ? String(s.quantity) : "",
  unit: s?.unit ?? "",
  price: s?.price != null ? String(s.price) : "",
  amount: s ? String(s.amount) : "",
  dueDate: s?.dueDate ?? "",
  documentNumber: s?.documentNumber ?? "",
  managerId: null,
  notes: s?.notes ?? "",
  reason: "",
  key: formKey(),
});

/** Поиск товара склада продаж: артикул или название, остаток и доступно к продаже. */
export function StockItemPicker({ onPick }: { onPick: (item: StockItem) => void }) {
  const t = useT();
  const [query, setQuery] = useState("");
  const [items, setItems] = useState<StockItem[]>([]);
  useEffect(() => {
    let stale = false;
    const timer = setTimeout(() => {
      bff<StockItem[]>(`crm/stock/items?take=20${query.trim() ? `&q=${encodeURIComponent(query.trim())}` : ""}`)
        .then((list) => !stale && setItems(list))
        .catch(() => !stale && setItems([]));
    }, 250);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  }, [query]);
  return (
    <div className="space-y-1">
      <input value={query} onChange={(e) => setQuery(e.target.value)} className={input} placeholder={t("Артикул или название товара")} autoComplete="off" />
      {items.length > 0 && (
        <ul className="max-h-48 overflow-auto rounded border border-line text-sm">
          {items.map((i) => (
            <li key={i.id}>
              <button type="button" onClick={() => onPick(i)} className="flex w-full justify-between gap-2 px-2 py-1 text-left hover:bg-muted">
                <span>
                  {i.sku} {i.name}
                </span>
                <span className={i.available > 0 ? "text-ink-3" : "text-bad"}>{t("доступно {n} {unit}", { n: qty(i.available), unit: i.unit })}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

/**
 * Отгрузка клиенту. Товар со склада списывается при сохранении (не хватает — ничего не записывается); позиция без склада — услуга,
 * доставка. Сумма пусто — количество × цена; срок оплаты пусто — дата + отсрочка клиента. Продавец пусто — менеджер клиента. Исправление и
 * отмена — только с причиной (журнал исправлений); отмена возвращает товар на склад. Удаления нет.
 */
export function SaleFormSheet({ open, onClose, form, sale, client = null }: { open: boolean; onClose: () => void; form: FormData; sale: SaleRow | null; client?: Ref | null }) {
  const t = useT();
  const [state, setState] = useState(() => saleState(sale, client));
  const [hints, setHints] = useState<SaleForm | null>(null);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setState(saleState(sale, client));
      setError(null);
    }
  }, [open, sale, client, setError]);
  const clientId = state.client?.id ?? null;
  useEffect(() => {
    if (!open) return;
    let stale = false;
    bff<SaleForm>(`crm/sales/form${clientId ? `?client=${clientId}` : ""}`)
      .then((f) => {
        if (stale) return;
        setHints(f);
        // Направление клиента, если оно у него одно, — сразу в новую отгрузку.
        if (!sale && f.clientDirections.length === 1) setState((s) => (s.directionId ? s : { ...s, directionId: f.clientDirections[0] }));
      })
      .catch(() => !stale && setHints(null));
    return () => {
      stale = true;
    };
  }, [open, clientId, sale]);
  const set = (patch: Partial<SaleState>) => setState((s) => ({ ...s, ...patch }));
  const term = hints?.clientTermDays ?? hints?.defaultTermDays ?? 30;
  const fromStock = state.item != null || sale?.itemId != null;
  const computed = useMemo(() => {
    const [q, p] = [numOrNull(state.quantity), numOrNull(state.price)];
    return q != null && p != null ? Math.round(q * p * 100) / 100 : null;
  }, [state.quantity, state.price]);
  const pickArticle = (article: string) => {
    const hint = hints?.articles.find((a) => a.article.toLowerCase() === article.trim().toLowerCase());
    setState((s) => ({
      ...s,
      article,
      price: hint && s.price === "" && hint.price != null ? String(hint.price) : s.price,
      unit: hint && s.unit === "" && hint.unit ? hint.unit : s.unit,
      directionId: hint && !s.directionId ? hint.directionId : s.directionId,
    }));
  };
  const pickItem = (item: StockItem) =>
    setState((s) => ({ ...s, item, article: `${item.sku} ${item.name}`, unit: item.unit, price: s.price === "" && item.lastPrice != null ? String(item.lastPrice) : s.price }));
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!state.client) {
      setError(t("Выберите клиента."));
      return;
    }
    const wrong = notNumber([["Количество", state.quantity], ["Цена", state.price], ["Сумма", state.amount]]);
    if (wrong) {
      setError(t(notNumberText, { field: t(wrong) }));
      return;
    }
    if (sale && !state.reason.trim()) {
      setError(t("Укажите причину исправления — она попадёт в журнал исправлений."));
      return;
    }
    const body = {
      clientId: state.client.id,
      directionId: state.directionId,
      date: state.date || null,
      article: fromStock ? null : orNull(state.article),
      quantity: numOrNull(state.quantity),
      unit: fromStock ? null : orNull(state.unit),
      price: numOrNull(state.price),
      amount: numOrNull(state.amount),
      dueDate: state.dueDate || null,
      documentNumber: orNull(state.documentNumber),
      managerId: sale ? (sale.manager?.id ?? null) : state.managerId,
      notes: orNull(state.notes),
      itemId: state.item?.id ?? sale?.itemId ?? null,
      clientKey: state.key,
      reason: sale ? state.reason.trim() : null,
    };
    void run(sale ? `crm/sales/${sale.id}` : "crm/sales", json(sale ? "PUT" : "POST", body), onClose);
  };
  const cancel = () => {
    if (!sale) return;
    if (!state.reason.trim()) {
      setError(t("Укажите причину отмены в поле «Причина»."));
      return;
    }
    const what = sale.saleNumber ? t("продажу {number}", { number: sale.saleNumber }) : t("отгрузку «{name}»", { name: sale.article });
    if (window.confirm(t("Отменить {what} от {date}? Товар со склада вернётся на склад, долг клиента пересчитается.", { what, date: dateLabel(sale.date) })))
      void run(`crm/sales/${sale.id}/cancel`, json("POST", { reason: state.reason.trim() }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t(sale ? "Отгрузка" : "Новая отгрузка")}
      subtitle={[sale?.saleNumber, state.client?.name].filter(Boolean).join(" · ") || undefined}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} extra={sale?.canEdit ? <button type="button" onClick={cancel} disabled={busy} className={danger}>{t("Отменить отгрузку")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="space-y-3">
        {!client && !sale && (
          <Field label="Клиент">
            <ClientPicker value={state.client} onChange={(c) => set({ client: c })} />
          </Field>
        )}
        <div className={grid}>
          <Field label="Дата отгрузки">
            <input type="date" value={state.date} onChange={(e) => set({ date: e.target.value })} className={input} required />
          </Field>
          <Field label="Направление">
            <DictSelect form={form} kind="direction" value={state.directionId} onChange={(v) => set({ directionId: v })} />
          </Field>
          {fromStock ? (
            <Field label="Товар со склада" wide hint={sale ? "Изменение количества — исправление продажи: прежнее количество вернётся на склад, новое спишется." : undefined}>
              <div className="flex items-center justify-between gap-2 rounded border border-line px-2 py-1.5 text-sm">
                <span>{state.article}</span>
                {state.item && (
                  <span className="flex items-center gap-2 text-ink-3">
                    {t("на складе {n}, доступно {a} {unit}", { n: qty(state.item.onHand), a: qty(state.item.available), unit: state.item.unit })}
                    <button type="button" onClick={() => set({ item: null, article: "", unit: "" })} className="underline">
                      {t("Убрать")}
                    </button>
                  </span>
                )}
              </div>
            </Field>
          ) : (
            <>
              {!sale && (
                <Field label="Товар со склада" wide hint="Списывается со склада при сохранении. Не выбран — позиция без склада (услуга, доставка).">
                  <StockItemPicker onPick={pickItem} />
                </Field>
              )}
              <Field label="Позиция" wide hint="Без склада: «Доставка», «Пусконаладка». Товар — выберите выше.">
                <input value={state.article} onChange={(e) => pickArticle(e.target.value)} className={input} required maxLength={200} list="crm-sale-articles" autoComplete="off" />
                <datalist id="crm-sale-articles">
                  {hints?.articles.map((a) => (
                    <option key={a.article} value={a.article}>
                      {a.price != null ? `${sum(a.price)} ${t("сум")}` : ""}
                    </option>
                  ))}
                </datalist>
              </Field>
            </>
          )}
          <Field label="Количество">
            <input value={state.quantity} onChange={(e) => set({ quantity: e.target.value })} className={input} inputMode="decimal" required />
          </Field>
          {!fromStock && (
            <Field label="Единица" hint="Пусто — штуки.">
              <input value={state.unit} onChange={(e) => set({ unit: e.target.value })} className={input} maxLength={16} placeholder={t("шт")} />
            </Field>
          )}
          <Field label="Цена за единицу, сум">
            <input value={state.price} onChange={(e) => set({ price: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Сумма, сум" hint={computed != null ? t("Пусто — {sum} (количество × цена).", { sum: sum(computed) }) : "Пусто — количество × цена."}>
            <input value={state.amount} onChange={(e) => set({ amount: e.target.value })} className={input} inputMode="decimal" placeholder={computed != null ? sum(computed) : ""} />
          </Field>
          <Field label="Срок оплаты" hint={t("Пусто — {date} (отсрочка {n} дн.).", { date: state.date ? dateLabel(addDays(state.date, term)) : "—", n: term })}>
            <input type="date" value={state.dueDate} onChange={(e) => set({ dueDate: e.target.value })} className={input} min={state.date || undefined} />
          </Field>
          <Field label="Накладная / реализация 1С">
            <input value={state.documentNumber} onChange={(e) => set({ documentNumber: e.target.value })} className={input} maxLength={100} />
          </Field>
          {!sale && (
            <Field label="Продавец" hint="Пусто — менеджер клиента.">
              <ManagerSelect managers={form.manages ? form.managers : form.managers.filter((m) => m.id === form.userId)} value={state.managerId} onChange={(v) => set({ managerId: v })} />
            </Field>
          )}
          <Field label="Примечание" wide>
            <textarea value={state.notes} onChange={(e) => set({ notes: e.target.value })} className={area} maxLength={2000} />
          </Field>
          {sale?.canEdit && (
            <Field label="Причина" wide hint="Обязательна для исправления и отмены: кто, когда и почему — в журнале исправлений.">
              <input value={state.reason} onChange={(e) => set({ reason: e.target.value })} className={input} maxLength={1000} />
            </Field>
          )}
        </div>
        {sale && (
          <p className="text-xs text-ink-3">
            {t("Оплачено {paid} из {amount} сум, долг {debt} сум.", { paid: sum(sale.paid), amount: sum(sale.amount), debt: sum(sale.debt) })}
            {sale.quantity > 0 && sale.price == null && ` ${t("Цена за единицу: {price} сум.", { price: qty(sale.amount / sale.quantity) })}`}
          </p>
        )}
      </form>
    </Sheet>
  );
}

// ---------- Оплата клиента ----------

/**
 * Оплата клиента: гасит его самые ранние по сроку отгрузки (с направлением — сначала отгрузки этого направления). Исправление и отмена —
 * только с причиной; удаления нет.
 */
export function ReceiptFormSheet({ open, onClose, form, receipt, client = null }: { open: boolean; onClose: () => void; form: FormData; receipt: ReceiptRow | null; client?: Ref | null }) {
  const t = useT();
  const blank = () => ({
    client: receipt?.client ?? client,
    directionId: receipt?.direction?.id ?? (null as string | null),
    date: receipt?.date ?? todayIso(),
    amount: receipt ? String(receipt.amount) : "",
    method: receipt?.method ?? ("Bank" as ReceiptMethod),
    documentNumber: receipt?.documentNumber ?? "",
    notes: receipt?.notes ?? "",
    reason: "",
    key: formKey(),
  });
  const [state, setState] = useState(blank);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setState(blank());
      setError(null);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, receipt, client]);
  const set = (patch: Partial<ReturnType<typeof blank>>) => setState((s) => ({ ...s, ...patch }));
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!state.client) {
      setError(t("Выберите клиента."));
      return;
    }
    if (notNumber([["Сумма", state.amount]])) {
      setError(t(notNumberText, { field: t("Сумма") }));
      return;
    }
    if (receipt && !state.reason.trim()) {
      setError(t("Укажите причину исправления — она попадёт в журнал исправлений."));
      return;
    }
    const body = {
      clientId: state.client.id,
      directionId: state.directionId,
      date: state.date || null,
      amount: numOrNull(state.amount),
      method: state.method,
      documentNumber: orNull(state.documentNumber),
      notes: orNull(state.notes),
      clientKey: state.key,
      reason: receipt ? state.reason.trim() : null,
    };
    void run(receipt ? `crm/receipts/${receipt.id}` : "crm/receipts", json(receipt ? "PUT" : "POST", body), onClose);
  };
  const cancel = () => {
    if (!receipt) return;
    if (!state.reason.trim()) {
      setError(t("Укажите причину отмены в поле «Причина»."));
      return;
    }
    if (window.confirm(t("Отменить оплату {amount} сум от {date}? Долг клиента пересчитается.", { amount: sum(receipt.amount), date: dateLabel(receipt.date) })))
      void run(`crm/receipts/${receipt.id}/cancel`, json("POST", { reason: state.reason.trim() }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t(receipt ? "Оплата клиента" : "Новая оплата")} subtitle={state.client?.name}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} extra={receipt?.canEdit ? <button type="button" onClick={cancel} disabled={busy} className={danger}>{t("Отменить оплату")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="space-y-3">
        {!client && !receipt && (
          <Field label="Клиент">
            <ClientPicker value={state.client} onChange={(c) => set({ client: c })} />
          </Field>
        )}
        <div className={grid}>
          <Field label="Дата оплаты">
            <input type="date" value={state.date} onChange={(e) => set({ date: e.target.value })} className={input} required />
          </Field>
          <Field label="Сумма, сум">
            <input value={state.amount} onChange={(e) => set({ amount: e.target.value })} className={input} inputMode="decimal" required />
          </Field>
          <Field label="Способ" hint={state.method === "Return" ? "Возврат товара гасит долг, но в «Поступило» не входит." : undefined}>
            <select value={state.method} onChange={(e) => set({ method: e.target.value as ReceiptMethod })} className={input}>
              {(Object.keys(receiptMethodLabels) as ReceiptMethod[]).map((m) => (
                <option key={m} value={m}>
                  {t(receiptMethodLabels[m])}
                </option>
              ))}
            </select>
          </Field>
          <Field label="За что (направление)" hint="Пусто — гасит самые ранние по сроку отгрузки.">
            <DictSelect form={form} kind="direction" value={state.directionId} onChange={(v) => set({ directionId: v })} empty="Любые отгрузки" />
          </Field>
          <Field label="Документ" hint="Номер платёжного поручения, ордера или чека.">
            <input value={state.documentNumber} onChange={(e) => set({ documentNumber: e.target.value })} className={input} maxLength={100} />
          </Field>
          <Field label="Примечание">
            <input value={state.notes} onChange={(e) => set({ notes: e.target.value })} className={input} maxLength={2000} />
          </Field>
          {receipt?.canEdit && (
            <Field label="Причина" wide hint="Обязательна для исправления и отмены: кто, когда и почему — в журнале исправлений.">
              <input value={state.reason} onChange={(e) => set({ reason: e.target.value })} className={input} maxLength={1000} />
            </Field>
          )}
        </div>
      </form>
    </Sheet>
  );
}

// ---------- Запрос на расходники ----------

/** Запрос клиента на расходники: производитель, тип, что нужно, количество, цена, к какому сроку, статус и комментарий. */
export function RequestFormSheet({ open, onClose, form, request, client = null }: { open: boolean; onClose: () => void; form: FormData; request: RequestRow | null; client?: Ref | null }) {
  const t = useT();
  const blank = () => ({
    client: request?.client ?? client,
    date: request?.date ?? todayIso(),
    manufacturerId: request?.manufacturer?.id ?? (null as string | null),
    product: request?.product ?? "",
    text: request?.text ?? "",
    quantity: request?.quantity != null ? String(request.quantity) : "",
    price: request?.price != null ? String(request.price) : "",
    currency: request?.currency ?? "UZS",
    neededBy: request?.neededBy ?? "",
    status: request?.status ?? ("New" as RequestStatus),
    managerId: request ? (request.manager?.id ?? null) : defaultManager(form),
    comment: request?.comment ?? "",
  });
  const [state, setState] = useState(blank);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setState(blank());
      setError(null);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, request, client]);
  const set = (patch: Partial<ReturnType<typeof blank>>) => setState((s) => ({ ...s, ...patch }));
  const managerLocked = !form.manages && request !== null && request.manager !== null && request.manager.id !== form.userId;
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!state.client) {
      setError(t("Выберите клиента."));
      return;
    }
    const wrong = notNumber([["Количество", state.quantity], ["Цена", state.price]]);
    if (wrong) {
      setError(t(notNumberText, { field: t(wrong) }));
      return;
    }
    const body = {
      clientId: state.client.id,
      date: state.date || null,
      manufacturerId: state.manufacturerId,
      product: orNull(state.product),
      text: orNull(state.text),
      quantity: numOrNull(state.quantity),
      price: numOrNull(state.price),
      currency: state.currency,
      neededBy: state.neededBy || null,
      status: state.status,
      managerId: state.managerId,
      comment: orNull(state.comment),
    };
    void run(request ? `crm/requests/${request.id}` : "crm/requests", json(request ? "PUT" : "POST", body), onClose);
  };
  const remove = () => {
    if (request && window.confirm(t("Удалить запрос «{name}»?", { name: request.text }))) void run(`crm/requests/${request.id}`, json("DELETE"), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t(request ? "Запрос на расходники" : "Новый запрос")} subtitle={state.client?.name}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} extra={request?.canEdit ? <button type="button" onClick={remove} disabled={busy} className={danger}>{t("Удалить")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="space-y-3">
        {!client && !request && (
          <Field label="Клиент">
            <ClientPicker value={state.client} onChange={(c) => set({ client: c })} />
          </Field>
        )}
        <div className={grid}>
          <Field label="Дата запроса">
            <input type="date" value={state.date} onChange={(e) => set({ date: e.target.value })} className={input} required />
          </Field>
          <Field label="Статус">
            <select value={state.status} onChange={(e) => set({ status: e.target.value as RequestStatus })} className={input}>
              {requestStatusOrder.map((s) => (
                <option key={s} value={s}>
                  {t(requestStatusLabels[s])}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Производитель">
            <DictSelect form={form} kind="manufacturer" value={state.manufacturerId} onChange={(v) => set({ manufacturerId: v })} />
          </Field>
          <Field label="Тип" hint="Клипсы, петли, оболочка…">
            <input value={state.product} onChange={(e) => set({ product: e.target.value })} className={input} maxLength={100} />
          </Field>
          <Field label="Что нужно" wide hint="Размер, количество, условия: «15-8, 50 000 шт, к концу месяца».">
            <textarea value={state.text} onChange={(e) => set({ text: e.target.value })} className={area} required maxLength={1000} />
          </Field>
          <Field label="Количество">
            <input value={state.quantity} onChange={(e) => set({ quantity: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Нужно к">
            <input type="date" value={state.neededBy} onChange={(e) => set({ neededBy: e.target.value })} className={input} min={state.date || undefined} />
          </Field>
          <Field label="Цена за единицу">
            <input value={state.price} onChange={(e) => set({ price: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Валюта цены">
            <select value={state.currency} onChange={(e) => set({ currency: e.target.value })} className={input}>
              {form.currencies.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Менеджер" hint={managerLocked ? "Менеджера меняет руководитель продаж." : undefined}>
            <ManagerSelect managers={form.manages ? form.managers : form.managers.filter((m) => m.id === form.userId || m.id === state.managerId)} value={state.managerId}
              onChange={(v) => set({ managerId: v })} disabled={managerLocked} />
          </Field>
          <Field label="Комментарий" wide>
            <textarea value={state.comment} onChange={(e) => set({ comment: e.target.value })} className={area} maxLength={2000} />
          </Field>
        </div>
      </form>
    </Sheet>
  );
}

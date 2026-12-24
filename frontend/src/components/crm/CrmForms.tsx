"use client";

import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import {
  activityKindLabels,
  clientHref,
  clientStatusLabels,
  dealHref,
  options,
  schemeHints,
  schemeLabels,
  stageLabels,
  stageOrder,
  todayIso,
  defaultManager,
  type ActivityKind,
  type ActivityRow,
  type ClientCard,
  type ClientStatus,
  type Contact,
  type DealCard,
  type DealScheme,
  type DealStage,
  type EquipmentRow,
  type FormData,
  type Payment,
  type Ref,
} from "@/lib/crm";
import { area, ClientPicker, DictSelect, Field, FormFooter, input, json, ManagerSelect, notNumber, numOrNull, orNull, useCrmAction } from "./CrmKit";

const grid = "grid gap-3 sm:grid-cols-2";

// ---------- Клиент ----------

type ClientState = {
  name: string;
  legalName: string;
  inn: string;
  status: ClientStatus;
  segmentId: string | null;
  regionId: string | null;
  sourceId: string | null;
  managerId: string | null;
  phone: string;
  email: string;
  address: string;
  website: string;
  clipSupplier: string;
  clipSizes: string;
  notes: string;
  directionIds: string[];
  paymentTermDays: string;
};

const clientState = (c: ClientCard | null, form: FormData): ClientState => ({
  name: c?.name ?? "",
  legalName: c?.legalName ?? "",
  inn: c?.inn ?? "",
  status: c?.status ?? "Lead",
  segmentId: c?.segment?.id ?? null,
  regionId: c?.region?.id ?? null,
  sourceId: c?.source?.id ?? null,
  managerId: c ? (c.manager?.id ?? null) : defaultManager(form),
  phone: c?.phone ?? "",
  email: c?.email ?? "",
  address: c?.address ?? "",
  website: c?.website ?? "",
  clipSupplier: c?.clipSupplier ?? "",
  clipSizes: c?.clipSizes ?? "",
  notes: c?.notes ?? "",
  directionIds: c?.directions.map((d) => d.id) ?? [],
  paymentTermDays: c?.paymentTermDays != null ? String(c.paymentTermDays) : "",
});

/** Новый клиент или правка карточки. Менеджера меняет руководитель продаж; сотрудник может взять клиента на себя. */
export function ClientFormSheet({ open, onClose, form, client }: { open: boolean; onClose: () => void; form: FormData; client: ClientCard | null }) {
  const t = useT();
  const router = useRouter();
  const [state, setState] = useState(() => clientState(client, form));
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setState(clientState(client, form));
      setError(null);
    }
  }, [open, client, form, setError]);
  const set = (patch: Partial<ClientState>) => setState((s) => ({ ...s, ...patch }));
  const directions = options(form, "direction").concat(form.dictionary.filter((d) => d.kind === "direction" && !d.isActive && state.directionIds.includes(d.id)));
  const managerLocked = !form.manages && client !== null && client.manager !== null && client.manager.id !== form.userId;
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const term = numOrNull(state.paymentTermDays);
    if (state.paymentTermDays.trim() !== "" && (term === null || !Number.isInteger(term) || term < 0 || term > 365)) {
      setError(t("Отсрочка оплаты — целое число дней от 0 до 365."));
      return;
    }
    const body = {
      ...state,
      paymentTermDays: term,
      legalName: orNull(state.legalName),
      inn: orNull(state.inn),
      phone: orNull(state.phone),
      email: orNull(state.email),
      address: orNull(state.address),
      website: orNull(state.website),
      clipSupplier: orNull(state.clipSupplier),
      clipSizes: orNull(state.clipSizes),
      notes: orNull(state.notes),
    };
    void run<{ id: string }>(client ? `crm/clients/${client.id}` : "crm/clients", json(client ? "PUT" : "POST", body), (r) => {
      onClose();
      if (!client && r?.id) router.push(clientHref(r.id));
    });
  };
  return (
    <Sheet open={open} onClose={onClose} title={t(client ? "Карточка клиента" : "Новый клиент")} subtitle={client?.name} size="xl"
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="space-y-4">
        <div className={grid}>
          <Field label="Название" wide>
            <input value={state.name} onChange={(e) => set({ name: e.target.value })} className={input} required maxLength={200} autoFocus />
          </Field>
          <Field label="Юридическое название">
            <input value={state.legalName} onChange={(e) => set({ legalName: e.target.value })} className={input} maxLength={300} />
          </Field>
          <Field label="ИНН">
            <input value={state.inn} onChange={(e) => set({ inn: e.target.value })} className={input} inputMode="numeric" maxLength={20} />
          </Field>
          <Field label="Статус">
            <select value={state.status} onChange={(e) => set({ status: e.target.value as ClientStatus })} className={input}>
              {(Object.keys(clientStatusLabels) as ClientStatus[]).map((s) => (
                <option key={s} value={s}>
                  {t(clientStatusLabels[s])}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Менеджер" hint={managerLocked ? "Менеджера меняет руководитель продаж." : undefined}>
            <ManagerSelect
              managers={form.manages ? form.managers : form.managers.filter((m) => m.id === form.userId || m.id === state.managerId)}
              value={state.managerId}
              onChange={(v) => set({ managerId: v })}
              disabled={managerLocked}
            />
          </Field>
          <Field label="Сегмент">
            <DictSelect form={form} kind="segment" value={state.segmentId} onChange={(v) => set({ segmentId: v })} />
          </Field>
          <Field label="Регион">
            <DictSelect form={form} kind="region" value={state.regionId} onChange={(v) => set({ regionId: v })} />
          </Field>
          <Field label="Источник">
            <DictSelect form={form} kind="source" value={state.sourceId} onChange={(v) => set({ sourceId: v })} />
          </Field>
          <Field label="Телефон">
            <input value={state.phone} onChange={(e) => set({ phone: e.target.value })} className={input} maxLength={200} inputMode="tel" />
          </Field>
          <Field label="Email">
            <input value={state.email} onChange={(e) => set({ email: e.target.value })} className={input} maxLength={200} type="email" />
          </Field>
          <Field label="Сайт">
            <input value={state.website} onChange={(e) => set({ website: e.target.value })} className={input} maxLength={200} />
          </Field>
          <Field label="Адрес" wide>
            <input value={state.address} onChange={(e) => set({ address: e.target.value })} className={input} maxLength={500} />
          </Field>
        </div>
        <fieldset>
          <legend className="mb-1 text-xs font-medium text-ink-2">{t("Направления")}</legend>
          {directions.length === 0 ? (
            <p className="text-xs text-ink-3">{t("Справочник направлений пуст — его заполняет руководитель в «CRM → Настройки».")}</p>
          ) : (
            <div className="flex flex-wrap gap-2">
              {directions.map((d) => {
                const on = state.directionIds.includes(d.id);
                return (
                  <button key={d.id} type="button" aria-pressed={on}
                    onClick={() => set({ directionIds: on ? state.directionIds.filter((x) => x !== d.id) : [...state.directionIds, d.id] })}
                    className={`rounded-full border px-3 py-1 text-xs font-medium ${on ? "border-accent bg-accent-soft text-accent" : "border-line text-ink-2 hover:bg-muted"}`}>
                    {d.name}
                  </button>
                );
              })}
            </div>
          )}
        </fieldset>
        <div className={grid}>
          <Field label="Чьи клипсы использует" hint="Поставщик клипс и петель у клиента сейчас.">
            <input value={state.clipSupplier} onChange={(e) => set({ clipSupplier: e.target.value })} className={input} maxLength={200} />
          </Field>
          <Field label="Размеры клипс">
            <input value={state.clipSizes} onChange={(e) => set({ clipSizes: e.target.value })} className={input} maxLength={500} />
          </Field>
          <Field label="Отсрочка оплаты, дней" hint="Срок оплаты отгрузки — дата отгрузки плюс столько дней. Пусто — 30.">
            <input value={state.paymentTermDays} onChange={(e) => set({ paymentTermDays: e.target.value })} className={input} inputMode="numeric" maxLength={3} placeholder="30" />
          </Field>
          <Field label="Примечание" wide>
            <textarea value={state.notes} onChange={(e) => set({ notes: e.target.value })} className={area} maxLength={4000} />
          </Field>
        </div>
      </form>
    </Sheet>
  );
}

// ---------- Контакт ----------

export function ContactFormSheet({ open, onClose, clientId, contact }: { open: boolean; onClose: () => void; clientId: string; contact: Contact | null }) {
  const t = useT();
  const blank = { name: "", position: "", phone: "", email: "", notes: "", isPrimary: false };
  const [state, setState] = useState(blank);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setState(contact ? { name: contact.name, position: contact.position ?? "", phone: contact.phone ?? "", email: contact.email ?? "", notes: contact.notes ?? "", isPrimary: contact.isPrimary } : blank);
      setError(null);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, contact]);
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const body = { name: state.name, position: orNull(state.position), phone: orNull(state.phone), email: orNull(state.email), notes: orNull(state.notes), isPrimary: state.isPrimary };
    void run(contact ? `crm/contacts/${contact.id}` : `crm/clients/${clientId}/contacts`, json(contact ? "PUT" : "POST", body), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t(contact ? "Контакт" : "Новый контакт")} footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="space-y-3">
        <Field label="Имя">
          <input value={state.name} onChange={(e) => setState({ ...state, name: e.target.value })} className={input} required maxLength={200} autoFocus />
        </Field>
        <Field label="Должность">
          <input value={state.position} onChange={(e) => setState({ ...state, position: e.target.value })} className={input} maxLength={200} />
        </Field>
        <Field label="Телефон">
          <input value={state.phone} onChange={(e) => setState({ ...state, phone: e.target.value })} className={input} maxLength={200} inputMode="tel" />
        </Field>
        <Field label="Email">
          <input value={state.email} onChange={(e) => setState({ ...state, email: e.target.value })} className={input} maxLength={200} type="email" />
        </Field>
        <Field label="Примечание">
          <textarea value={state.notes} onChange={(e) => setState({ ...state, notes: e.target.value })} className={area} maxLength={1000} />
        </Field>
        <label className="flex items-center gap-2 text-sm text-ink-2">
          <input type="checkbox" checked={state.isPrimary} onChange={(e) => setState({ ...state, isPrimary: e.target.checked })} className="size-4 accent-[var(--color-accent)]" />
          {t("Основной контакт")}
        </label>
      </form>
    </Sheet>
  );
}

// ---------- Сделка ----------

type DealState = {
  clientId: string | null;
  title: string;
  directionId: string | null;
  manufacturerId: string | null;
  stage: DealStage;
  probability: string;
  amount: string;
  currency: string;
  scheme: DealScheme;
  commissionPercent: string;
  exchangeRate: string;
  managerId: string | null;
  expectedCloseDate: string;
  contractDate: string;
  contractNumber: string;
  prepaymentDate: string;
  shipmentDate: string;
  installationDate: string;
  revenueMonth: string;
  lossReasonId: string | null;
  lossComment: string;
  notes: string;
};

const dealState = (d: DealCard | null, form: FormData, client: Ref | null, stage?: DealStage): DealState => ({
  clientId: d?.client.id ?? client?.id ?? null,
  title: d?.title ?? "",
  directionId: d?.direction?.id ?? null,
  manufacturerId: d?.manufacturer?.id ?? null,
  stage: d?.stage ?? stage ?? "Lead",
  probability: d ? String(d.probability) : "",
  amount: d ? String(d.amount) : "",
  currency: d?.currency ?? form.currencies[0] ?? "EUR",
  scheme: d?.scheme ?? "ThroughUs",
  commissionPercent: d?.commissionPercent != null ? String(d.commissionPercent) : "",
  exchangeRate: d?.exchangeRate != null ? String(d.exchangeRate) : "",
  managerId: d ? (d.manager?.id ?? null) : defaultManager(form),
  expectedCloseDate: d?.expectedCloseDate ?? "",
  contractDate: d?.contractDate ?? "",
  contractNumber: d?.contractNumber ?? "",
  prepaymentDate: d?.prepaymentDate ?? "",
  shipmentDate: d?.shipmentDate ?? "",
  installationDate: d?.installationDate ?? "",
  revenueMonth: d?.revenueMonth?.slice(0, 7) ?? "",
  lossReasonId: d?.lossReason?.id ?? null,
  lossComment: d?.lossComment ?? "",
  notes: d?.notes ?? "",
});

/**
 * Новая сделка или правка. Вероятность пустая — по этапу; даты этапов пустые — сервер поставит сегодняшнюю при переходе на этап.
 * Новая сделка без карточки клиента — клиент выбирается поиском (ClientPicker).
 */
export function DealFormSheet({
  open,
  onClose,
  form,
  deal,
  client,
  stage,
}: {
  open: boolean;
  onClose: () => void;
  form: FormData;
  deal: DealCard | null;
  client?: Ref | null;
  /** Этап новой сделки (кнопка «+» в колонке воронки); пусто — «Лид». */
  stage?: DealStage;
}) {
  const t = useT();
  const router = useRouter();
  const [state, setState] = useState(() => dealState(deal, form, client ?? null, stage));
  const [picked, setPicked] = useState<Ref | null>(null);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setState(dealState(deal, form, client ?? null, stage));
      setPicked(null);
      setError(null);
    }
  }, [open, deal, form, client, stage, setError]);
  const set = (patch: Partial<DealState>) => setState((s) => ({ ...s, ...patch }));
  const managerLocked = !form.manages && deal !== null && deal.manager !== null && deal.manager.id !== form.userId;
  const date = (v: string) => (v === "" ? null : v);
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!state.clientId) {
      setError(t("Выберите клиента"));
      return;
    }
    const direct = state.scheme === "Direct";
    const wrong = notNumber([["Вероятность, %", state.probability], ["Сумма", state.amount], ["Комиссия продавца, %", direct ? state.commissionPercent : ""], ["Курс к суму", state.exchangeRate]]);
    if (wrong) {
      setError(t("«{field}» — не число. Пишите цифрами: 1 200 000 или 1200000,50.", { field: t(wrong) }));
      return;
    }
    const body = {
      clientId: state.clientId,
      title: state.title,
      directionId: state.directionId,
      manufacturerId: state.manufacturerId,
      stage: state.stage,
      probability: numOrNull(state.probability),
      amount: numOrNull(state.amount) ?? 0,
      currency: state.currency,
      scheme: state.scheme,
      // Комиссия продавца — только у прямого договора; через нас её нет.
      commissionPercent: direct ? numOrNull(state.commissionPercent) : null,
      exchangeRate: numOrNull(state.exchangeRate),
      managerId: state.managerId,
      expectedCloseDate: date(state.expectedCloseDate),
      contractDate: date(state.contractDate),
      contractNumber: orNull(state.contractNumber),
      prepaymentDate: date(state.prepaymentDate),
      shipmentDate: date(state.shipmentDate),
      installationDate: date(state.installationDate),
      revenueMonth: state.revenueMonth ? `${state.revenueMonth}-01` : null,
      lossReasonId: state.stage === "Lost" ? state.lossReasonId : null,
      lossComment: state.stage === "Lost" ? orNull(state.lossComment) : null,
      notes: orNull(state.notes),
    };
    void run<{ id: string }>(deal ? `crm/deals/${deal.id}` : "crm/deals", json(deal ? "PUT" : "POST", body), (r) => {
      onClose();
      if (!deal && r?.id) router.push(dealHref(r.id));
    });
  };
  const stageProbability = form.stages.find((s) => s.stage === state.stage)?.probability;
  return (
    <Sheet open={open} onClose={onClose} title={t(deal ? "Сделка" : "Новая сделка")} subtitle={deal?.title} size="xl"
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="space-y-4">
        <div className={grid}>
          {!deal && !client && (
            <Field label="Клиент" wide>
              <ClientPicker
                value={picked}
                onChange={(c) => {
                  setPicked(c);
                  set({ clientId: c?.id ?? null });
                }}
              />
            </Field>
          )}
          <Field label="Название сделки" wide>
            <input value={state.title} onChange={(e) => set({ title: e.target.value })} className={input} required maxLength={300} autoFocus
              placeholder={t("Например: линия клипсования, 2 шт.")} />
          </Field>
          <Field label="Направление">
            <DictSelect form={form} kind="direction" value={state.directionId} onChange={(v) => set({ directionId: v })} />
          </Field>
          <Field label="Производитель">
            <DictSelect form={form} kind="manufacturer" value={state.manufacturerId} onChange={(v) => set({ manufacturerId: v })} />
          </Field>
          <Field label="Этап">
            <select value={state.stage} onChange={(e) => set({ stage: e.target.value as DealStage, probability: "" })} className={input}>
              {stageOrder.map((s) => (
                <option key={s} value={s}>
                  {t(stageLabels[s])}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Вероятность, %" hint={stageProbability != null ? t("Пусто — по этапу: {n} %", { n: stageProbability }) : undefined}>
            <input value={state.probability} onChange={(e) => set({ probability: e.target.value })} className={input} inputMode="numeric" />
          </Field>
          <Field label="Сумма">
            <input value={state.amount} onChange={(e) => set({ amount: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Валюта">
            <select value={state.currency} onChange={(e) => set({ currency: e.target.value })} className={input}>
              {form.currencies.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Тип договора" hint={schemeHints[state.scheme]}>
            <select value={state.scheme} onChange={(e) => set({ scheme: e.target.value as DealScheme })} className={input}>
              {(["ThroughUs", "Direct"] as const).map((s) => (
                <option key={s} value={s}>
                  {t(schemeLabels[s])}
                </option>
              ))}
            </select>
          </Field>
          {state.scheme === "Direct" && (
            <Field label="Комиссия продавца, %" hint="% от суммы сделки.">
              <input value={state.commissionPercent} onChange={(e) => set({ commissionPercent: e.target.value })} className={input} inputMode="decimal" />
            </Field>
          )}
          <Field label="Курс к суму" hint="На дату договора или оплаты.">
            <input value={state.exchangeRate} onChange={(e) => set({ exchangeRate: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Менеджер" hint={managerLocked ? "Менеджера меняет руководитель продаж." : undefined}>
            <ManagerSelect
              managers={form.manages ? form.managers : form.managers.filter((m) => m.id === form.userId || m.id === state.managerId)}
              value={state.managerId}
              onChange={(v) => set({ managerId: v })}
              disabled={managerLocked}
            />
          </Field>
          <Field label="Ожидаемое закрытие">
            <input type="date" value={state.expectedCloseDate} onChange={(e) => set({ expectedCloseDate: e.target.value })} className={input} />
          </Field>
        </div>
        <fieldset className={`${grid} rounded-xl border border-line p-3`}>
          <legend className="px-1 text-xs font-semibold text-ink-2">{t("Договор и исполнение")}</legend>
          <Field label="Дата договора">
            <input type="date" value={state.contractDate} onChange={(e) => set({ contractDate: e.target.value })} className={input} />
          </Field>
          <Field label="Номер договора в 1С">
            <input value={state.contractNumber} onChange={(e) => set({ contractNumber: e.target.value })} className={input} maxLength={100} />
          </Field>
          <Field label="Предоплата">
            <input type="date" value={state.prepaymentDate} onChange={(e) => set({ prepaymentDate: e.target.value })} className={input} />
          </Field>
          <Field label="Отгрузка">
            <input type="date" value={state.shipmentDate} onChange={(e) => set({ shipmentDate: e.target.value })} className={input} />
          </Field>
          <Field label="Монтаж и запуск">
            <input type="date" value={state.installationDate} onChange={(e) => set({ installationDate: e.target.value })} className={input} />
          </Field>
          <Field label="Месяц выручки" hint="Пусто — месяц договора.">
            <input type="month" value={state.revenueMonth} onChange={(e) => set({ revenueMonth: e.target.value })} className={input} />
          </Field>
        </fieldset>
        {state.stage === "Lost" && (
          <div className={`${grid} rounded-xl border border-bad/30 bg-bad-soft/40 p-3`}>
            <Field label="Причина проигрыша">
              <DictSelect form={form} kind="lossReason" value={state.lossReasonId} onChange={(v) => set({ lossReasonId: v })} />
            </Field>
            <Field label="Комментарий">
              <input value={state.lossComment} onChange={(e) => set({ lossComment: e.target.value })} className={input} maxLength={1000} />
            </Field>
          </div>
        )}
        <Field label="Примечание">
          <textarea value={state.notes} onChange={(e) => set({ notes: e.target.value })} className={area} maxLength={4000} />
        </Field>
      </form>
    </Sheet>
  );
}

/** Перевод сделки в «Проиграна» с канбана или из карточки: нужна причина (справочник) или комментарий. */
export function LossSheet({ open, onClose, form, dealId }: { open: boolean; onClose: () => void; form: FormData; dealId: string | null }) {
  const t = useT();
  const [reason, setReason] = useState<string | null>(null);
  const [comment, setComment] = useState("");
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setReason(null);
      setComment("");
      setError(null);
    }
  }, [open, setError]);
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!dealId) return;
    void run(`crm/deals/${dealId}/stage`, json("POST", { stage: "Lost", lossReasonId: reason, lossComment: orNull(comment) }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Сделка проиграна")} footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Отметить проигранной" />}>
      <form id="crm-form" onSubmit={submit} className="space-y-3">
        <Field label="Причина">
          <DictSelect form={form} kind="lossReason" value={reason} onChange={setReason} />
        </Field>
        <Field label="Комментарий" hint="Причина или комментарий — обязательно.">
          <textarea value={comment} onChange={(e) => setComment(e.target.value)} className={area} maxLength={1000} />
        </Field>
      </form>
    </Sheet>
  );
}

// ---------- Платёж по графику ----------

export function PaymentFormSheet({ open, onClose, dealId, payment, currency }: { open: boolean; onClose: () => void; dealId: string; payment: Payment | null; currency: string }) {
  const t = useT();
  const [state, setState] = useState({ dueDate: "", amount: "", paidOn: "", paidAmount: "", note: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setState(
        payment
          ? { dueDate: payment.dueDate, amount: String(payment.amount), paidOn: payment.paidOn ?? "", paidAmount: payment.paidAmount != null ? String(payment.paidAmount) : "", note: payment.note ?? "" }
          : { dueDate: todayIso(), amount: "", paidOn: "", paidAmount: "", note: "" },
      );
      setError(null);
    }
  }, [open, payment, setError]);
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const wrong = notNumber([["Сумма", state.amount], ["Оплачено", state.paidAmount]]);
    if (wrong) {
      setError(t("«{field}» — не число. Пишите цифрами: 1 200 000 или 1200000,50.", { field: t(wrong) }));
      return;
    }
    const body = { dueDate: state.dueDate || null, amount: numOrNull(state.amount), paidOn: state.paidOn || null, paidAmount: numOrNull(state.paidAmount), note: orNull(state.note) };
    void run(payment ? `crm/payments/${payment.id}` : `crm/deals/${dealId}/payments`, json(payment ? "PUT" : "POST", body), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t(payment ? "Платёж" : "Новый платёж")} subtitle={currency} footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="space-y-3">
        <Field label="Срок">
          <input type="date" value={state.dueDate} onChange={(e) => setState({ ...state, dueDate: e.target.value })} className={input} required />
        </Field>
        <Field label="Сумма">
          <input value={state.amount} onChange={(e) => setState({ ...state, amount: e.target.value })} className={input} inputMode="decimal" required />
        </Field>
        <Field label="Оплачен" hint="Дата оплаты; пусто — ещё не оплачен.">
          <input type="date" value={state.paidOn} onChange={(e) => setState({ ...state, paidOn: e.target.value })} className={input} />
        </Field>
        <Field label="Оплачено" hint="Пусто — вся сумма платежа.">
          <input value={state.paidAmount} onChange={(e) => setState({ ...state, paidAmount: e.target.value })} className={input} inputMode="decimal" />
        </Field>
        <Field label="Примечание">
          <input value={state.note} onChange={(e) => setState({ ...state, note: e.target.value })} className={input} maxLength={500} />
        </Field>
      </form>
    </Sheet>
  );
}

// ---------- Запись истории ----------

/**
 * Новая запись истории (звонок, встреча…) со следующим шагом или правка. Новая запись закрывает прежний невыполненный шаг автора по этому
 * клиенту и этой сделке.
 */
export function ActivityFormSheet({
  open,
  onClose,
  client,
  deals,
  dealId,
  activity,
}: {
  open: boolean;
  onClose: () => void;
  client: Ref;
  deals: Ref[];
  dealId?: string | null;
  activity: ActivityRow | null;
}) {
  const t = useT();
  const blank = { kind: "Call" as ActivityKind, date: todayIso(), summary: "", nextStep: "", nextStepDue: "", dealId: dealId ?? "" };
  const [state, setState] = useState(blank);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setState(
        activity
          ? { kind: activity.kind, date: activity.date, summary: activity.summary, nextStep: activity.nextStep ?? "", nextStepDue: activity.nextStepDue ?? "", dealId: activity.deal?.id ?? "" }
          : { ...blank, date: todayIso(), dealId: dealId ?? "" },
      );
      setError(null);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, activity, dealId]);
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const body = {
      clientId: client.id,
      dealId: state.dealId || null,
      kind: state.kind,
      date: state.date || null,
      summary: state.summary,
      nextStep: orNull(state.nextStep),
      nextStepDue: state.nextStepDue || null,
    };
    void run(activity ? `crm/activities/${activity.id}` : "crm/activities", json(activity ? "PUT" : "POST", body), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t(activity ? "Запись истории" : "Новая запись")} subtitle={client.name} footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="space-y-3">
        <div className={grid}>
          <Field label="Что было">
            <select value={state.kind} onChange={(e) => setState({ ...state, kind: e.target.value as ActivityKind })} className={input}>
              {(Object.keys(activityKindLabels) as ActivityKind[]).map((k) => (
                <option key={k} value={k}>
                  {t(activityKindLabels[k])}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Дата">
            <input type="date" value={state.date} onChange={(e) => setState({ ...state, date: e.target.value })} className={input} required />
          </Field>
        </div>
        {deals.length > 0 && (
          <Field label="Сделка">
            <select value={state.dealId} onChange={(e) => setState({ ...state, dealId: e.target.value })} className={input}>
              <option value="">{t("Без сделки")}</option>
              {deals.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.name}
                </option>
              ))}
            </select>
          </Field>
        )}
        <Field label="Итог">
          <textarea value={state.summary} onChange={(e) => setState({ ...state, summary: e.target.value })} className={area} required maxLength={4000} autoFocus
            placeholder={t("О чём договорились, что важно клиенту")} />
        </Field>
        <div className={grid}>
          <Field label="Следующий шаг">
            <input value={state.nextStep} onChange={(e) => setState({ ...state, nextStep: e.target.value })} className={input} maxLength={500} placeholder={t("Например: отправить КП")} />
          </Field>
          <Field label="Срок шага">
            <input type="date" value={state.nextStepDue} onChange={(e) => setState({ ...state, nextStepDue: e.target.value })} className={input} required={state.nextStep.trim() !== ""} />
          </Field>
        </div>
      </form>
    </Sheet>
  );
}

// ---------- Оборудование ----------

export function EquipmentFormSheet({
  open,
  onClose,
  form,
  client,
  deals,
  equipment,
}: {
  open: boolean;
  onClose: () => void;
  form: FormData;
  client: Ref;
  deals: Ref[];
  equipment: EquipmentRow | null;
}) {
  const t = useT();
  const blank = { manufacturerId: null as string | null, model: "", serialNumber: "", year: "", installedOn: "", warrantyUntil: "", lastServiceOn: "", dealId: "", inUse: true, notes: "" };
  const [state, setState] = useState(blank);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) {
      setState(
        equipment
          ? {
              manufacturerId: equipment.manufacturer?.id ?? null,
              model: equipment.model,
              serialNumber: equipment.serialNumber ?? "",
              year: equipment.year != null ? String(equipment.year) : "",
              installedOn: equipment.installedOn ?? "",
              warrantyUntil: equipment.warrantyUntil ?? "",
              lastServiceOn: equipment.lastServiceOn ?? "",
              dealId: equipment.deal?.id ?? "",
              inUse: equipment.inUse,
              notes: equipment.notes ?? "",
            }
          : blank,
      );
      setError(null);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, equipment]);
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const wrong = notNumber([["Год выпуска", state.year]]);
    if (wrong) {
      setError(t("«{field}» — не число. Пишите цифрами: 1 200 000 или 1200000,50.", { field: t(wrong) }));
      return;
    }
    const body = {
      clientId: client.id,
      manufacturerId: state.manufacturerId,
      model: state.model,
      serialNumber: orNull(state.serialNumber),
      year: numOrNull(state.year),
      installedOn: state.installedOn || null,
      warrantyUntil: state.warrantyUntil || null,
      lastServiceOn: state.lastServiceOn || null,
      dealId: state.dealId || null,
      inUse: state.inUse,
      notes: orNull(state.notes),
    };
    void run(equipment ? `crm/equipment/${equipment.id}` : "crm/equipment", json(equipment ? "PUT" : "POST", body), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t(equipment ? "Оборудование" : "Новое оборудование")} subtitle={client.name} size="xl"
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className={`${grid} items-start`}>
        <Field label="Производитель">
          <DictSelect form={form} kind="manufacturer" value={state.manufacturerId} onChange={(v) => setState({ ...state, manufacturerId: v })} />
        </Field>
        <Field label="Модель">
          <input value={state.model} onChange={(e) => setState({ ...state, model: e.target.value })} className={input} required maxLength={200} autoFocus />
        </Field>
        <Field label="Серийный номер">
          <input value={state.serialNumber} onChange={(e) => setState({ ...state, serialNumber: e.target.value })} className={input} maxLength={100} />
        </Field>
        <Field label="Год выпуска">
          <input value={state.year} onChange={(e) => setState({ ...state, year: e.target.value })} className={input} inputMode="numeric" maxLength={4} />
        </Field>
        <Field label="Установлено">
          <input type="date" value={state.installedOn} onChange={(e) => setState({ ...state, installedOn: e.target.value })} className={input} />
        </Field>
        <Field label="Гарантия до">
          <input type="date" value={state.warrantyUntil} onChange={(e) => setState({ ...state, warrantyUntil: e.target.value })} className={input} />
        </Field>
        <Field label="Последнее обслуживание">
          <input type="date" value={state.lastServiceOn} onChange={(e) => setState({ ...state, lastServiceOn: e.target.value })} className={input} />
        </Field>
        <Field label="Продано по сделке">
          <select value={state.dealId} onChange={(e) => setState({ ...state, dealId: e.target.value })} className={input}>
            <option value="">{t("Не по сделке")}</option>
            {deals.map((d) => (
              <option key={d.id} value={d.id}>
                {d.name}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Примечание" wide>
          <textarea value={state.notes} onChange={(e) => setState({ ...state, notes: e.target.value })} className={area} maxLength={2000} />
        </Field>
        <label className="flex items-center gap-2 text-sm text-ink-2 sm:col-span-2">
          <input type="checkbox" checked={state.inUse} onChange={(e) => setState({ ...state, inUse: e.target.checked })} className="size-4 accent-[var(--color-accent)]" />
          {t("В работе у клиента")}
        </label>
      </form>
    </Sheet>
  );
}

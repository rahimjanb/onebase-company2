// Платежи заявок по типу закупки (этап 6 плана): блок «Платежи» в карточке, колонка «Оплата» списка, страница «Финансы закупок».
// Чистые функции проверяются тестами: node --test src/lib/procurement-payments.test.mjs.
import type { TermsPart } from "./procurement-process.ts";

export type PaymentParty = "client" | "supplier";
export type PaymentStatus = "paid" | "overdue" | "due";
/** Чем подтверждена оплата: bank — сверка с выпиской, mark — отметка финансов, partial — сверено частично. */
export type PaymentConfirmation = "bank" | "mark" | "partial";

export type PaymentRow = {
  id: string;
  party: PaymentParty;
  orderNumber: string | null;
  date: string;
  amount: number;
  currency: string;
  amountUzs: number | null;
  paidOn: string | null;
  matched: number;
  status: PaymentStatus;
  confirmation: PaymentConfirmation | null;
  counterparty: string | null;
  document: string | null;
  note: string | null;
  scheduled: boolean;
};

export type PaymentTotal = { party: PaymentParty; currency: string; planned: number; paid: number; overdue: number; expected: number };
export type PaymentTerms = { name: string; summary: string; individual: boolean; currency: string | null; dayKind: string; parts: TermsPart[] };

export type RequestPayments = {
  requestId: string;
  hasClient: boolean;
  clientAmount: number | null;
  clientCurrency: string | null;
  supplierTerms: PaymentTerms | null;
  clientTerms: PaymentTerms | null;
  prepaymentRequired: boolean;
  prepaymentPercent: number;
  serviceNote: string | null;
  parties: PaymentParty[];
  pending: boolean;
  rows: PaymentRow[];
  totals: PaymentTotal[];
  canEditSale: boolean;
  canSchedule: boolean;
  canMarkPaid: boolean;
  canEditTerms: boolean;
  version: number;
};

export type FinanceRow = {
  requestId: string;
  number: string;
  title: string;
  typeName: string | null;
  clientName: string | null;
  status: string;
  purchase: number;
  cost: number;
  sale: number | null;
  difference: number | null;
  grossProfit: number | null;
  clientPrepaid: number;
  supplierPrepaid: number;
  outPaid: number;
  outUnpaid: number;
  outOverdue: number;
  inPaid: number;
  inUnpaid: number;
  inOverdue: number;
  missingRate: boolean;
};

export type FinanceTotals = {
  purchase: number;
  cost: number;
  sale: number;
  difference: number;
  grossProfit: number;
  clientPrepaid: number;
  supplierPrepaid: number;
  paid: number;
  unpaid: number;
  overdue: number;
  expected: number;
  outPaid: number;
  outUnpaid: number;
  outOverdue: number;
  inPaid: number;
  inUnpaid: number;
  inOverdue: number;
  requests: number;
  withoutRate: number;
};

export type ProcurementFinance = { from: string; to: string; totals: FinanceTotals; rows: FinanceRow[]; overdue: PaymentRow[]; upcoming: PaymentRow[] };

/** Основания частей оплаты — как в настройках условий (ProcurementSetupRules.PaymentBases). */
export const paymentBases: { value: string; title: string }[] = [
  { value: "OrderDate", title: "Дата заказа" },
  { value: "Approval", title: "Согласование" },
  { value: "SupplierShipment", title: "Отгрузка поставщиком" },
  { value: "Receipt", title: "Поступление на склад" },
  { value: "ClientShipment", title: "Отгрузка клиенту" },
  { value: "InvoiceDate", title: "Дата счёта" },
  { value: "Manual", title: "Дата вручную" },
];

/** Основания для стороны: отгрузка поставщиком — только поставщику, отгрузка клиенту — только клиенту (как проверяет сервер). */
export function basesFor(party: PaymentParty): { value: string; title: string }[] {
  return paymentBases.filter((b) => (party === "supplier" ? b.value !== "ClientShipment" : b.value !== "SupplierShipment"));
}

export function baseTitle(base: string): string {
  return paymentBases.find((b) => b.value === base)?.title ?? base;
}

export const statusLook: Record<PaymentStatus, { label: string; tone: string }> = {
  paid: { label: "оплачено", tone: "bg-ok-soft text-ok" },
  overdue: { label: "просрочено", tone: "bg-bad-soft text-bad" },
  due: { label: "ожидается", tone: "bg-muted text-ink-2" },
};

/** Подпись подтверждения: оплата считается выполненной только по выписке или отметке финансов (не по статусу заявки). */
export function confirmationLabel(c: PaymentConfirmation | null): string | null {
  if (c === "bank") return "сверено с выпиской";
  if (c === "mark") return "отметка финансов";
  if (c === "partial") return "сверено частично";
  return null;
}

/** Колонка «Оплата» в списке заявок: paid — всё оплачено, overdue — есть просрочка, due — есть платежи к оплате. */
export const rowPaymentLook: Record<PaymentStatus, { label: string; tone: string }> = {
  paid: { label: "оплачено", tone: "text-ok" },
  overdue: { label: "просрочка оплаты", tone: "font-semibold text-bad" },
  due: { label: "ожидает оплаты", tone: "text-ink-3" },
};

/** Часть условий строкой: «30 % · отгрузка клиенту +10 дн.» / «1 000 000 · дата заказа». */
export function partText(p: Pick<TermsPart, "percent" | "amount" | "base" | "offsetDays">, money: (n: number) => string): string {
  const size = p.amount !== null ? money(p.amount) : `${p.percent ?? 0} %`;
  const shift = p.offsetDays === 0 ? "" : p.offsetDays > 0 ? ` +${p.offsetDays}` : ` ${p.offsetDays}`;
  return `${size} · ${baseTitle(p.base).toLowerCase()}${shift ? `${shift} дн.` : ""}`;
}

/** Сумма процентов частей (подсказка «должно быть 100 %»). */
export function partsPercent(parts: Pick<TermsPart, "percent">[]): number {
  return Math.round(parts.reduce((sum, p) => sum + (p.percent ?? 0), 0) * 100) / 100;
}

/** Ошибка частей до отправки на сервер (сервер проверяет так же): нет частей, пустой процент/сумма, сумма процентов больше 100. */
export function partsProblem(parts: Pick<TermsPart, "percent" | "amount" | "offsetDays">[]): string | null {
  if (parts.length === 0) return "Добавьте хотя бы одну часть оплаты.";
  if (parts.some((p) => (p.percent === null || p.percent <= 0) && (p.amount === null || p.amount <= 0))) return "У каждой части — процент или сумма больше нуля.";
  if (parts.some((p) => p.offsetDays < -365 || p.offsetDays > 365)) return "Сдвиг части — от −365 до 365 дней.";
  if (partsPercent(parts) > 100) return "Сумма процентов частей больше 100 %.";
  return null;
}

/** Строки стороны по дате; итоги стороны. */
export function partyRows(data: Pick<RequestPayments, "rows">, party: PaymentParty): PaymentRow[] {
  return data.rows.filter((r) => r.party === party).sort((a, b) => a.date.localeCompare(b.date));
}

export function partyTotals(data: Pick<RequestPayments, "totals">, party: PaymentParty): PaymentTotal[] {
  return data.totals.filter((t) => t.party === party);
}

/** Стороны блока: клиент — если в заявке есть клиент или есть строки клиента; поставщик — всегда. */
export function shownParties(data: Pick<RequestPayments, "hasClient" | "rows">): PaymentParty[] {
  return data.hasClient || data.rows.some((r) => r.party === "client") ? ["client", "supplier"] : ["supplier"];
}

/** Можно ли снять отметку: строку, сверенную с выпиской полностью, не снять (сверку снимают в «AI-финансисте»). */
export function canUnmark(row: Pick<PaymentRow, "paidOn" | "matched" | "amount">): boolean {
  return row.paidOn !== null && row.matched < row.amount;
}

/** Параметры страницы «Финансы закупок» → запрос API (пустые — не передаются). */
export function financeQuery(params: { from?: string; to?: string; typeId?: string; clientId?: string; supplierId?: string; overdue?: string }): string {
  const q = new URLSearchParams();
  const date = /^\d{4}-\d{2}-\d{2}$/;
  const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
  if (params.from && date.test(params.from)) q.set("from", params.from);
  if (params.to && date.test(params.to)) q.set("to", params.to);
  if (params.typeId && guid.test(params.typeId)) q.set("typeId", params.typeId);
  if (params.clientId && guid.test(params.clientId)) q.set("clientId", params.clientId);
  if (params.supplierId && guid.test(params.supplierId)) q.set("supplierId", params.supplierId);
  if (params.overdue === "1" || params.overdue === "true") q.set("overdue", "true");
  return q.size ? `?${q}` : "";
}

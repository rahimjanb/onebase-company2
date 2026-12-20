// «Сервис»: заявки клиентов по оборудованию, выезды инженеров, запчасти, плановое ТО, загрузка инженеров. Типы ответов api/service/* и подписи.

import type { Page, Ref } from "./crm";

export type ServiceKind = "Commissioning" | "Maintenance" | "Repair" | "Warranty" | "Consultation";
export type ServicePriority = "Low" | "Normal" | "High" | "Urgent";
/** Статус заявки — по событиям (выезды, диагноз, запчасти, оплата), не выбирается вручную; закрытие — «выполнена» или «отменена». */
export type ServiceStatus =
  | "New"
  | "Assigned"
  | "Planned"
  | "InProgress"
  | "Diagnosed"
  | "QuoteSent"
  | "QuoteAccepted"
  | "AwaitingPayment"
  | "Paid"
  | "AwaitingInvoice"
  | "WaitingParts"
  | "PartsArrived"
  | "ReadyToIssue"
  | "PartsIssued"
  | "AwaitingRevisit"
  | "Repaired"
  | "Done"
  | "Cancelled";
export type PlanState = "overdue" | "soon" | "planned" | "ok" | "nointerval";

export type ServiceEquipment = { id: string; model: string; manufacturer: string | null; serialNumber: string | null; warrantyUntil: string | null };

export type ServiceRow = {
  id: string;
  number: number;
  title: string;
  client: Ref;
  equipment: ServiceEquipment | null;
  kind: ServiceKind;
  priority: ServicePriority;
  status: ServiceStatus;
  openedOn: string;
  dueDate: string | null;
  plannedOn: string | null;
  closedOn: string | null;
  engineer: Ref | null;
  billable: boolean;
  overdue: boolean;
  visits: number;
  hours: number;
  labor: number;
  parts: number;
  total: number;
  expenses: number;
  /** Стоимость выездов и диагностики для клиента, сум. */
  fees?: number;
  statusLabel?: string | null;
  /** Решение по гарантии: true — гарантийный случай, false — платный ремонт, null — не решено. */
  warranty?: boolean | null;
};

export type ServiceTotals = { open: number; urgent: number; overdue: number; waitingParts: number; unassigned: number; doneThisMonth: number; hoursThisMonth: number };

export type ServicePage = Page<ServiceRow> & { totals: ServiceTotals };

/** Данные форм: инженеры, ведёт ли пользователь все заявки, инженер ли он, касса ли (принимает деньги, возвраты). */
export type ServiceOptions = { engineers: Ref[]; manages: boolean; engineer: boolean; userId: string; cash?: boolean };

/** Выезд: проведённый (Done) или запланированный (Planned); стоимость выезда и диагностики для клиента. */
export type ServiceVisit = {
  id: string;
  date: string;
  engineer: Ref | null;
  hours: number;
  laborAmount: number;
  expenses: number;
  summary: string | null;
  status?: "Done" | "Planned";
  visitFee?: number;
  diagnosticsFee?: number;
};

/** Этап строки запчасти карточкой склада. */
export type ServicePartStage = "new" | "reserved" | "ordered" | "purchase" | "issued" | "returned" | "cancelled";

/**
 * Запчасть заявки. До полного цикла — позиция 1С (itemId, code) или название; карточкой склада — stockItemId, артикул, себестоимость, выдано и
 * возвращено, заявка снабжения, остаток, резерв, заказано и этап.
 */
export type ServicePart = {
  id: string;
  itemId: string | null;
  name: string;
  code: string | null;
  unit: string | null;
  quantity: number;
  price: number | null;
  amount: number;
  stockItemId?: string | null;
  article?: string | null;
  unitCost?: number | null;
  costSource?: "Stock" | "Invoice" | "Manual" | null;
  issuedQty?: number;
  returnedQty?: number;
  cancelled?: boolean;
  requestId?: string | null;
  requestNumber?: string | null;
  onHand?: number;
  available?: number;
  reserved?: number;
  onOrder?: number;
  stage?: ServicePartStage | null;
  /** Цена поставщика за единицу (заказ или предложение) — для недостающего. */
  invoiceCost?: number | null;
  /** Источники цены строк КП по этой запчасти через запятую: Stock, Invoice, Manual, Price (цена продажи вручную). */
  priceSource?: string | null;
  /** Модели оборудования, к которым подходит деталь (каталог применяемости). */
  models?: string[] | null;
  /** Закупка за единицу из действующего КП и её валюта (UZS, EUR, USD) — в том числе своя закупка, указанная вручную. */
  quoteCost?: number | null;
  quoteCurrency?: string | null;
};

/** КП по платной заявке: действующее — последнее не отменённое; устарело — запчасти заявки изменились после сборки. */
export type ServiceQuote = {
  id: string;
  number: string;
  date: string;
  status: "Draft" | "Sent" | "Accepted" | "Rejected" | "Cancelled";
  subtotal: number;
  total: number;
  prepaymentPercent: number;
  prepayment: number;
  outdated: boolean;
  active: boolean;
  cancelReason: string | null;
};

/** Заявка подробно: телефон и адрес, решение по гарантии и подсказка по оборудованию, диагноз, ремонт завершён. */
export type ServiceDetails = {
  contactPhone: string | null;
  address: string | null;
  warranty: boolean | null;
  warrantyHint: boolean;
  diagnosis: string | null;
  requiredWork: string | null;
  diagnosedAt: string | null;
  diagnosedBy: string | null;
  repairedAt: string | null;
  repairedBy: string | null;
  statusLabel: string;
  /** Стоимость работ по ремонту для клиента (платная), сум без НДС. */
  repairPrice?: number | null;
};

export type ServiceEvent = {
  id: string;
  at: string;
  kind: string;
  text: string;
  actor: string | null;
  fromStatus: ServiceStatus | null;
  toStatus: ServiceStatus | null;
  refType: string | null;
  refId: string | null;
};

export type ServiceSupply = { id: string; number: string; status: string; statusLabel: string; createdAt: string };
export type ServiceStockDoc = { id: string; number: string; kind: string; at: string; receiver: string | null; comment: string | null; lines: string };

export type ServiceClient = { id: string; name: string; phone: string | null; address: string | null; contactName: string | null; contactPhone: string | null };

export type ServiceCard = {
  ticket: ServiceRow;
  description: string | null;
  contact: string | null;
  resolution: string | null;
  deal: Ref | null;
  createdBy: Ref | null;
  createdAt: string;
  client: ServiceClient;
  visits: ServiceVisit[];
  partLines: ServicePart[];
  canEdit: boolean;
  details?: ServiceDetails | null;
  /** История заявки: создание, выезды, диагноз, запчасти, снабжение, склад, статусы. */
  events?: ServiceEvent[] | null;
  supply?: ServiceSupply[] | null;
  documents?: ServiceStockDoc[] | null;
  /** Что мешает выполнить заявку (пусто — можно). */
  closeProblems?: string[] | null;
  /** Расходы компании: гарантийная выдача по себестоимости и расходы на выезды, сум. */
  costs?: { warrantyParts: number; expenses: number } | null;
  /** КП по заявке (платная): все редакции. */
  quotes?: ServiceQuote[] | null;
  /** Закупки и инвойсы: предложения поставщиков с инвойсом и заказы по запчастям заявки. */
  purchases?: ServicePurchase[] | null;
  /** Оплаты и продажи по заявке (гарантийная без денег — нет). */
  money?: ServiceMoneyInfo | null;
};

export type ServicePaymentMethod = "Cash" | "Bank";
export type ServicePaymentStatus = "AtEngineer" | "Posted" | "Cancelled";
export type ServiceCancelMoney = "Advance" | "Refund";

/**
 * Оплата по заявке: наличные у инженера (ещё не сданы в кассу), проведённая (есть оплата клиента в журнале CRM) или отменённая; возврат
 * денег — отрицательная сумма со ссылкой на исходную оплату (refundOfId). refunded — сколько по этой оплате уже возвращено.
 */
export type ServicePaymentRow = {
  id: string;
  method: ServicePaymentMethod;
  status: ServicePaymentStatus;
  statusLabel: string;
  amount: number;
  date: string;
  invoiceNumber: string | null;
  documentNumber: string | null;
  note: string | null;
  receivedBy: string | null;
  postedBy: string | null;
  postedAt: string | null;
  receiptId: string | null;
  refundOfId: string | null;
  refunded: number;
  cancelReason: string | null;
  canPost: boolean;
  canCancel: boolean;
  canRefund: boolean;
};

/** Продажа по заявке: запчасти (при выдаче, со списанием со склада) или услуги (при выполнении или отмене), сум с НДС. */
export type ServiceSaleRow = {
  id: string;
  number: string;
  date: string;
  kind: "Parts" | "Services";
  status: "Posted" | "Cancelled";
  amount: number;
  lines: string;
  stockDocument: string | null;
  cancelReason: string | null;
};

/** Услуга к продаже при выполнении: выезд, диагностика или работы, сум с НДС. */
export type ServiceChargeLine = { kind: "Visit" | "Diagnostics" | "Labor"; name: string; amount: number };

/**
 * Деньги заявки: итог КП и нужная до выдачи оплата, счёт на оплату; оплачено (у инженера + проведено − возвращено), продано; баланс —
 * продано минус оплачено (больше нуля — клиент должен, меньше — переплата); что будет продано при выполнении; решение по деньгам при отмене.
 */
export type ServiceMoneyInfo = {
  quoteTotal: number | null;
  required: number;
  invoiceNumber: string | null;
  invoicedOn: string | null;
  paid: number;
  atEngineer: number;
  posted: number;
  refunded: number;
  sold: number;
  balance: number;
  charges: ServiceChargeLine[];
  chargesTotal: number;
  cancelMoney: ServiceCancelMoney | null;
  toRefund: number;
  payments: ServicePaymentRow[];
  sales: ServiceSaleRow[];
  canRecordCash: boolean;
  canRecordBank: boolean;
  canInvoice: boolean;
};

/** Записать оплату: наличные у инженера (posted не указан) или касса — проведённой, с номером ПКО / платёжного поручения. */
export type ServicePaymentInput = {
  method: ServicePaymentMethod;
  amount: number;
  date?: string | null;
  documentNumber?: string | null;
  invoiceNumber?: string | null;
  note?: string | null;
  posted?: boolean | null;
  clientKey?: string | null;
};

export type ServiceRefundInput = { amount: number; method: ServicePaymentMethod; date?: string | null; documentNumber: string; reason: string; clientKey?: string | null };

/** Отмена заявки: причина; деньги клиента сверх проданного — оставить авансом или вернуть; выставить проведённые выезды и диагностику. */
export type ServiceCancelInput = { reason: string; money?: ServiceCancelMoney | null; billServices?: boolean };

/** Касса сервиса: наличные у инженеров (сколько дней не сданы) и деньги к возврату по отменённым заявкам. */
export type ServiceCashDesk = {
  atEngineers: { paymentId: string; ticketId: string; ticketNumber: number; client: string; amount: number; date: string; receivedBy: string | null; days: number; note: string | null }[];
  atEngineersTotal: number;
  refunds: { ticketId: string; ticketNumber: number; client: string; amount: number; cancelledOn: string | null }[];
  refundsTotal: number;
};

export const paymentMethodLabels: Record<ServicePaymentMethod, string> = { Cash: "Наличные", Bank: "По счёту" };

export const paymentStatusTone: Record<ServicePaymentStatus, string> = {
  AtEngineer: "bg-warn-soft text-warn",
  Posted: "bg-ok-soft text-ok",
  Cancelled: "bg-muted text-ink-3",
};

export const cancelMoneyLabels: Record<ServiceCancelMoney, string> = { Advance: "Оставить авансом клиента", Refund: "Вернуть клиенту" };


export type ServiceMoney = { currency: string; amount: number };

/**
 * Закупка запчастей по заявке: Offer — цена и инвойс поставщика (заказа ещё нет), Order — заказ поставщику; инвойс, оплачено и к оплате
 * поставщику по валютам, затраты (таможня, пошлина, фрахт…), доставка словами, приходы на склад, позиции заявки.
 */
export type ServicePurchase = {
  kind: "Offer" | "Order";
  id: string;
  number: string | null;
  status: string;
  statusLabel: string;
  supplier: string;
  requestId: string;
  requestNumber: string;
  orderDate: string | null;
  expectedDate: string | null;
  deliveryDays: number | null;
  invoiceNumber: string | null;
  invoiceDate: string | null;
  invoiceCurrency: string | null;
  invoiceAmount: number | null;
  paid: ServiceMoney[];
  unpaid: ServiceMoney[];
  /** Затраты в себестоимости, сум. */
  costsUzs: number;
  shippedOn: string | null;
  clearedOn: string | null;
  customsDeclaration: string | null;
  delivery: string;
  receipts: string[];
  lines: { name: string; article: string | null; quantity: number; unitPrice: number; received: number }[];
  costs?: { kind: string; label: string; amount: number; currency: string; paidOn: string | null; inCost: boolean }[] | null;
};

export type ServicePlanRow = {
  equipmentId: string;
  client: Ref;
  model: string;
  manufacturer: string | null;
  serialNumber: string | null;
  intervalMonths: number | null;
  lastServiceOn: string | null;
  installedOn: string | null;
  nextService: string | null;
  daysLeft: number | null;
  warrantyUntil: string | null;
  state: PlanState;
  openTicketId: string | null;
  openTicketNumber: number | null;
};

export type ServicePlan = { rows: ServicePlanRow[]; overdue: number; soon: number; planned: number; noInterval: number };

export type ServiceEngineerRow = { engineer: Ref; visits: number; hours: number; labor: number; expenses: number; done: number; open: number; overdue: number };
export type ServiceKindRow = { kind: ServiceKind; opened: number; done: number; hours: number; labor: number; parts: number };
export type ServiceReport = {
  from: string;
  to: string;
  engineers: ServiceEngineerRow[];
  kinds: ServiceKindRow[];
  hours: number;
  labor: number;
  parts: number;
  expenses: number;
  avgCloseDays: number | null;
  /** Деньги сервиса за период: выручка (запчасти, услуги), расходы на гарантию, поступило; наличные у инженеров сейчас. */
  money?: { partsRevenue: number; servicesRevenue: number; warrantyParts: number; warrantyVisits: number; received: number; atEngineers: number } | null;
};

export const serviceKindLabels: Record<ServiceKind, string> = {
  Commissioning: "Пусконаладка",
  Maintenance: "Плановое ТО",
  Repair: "Ремонт",
  Warranty: "Гарантия",
  Consultation: "Консультация",
};

export const servicePriorityLabels: Record<ServicePriority, string> = { Low: "Низкая", Normal: "Обычная", High: "Высокая", Urgent: "Авария" };

export const servicePriorityTone: Record<ServicePriority, string> = {
  Low: "bg-muted text-ink-3",
  Normal: "bg-muted text-ink-2",
  High: "bg-warn-soft text-warn",
  Urgent: "bg-bad-soft text-bad",
};

export const serviceStatusLabels: Record<ServiceStatus, string> = {
  New: "Новая",
  Assigned: "Назначен инженер",
  Planned: "Запланирован выезд",
  InProgress: "В работе",
  Diagnosed: "Диагностика завершена",
  QuoteSent: "Ожидает согласования КП",
  QuoteAccepted: "КП согласовано",
  AwaitingPayment: "Ожидает оплаты",
  Paid: "Оплачено",
  AwaitingInvoice: "Ожидает инвойс",
  WaitingParts: "Ожидает поступления запчастей",
  PartsArrived: "Запчасти поступили",
  ReadyToIssue: "Готово к выдаче",
  PartsIssued: "Запчасти выданы",
  AwaitingRevisit: "Ожидает повторного выезда",
  Repaired: "Ремонт завершён",
  Done: "Выполнена",
  Cancelled: "Отменена",
};

export const serviceStatusTone: Record<ServiceStatus, string> = {
  New: "bg-accent-soft text-accent",
  Assigned: "bg-accent-soft text-accent",
  Planned: "bg-accent-soft text-accent",
  InProgress: "bg-warn-soft text-warn",
  Diagnosed: "bg-warn-soft text-warn",
  QuoteSent: "bg-warn-soft text-warn",
  QuoteAccepted: "bg-warn-soft text-warn",
  AwaitingPayment: "bg-bad-soft text-bad",
  Paid: "bg-ok-soft text-ok",
  AwaitingInvoice: "bg-warn-soft text-warn",
  WaitingParts: "bg-warn-soft text-warn",
  PartsArrived: "bg-ok-soft text-ok",
  ReadyToIssue: "bg-ok-soft text-ok",
  PartsIssued: "bg-accent-soft text-accent",
  AwaitingRevisit: "bg-warn-soft text-warn",
  Repaired: "bg-ok-soft text-ok",
  Done: "bg-ok-soft text-ok",
  Cancelled: "bg-muted text-ink-3",
};

/** Порядок статусов по ходу заявки: до диагноза, КП и оплата, запчасти, ремонт, закрытие. */
export const serviceStatusOrder: ServiceStatus[] = [
  "New",
  "Assigned",
  "Planned",
  "InProgress",
  "Diagnosed",
  "QuoteSent",
  "QuoteAccepted",
  "AwaitingPayment",
  "Paid",
  "AwaitingInvoice",
  "WaitingParts",
  "PartsArrived",
  "ReadyToIssue",
  "PartsIssued",
  "AwaitingRevisit",
  "Repaired",
  "Done",
  "Cancelled",
];
export const serviceKindOrder: ServiceKind[] = ["Repair", "Maintenance", "Warranty", "Commissioning", "Consultation"];
export const servicePriorityOrder: ServicePriority[] = ["Urgent", "High", "Normal", "Low"];

export const planStateLabels: Record<PlanState, string> = {
  overdue: "ТО просрочено",
  soon: "ТО скоро",
  planned: "Заявка открыта",
  ok: "В графике",
  nointerval: "Интервал не задан",
};

export const planStateTone: Record<PlanState, string> = {
  overdue: "bg-bad-soft text-bad",
  soon: "bg-warn-soft text-warn",
  planned: "bg-accent-soft text-accent",
  ok: "bg-ok-soft text-ok",
  nointerval: "bg-muted text-ink-3",
};

export const isClosed = (status: ServiceStatus) => status === "Done" || status === "Cancelled";

/** Запчасть для выбора: карточка склада или деталь каталога завода (карточка заведётся при выборе); остаток, себестоимость, подходит ли к модели. */
export type ServicePartOption = {
  itemId: string | null;
  catalogPartId: string | null;
  article: string;
  name: string;
  unit: string | null;
  onHand: number;
  available: number;
  unitCost: number | null;
  fits: boolean;
};

export const partStageLabels: Record<ServicePartStage, string> = {
  new: "Не передана на склад",
  reserved: "В резерве",
  ordered: "Заказана",
  purchase: "Ждёт закупки",
  issued: "Выдана",
  returned: "Возвращена",
  cancelled: "Отменена",
};

export const partStageTone: Record<ServicePartStage, string> = {
  new: "bg-muted text-ink-2",
  reserved: "bg-ok-soft text-ok",
  ordered: "bg-accent-soft text-accent",
  purchase: "bg-warn-soft text-warn",
  issued: "bg-accent-soft text-accent",
  returned: "bg-muted text-ink-3",
  cancelled: "bg-muted text-ink-3",
};

const priceSourceLabels: Record<string, string> = { Stock: "Склад", Invoice: "Инвойс поставщика", Manual: "Вручную", Price: "Цена вручную" };

/** Источник цены строки: из КП (через запятую: Stock, Invoice, Manual, Price), иначе — источник себестоимости; подписи по-русски. */
export function priceSourceText(part: Pick<ServicePart, "priceSource" | "costSource">): string | null {
  const codes = (part.priceSource ?? part.costSource ?? "").split(",").map((x) => x.trim()).filter(Boolean);
  return codes.length === 0 ? null : codes.map((c) => priceSourceLabels[c] ?? c).join(", ");
}

/** Строка карточкой склада (полный цикл): резерв, выдача, возврат. Иначе — прежняя строка (позиция 1С или название). */
export const isStockPart = (p: ServicePart) => Boolean(p.stockItemId);

/** Сколько можно выдать сейчас: в резерве под заявку, но не больше, чем ещё нужно; строка передана на склад и не отменена. */
export function issuable(p: ServicePart): number {
  if (!isStockPart(p) || p.cancelled || !p.requestId) return 0;
  return Math.max(0, Math.min(p.reserved ?? 0, p.quantity - (p.issuedQty ?? 0)));
}

/** Сколько можно вернуть на склад: выдано минус уже возвращено. */
export const returnable = (p: ServicePart) => (isStockPart(p) ? Math.max(0, (p.issuedQty ?? 0) - (p.returnedQty ?? 0)) : 0);

/** Деньги клиента по заявке сверх проданного — при отмене их оставляют авансом или возвращают. */
export const moneyLeft = (m: Pick<ServiceMoneyInfo, "paid" | "sold">) => Math.max(0, m.paid - m.sold);

export const eventKindLabels: Record<string, string> = {
  Created: "Создана",
  Updated: "Изменена",
  Status: "Статус",
  Visit: "Выезд",
  Diagnosis: "Диагностика",
  Parts: "Запчасти",
  Supply: "Снабжение",
  Invoice: "Инвойс",
  Ordered: "Заказ",
  Received: "Поступление",
  Issued: "Выдача",
  Returned: "Возврат",
  Quote: "КП",
  Payment: "Оплата",
  Repaired: "Ремонт",
  Closed: "Закрытие",
  Cancelled: "Отмена",
  Reopened: "В работу",
};

export const saleKindLabels: Record<ServiceSaleRow["kind"], string> = { Parts: "Запчасти", Services: "Услуги" };

export const serviceCashHref = "/service/cash";

/** Ключ повтора формы (UUID): одна форма — одна операция, повторное нажатие или обрыв связи не проведут её второй раз. */
/** Закупка за единицу: себестоимость склада, цена поставщика по заявке снабжения, иначе закупка из КП (валюта — если не сумы). */
export function partPurchase(p: ServicePart): { amount: number; currency: string | null } | null {
  if (p.unitCost != null) return { amount: p.unitCost, currency: null };
  if (p.invoiceCost != null) return { amount: p.invoiceCost, currency: null };
  if (p.quoteCost != null) return { amount: p.quoteCost, currency: p.quoteCurrency && p.quoteCurrency !== "UZS" ? p.quoteCurrency : null };
  return null;
}

/** Цена продажи за единицу без НДС: указанная, иначе сумма строки (из КП) на количество. */
export function partUnitPrice(p: ServicePart): number | null {
  if (p.price !== null) return p.price;
  return p.amount > 0 && p.quantity > 0 ? Math.round((p.amount / p.quantity) * 100) / 100 : null;
}

/**
 * Сколько клиенту ещё оплатить, сум: ожидаемое (КП с НДС или продано — что больше; у отменённой заявки — только продано) минус оплачено.
 * Меньше нуля — переплата.
 */
export function clientToPay(m: Pick<ServiceMoneyInfo, "quoteTotal" | "sold" | "paid">, cancelled: boolean): number {
  const expected = cancelled ? m.sold : Math.max(m.quoteTotal ?? 0, m.sold);
  return Math.round((expected - m.paid) * 100) / 100;
}

/** Момент события по Ташкенту: «20.12.2026 14:05». */
export function momentTimeLabel(iso: string | null | undefined): string {
  const ms = iso ? Date.parse(iso) : NaN;
  if (Number.isNaN(ms)) return "—";
  const local = new Date(ms + 5 * 3600_000);
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${pad(local.getUTCDate())}.${pad(local.getUTCMonth() + 1)}.${local.getUTCFullYear()} ${pad(local.getUTCHours())}:${pad(local.getUTCMinutes())}`;
}

export function newKey(): string {
  if (typeof crypto !== "undefined" && "randomUUID" in crypto) return crypto.randomUUID();
  const hex = Array.from({ length: 32 }, () => Math.floor(Math.random() * 16).toString(16)).join("");
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-4${hex.slice(13, 16)}-a${hex.slice(17, 20)}-${hex.slice(20)}`;
}

export const serviceBase = "/service";
export const servicePlanHref = "/service/plan";
export const serviceReportHref = "/service/report";
export const serviceTicketHref = (id: string) => `/service/${id}`;

/** Номер заявки: «№ 17». */
export const ticketNumber = (n: number) => `№ ${n}`;

/** Часы числом: «4,5»; ноль — null (в таблице — «—»). Единица «ч» — в подписи через t("{n} ч"). */
export function hoursNumber(hours: number, locale = "ru-RU"): string | null {
  if (!hours) return null;
  return new Intl.NumberFormat(locale, { maximumFractionDigits: 2 }).format(hours);
}

/** Дней до ТО: «через 26 дн.», «просрочено на 100 дн.», «сегодня»; нет даты — «—». */
export function daysLeftLabel(days: number | null): { text: string; vars: Record<string, number> } {
  if (days === null) return { text: "—", vars: {} };
  if (days === 0) return { text: "сегодня", vars: {} };
  return days > 0 ? { text: "через {n} дн.", vars: { n: days } } : { text: "просрочено на {n} дн.", vars: { n: -days } };
}

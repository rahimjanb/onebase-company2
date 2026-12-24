// Оплаты поставщику по поставкам ВЭД: типы ответов api/crm/shipments/{id}/payments и api/crm/deals/{id}/supplier, статус строки, ссылка
// плитки «Поставщику» и проверка формы оплаты. Каждая строка графика — это строка «Финансы → Плановые платежи»: отметка об оплате одна на оба места.
// Без зависимостей от "@/": модуль проверяется node --test.

export type ShipmentPaymentRow = {
  id: string;
  date: string;
  amount: number;
  currency: string;
  paidOn: string | null;
  /** Оплачено: отмечено — вся сумма, иначе сверено с выпиской. */
  paid: number;
  /** Сверено с оплатами ДДС (выписка банка). */
  matched: number;
  rate: number | null;
  counterparty: string | null;
  documentNumber: string | null;
  note: string | null;
  overdue: boolean;
};

/** Итог по валюте: всего (инвойс, а без него — график), в графике, оплачено, осталось, просрочено, не распределено (инвойс − график). */
export type SupplierMoneyLine = { currency: string; total: number; scheduled: number; paid: number; left: number; overdue: number; unscheduled: number };

export type SupplierNextPayment = { date: string; amount: number; currency: string };

export type ShipmentPayments = {
  items: ShipmentPaymentRow[];
  totals: SupplierMoneyLine[];
  next: SupplierNextPayment | null;
  supplier: string | null;
  invoiceNumber: string | null;
  invoiceCurrency: string;
  canPlan: boolean;
  canPay: boolean;
  canLink: boolean;
};

export type LinkablePaymentRow = {
  id: string;
  date: string;
  amount: number;
  currency: string;
  category: string;
  counterparty: string | null;
  documentNumber: string | null;
  note: string | null;
  paidOn: string | null;
};

export type DealSupplierSummary = {
  totals: SupplierMoneyLine[];
  next: SupplierNextPayment | null;
  shipments: { id: string; name: string }[];
  clientPaidUzs: number | null;
  supplierPaidUzs: number | null;
  differenceUzs: number | null;
  missingRates: string[];
};

export type SupplierPaymentStatus = "paid" | "overdue" | "partly" | "open";

/** Статус строки: оплачена; просрочена; частично сверена с выпиской; ждёт оплаты. */
export function supplierPaymentStatus(row: Pick<ShipmentPaymentRow, "paidOn" | "matched" | "overdue">): SupplierPaymentStatus {
  if (row.paidOn) return "paid";
  if (row.overdue) return "overdue";
  return row.matched > 0 ? "partly" : "open";
}

export const supplierStatusLabels: Record<SupplierPaymentStatus, string> = {
  paid: "Оплачено",
  overdue: "Просрочено",
  partly: "Частично по выписке",
  open: "К оплате",
};

/** Куда ведёт плитка «Поставщику»: одна поставка — в её карточку, несколько — в список поставок сделки, нет — никуда. */
export function supplierLink(dealId: string, shipments: { id: string }[]): string | null {
  if (shipments.length === 0) return null;
  return shipments.length === 1 ? `/crm/shipments/${shipments[0].id}` : `/crm/shipments?deal=${dealId}&stage=all`;
}

/** Число из поля формы: пробелы и неразрывные пробелы между разрядами убираются, запятая — десятичный разделитель. Пусто — null, мусор — NaN. */
export function parseAmount(text: string): number | null {
  const clean = text.replace(/[\s  ]/g, "").replace(",", ".");
  if (clean === "") return null;
  return /^\d+(\.\d+)?$/.test(clean) ? Number(clean) : Number.NaN;
}

/**
 * Проверка отметки об оплате до отправки: оплачено — больше нуля и не больше суммы строки (меньше — остаток останется к оплате тем же сроком),
 * не меньше сверенного с выпиской. Возвращает текст ошибки (для перевода, с {плейсхолдерами}) и значения или null.
 */
export function payProblem(paidText: string, row: Pick<ShipmentPaymentRow, "amount" | "matched">): { message: string; values?: Record<string, string | number> } | null {
  const paid = parseAmount(paidText);
  if (paid === null) return null;
  if (Number.isNaN(paid) || paid <= 0) return { message: "Оплаченная сумма — число больше нуля." };
  if (paid > row.amount) return { message: "Оплачено больше суммы платежа ({amount}) — увеличьте сумму платежа или добавьте ещё одну строку.", values: { amount: row.amount } };
  if (paid < row.matched) return { message: "По выписке уже сверено {amount} — оплачено не меньше.", values: { amount: row.matched } };
  return null;
}

/** Остаток, который останется к оплате после частичной отметки; вся сумма или пусто — 0. */
export function remainderAfter(paidText: string, amount: number): number {
  const paid = parseAmount(paidText);
  return paid === null || Number.isNaN(paid) || paid >= amount || paid <= 0 ? 0 : Math.round((amount - paid) * 100) / 100;
}

export const shipmentPaymentsPath = (shipmentId: string) => `crm/shipments/${shipmentId}/payments`;
export const shipmentPaymentPath = (paymentId: string) => `crm/shipment-payments/${paymentId}`;
export const dealSupplierPath = (dealId: string) => `crm/deals/${dealId}/supplier`;

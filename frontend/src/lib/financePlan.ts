// «Финансы: план»: направления, платёжный календарь, кредиты, бюджет, наличные расходы. Типы ответов api/finance/plan/* и подписи.

import { formatDate } from "../i18n/core.ts";
import type { Money, Ref } from "./crm";

export type PlanRate = { currency: string; rate: number | null; updatedAt: string | null };
export type PlanOptions = { directions: Ref[]; currencies: string[]; rates: PlanRate[]; cashCategories: string[]; canEdit: boolean };

export type DirectionRow = {
  direction: Ref | null;
  revenue: number;
  cost: number;
  gross: number;
  marginPercent: number | null;
  share: number | null;
  cashExpenses: number;
  monthRevenue: number[];
  monthGross: number[];
};
export type DirectionPnl = {
  from: string;
  to: string;
  months: string[];
  rows: DirectionRow[];
  total: DirectionRow;
  bookRevenue: number;
  bookCost: number;
  periodExpenses: number;
  netProfit: number;
  cashExpenses: number;
  unmappedGroups: number;
};
export type PlanGroup = { groupId: string; name: string; path: string | null; items: number; direction: Ref | null; inherited: Ref | null };

export type Flow = "In" | "Out";
export type CalendarItem = {
  source: "deal" | "sale" | "planned" | "loan";
  id: string | null;
  refId: string | null;
  date: string;
  overdue: boolean;
  flow: Flow;
  category: string;
  title: string;
  counterparty: string | null;
  amount: number;
  currency: string;
  amountUzs: number | null;
};
export type CalendarRow = { flow: Flow; category: string; weeks: number[]; total: number };
export type PaymentCalendar = {
  from: string;
  weeks: number;
  opening: number;
  openingAsOf: string | null;
  weekStarts: string[];
  rows: CalendarRow[];
  in: number[];
  out: number[];
  closing: number[];
  items: CalendarItem[];
  missingRates: string[];
  overdueIn: number;
  overdueOut: number;
};

export type PaymentCategory = "Supplier" | "Tax" | "Payroll" | "Rent" | "Logistics" | "Customer" | "Other";
export type PlannedRow = {
  id: string;
  date: string;
  flow: Flow;
  category: PaymentCategory;
  amount: number;
  currency: string;
  counterparty: string | null;
  documentNumber: string | null;
  note: string | null;
  paidOn: string | null;
  overdue: boolean;
  seriesId: string | null;
  /** Поставка ВЭД, к оплатам поставщику которой привязан платёж. */
  shipment?: Ref | null;
};
export type PlannedPage = { items: PlannedRow[]; total: number; page: number; pageSize: number; openIn: Money[]; openOut: Money[] };

export type LoanKind = "BankCredit" | "LoanReceived" | "Leasing" | "LoanGiven";
export type LoanRow = {
  id: string;
  kind: LoanKind;
  lender: string;
  contractNumber: string | null;
  currency: string;
  principal: number;
  ratePercent: number;
  startDate: string;
  endDate: string;
  paidPrincipal: number;
  remaining: number;
  interestPaid: number;
  interestLeft: number;
  nextDate: string | null;
  nextAmount: number | null;
  overdue: number;
  notes: string | null;
};
export type LoanPayment = { id: string; dueDate: string; principal: number; interest: number; total: number; paidOn: string | null; overdue: boolean };
export type LoanCard = { loan: LoanRow; payments: LoanPayment[]; canEdit: boolean };
export type LoanList = { items: LoanRow[]; remaining: Money[]; next30Days: Money[] };

export type BudgetLine = {
  code: string;
  title: string;
  kind: "income" | "expense" | "total";
  editable: boolean;
  plan: (number | null)[];
  fact: (number | null)[];
  planTotal: number;
  factTotal: number;
  planToDate: number;
  factToDate: number;
};
export type BudgetView = { year: number; monthsWithFact: number; lines: BudgetLine[]; hasPlan: boolean; canEdit: boolean };

export type CashExpense = { id: string; date: string; amount: number; category: string; direction: Ref | null; paidBy: string | null; note: string | null; createdBy: Ref | null };
export type CashExpensePage = { items: CashExpense[]; total: number; page: number; pageSize: number; amount: number; byCategory: { category: string; amount: number; count: number }[] };

export const calendarCategoryLabels: Record<string, string> = {
  deals: "Оплаты по сделкам",
  sales: "Долги клиентов (журнал продаж)",
  customer: "Прочие поступления от клиентов",
  loans_given: "Возврат выданных займов",
  supplier: "Поставщикам (проформы)",
  tax: "Налоги",
  payroll: "Зарплата",
  rent: "Аренда",
  logistics: "Таможня и логистика",
  loans: "Кредиты и займы",
  other: "Прочее",
};

export const paymentCategories: PaymentCategory[] = ["Supplier", "Tax", "Payroll", "Rent", "Logistics", "Customer", "Other"];
export const paymentCategoryLabels: Record<PaymentCategory, string> = {
  Supplier: "Поставщику (проформа)",
  Tax: "Налоги",
  Payroll: "Зарплата",
  Rent: "Аренда",
  Logistics: "Таможня и логистика",
  Customer: "От клиента",
  Other: "Прочее",
};

export const loanKinds: LoanKind[] = ["BankCredit", "LoanReceived", "Leasing", "LoanGiven"];
export const loanKindLabels: Record<LoanKind, string> = {
  BankCredit: "Банковский кредит",
  LoanReceived: "Полученный заём",
  Leasing: "Лизинг",
  LoanGiven: "Выданный заём",
};

export const scheduleLabels: Record<string, string> = {
  annuity: "Аннуитет (равные платежи)",
  equal: "Равными долями основного долга",
  bullet: "Долг в конце срока, проценты ежемесячно",
  none: "Без графика — заполню вручную",
};

export const calendarSourceLabels: Record<CalendarItem["source"], string> = {
  deal: "Сделка",
  sale: "Журнал продаж",
  planned: "Плановый платёж",
  loan: "Кредит",
};

/** Ссылка строки календаря: сделка, клиент, кредит; плановый платёж — список плановых платежей. */
export function calendarItemHref(item: Pick<CalendarItem, "source" | "refId">): string | null {
  if (!item.refId) return null;
  switch (item.source) {
    case "deal":
      return `/crm/deals/${item.refId}`;
    case "sale":
      return `/crm/clients/${item.refId}`;
    case "loan":
      return `/finance/loans/${item.refId}`;
    default:
      return "/finance/calendar/payments";
  }
}

/** Годовые итоги строки бюджета: выполнение плана, % (план 0 или нет — null). Для расходов «лучше» — меньше факта. */
export function budgetProgress(plan: number, fact: number): number | null {
  if (plan === 0) return null;
  return Math.round((fact / plan) * 1000) / 10;
}

/** Хорошо ли отклонение факта от плана: доходы и итоги — больше лучше, расходы — меньше лучше. */
export function budgetGood(kind: BudgetLine["kind"], plan: number, fact: number): boolean | null {
  if (plan === 0 && fact === 0) return null;
  return kind === "expense" ? fact <= plan : fact >= plan;
}

/** Номер недели в подписи: «7–13 дек». */
export function weekLabel(start: string, locale = "ru-RU"): string {
  const from = new Date(`${start}T00:00:00Z`);
  const to = new Date(from.getTime() + 6 * 86_400_000);
  const day = (d: Date) => d.getUTCDate();
  // formatDate: по-узбекски Intl браузера месяцев не знает («M12»).
  const month = (d: Date) => formatDate(d, locale, { month: "short", timeZone: "UTC" }).replace(".", "");
  return from.getUTCMonth() === to.getUTCMonth() ? `${day(from)}–${day(to)} ${month(to)}` : `${day(from)} ${month(from)} – ${day(to)} ${month(to)}`;
}

export const PLAN_HREF = {
  directions: "/finance/directions",
  calendar: "/finance/calendar",
  payments: "/finance/calendar/payments",
  loans: "/finance/loans",
  budget: "/finance/budget",
  cashbook: "/finance/cashbook",
} as const;

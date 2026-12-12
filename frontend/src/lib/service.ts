// «Сервис»: заявки клиентов по оборудованию, выезды инженеров, запчасти, плановое ТО, загрузка инженеров. Типы ответов api/service/* и подписи.

import type { Page, Ref } from "./crm";

export type ServiceKind = "Commissioning" | "Maintenance" | "Repair" | "Warranty" | "Consultation";
export type ServicePriority = "Low" | "Normal" | "High" | "Urgent";
export type ServiceStatus = "New" | "Planned" | "InProgress" | "WaitingParts" | "Done" | "Cancelled";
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
};

export type ServiceTotals = { open: number; urgent: number; overdue: number; waitingParts: number; unassigned: number; doneThisMonth: number; hoursThisMonth: number };

export type ServicePage = Page<ServiceRow> & { totals: ServiceTotals };

export type ServiceOptions = { engineers: Ref[]; manages: boolean; engineer: boolean; userId: string };

export type ServiceVisit = { id: string; date: string; engineer: Ref | null; hours: number; laborAmount: number; expenses: number; summary: string | null };

export type ServicePart = { id: string; itemId: string | null; name: string; code: string | null; unit: string | null; quantity: number; price: number | null; amount: number };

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
  Planned: "Выезд запланирован",
  InProgress: "В работе",
  WaitingParts: "Ждём запчасти",
  Done: "Выполнена",
  Cancelled: "Отменена",
};

export const serviceStatusTone: Record<ServiceStatus, string> = {
  New: "bg-accent-soft text-accent",
  Planned: "bg-accent-soft text-accent",
  InProgress: "bg-warn-soft text-warn",
  WaitingParts: "bg-warn-soft text-warn",
  Done: "bg-ok-soft text-ok",
  Cancelled: "bg-muted text-ink-3",
};

export const serviceStatusOrder: ServiceStatus[] = ["New", "Planned", "InProgress", "WaitingParts", "Done", "Cancelled"];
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

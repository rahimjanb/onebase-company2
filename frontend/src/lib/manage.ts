// «Управление»: вопросы руководства, KPI менеджеров продаж, утренняя сводка. Типы ответов api/manage/* и api/crm/kpi, подписи и цвета.

import type { Money, Ref } from "./crm";

export type IssueUrgency = "Urgent" | "Important" | "Later";
export type IssueStatus = "Open" | "InProgress" | "Decided" | "Dropped";

export const issueUrgencies: IssueUrgency[] = ["Urgent", "Important", "Later"];
export const issueStatuses: IssueStatus[] = ["Open", "InProgress", "Decided", "Dropped"];

export const urgencyLabels: Record<IssueUrgency, string> = { Urgent: "Срочно", Important: "Важно", Later: "Можно позже" };
export const urgencyTone: Record<IssueUrgency, string> = {
  Urgent: "bg-bad-soft text-bad",
  Important: "bg-warn-soft text-warn",
  Later: "bg-muted text-ink-3",
};
export const statusLabels: Record<IssueStatus, string> = { Open: "Открыт", InProgress: "В работе", Decided: "Решён", Dropped: "Снят" };
export const statusTone: Record<IssueStatus, string> = {
  Open: "bg-accent-soft text-accent-strong",
  InProgress: "bg-warn-soft text-warn",
  Decided: "bg-ok-soft text-ok",
  Dropped: "bg-muted text-ink-3",
};

/** Отбор состояния в адресе (?status=): пусто — активные (открыт и в работе). */
export const statusFilters: { value: string; label: string }[] = [
  { value: "open", label: "Открыт" },
  { value: "inprogress", label: "В работе" },
  { value: "decided", label: "Решён" },
  { value: "dropped", label: "Снят" },
  { value: "closed", label: "Закрытые" },
  { value: "all", label: "Все вопросы" },
];

export type IssueRow = {
  id: string;
  number: number;
  title: string;
  details: string | null;
  urgency: IssueUrgency;
  status: IssueStatus;
  area: string | null;
  owner: Ref | null;
  dueDate: string | null;
  overdue: boolean;
  overdueDays: number | null;
  decision: string | null;
  closedOn: string | null;
  author: Ref | null;
  createdAt: string;
  updatedAt: string | null;
  notes: number;
  lastNote: string | null;
  canEdit: boolean;
};
export type IssueTotals = { open: number; urgent: number; overdue: number; mine: number; decidedThisMonth: number };
export type IssuePage = { items: IssueRow[]; total: number; page: number; pageSize: number; totals: IssueTotals };
export type IssueNote = { id: string; text: string; author: Ref | null; createdAt: string; canDelete: boolean };
export type IssueCard = { issue: IssueRow; notes: IssueNote[] };
export type IssueOptions = { users: Ref[]; areas: string[]; manages: boolean; userId: string };

export const issueHref = (id: string) => `/manage/issues/${id}`;
export const issueNumber = (n: number) => `№ ${n}`;

/** Активный вопрос: открыт или в работе. */
export const isActive = (status: IssueStatus) => status === "Open" || status === "InProgress";

// ---------- KPI менеджеров ----------

export type ManagerTarget = { wonUzs: number | null; salesUzs: number | null; receiptsUzs: number | null; activities: number | null };
export type ManagerKpiRow = {
  manager: Ref | null;
  newDeals: number;
  wonDeals: number;
  won: Money[];
  wonUzs: number | null;
  lostDeals: number;
  winRate: number | null;
  openDeals: number;
  pipelineUzs: number | null;
  sales: number;
  receipts: number;
  debt: number;
  overdue: number;
  activities: number;
  overdueSteps: number;
  target: ManagerTarget | null;
  wonPercent: number | null;
  salesPercent: number | null;
  receiptsPercent: number | null;
  activitiesPercent: number | null;
};
export type ManagerKpi = { month: string; rows: ManagerKpiRow[]; total: ManagerKpiRow; missingRates: string[]; canEditTargets: boolean };

/** Месяц из адреса (?month=2026-11 или 2026-11-01) — «YYYY-MM-01»; неверный — null (сервер возьмёт текущий). */
export function monthParam(value: string | null | undefined): string | null {
  const m = value?.match(/^(\d{4})-(0[1-9]|1[0-2])(?:-\d{2})?$/);
  return m ? `${m[1]}-${m[2]}-01` : null;
}

/** Соседний месяц: shiftMonth("2026-01-01", -1) — «2025-12-01». */
export function shiftMonth(month: string, delta: number): string {
  const [y, m] = month.split("-").map(Number);
  const index = y * 12 + (m - 1) + delta;
  return `${Math.floor(index / 12)}-${String((index % 12) + 1).padStart(2, "0")}-01`;
}

/** Выполнение плана: цвет по проценту — от 100 % хорошо, от 70 % — внимание, ниже — плохо. */
export function percentTone(percent: number | null): string {
  if (percent == null) return "text-ink-3";
  if (percent >= 100) return "text-ok";
  return percent >= 70 ? "text-warn" : "text-bad";
}

// ---------- Сводка ----------

export type SummaryItem = { label: string; value: string; href: string | null; bad: boolean };
export type SummarySection = { key: string; title: string; href: string; items: SummaryItem[] };
export type DigestState = { enabled: boolean; telegramLinked: boolean; lastSentOn: string | null; lastSentAt: string | null; lastError: string | null };
export type ManagementSummary = { date: string; sections: SummarySection[]; digest: DigestState };

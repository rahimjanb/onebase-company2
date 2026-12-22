// Процессы заявок по типам закупки: ход процесса в карточке, «Мои этапы», колонки и фильтры списка, форма заявки по типу.
import { stampRu, type RequestKind, type RequestStatus } from "./procurement.ts";

export type ProcessStatus = "Running" | "Completed" | "Cancelled" | "Error";
export type StepStatus = "Active" | "Done" | "Skipped" | "Rejected" | "Returned" | "Cancelled";
export type AssignmentStatus = "Active" | "Done" | "Removed";
export type DecisionKind = "Approved" | "Rejected" | "Returned";
export type AssigneeRole = "main" | "co" | "backup";

/** Исполнитель или согласующий этапа; reassignedFromName — от кого передан этап. */
export type ProcessAssignee = {
  id: string;
  userId: string;
  name: string;
  userActive: boolean;
  role: AssigneeRole;
  level: number;
  status: AssignmentStatus;
  reassignedFromName: string | null;
  assignedAt: string;
  closedAt: string | null;
  comment: string | null;
  taskId: string | null;
};

/** Этап процесса: levels/level — уровни согласования, rule — правило, по которому они взяты. */
export type ProcessStep = {
  id: string;
  seq: number;
  nodeKey: string;
  kind: string;
  name: string;
  status: StepStatus;
  outcome: string | null;
  enteredAt: string;
  dueAt: string | null;
  overdue: boolean;
  waitUntil: string | null;
  finishedAt: string | null;
  finishedByName: string | null;
  comment: string | null;
  level: number;
  levels: number;
  rule: string | null;
  assignees: ProcessAssignee[];
};

export type ProcessDecision = {
  id: string;
  stepId: string;
  stepName: string;
  level: number;
  userName: string;
  decision: DecisionKind;
  comment: string | null;
  amount: number | null;
  at: string;
};

export type ProcessEvent = { id: number; at: string; actorName: string; kind: string; nodeKey: string | null; text: string };

/** Что может зритель на текущем этапе (решает сервер). */
export type ProcessAbilities = {
  complete: boolean;
  /** Соисполнитель отмечает только свою часть. */
  partOnly: boolean;
  /** Вопрос этапа-проверки: ответ «Да» или «Нет». */
  question: string | null;
  decide: boolean;
  /** Согласующий может вернуть на доработку. */
  return: boolean;
  returnTo: { key: string; name: string }[];
  skip: boolean;
  delegate: boolean;
  assign: boolean;
  cancel: boolean;
  resume: boolean;
  missingDocuments: string[];
};

export type ProcessInstance = {
  id: string;
  definitionId: string;
  definitionName: string;
  versionId: string;
  versionNumber: number;
  publishedNumber: number | null;
  status: ProcessStatus;
  error: string | null;
  startedAt: string;
  finishedAt: string | null;
  currentStepId: string | null;
  steps: ProcessStep[];
  decisions: ProcessDecision[];
  events: ProcessEvent[];
  responsible: string[];
  can: ProcessAbilities;
  graph: unknown;
  version: number;
};

/** Процесс заявки: canStart — автор может отправить черновик; missingFields — каких обязательных полей типа не хватает. */
export type RequestProcess = {
  requestId: string;
  number: string;
  title: string;
  status: RequestStatus;
  statusLabel: string;
  typeId: string | null;
  typeName: string | null;
  canStart: boolean;
  missingFields: string[];
  process: ProcessInstance | null;
};

export type MyStep = {
  assignmentId: string;
  stepId: string;
  instanceId: string;
  subjectId: string;
  subjectTitle: string;
  link: string;
  stepName: string;
  kind: string;
  role: AssigneeRole;
  level: number;
  enteredAt: string;
  dueAt: string | null;
  overdue: boolean;
};

export type InactiveWork = {
  assignmentId: string;
  userId: string;
  userName: string;
  subjectId: string;
  subjectTitle: string;
  link: string;
  stepName: string;
  kind: string;
  assignedAt: string;
};

export type UnassignedStep = { stepId: string; instanceId: string; subjectId: string; subjectTitle: string; link: string; stepName: string; kind: string; enteredAt: string };
export type AssignmentProblems = { inactive: InactiveWork[]; unassigned: UnassignedStep[] };

/** Тип закупки в форме: ready — процесс опубликован (заявку можно отправить). */
export type ProcurementTypeOption = {
  id: string;
  code: string;
  name: string;
  description: string | null;
  baseKind: RequestKind;
  requiredFields: string[];
  warrantyAllowed: boolean;
  ready: boolean;
};

export type Lookup = { id: string; name: string; hint: string | null };
export type ProcessFilters = { types: Lookup[]; steps: string[]; responsible: Lookup[] };

/** Колонки процесса в строке списка (только у заявок по типу). */
export type RowProcess = {
  typeId: string;
  typeName: string;
  clientName: string | null;
  supplierName: string | null;
  quantity: number;
  stepName: string | null;
  stepKind: string | null;
  stepDueAt: string | null;
  stepOverdue: boolean;
  responsible: string[];
  plannedDelivery: string | null;
  processStatus: ProcessStatus | null;
  /** Оплата по заявке: paid — всё оплачено, overdue — есть просрочка, due — есть к оплате; null — платежей нет. */
  payment?: "paid" | "overdue" | "due" | null;
};

export type TermsPart = { percent: number | null; amount: number | null; base: string; offsetDays: number; note: string | null };
export type TermsTemplate = { id: string; name: string; party: string; currency: string | null; dayKind: string; individual: boolean; summary: string; parts: TermsPart[] };
export type TermsSnapshot = { supplier: TermsTemplate | null; client: TermsTemplate | null; warranty: boolean; takenAt: string };

/** Заявка по типу в карточке: тип, клиент, оборудование, поставщик, гарантия, условия оплаты (закреплены при отправке). */
export type RequestTyped = {
  typeId: string;
  typeName: string;
  clientId: string | null;
  clientName: string | null;
  equipmentId: string | null;
  equipmentName: string | null;
  supplierId: string | null;
  supplierName: string | null;
  warranty: boolean;
  terms: TermsSnapshot | null;
};

// ---------- Подписи ----------

export const stepKindLabel: Record<string, string> = {
  start: "Начало",
  task: "Задача",
  check: "Проверка",
  approval: "Согласование",
  condition: "Условие",
  // Контекст «этап::» — в общем словаре «Ожидание» переведено как ожидаемый результат, а здесь это этап «ждать события».
  wait: "этап::Ожидание",
  payment: "Оплата",
  document: "Документы",
  notify: "Уведомление",
  action: "Действие",
  end: "Завершение",
  cancel: "Отмена",
};

export const stepStatusLabel: Record<StepStatus, string> = {
  Active: "Идёт",
  Done: "Выполнен",
  Skipped: "Пропущен",
  Rejected: "Отказ",
  Returned: "Возвращён",
  Cancelled: "Отменён",
};

export const processStatusLabel: Record<ProcessStatus, string> = {
  Running: "Идёт",
  Completed: "Завершён",
  Cancelled: "Отменён",
  Error: "Ошибка",
};

export const decisionLabel: Record<DecisionKind, string> = {
  Approved: "Согласовано",
  Rejected: "Отказано",
  Returned: "Возвращено на доработку",
};

export const assigneeRoleLabel: Record<AssigneeRole, string> = { main: "", co: "соисполнитель", backup: "замещающий" };

/** Обязательные поля типа — как в «Настройки → Закупки». */
export const requiredFieldLabel: Record<string, string> = {
  client: "Клиент",
  equipment: "Оборудование клиента",
  desired_date: "Желаемая дата",
  reason: "Обоснование",
  supplier: "Поставщик",
  estimated_price: "Ориентировочная цена позиций",
  attachment: "Файл или фото",
};

/** Этапы, которые ничего не ждут от людей — пройдены автоматически; в ходе процесса их не показываем. */
const automatic = new Set(["start", "condition", "notify", "action"]);
/** Этапы ожидания: «Проверить сейчас» — не дожидаясь фоновой проверки. */
const waiting = new Set(["wait", "payment", "document"]);

export function currentStep(p: ProcessInstance): ProcessStep | null {
  return p.steps.find((s) => s.id === p.currentStepId && s.status === "Active") ?? null;
}

/** Этапы для показа: без автоматических (начало, условия, действия, уведомления), кроме текущего. */
export function visibleSteps(p: ProcessInstance): ProcessStep[] {
  return [...p.steps].sort((a, b) => a.seq - b.seq).filter((s) => !automatic.has(s.kind) || s.status === "Active");
}

/** Активные исполнители этапа (на согласовании — текущего уровня). */
export function activeAssignees(step: ProcessStep): ProcessAssignee[] {
  return step.assignees.filter((a) => a.status === "Active" && (step.kind !== "approval" || a.level === step.level));
}

export type ProcessAction = "resume" | "approve" | "reject" | "returnBack" | "yes" | "no" | "complete" | "check" | "returnTo" | "skip" | "delegate" | "assign" | "cancel";

/** Какие кнопки показать на текущем этапе — по правам с сервера и виду этапа (порядок — как на экране). */
export function processActions(p: ProcessInstance): ProcessAction[] {
  const can = p.can;
  if (p.status === "Error") return can.resume ? ["resume"] : [];
  if (p.status !== "Running") return [];
  const step = currentStep(p);
  const actions: ProcessAction[] = [];
  if (can.decide) {
    actions.push("approve", "reject");
    if (can.return) actions.push("returnBack");
  }
  if (can.complete) {
    if (can.question) actions.push("yes", "no");
    else actions.push("complete");
  }
  if (step && waiting.has(step.kind) && !actions.includes("complete")) actions.push("check");
  if (can.returnTo.length > 0) actions.push("returnTo");
  if (can.skip) actions.push("skip");
  if (can.delegate) actions.push("delegate");
  if (can.assign) actions.push("assign");
  if (can.cancel) actions.push("cancel");
  return actions;
}

/** Решения с обязательным комментарием: отказ, возврат, возврат на прошлый этап, отмена. */
export function needsComment(action: ProcessAction): boolean {
  return action === "reject" || action === "returnBack" || action === "returnTo" || action === "cancel";
}

/** Срок этапа: «до 25.12.2026 14:00» или «просрочен с 25.12.2026 14:00»; без срока — null. */
export function dueText(
  step: Pick<ProcessStep, "dueAt" | "overdue" | "status">,
  now = Date.now(),
): { text: string; key: "до {date}" | "просрочен с {date}"; date: string; overdue: boolean } | null {
  if (!step.dueAt || step.status !== "Active") return null;
  const overdue = step.overdue || new Date(step.dueAt).getTime() < now;
  const date = stampRu(step.dueAt);
  // key + date — для перевода t(key, { date }): короткий шаблон «до {date}» словарь по готовому тексту не узнаёт.
  return { text: `${overdue ? "просрочен с" : "до"} ${date}`, key: overdue ? "просрочен с {date}" : "до {date}", date, overdue };
}

/** Заявка идёт по старой версии процесса: «версия 2 из 3» — подсказка, почему схема в настройках другая. */
export function versionNote(p: Pick<ProcessInstance, "versionNumber" | "publishedNumber">): string | null {
  return p.publishedNumber != null && p.publishedNumber !== p.versionNumber ? `Заявка идёт по версии ${p.versionNumber} процесса (сейчас опубликована ${p.publishedNumber})` : null;
}

/** Уровень согласования: «уровень 1 из 2»; один уровень — пусто. */
export function levelText(step: Pick<ProcessStep, "kind" | "level" | "levels">): string | null {
  return step.kind === "approval" && step.levels > 1 ? `уровень ${step.level + 1} из ${step.levels}` : null;
}

// ---------- Форма заявки по типу ----------

export type TypedDraft = {
  clientId: string | null;
  equipmentId: string | null;
  supplierId: string | null;
  desiredDate: string;
  reason: string;
  /** Цены позиций (пустые — null). */
  prices: (number | null)[];
  files: number;
};

/** Каких обязательных полей типа не хватает (подписи); сервер проверяет то же при отправке. */
export function missingRequired(type: Pick<ProcurementTypeOption, "requiredFields">, d: TypedDraft): string[] {
  const ok: Record<string, boolean> = {
    client: !!d.clientId,
    equipment: !!d.equipmentId,
    desired_date: !!d.desiredDate,
    reason: d.reason.trim().length > 0,
    supplier: !!d.supplierId,
    estimated_price: d.prices.length > 0 && d.prices.every((p) => p != null && p > 0),
    attachment: d.files > 0,
  };
  return type.requiredFields.filter((f) => ok[f] === false).map((f) => requiredFieldLabel[f] ?? f);
}

/** Параметры фильтров «по процессу» в адресе списка (передаются в API как есть). */
export const processFilterKeys = ["type", "client", "supplier", "responsible", "step", "overdue", "min", "max"] as const;

/** «Мои этапы»: сначала просроченные, затем по сроку (без срока — в конце), затем по времени прихода. */
export function sortMySteps<T extends Pick<MyStep, "overdue" | "dueAt" | "enteredAt">>(rows: T[]): T[] {
  const time = (s: string | null) => (s ? new Date(s).getTime() : Number.POSITIVE_INFINITY);
  return [...rows].sort((a, b) => Number(b.overdue) - Number(a.overdue) || time(a.dueAt) - time(b.dueAt) || time(a.enteredAt) - time(b.enteredAt));
}

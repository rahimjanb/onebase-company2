// «Настройки → Закупки» (этап 5 плана): типы API настроек и чистые функции конструктора процесса — схема ↔ холст, связи по выходам этапа,
// ошибки проверки по этапам, порядок этапов для предпросмотра и телефона. Проверяются тестами: node --test src/lib/procurement-setup.test.mjs.

// ---------- Каталог ----------

export type SetupOption = { value: string; title: string };
export type FieldType = "number" | "money" | "bool" | "enum" | "ref" | "date" | "text" | "user";
export type CatalogField = { code: string; title: string; type: FieldType; options?: SetupOption[] | null; ref?: string | null };
export type CatalogItem = { code: string; title: string; description?: string | null };
export type ActionParam = { name: string; title: string; type: "text" | "int" | "assignees" | "party"; required: boolean };
export type ActionSpec = { code: string; title: string; description: string; params: ActionParam[] };
export type NodeKindInfo = { kind: string; title: string; description: string; exits: string[]; blocking: boolean };
export type ConditionOperator = { code: string; title: string; value: "none" | "one" | "many" | "days" };

export type SetupCatalog = {
  workflow: { module: string; fields: CatalogField[]; events: CatalogItem[]; actions: ActionSpec[]; slots: CatalogItem[] };
  nodeKinds: NodeKindInfo[];
  edgeKinds: SetupOption[];
  assigneeKinds: SetupOption[];
  operators: ConditionOperator[];
  operatorsByType: Record<string, string[]>;
  requiredFields: SetupOption[];
  baseKinds: SetupOption[];
  paymentBases: SetupOption[];
  documentTypes: SetupOption[];
  roles: SetupOption[];
  users: SetupOption[];
  departments: SetupOption[];
  permissions: SetupOption[];
  types: SetupOption[];
  terms: SetupOption[];
  canWorkflow: boolean;
  canTerms: boolean;
  canSettings: boolean;
};

// ---------- Схема процесса ----------

export type AssigneeRole = "main" | "co" | "backup";
export type Assignee = {
  kind: string;
  userId?: string | null;
  roleId?: string | null;
  permission?: string | null;
  field?: string | null;
  slot?: string | null;
  role: AssigneeRole;
};
export type ApprovalLevel = { approvers: Assignee[]; mode: "any" | "all" };
export type Condition = { all?: Condition[]; any?: Condition[]; field?: string; op?: string; value?: unknown };
export type WfAction = { code: string; params?: Record<string, unknown> | null };
export type WfWait = { event?: string | null; days?: number | null; hours?: number | null; field?: string | null; offsetDays?: number; businessDays?: boolean };

export type WfNode = {
  key: string;
  kind: string;
  name?: string | null;
  description?: string | null;
  x: number;
  y: number;
  assignees?: Assignee[] | null;
  dueDays?: number | null;
  dueHours?: number | null;
  businessDays?: boolean;
  optional?: boolean;
  canDelegate?: boolean;
  confirm?: boolean;
  documents?: { type: string; required: boolean }[] | null;
  onEnter?: WfAction[] | null;
  onComplete?: WfAction[] | null;
  returnTo?: string[] | null;
  approval?: { source: "rules" | "levels"; levels?: ApprovalLevel[] | null } | null;
  condition?: Condition | null;
  question?: string | null;
  wait?: WfWait | null;
  payment?: { party: "supplier" | "client"; await: "none" | "first" | "all" } | null;
  notify?: { recipients: Assignee[]; title: string; body?: string | null } | null;
  actions?: WfAction[] | null;
};
export type WfEdge = { key: string; from: string; to: string; kind: string; label?: string | null };
export type WfGraph = { nodes: WfNode[]; edges: WfEdge[] };
export type WorkflowProblem = { node?: string | null; edge?: string | null; message: string };

export type WorkflowVersionRow = {
  id: string;
  number: number;
  status: "Draft" | "Published" | "Archived" | string;
  comment: string | null;
  checksum: string | null;
  createdAt: string;
  createdBy: string | null;
  publishedAt: string | null;
  publishedBy: string | null;
};
export type WorkflowDefinitionView = {
  id: string;
  code: string;
  name: string;
  description: string | null;
  publishedVersionId: string | null;
  publishedNumber: number | null;
  published: WfGraph | null;
  draft: WfGraph | null;
  draftVersion: number | null;
  draftUpdatedAt: string | null;
  versions: WorkflowVersionRow[];
};
export type DraftResult = { versionId: string; version: number; problems: WorkflowProblem[] };
export type PublishResult = { published: boolean; versionId: string | null; number: number | null; problems: WorkflowProblem[] };

// ---------- Типы, условия, правила, справочники ----------

export type StockRules = { checkStock: boolean; reserve: boolean; serialNumbers: boolean; qualityCheck: boolean };
export type ProcurementTypeInput = {
  code: string;
  name: string;
  description: string | null;
  baseKind: string;
  sortOrder: number;
  requiredFields: string[];
  supplierTermId: string | null;
  clientTermId: string | null;
  warrantyClientTermId: string | null;
  warrantyAllowed: boolean;
  stockRules: StockRules;
  version?: number | null;
};
export type ProcurementTypeRow = ProcurementTypeInput & {
  id: string;
  isActive: boolean;
  archivedAt: string | null;
  definitionId: string;
  publishedNumber: number | null;
  hasDraft: boolean;
  requests: number;
  updatedAt: string | null;
  version: number;
};

/** Тип закупки для запчастей сервисных заявок (пусто — прежний путь без процесса). */
export type ServiceType = { typeId: string | null; typeName: string | null };

export type TermPart = { percent: number | null; amount: number | null; base: string; offsetDays: number; note?: string | null };
export type TermInput = {
  name: string;
  party: "Supplier" | "Client";
  currency: string | null;
  dayKind: "Calendar" | "Business";
  individual: boolean;
  note: string | null;
  parts: TermPart[];
  version?: number | null;
};
export type TermRow = TermInput & { id: string; isActive: boolean; summary: string; uses: number; updatedAt: string | null; version: number };

export type ApprovalRuleInput = {
  name: string;
  isActive: boolean;
  priority: number;
  typeId: string | null;
  departmentId: string | null;
  supplierId: string | null;
  minAmount: number | null;
  maxAmount: number | null;
  levels: ApprovalLevel[];
  version?: number | null;
};
export type ApprovalRuleRow = ApprovalRuleInput & { id: string; updatedAt: string | null; version: number };

export type ClientTermsInput = {
  requirePrepayment: boolean | null;
  prepaymentPercent: number | null;
  allowWithoutPrepayment: boolean;
  warrantyWithoutPrepayment: boolean;
  minOrderAmount: number | null;
  debtLimit: number | null;
  overrides: boolean;
  paymentTermId: string | null;
  note: string | null;
  version?: number | null;
};
export type ClientTermsView = {
  clientId: string;
  clientName: string;
  paymentTermDays: number | null;
  exists: boolean;
  terms: ClientTermsInput;
  updatedAt: string | null;
  version: number;
};

export type SupplierTermsInput = {
  paymentTermId: string | null;
  currency: string | null;
  minOrderAmount: number | null;
  deliveryTerms: string | null;
  managerId: string | null;
  agreements: string | null;
  seen?: string | null;
};
export type SupplierTermsView = { supplierId: string; supplierName: string; paymentTermsNote: string | null; terms: SupplierTermsInput; updatedAt: string | null };

export type DocumentTypeInput = { code: string; name: string; formats: string | null; isActive: boolean; sortOrder: number; seen?: string | null };
export type DocumentTypeRow = { id: string; code: string; name: string; formats: string; isActive: boolean; sortOrder: number; system: boolean; updatedAt: string | null };

export type HolidayRow = { date: string; name: string };

export type JournalRow = {
  id: number;
  entity: string;
  entityId: string | null;
  action: string;
  title: string | null;
  actor: string | null;
  at: string;
  comment: string | null;
  canRestore: boolean;
  before: unknown;
  after: unknown;
};
export type PageResult<T> = { items: T[]; total: number; page: number; pageSize: number };

// ---------- Подписи ----------

/** Подписи выходов этапа (связей): как WorkflowEdgeKinds.Title на сервере. */
export const edgeTitle: Record<string, string> = {
  next: "Далее",
  yes: "Да",
  no: "Нет",
  approved: "Согласовано",
  rejected: "Отклонено",
  returned: "На доработку",
};

/** Цвет связи по исходу: «да» и «согласовано» — зелёные, «нет» и «отклонено» — красные, «на доработку» — оранжевая. */
export const edgeTone: Record<string, "ok" | "bad" | "warn" | "muted"> = {
  next: "muted",
  yes: "ok",
  approved: "ok",
  no: "bad",
  rejected: "bad",
  returned: "warn",
};

/** Порядок выходов: в предпросмотре ветки идут в этом порядке. */
const exitOrder = ["next", "yes", "approved", "no", "rejected", "returned"];

export const journalEntityTitle: Record<string, string> = {
  type: "Тип закупки",
  workflow: "Процесс",
  term: "Условия оплаты",
  approval_rule: "Правило согласования",
  rule: "Автоматизация",
  notification_rule: "Уведомление",
  document_type: "Вид документа",
  client_terms: "Условия клиента",
  supplier_terms: "Условия поставщика",
  holiday: "Календарь",
};

export const journalActionTitle: Record<string, string> = {
  created: "создано",
  updated: "изменено",
  deleted: "удалено",
  archived: "в архиве",
  unarchived: "из архива",
  restored: "восстановлено",
  published: "опубликовано",
  rolled_back: "откат версии",
  draft_discarded: "черновик удалён",
};

// ---------- Этапы и связи ----------

/**
 * Ключ перевода названия вида этапа из каталога. «Ожидание» в общем словаре — ожидаемый результат,
 * поэтому у этапа «ждать» свой контекст (как в stepKindLabel заявки).
 */
export function kindTitleKey(kind: string, kinds: NodeKindInfo[]): string {
  if (kind === "wait") return "этап::Ожидание";
  return kinds.find((k) => k.kind === kind)?.title ?? kind;
}

/**
 * Начальный вид схемы в окне box: целиком, если так она читается (масштаб от 0,7, не крупнее 1); длинную схему — с начала,
 * по ширине, в масштабе от 0,6 до 0,85, дальше её прокручивают. bounds — рамка всех этапов в координатах схемы.
 */
export function startViewport(
  bounds: { x: number; y: number; width: number; height: number },
  box: { width: number; height: number },
  pad = 40,
): { x: number; y: number; zoom: number } {
  const fitWidth = (box.width - 2 * pad) / Math.max(bounds.width, 1);
  const fitHeight = (box.height - 2 * pad) / Math.max(bounds.height, 1);
  const fit = Math.min(fitWidth, fitHeight, 1);
  if (fit >= 0.7) {
    return { zoom: fit, x: (box.width - bounds.width * fit) / 2 - bounds.x * fit, y: (box.height - bounds.height * fit) / 2 - bounds.y * fit };
  }
  const zoom = Math.max(0.6, Math.min(0.85, fitWidth));
  const width = bounds.width * zoom;
  const x = width <= box.width - 2 * pad ? (box.width - width) / 2 - bounds.x * zoom : pad - bounds.x * zoom;
  return { zoom, x, y: pad - bounds.y * zoom };
}

/** Выходы этапа: из каталога; у согласования — ещё необязательный «На доработку». */
export function exitsFor(kind: string, kinds: NodeKindInfo[]): string[] {
  const exits = kinds.find((k) => k.kind === kind)?.exits ?? [];
  return kind === "approval" ? [...exits, "returned"] : exits;
}

/** Свободный ключ вида «prefix_N»: ключи этапов и связей — латиница, цифры и «_» (как проверяет сервер). */
export function nextKey(prefix: string, taken: Iterable<string>): string {
  const used = new Set(taken);
  const base = prefix.replace(/[^a-z0-9_-]/g, "").slice(0, 30) || "step";
  for (let i = 1; ; i++) {
    const key = `${base}_${i}`;
    if (!used.has(key)) return key;
  }
}

/** Настройки нового этапа по виду — чтобы форма сразу показывала нужные поля. */
export function nodeDefaults(kind: string): Partial<WfNode> {
  switch (kind) {
    case "task":
      return { assignees: [] };
    case "check":
      return { assignees: [], question: "" };
    case "approval":
      return { approval: { source: "rules" } };
    case "condition":
      return { condition: { all: [] } };
    case "wait":
      return { wait: { days: 1 } };
    case "payment":
      return { payment: { party: "supplier", await: "none" } };
    case "document":
      return { documents: [] };
    case "notify":
      return { notify: { recipients: [], title: "" } };
    case "action":
      return { actions: [] };
    default:
      return {};
  }
}

/** Добавить этап: ключ по виду, название — переданное (уже на языке пользователя). */
export function addNode(graph: WfGraph, kind: string, name: string, x: number, y: number): { graph: WfGraph; key: string } {
  const key = nextKey(kind, graph.nodes.map((n) => n.key));
  const node: WfNode = { key, kind, name, x: Math.round(x), y: Math.round(y), ...nodeDefaults(kind) };
  return { graph: { ...graph, nodes: [...graph.nodes, node] }, key };
}

/**
 * Свободное место для нового этапа рядом с (x, y): если там уже стоит этап, сдвигаемся вправо, пока карточка не встанет без
 * наложения. sizes — размеры карточек на холсте; у ещё не измеренных — size.
 */
export function freeSpot(
  graph: WfGraph,
  sizes: Record<string, { width: number; height: number } | undefined>,
  x: number,
  y: number,
  size = { width: 220, height: 110 },
  gap = 24,
): { x: number; y: number } {
  const boxes = graph.nodes.map((n) => ({ x: n.x, y: n.y, ...(sizes[n.key] ?? size) }));
  let cx = x;
  for (let i = 0; i < 200; i++) {
    const hit = boxes.find((b) => cx < b.x + b.width + gap && cx + size.width + gap > b.x && y < b.y + b.height + gap && y + size.height + gap > b.y);
    if (!hit) break;
    cx = hit.x + hit.width + gap;
  }
  return { x: Math.round(cx), y: Math.round(y) };
}

/** Удалить этап вместе с его связями и возвратами на него. */
export function removeNode(graph: WfGraph, key: string): WfGraph {
  return {
    nodes: graph.nodes
      .filter((n) => n.key !== key)
      .map((n) => (n.returnTo?.includes(key) ? { ...n, returnTo: n.returnTo.filter((r) => r !== key) } : n)),
    edges: graph.edges.filter((e) => e.from !== key && e.to !== key),
  };
}

export function removeEdge(graph: WfGraph, key: string): WfGraph {
  return { ...graph, edges: graph.edges.filter((e) => e.key !== key) };
}

export function updateNode(graph: WfGraph, key: string, patch: Partial<WfNode>): WfGraph {
  return { ...graph, nodes: graph.nodes.map((n) => (n.key === key ? { ...n, ...patch } : n)) };
}

/** Новые места этапов после перетаскивания (округляются до целых). */
export function moveNodes(graph: WfGraph, moved: Record<string, { x: number; y: number }>): WfGraph {
  return {
    ...graph,
    nodes: graph.nodes.map((n) => (moved[n.key] ? { ...n, x: Math.round(moved[n.key].x), y: Math.round(moved[n.key].y) } : n)),
  };
}

/**
 * Соединить выход этапа с другим этапом. У каждого выхода связь одна: новая заменяет прежнюю с того же выхода. Нельзя соединить этап сам с
 * собой и вести связь в начало процесса (для повтора — «Возврат на этап»), выход должен быть у этого вида этапа.
 */
export function connect(graph: WfGraph, kinds: NodeKindInfo[], from: string, exit: string, to: string): { graph: WfGraph; error: string | null } {
  const source = graph.nodes.find((n) => n.key === from);
  const target = graph.nodes.find((n) => n.key === to);
  if (!source || !target) return { graph, error: "Этап не найден." };
  if (from === to) return { graph, error: "Этап нельзя соединить сам с собой — для повтора есть «Возврат на этап»." };
  if (target.kind === "start") return { graph, error: "В начало процесса нельзя вернуться связью — для возврата есть «Возврат на этап»." };
  if (!exitsFor(source.kind, kinds).includes(exit)) return { graph, error: "У этого этапа нет такого выхода." };
  const key = nextKey("e", graph.edges.map((e) => e.key));
  const edges = graph.edges.filter((e) => !(e.from === from && e.kind === exit));
  return { graph: { ...graph, edges: [...edges, { key, from, to, kind: exit }] }, error: null };
}

/** Выходы этапа без связи — подсказка на холсте и в списке. «На доработку» необязателен. */
export function openExits(graph: WfGraph, kinds: NodeKindInfo[], key: string): string[] {
  const node = graph.nodes.find((n) => n.key === key);
  if (!node) return [];
  return exitsFor(node.kind, kinds).filter((exit) => exit !== "returned" && !graph.edges.some((e) => e.from === key && e.kind === exit));
}

// ---------- Ошибки проверки ----------

export type ProblemIndex = { nodes: Map<string, string[]>; edges: Map<string, string[]>; general: string[] };

/** Ошибки сервера по этапам и связям (подсветка на холсте) и общие (нет начала, нет завершения …). */
export function indexProblems(problems: WorkflowProblem[]): ProblemIndex {
  const nodes = new Map<string, string[]>();
  const edges = new Map<string, string[]>();
  const general: string[] = [];
  for (const p of problems) {
    if (p.node) nodes.set(p.node, [...(nodes.get(p.node) ?? []), p.message]);
    else if (p.edge) edges.set(p.edge, [...(edges.get(p.edge) ?? []), p.message]);
    else general.push(p.message);
  }
  return { nodes, edges, general };
}

// ---------- Порядок этапов (предпросмотр, телефон) ----------

export type StepListItem = {
  node: WfNode;
  /** Номер по порядку обхода от начала; у недостижимых — null. */
  number: number | null;
  exits: { kind: string; to: string; toName: string; toNumber: number | null }[];
  returnTo: string[];
};

/**
 * Этапы списком: обход в ширину от начала, ветки — в порядке выходов (далее, да, согласовано, нет, отклонено, на доработку); этапы, до
 * которых нельзя дойти, — в конце без номера. Так процесс читается сверху вниз на телефоне и в предпросмотре.
 */
export function stepList(graph: WfGraph): StepListItem[] {
  const byKey = new Map(graph.nodes.map((n) => [n.key, n]));
  const order: string[] = [];
  const seen = new Set<string>();
  const start = graph.nodes.find((n) => n.kind === "start");
  const queue = start ? [start.key] : [];
  while (queue.length > 0) {
    const key = queue.shift()!;
    if (seen.has(key) || !byKey.has(key)) continue;
    seen.add(key);
    order.push(key);
    for (const e of outgoing(graph, key)) if (!seen.has(e.to)) queue.push(e.to);
  }
  const numbers = new Map(order.map((k, i) => [k, i + 1]));
  const rest = graph.nodes.filter((n) => !seen.has(n.key)).map((n) => n.key);
  const name = (key: string) => byKey.get(key)?.name?.trim() || key;
  return [...order, ...rest].map((key) => {
    const node = byKey.get(key)!;
    return {
      node,
      number: numbers.get(key) ?? null,
      exits: outgoing(graph, key).map((e) => ({ kind: e.kind, to: e.to, toName: name(e.to), toNumber: numbers.get(e.to) ?? null })),
      returnTo: (node.returnTo ?? []).map(name),
    };
  });
}

function outgoing(graph: WfGraph, key: string): WfEdge[] {
  const rank = (kind: string) => (exitOrder.indexOf(kind) + 1 || exitOrder.length + 1);
  return graph.edges.filter((e) => e.from === key).sort((a, b) => rank(a.kind) - rank(b.kind));
}

// ---------- Описания ----------

/** Кто исполнитель: ключ подписи для t() и подставляемое имя (из каталога). */
export function assigneeText(a: Assignee, catalog: SetupCatalog): { key: string; name: string } {
  const find = (list: { value?: string; code?: string; title: string }[], id: string | null | undefined) =>
    list.find((x) => (x.value ?? x.code) === id)?.title ?? null;
  switch (a.kind) {
    case "user":
      return { key: "{name}", name: find(catalog.users, a.userId) ?? "сотрудник отключён или не выбран" };
    case "role":
      return { key: "роль «{name}»", name: find(catalog.roles, a.roleId) ?? "?" };
    case "department_head":
      return { key: "Руководитель отдела заявки", name: "" };
    case "permission":
      return { key: "все с правом «{name}»", name: find(catalog.permissions, a.permission) ?? a.permission ?? "?" };
    case "field":
      return { key: "из заявки: {name}", name: find(catalog.workflow.fields, a.field) ?? a.field ?? "?" };
    case "slot":
      return { key: "{name}", name: find(catalog.workflow.slots, a.slot) ?? a.slot ?? "?" };
    case "initiator":
      return { key: "Автор заявки", name: "" };
    default:
      return { key: "{name}", name: a.kind };
  }
}

/** Пустой исполнитель выбранного способа: значение — первое из каталога (его меняют в форме). */
export function newAssignee(kind: string, catalog: SetupCatalog, role: AssigneeRole = "main"): Assignee {
  switch (kind) {
    case "user":
      return { kind, userId: catalog.users[0]?.value ?? null, role };
    case "role":
      return { kind, roleId: catalog.roles[0]?.value ?? null, role };
    case "permission":
      return { kind, permission: catalog.permissions[0]?.value ?? null, role };
    case "field":
      return { kind, field: catalog.workflow.fields.find((f) => f.type === "user")?.code ?? null, role };
    case "slot":
      return { kind, slot: catalog.workflow.slots[0]?.code ?? null, role };
    default:
      return { kind, role };
  }
}

/** Срок этапа коротко: «2 раб. дн. 4 ч» — или null, если срока нет. */
export function dueSummary(node: Pick<WfNode, "dueDays" | "dueHours" | "businessDays">): { key: string; vars: Record<string, number> } | null {
  const d = node.dueDays ?? 0;
  const h = node.dueHours ?? 0;
  if (d <= 0 && h <= 0) return null;
  if (d > 0 && h > 0) return { key: node.businessDays ? "{d} раб. дн. {h} ч" : "{d} дн. {h} ч", vars: { d, h } };
  if (d > 0) return { key: node.businessDays ? "{d} раб. дн." : "{d} дн.", vars: { d } };
  return { key: "{h} ч", vars: { h } };
}

/** Число сравнений в условии (для подписи на холсте). */
export function conditionSize(c: Condition | null | undefined): number {
  if (!c) return 0;
  if (c.all || c.any) return (c.all ?? c.any ?? []).reduce((sum, x) => sum + conditionSize(x), 0);
  return c.field ? 1 : 0;
}

/** Сумма процентов частей оплаты — подсказка «должно быть 100 %» в форме условий. */
export function percentTotal(parts: TermPart[]): number {
  return Math.round(parts.reduce((sum, p) => sum + (p.percent ?? 0), 0) * 100) / 100;
}

/** Читаемая схема из ответа сервера: пустая — без этапов и связей. */
export function asGraph(value: unknown): WfGraph {
  const g = (value ?? {}) as Partial<WfGraph>;
  return { nodes: Array.isArray(g.nodes) ? g.nodes : [], edges: Array.isArray(g.edges) ? g.edges : [] };
}

// ---------- Уведомления и правила автоматизации (этап 7) ----------

export type NotificationRuleInput = {
  name: string;
  typeId: string | null;
  event: string;
  recipients: Assignee[];
  offsetDays: number | null;
  title: string;
  body: string | null;
  isActive: boolean;
  version?: number | null;
};
export type NotificationRuleRow = NotificationRuleInput & { id: string; updatedAt: string | null; version: number };

export type AutomationRuleInput = {
  name: string;
  typeId: string | null;
  trigger: string;
  condition: Condition | null;
  actions: WfAction[];
  sortOrder: number;
  isActive: boolean;
  version?: number | null;
};
export type AutomationRuleRow = AutomationRuleInput & { id: string; updatedAt: string | null; version: number };

/** События сроков: у них есть сдвиг в днях (как проверяет сервер — ProcurementSetupRules.OffsetEvents). */
export const offsetEvents = ["payment.due_soon", "payment.overdue", "step.overdue"] as const;

export function hasOffset(event: string): boolean {
  return (offsetEvents as readonly string[]).includes(event);
}

/** Подсказка к сдвигу события и значение по умолчанию (без сдвига): «скоро платёж» — за 3 дня, просрочки — сразу. */
export function offsetHint(event: string): { label: string; hint: string; fallback: number } | null {
  if (event === "payment.due_soon") return { label: "За сколько дней до платежа", hint: "Пусто — за 3 дня.", fallback: 3 };
  if (event === "payment.overdue") return { label: "Через сколько дней просрочки", hint: "0 или пусто — на следующий день после даты платежа.", fallback: 0 };
  if (event === "step.overdue") return { label: "Через сколько дней после срока этапа", hint: "0 или пусто — сразу после срока.", fallback: 0 };
  return null;
}

/** Пустое условие правила (группа «все» без сравнений) — без условия. */
export function emptyCondition(c: Condition | null | undefined): boolean {
  if (!c) return true;
  if (c.all || c.any) return (c.all ?? c.any ?? []).every(emptyCondition);
  return !c.field;
}

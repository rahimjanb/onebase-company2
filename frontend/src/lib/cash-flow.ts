/**
 * ДДС «AI-финансиста» (/api/finance-agent/cash-flow): статьи, счета, лента фактических операций, загрузка выписок, правила разнесения,
 * обязательства и сверка, отчёт. Факт — только подтверждённые операции; обязательства — неоплаченный остаток плановых платежей; прогноз —
 * графики оплат сделок CRM. Все суммы отчёта — в сумах, знак: поступление +, платёж −.
 */

export type Section = "operating" | "investing" | "financing" | "technical";
export type ItemKind = "inflow" | "outflow" | "transfer";
export type Direction = "in" | "out";
export type OperationStatus = "pending" | "confirmed" | "rejected";
export type OperationSource = "manual" | "import" | "onec" | "telegram";
export type ClassifiedBy = "none" | "manual" | "import" | "rule" | "history" | "ai";
export type AccountKind = "bank" | "card" | "cash";
export type AccessLevel = "view" | "submit" | "approve";

export type EntityOption = { id: string; name: string; level: AccessLevel };
export type ItemOption = { id: string; name: string; group: string; sub: string | null; section: Section; kind: ItemKind; legalEntityId: string | null; active: boolean };
export type AccountOption = { id: string; legalEntityId: string; name: string; currency: string; kind: AccountKind; active: boolean };
export type ProjectOption = { id: string; name: string };
export type Thresholds = { autoThreshold: number; reviewThreshold: number };

export type CashFlowOptions = {
  legalEntities: EntityOption[];
  items: ItemOption[];
  accounts: AccountOption[];
  projects: ProjectOption[];
  canPlan: boolean;
  canApprove: boolean;
  canManage: boolean;
  canReadFinance: boolean;
  settings: Thresholds;
};

export type ItemView = ItemOption & { hint: string | null; legalEntityName: string | null; oneCItemId: string | null; sortOrder: number; operations: number; rules: number };
export type ItemInput = { name: string; section: Section; kind: ItemKind; hint: string | null; legalEntityId: string | null; oneCItemId: string | null; active: boolean; sortOrder: number };
export type ItemsImportResult = { created: number; existing: number; conflicts: number; messages: string[] };

export type AccountView = {
  id: string;
  legalEntityId: string;
  legalEntityName: string;
  name: string;
  kind: AccountKind;
  currency: string;
  bank: string | null;
  number: string | null;
  openingBalance: number | null;
  openingDate: string | null;
  active: boolean;
  sortOrder: number;
  balance: number | null;
  operations: number;
};
export type AccountInput = Omit<AccountView, "id" | "legalEntityName" | "balance" | "operations">;

export type OperationView = {
  id: string;
  legalEntityId: string;
  legalEntityName: string;
  accountId: string | null;
  accountName: string | null;
  date: string;
  direction: Direction;
  amount: number;
  currency: string;
  amountUzs: number | null;
  rateSource: string | null;
  counterparty: string | null;
  counterpartyInn: string | null;
  projectId: string | null;
  projectName: string | null;
  purpose: string | null;
  documentNumber: string | null;
  bankReference: string | null;
  itemId: string | null;
  itemName: string | null;
  itemSection: Section | null;
  classifiedBy: ClassifiedBy;
  suggestedItemId: string | null;
  suggestedItemName: string | null;
  confidence: number | null;
  classificationNote: string | null;
  status: OperationStatus;
  source: OperationSource;
  matchedAmount: number;
  createdByName: string | null;
  confirmedByName: string | null;
  confirmedAt: string | null;
  createdAt: string;
  version: number;
  canEdit: boolean;
  canConfirm: boolean;
};

export type OperationTotals = { inUzs: number; outUzs: number; unclassified: number; suggested: number; pending: number; missingRate: number };
export type OperationPage = { items: OperationView[]; total: number; totals: OperationTotals };
export type OperationFilter = "" | "unclassified" | "suggested" | "unmatched" | "missing_rate";
export type OperationSearch = {
  legalEntityId?: string;
  accountId?: string;
  from?: string;
  to?: string;
  direction?: string;
  itemId?: string;
  status?: string;
  filter?: OperationFilter;
  search?: string;
  importId?: string;
  skip?: number;
  take?: number;
};
export type OperationInput = {
  legalEntityId: string;
  accountId: string | null;
  date: string;
  direction: Direction;
  amount: number | null;
  currency: string | null;
  amountUzs: number | null;
  counterparty: string | null;
  counterpartyInn: string | null;
  projectId: string | null;
  purpose: string | null;
  documentNumber: string | null;
  bankReference: string | null;
  itemId: string | null;
  confirm: boolean;
  version: number | null;
};

export type ChangeView = { at: string; userName: string | null; action: string; field: string | null; before: string | null; after: string | null };
export type DuplicateView = { id: string; date: string; direction: Direction; amount: number; currency: string; counterparty: string | null; purpose: string | null; status: OperationStatus; source: OperationSource };
export type MatchView = {
  id: string;
  plannedPaymentId: string;
  operationId: string;
  amount: number;
  currency: string;
  operationAmount: number;
  operationCurrency: string;
  operationDate: string;
  obligationDate: string;
  counterparty: string | null;
  purpose: string | null;
  documentNumber: string | null;
  createdByName: string | null;
  createdAt: string;
};
export type ObligationCandidate = { plannedPaymentId: string; date: string; remaining: number; currency: string; counterparty: string | null; documentNumber: string | null; note: string | null; score: number; reason: string };
export type OperationCard = { operation: OperationView; history: ChangeView[]; matches: MatchView[]; possibleDuplicates: DuplicateView[]; obligations: ObligationCandidate[] };

export type ImportRowStatus = "new" | "loaded" | "duplicate" | "error" | "warning";
export type ImportRow = {
  row: number;
  date: string | null;
  direction: Direction | null;
  amount: number | null;
  currency: string | null;
  amountUzs: number | null;
  counterparty: string | null;
  account: string | null;
  item: string | null;
  purpose: string | null;
  status: ImportRowStatus;
  message: string | null;
};
export type ImportPreview = {
  fileName: string;
  sheet: string;
  sheets: string[];
  headerRow: number;
  columns: { index: number; header: string; column: string }[];
  total: number;
  new: number;
  loaded: number;
  possibleDuplicates: number;
  errors: number;
  withItem: number;
  withoutItem: number;
  inUzs: number;
  outUzs: number;
  from: string | null;
  to: string | null;
  newAccounts: string[];
  unknownProjects: string[];
  missingRates: number;
  fileLoadedBefore: boolean;
  rows: ImportRow[];
};
export type ImportOptions = { legalEntityId: string; sheet: string | null; createAccounts: boolean; includePossibleDuplicates: boolean; confirm: boolean };
export type ImportResult = { importId: string; created: number; skipped: number; failed: number; classified: number; suggested: number; confirmed: number; accountsCreated: number };
export type ImportView = {
  id: string;
  legalEntityId: string;
  legalEntityName: string;
  fileName: string;
  rowsTotal: number;
  rowsCreated: number;
  rowsSkipped: number;
  rowsFailed: number;
  pending: number;
  hasFile: boolean;
  createdByName: string | null;
  createdAt: string;
};

export type RuleView = {
  id: string;
  legalEntityId: string | null;
  legalEntityName: string | null;
  direction: Direction | null;
  accountId: string | null;
  accountName: string | null;
  counterpartyInn: string | null;
  counterparty: string | null;
  purposeWords: string | null;
  itemId: string;
  itemName: string;
  projectId: string | null;
  projectName: string | null;
  priority: number;
  enabled: boolean;
  note: string | null;
  applied: number;
  description: string;
  version: number;
  createdAt: string;
  createdByName: string | null;
  updatedAt: string | null;
};
export type RuleInput = {
  itemId: string;
  legalEntityId: string | null;
  direction: Direction | null;
  accountId: string | null;
  counterpartyInn: string | null;
  counterparty: string | null;
  purposeWords: string | null;
  projectId: string | null;
  priority: number;
  enabled: boolean;
  note: string | null;
  version: number | null;
};
export type RuleChange = { at: string; userName: string | null; action: string; snapshot: string };
export type RuleCandidate = {
  legalEntityId: string;
  legalEntityName: string;
  counterparty: string;
  counterpartyInn: string | null;
  direction: Direction;
  itemId: string | null;
  itemName: string | null;
  operations: number;
  items: string[];
  ambiguous: boolean;
  ruleExists: boolean;
};
export type ApplyResult = { checked: number; classified: number; suggested: number };

export type ObligationStatus = "open" | "partial" | "matched" | "paid";
export type ObligationView = {
  id: string;
  date: string;
  flow: Direction;
  category: string;
  amount: number;
  currency: string;
  matchedAmount: number;
  remaining: number;
  status: ObligationStatus;
  paidOn: string | null;
  overdue: boolean;
  counterparty: string | null;
  counterpartyInn: string | null;
  documentNumber: string | null;
  note: string | null;
  legalEntityId: string | null;
  legalEntityName: string | null;
  itemId: string | null;
  itemName: string | null;
  fromPurchaseOrder: boolean;
  matches: number;
};
export type ObligationPage = { items: ObligationView[]; total: number; remainingInUzs: number; remainingOutUzs: number; missingRates: string[] };
export type ObligationSearch = { legalEntityId?: string; status?: string; flow?: string; from?: string; to?: string; search?: string; skip?: number; take?: number };
export type ObligationInput = {
  legalEntityId: string | null;
  date: string;
  flow: Direction;
  amount: number | null;
  currency: string;
  itemId: string | null;
  counterparty: string | null;
  counterpartyInn: string | null;
  documentNumber: string | null;
  note: string | null;
  category: string | null;
};
export type MatchCandidate = {
  operationId: string;
  date: string;
  amount: number;
  currency: string;
  unmatched: number;
  counterparty: string | null;
  purpose: string | null;
  documentNumber: string | null;
  legalEntityName: string;
  score: number;
  reason: string;
};
export type ObligationCard = { obligation: ObligationView; matches: MatchView[]; candidates: MatchCandidate[] };

export type ReportRow = {
  key: string;
  itemId: string | null;
  title: string;
  group: string | null;
  sub: string | null;
  actual: number[];
  committed: number[];
  forecast: number[];
  totalActual: number;
  totalPlanned: number;
  operations: number;
};
export type ReportBlock = { key: string; title: string; rows: ReportRow[]; actual: number[]; committed: number[]; forecast: number[] };
export type ReportSection = { code: string; title: string; inNet: boolean; blocks: ReportBlock[]; actual: number[]; committed: number[]; forecast: number[] };
export type AccountBalance = { id: string; name: string; legalEntityName: string; currency: string; balance: number | null; asOf: string; missingOpening: boolean };
export type CashFlowReport = {
  months: string[];
  currentMonth: number;
  legalEntityId: string | null;
  sections: ReportSection[];
  netActual: number[];
  netCommitted: number[];
  netForecast: number[];
  accounts: AccountBalance[];
  warnings: string[];
  includesCalendar: boolean;
};

// ---------- Подписи ----------

export const sectionLabel: Record<Section, string> = {
  operating: "Операционная деятельность",
  investing: "Инвестиционная деятельность",
  financing: "Финансовая деятельность",
  technical: "Технические операции",
};

export const kindLabel: Record<ItemKind, string> = { inflow: "Поступление", outflow: "Платёж", transfer: "Перемещение" };

export const directionLabel: Record<Direction, string> = { in: "Поступление", out: "Списание" };

export const statusLabel: Record<OperationStatus, string> = { pending: "Ждёт подтверждения", confirmed: "Подтверждена", rejected: "Отклонена" };

export const statusTone: Record<OperationStatus, string> = { pending: "bg-warn-soft text-warn", confirmed: "bg-ok-soft text-ok", rejected: "bg-muted text-ink-3" };

export const sourceLabel: Record<OperationSource, string> = { manual: "Вручную", import: "Загрузка файла", onec: "1С", telegram: "Telegram" };

export const classifiedByLabel: Record<ClassifiedBy, string> = {
  none: "Не разнесено",
  manual: "Вручную",
  import: "Из файла",
  rule: "По правилу",
  history: "По истории",
  ai: "AI",
};

export const rateSourceLabel: Record<string, string> = {
  uzs: "в сумах",
  file: "сумма в сумах из файла",
  onec: "курс 1С на дату",
  plan: "курс плана",
  manual: "введено вручную",
};

export const accountKindLabel: Record<AccountKind, string> = { bank: "Банковский счёт", card: "Корпоративная карта", cash: "Касса" };

export const accessLevelLabel: Record<AccessLevel, string> = { view: "видеть", submit: "вносить", approve: "подтверждать" };

export const importStatusLabel: Record<ImportRowStatus, string> = {
  new: "Новая",
  loaded: "Уже загружена",
  duplicate: "Похожа на имеющуюся",
  error: "Ошибка",
  warning: "С замечанием",
};

export const importStatusTone: Record<ImportRowStatus, string> = {
  new: "bg-ok-soft text-ok",
  loaded: "bg-muted text-ink-3",
  duplicate: "bg-warn-soft text-warn",
  error: "bg-bad-soft text-bad",
  warning: "bg-accent/10 text-accent",
};

/** Колонки файла, которые узнала загрузка (код с сервера → смысл). */
export const importColumnLabel: Record<string, string> = {
  date: "Дата",
  type: "Вид операции",
  item: "Статья ДДС",
  section: "Раздел ДДС",
  counterparty: "Контрагент",
  inn: "ИНН",
  project: "Проект",
  currency: "Валюта",
  amount: "Сумма",
  amountuzs: "Сумма в сумах",
  income: "Поступление",
  expense: "Списание",
  account: "Счёт",
  purpose: "Назначение",
  documentnumber: "Номер документа",
  bankreference: "Номер в банке",
};

export const obligationStatusLabel: Record<ObligationStatus, string> = {
  open: "Открыто",
  partial: "Оплачено частично",
  matched: "Закрыто оплатами",
  paid: "Отмечено оплаченным",
};

export const obligationStatusTone: Record<ObligationStatus, string> = {
  open: "bg-accent/10 text-accent",
  partial: "bg-warn-soft text-warn",
  matched: "bg-ok-soft text-ok",
  paid: "bg-muted text-ink-2",
};

/** Статьи платёжного календаря (категории плановых платежей). */
export const categoryLabel: Record<string, string> = {
  supplier: "Поставщик",
  tax: "Налоги",
  payroll: "Зарплата",
  rent: "Аренда",
  logistics: "Таможня и логистика",
  customer: "Клиент",
  other: "Прочее",
};

export const changeActionLabel: Record<string, string> = {
  created: "Создана",
  updated: "Изменена",
  confirmed: "Подтверждена",
  rejected: "Отклонена",
  pending: "Возвращена на проверку",
  classified: "Разнесена",
  deleted: "Удалена",
  matched: "Сверена",
  unmatched: "Сверка снята",
};

export const changeFieldLabel: Record<string, string> = {
  date: "Дата",
  direction: "Направление",
  amount: "Сумма",
  currency: "Валюта",
  amount_uzs: "Сумма в сумах",
  account: "Счёт",
  counterparty: "Контрагент",
  inn: "ИНН",
  project: "Проект",
  purpose: "Назначение",
  document: "Номер документа",
  bank_reference: "Номер в банке",
  item: "Статья",
  status: "Статус",
  obligation: "Обязательство",
};

export const ruleActionLabel: Record<string, string> = { created: "Создано", updated: "Изменено", enabled: "Включено", disabled: "Выключено" };

export const currencies = ["UZS", "USD", "EUR", "RUB"];

/** Валюты обязательств — как в платёжном календаре (курсы плана). */
export const planCurrencies = ["UZS", "USD", "EUR"];

// ---------- Формат ----------

const base = "finance-agent/cash-flow";

export const importFileUrl = (id: string) => `/bff/api/${base}/imports/${id}/file`;

/** Сумма: «1 234 567,89» (без лишних нулей), минус — настоящим знаком «−». */
export function money(value: number | null | undefined, digits = 2): string {
  if (value === null || value === undefined) return "—";
  const text = new Intl.NumberFormat("ru-RU", { maximumFractionDigits: digits, minimumFractionDigits: 0 }).format(Math.abs(value));
  return value < 0 ? `−${text}` : text;
}

/** Сумма со знаком направления: поступление «+», списание «−». */
export function signed(amount: number, direction: Direction): string {
  return `${direction === "in" ? "+" : "−"}${money(amount)}`;
}

export type Scale = 1 | 1000 | 1_000_000;

export const scaleLabel: Record<Scale, string> = { 1: "сум", 1000: "тыс. сум", 1_000_000: "млн сум" };

/** Ячейка отчёта в выбранном масштабе: ноль — пусто; тысячи и миллионы — с одной цифрой после запятой. */
export function reportMoney(value: number, scale: Scale): string {
  if (Math.abs(value) < 0.005) return "";
  const scaled = value / scale;
  return money(scaled, scale === 1 ? 0 : 1);
}

const monthNames = ["янв", "фев", "мар", "апр", "май", "июн", "июл", "авг", "сен", "окт", "ноя", "дек"];

/** «2026-03» → «мар 2026»; t — перевод названия месяца. */
export function monthLabel(key: string, t: (text: string) => string = (text) => text): string {
  const [y, m] = key.split("-").map(Number);
  return `${t(monthNames[(m || 1) - 1])} ${y}`;
}

/** «2026-03-05» → «05.03.2026». */
export function day(iso: string | null): string {
  if (!iso) return "—";
  const [y, m, d] = iso.slice(0, 10).split("-");
  return `${d}.${m}.${y}`;
}

/** Первое число месяца даты ISO: «2026-03-05» → «2026-03-01». */
export function monthStart(iso: string): string {
  return `${iso.slice(0, 7)}-01`;
}

/** Сегодня по Ташкенту, ISO-дата. */
export function todayTashkent(now = new Date()): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone: "Asia/Tashkent", year: "numeric", month: "2-digit", day: "2-digit" }).format(now);
}

/** Сдвиг месяца ISO-даты (первое число): «2026-01-01», −1 → «2025-12-01». */
export function addMonths(iso: string, months: number): string {
  const [y, m] = iso.split("-").map(Number);
  const total = y * 12 + (m - 1) + months;
  return `${Math.floor(total / 12)}-${String((total % 12) + 1).padStart(2, "0")}-01`;
}

export type Layer = "all" | "actual" | "committed" | "forecast";

export const layerLabel: Record<Layer, string> = {
  all: "Факт и план",
  actual: "Только факт",
  committed: "Только обязательства",
  forecast: "Только прогноз",
};

/**
 * Значение ячейки отчёта: в режиме «Факт и план» прошлые месяцы — факт, текущий — факт плюс остаток обязательств и прогноза, будущие — план.
 * planned — в значении есть план (показывается приглушённо).
 */
export function cell(row: Pick<ReportRow, "actual" | "committed" | "forecast">, month: number, current: number, layer: Layer): { value: number; planned: boolean } {
  const a = row.actual[month] ?? 0;
  const c = row.committed[month] ?? 0;
  const f = row.forecast[month] ?? 0;
  switch (layer) {
    case "actual":
      return { value: a, planned: false };
    case "committed":
      return { value: c, planned: c !== 0 };
    case "forecast":
      return { value: f, planned: f !== 0 };
    default: {
      // Без текущего месяца в периоде (current = −1) план приходит только в будущие месяцы — их и показываем планом.
      const plan = c + f;
      return { value: a + plan, planned: plan !== 0 && (current < 0 || month >= current) };
    }
  }
}

/** Строка без сумм в выбранном слое — скрывается, если не просили показать пустые. */
export function rowEmpty(row: Pick<ReportRow, "actual" | "committed" | "forecast">, layer: Layer): boolean {
  const values = layer === "actual" ? row.actual : layer === "committed" ? row.committed : layer === "forecast" ? row.forecast : [...row.actual, ...row.committed, ...row.forecast];
  return values.every((v) => Math.abs(v) < 0.005);
}

/** Итог строки за период в выбранном слое. */
export function rowTotal(row: Pick<ReportRow, "actual" | "committed" | "forecast">, layer: Layer): number {
  const sum = (values: number[]) => values.reduce((s, v) => s + v, 0);
  return layer === "actual" ? sum(row.actual) : layer === "committed" ? sum(row.committed) : layer === "forecast" ? sum(row.forecast) : sum(row.actual) + sum(row.committed) + sum(row.forecast);
}

/** Статьи для выбора: юрлица (и общие), подходящие направлению, включённые (и текущая — даже выключенная). */
export function itemsFor(items: ItemOption[], legalEntityId: string | null, direction: Direction | null, keep?: string | null): ItemOption[] {
  return items.filter(
    (i) =>
      (i.active || i.id === keep) &&
      (i.legalEntityId === null || i.legalEntityId === legalEntityId) &&
      (direction === null || i.kind === "transfer" || (i.kind === "inflow") === (direction === "in")),
  );
}

/** Число из поля ввода: пробелы и запятая допускаются («1 500 000,50»); пусто или не число — null. */
export function parseNumber(text: string): number | null {
  const clean = text.replace(/[\s  ]/g, "").replace(",", ".");
  if (clean === "" || !/^-?\d+(\.\d+)?$/.test(clean)) return null;
  return Number(clean);
}

/** Уровень доступа позволяет: вносить (submit и выше), подтверждать (approve). */
export function can(entities: EntityOption[], legalEntityId: string, level: AccessLevel): boolean {
  const order: AccessLevel[] = ["view", "submit", "approve"];
  const have = entities.find((e) => e.id === legalEntityId)?.level;
  return have !== undefined && order.indexOf(have) >= order.indexOf(level);
}

// ---------- Параметры адреса страницы ----------

export type PageParams = Record<string, string | string[] | undefined>;

const guidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const datePattern = /^\d{4}-\d{2}-\d{2}$/;

function first(params: PageParams, key: string): string | undefined {
  const value = params[key];
  const text = (Array.isArray(value) ? value[0] : value)?.trim();
  return text ? text : undefined;
}

const guidParam = (params: PageParams, key: string) => {
  const v = first(params, key);
  return v && guidPattern.test(v) ? v : undefined;
};
const dateParam = (params: PageParams, key: string) => {
  const v = first(params, key);
  return v && datePattern.test(v) ? v : undefined;
};
const oneOf = <T extends string>(params: PageParams, key: string, allowed: readonly T[]) => {
  const v = first(params, key);
  return v && (allowed as readonly string[]).includes(v) ? (v as T) : undefined;
};

/** Фильтры ленты операций из адреса страницы: неверные значения отбрасываются (ссылка из отчёта, обновление страницы). */
export function operationSearchFrom(params: PageParams): OperationSearch {
  return {
    legalEntityId: guidParam(params, "legalEntityId"),
    accountId: guidParam(params, "accountId"),
    itemId: guidParam(params, "itemId"),
    importId: guidParam(params, "importId"),
    from: dateParam(params, "from"),
    to: dateParam(params, "to"),
    direction: oneOf(params, "direction", ["in", "out"] as const),
    status: oneOf(params, "status", ["pending", "confirmed", "rejected", "all"] as const),
    filter: oneOf(params, "filter", ["unclassified", "suggested", "unmatched", "missing_rate"] as const),
    search: first(params, "search")?.slice(0, 200),
  };
}

/** Фильтры обязательств из адреса страницы. */
export function obligationSearchFrom(params: PageParams): ObligationSearch {
  return {
    legalEntityId: guidParam(params, "legalEntityId"),
    status: oneOf(params, "status", ["partial", "overdue", "closed", "all"] as const),
    flow: oneOf(params, "flow", ["in", "out"] as const),
    from: dateParam(params, "from"),
    to: dateParam(params, "to"),
    search: first(params, "search")?.slice(0, 200),
  };
}

/** Отчёт из адреса страницы: юрлицо, первый месяц (первое число), число месяцев 1–24 (по умолчанию 12). */
export function reportParamsFrom(params: PageParams): { legalEntityId?: string; from?: string; months: number } {
  const from = dateParam(params, "from");
  const months = Number(first(params, "months"));
  return {
    legalEntityId: guidParam(params, "legalEntityId"),
    from: from ? monthStart(from) : undefined,
    months: Number.isInteger(months) && months >= 1 && months <= 24 ? months : 12,
  };
}

/** Строка запроса без пустых значений: { a: "1", b: undefined } → «?a=1». */
export function queryString(q: Record<string, string | number | undefined | null>): string {
  const params = new URLSearchParams();
  for (const [k, v] of Object.entries(q)) if (v !== undefined && v !== null && v !== "") params.set(k, String(v));
  return params.size ? `?${params}` : "";
}

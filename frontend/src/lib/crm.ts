/**
 * CRM: типы ответов /api/crm, подписи этапов, статусов и видов записей, суммы по валютам, адреса и отборы страниц.
 * Без зависимостей от «@/…»: модуль проверяется node --test (src/lib/crm.test.mjs).
 */

export type Ref = { id: string; name: string };
export type Money = { currency: string; amount: number };
export type Page<T> = { items: T[]; total: number; page: number; pageSize: number };

export type DictionaryKind = "direction" | "segment" | "source" | "manufacturer" | "lossReason" | "region";
export type DictionaryRow = { id: string; kind: DictionaryKind; name: string; sortOrder: number; isActive: boolean; used: number };
export type StageInfo = { stage: DealStage; probability: number; open: boolean; won: boolean };
export type FormData = { dictionary: DictionaryRow[]; managers: Ref[]; stages: StageInfo[]; currencies: string[]; manages: boolean; userId: string };

/**
 * Менеджер новой записи по умолчанию: сам пользователь, если он в списке менеджеров (сотрудник продаж или руководитель CRM); иначе — без
 * менеджера (инженер, маркетинг, бухгалтерия не становятся менеджерами клиента молча).
 */
export const defaultManager = (form: Pick<FormData, "managers" | "userId">): string | null =>
  form.managers.some((m) => m.id === form.userId) ? form.userId : null;

export type ClientStatus = "Lead" | "Active" | "Sleeping" | "Lost";
export type DealStage = "Lead" | "Qualification" | "Proposal" | "Negotiation" | "Contract" | "Prepayment" | "Shipment" | "Installation" | "Completed" | "Lost";
/** Тип договора: через нас (клиент покупает у нас) или прямой (клиент покупает у завода, завод платит нам комиссию продавца). */
export type DealScheme = "ThroughUs" | "Direct";
export type ActivityKind = "Call" | "Meeting" | "Visit" | "Email" | "Message" | "Note";
export type WarrantyState = "none" | "expired" | "expiring" | "active";

export type ClientRow = {
  id: string;
  name: string;
  legalName: string | null;
  inn: string | null;
  status: ClientStatus;
  segment: Ref | null;
  region: Ref | null;
  manager: Ref | null;
  directions: string[];
  phone: string | null;
  openDeals: number;
  equipment: number;
  lastActivity: string | null;
  nextStep: string | null;
  nextStepDue: string | null;
  overdue: boolean;
  archived: boolean;
  /** Продажи за 12 месяцев, сум. */
  sales12m: number;
  /** Долг по журналу продаж, сум. */
  debt: number;
};

export type Contact = { id: string; name: string; position: string | null; phone: string | null; email: string | null; notes: string | null; isPrimary: boolean };

export type ClientCard = {
  id: string;
  name: string;
  legalName: string | null;
  inn: string | null;
  status: ClientStatus;
  segment: Ref | null;
  region: Ref | null;
  source: Ref | null;
  manager: Ref | null;
  phone: string | null;
  email: string | null;
  address: string | null;
  website: string | null;
  clipSupplier: string | null;
  clipSizes: string | null;
  notes: string | null;
  directions: Ref[];
  archived: boolean;
  createdAt: string;
  canEdit: boolean;
  contacts: Contact[];
  equipment: EquipmentRow[];
  deals: DealRow[];
  activities: ActivityRow[];
  /** Отсрочка оплаты отгрузок, дней; null — обычная (30). */
  paymentTermDays: number | null;
  sales: ClientSales;
};

export type DealRow = {
  id: string;
  title: string;
  client: Ref;
  stage: DealStage;
  probability: number;
  amount: number;
  currency: string;
  scheme: DealScheme;
  /** Комиссия продавца — только у прямого договора. */
  commission: number | null;
  direction: Ref | null;
  manufacturer: Ref | null;
  manager: Ref | null;
  expectedCloseDate: string | null;
  contractDate: string | null;
  revenueMonth: string | null;
  nextStep: string | null;
  nextStepDue: string | null;
  overdue: boolean;
  updatedAt: string | null;
};

export type Payment = { id: string; dueDate: string; amount: number; paidOn: string | null; paidAmount: number | null; note: string | null; overdue: boolean };

export type DealCard = {
  id: string;
  title: string;
  client: Ref;
  stage: DealStage;
  probability: number;
  amount: number;
  currency: string;
  scheme: DealScheme;
  /** Комиссия продавца, % — только у прямого договора. */
  commissionPercent: number | null;
  commission: number | null;
  exchangeRate: number | null;
  direction: Ref | null;
  manufacturer: Ref | null;
  manager: Ref | null;
  expectedCloseDate: string | null;
  contractDate: string | null;
  contractNumber: string | null;
  prepaymentDate: string | null;
  shipmentDate: string | null;
  installationDate: string | null;
  revenueMonth: string | null;
  lossReason: Ref | null;
  lossComment: string | null;
  notes: string | null;
  closedOn: string | null;
  createdAt: string;
  canEdit: boolean;
  scheduled: number;
  paid: number;
  payments: Payment[];
  activities: ActivityRow[];
  equipment: EquipmentRow[];
};

export type ActivityRow = {
  id: string;
  kind: ActivityKind;
  date: string;
  summary: string;
  nextStep: string | null;
  nextStepDue: string | null;
  nextStepDoneAt: string | null;
  overdue: boolean;
  author: Ref | null;
  client: Ref;
  deal: Ref | null;
  canEdit: boolean;
  /** Отметить шаг выполненным: автор, менеджер клиента, руководитель продаж. */
  canClose: boolean;
};

export type EquipmentRow = {
  id: string;
  client: Ref;
  manufacturer: Ref | null;
  model: string;
  serialNumber: string | null;
  year: number | null;
  installedOn: string | null;
  warrantyUntil: string | null;
  lastServiceOn: string | null;
  inUse: boolean;
  warranty: WarrantyState;
  deal: Ref | null;
  notes: string | null;
  /** Сколько КП для этой единицы (кроме отменённых). */
  quotes?: number;
};

export type StageSum = { stage: DealStage; deals: number; amount: Money[]; weighted: Money[] };
export type MonthSum = { month: string; deals: number; amount: Money[] };
export type ManagerStat = { manager: Ref | null; clients: number; openDeals: number; wonDeals: number; won: Money[]; activities30: number; overdueSteps: number };
export type Count = { name: string; count: number };
export type PaymentDue = { dealId: string; deal: string; client: Ref; dueDate: string; amount: number; currency: string; overdue: boolean };

export type Dashboard = {
  year: number;
  clients: number;
  clientsByStatus: Count[];
  openDeals: number;
  pipeline: Money[];
  weighted: Money[];
  wonDeals: number;
  won: Money[];
  wonCommission: Money[];
  lostDeals: number;
  stages: StageSum[];
  revenue: MonthSum[];
  lossReasons: Count[];
  wonByDirection: Count[];
  managers: ManagerStat[];
  overdueSteps: number;
  todaySteps: number;
  mySteps: ActivityRow[];
  warrantyEnding: EquipmentRow[];
  paymentsDue: PaymentDue[];
  receivables: Receivables;
  /** Годы переключателя: с данными по сделкам, текущий и выбранный — по возрастанию. */
  years?: number[];
};

// ---------- Продажи расходников: журнал отгрузок, оплаты, долги, запросы ----------

export type ReceiptMethod = "Bank" | "Cash" | "Card" | "Offset" | "Return";
export type RequestStatus = "New" | "Quoted" | "Ordered" | "Done" | "Declined";
export type PayFilter = "unpaid" | "overdue" | "paid";

export type SaleRow = {
  id: string;
  client: Ref;
  direction: Ref | null;
  date: string;
  article: string;
  quantity: number;
  unit: string | null;
  price: number | null;
  amount: number;
  dueDate: string;
  paid: number;
  debt: number;
  overdue: boolean;
  documentNumber: string | null;
  manager: Ref | null;
  notes: string | null;
  canEdit: boolean;
  /** Продажа (документ), в которую входит строка; null — строка до документов продаж. */
  saleDocumentId: string | null;
  saleNumber: string | null;
  /** Товар склада, списанный строкой; null — позиция без склада. */
  itemId: string | null;
};

/** Товар склада продаж: на складе, в резерве, доступно, последняя цена продажи. */
export type StockItem = { id: string; sku: string; name: string; unit: string; onHand: number; reserved: number; available: number; lastPrice: number | null;
  unitCost?: number | null };

/** Ключ повтора формы: одна отправка формы — одна запись, сколько бы раз ни нажали «Сохранить». */
export const formKey = () => crypto.randomUUID();

export type SalePage = Page<SaleRow> & { quantity: number; amount: number; debt: number; overdue: number };

export type SaleArticle = { article: string; unit: string | null; price: number | null; directionId: string | null; count: number };
export type SaleForm = { articles: SaleArticle[]; defaultTermDays: number; clientTermDays: number | null; clientDirections: string[]; client?: SaleClient | null };

/**
 * Клиент в окне отгрузки: долг и просрочка на сегодня — тем же расчётом, что «Долги»; дней просрочки самой старой неоплаченной отгрузки;
 * отсрочка — своя по договору (ownTerm) или обычная; менеджер — продавец по умолчанию.
 */
export type SaleClient = { id: string; name: string; debt: number; overdue: number; daysOverdue: number; termDays: number; ownTerm: boolean; manager: Ref | null };

/** Позиция проведённой продажи: товар склада (item — «артикул название») или позиция без склада. */
export type SaleDocumentLine = {
  id: string;
  item: Ref | null;
  article: string;
  quantity: number;
  unit: string | null;
  price: number | null;
  amount: number;
  direction: Ref | null;
  dueDate: string;
  notes: string | null;
  documentNumber: string | null;
  manager: Ref | null;
};

/** Продажа (отгрузка) целиком — для окна отгрузки при исправлении. */
export type SaleDocumentView = { id: string; number: string; client: Ref; date: string; status: "Posted" | "Cancelled"; amount: number; lines: SaleDocumentLine[]; canEdit: boolean };

/** Проведённая продажа: id, номер, первая строка журнала. */
export type SalePosted = { id: string; number: string; firstLineId: string };

export type ReceiptRow = {
  id: string;
  client: Ref;
  direction: Ref | null;
  date: string;
  amount: number;
  method: ReceiptMethod;
  documentNumber: string | null;
  notes: string | null;
  canEdit: boolean;
};

export type ReceiptPage = Page<ReceiptRow> & { amount: number };

export type Aging = { current: number; days30: number; days60: number; days90: number; over90: number };

export type DebtRow = {
  client: Ref;
  manager: Ref | null;
  termDays: number;
  debt: number;
  overdue: number;
  advance: number;
  oldestDue: string | null;
  daysOverdue: number;
  aging: Aging;
  lastSale: string | null;
  sales12m: number;
  lastReceipt: string | null;
};

export type DebtReport = { today: string; rows: DebtRow[]; debt: number; overdue: number; advance: number; aging: Aging };
/** Дебиторка в сводке: итоги, должники (из них с просрочкой) и по десять крупнейших — всех и с просрочкой. */
export type Receivables = { debt: number; overdue: number; advance: number; debtors: number; top: DebtRow[]; overdueDebtors?: number; topOverdue?: DebtRow[] };

export type ClientSales = {
  termDays: number;
  sales12m: number;
  lastSale: string | null;
  debt: number;
  overdue: number;
  advance: number;
  sales: SaleRow[];
  receipts: ReceiptRow[];
  requests: RequestRow[];
};

export type DirectionSales = { direction: Ref | null; sales: number; share: number; quantity: number; paid: number; debt: number; paidPercent: number | null };
export type SalesMonth = { month: string; byDirection: { directionId: string | null; amount: number }[]; sales: number; received: number; debt: number };
export type SalesTop = { id: string | null; name: string; quantity: number; amount: number; debt: number };

export type SalesOverview = {
  from: string;
  to: string;
  sales: number;
  received: number;
  periodDebt: number;
  totalDebt: number;
  overdue: number;
  paidPercent: number | null;
  directions: DirectionSales[];
  months: SalesMonth[];
  articles: SalesTop[];
  clients: SalesTop[];
};

export type ReconcileStatus = "match" | "diff" | "journal" | "oneC";
export type ReconcileRow = {
  client: Ref | null;
  counterparty: string | null;
  inn: string | null;
  journalSales: number;
  journal: number;
  oneCDocuments: number;
  oneC: number;
  difference: number;
  status: ReconcileStatus;
};
export type ReconcileReport = { month: string; item: string | null; hasOneC: boolean; journal: number; oneC: number; rows: ReconcileRow[] };

export type RequestRow = {
  id: string;
  client: Ref;
  date: string;
  manufacturer: Ref | null;
  product: string | null;
  text: string;
  quantity: number | null;
  price: number | null;
  currency: string;
  neededBy: string | null;
  status: RequestStatus;
  closedOn: string | null;
  manager: Ref | null;
  comment: string | null;
  late: boolean;
  canEdit: boolean;
};

export const receiptMethodLabels: Record<ReceiptMethod, string> = {
  Bank: "Банк",
  Cash: "Наличные",
  Card: "Карта",
  Offset: "Взаимозачёт",
  Return: "Возврат товара",
};

export const requestStatusLabels: Record<RequestStatus, string> = {
  New: "Новый",
  Quoted: "Цена отправлена",
  Ordered: "Заказано",
  Done: "Выполнен",
  Declined: "Отказ",
};

export const requestStatusOrder: RequestStatus[] = ["New", "Quoted", "Ordered", "Done", "Declined"];
export const openRequestStatuses: RequestStatus[] = ["New", "Quoted", "Ordered"];

export const requestStatusTone: Record<RequestStatus, string> = {
  New: "bg-accent-soft text-accent",
  Quoted: "bg-warn-soft text-warn",
  Ordered: "bg-warn-soft text-warn",
  Done: "bg-ok-soft text-ok",
  Declined: "bg-muted text-ink-3",
};

export const reconcileLabels: Record<ReconcileStatus, string> = {
  match: "Сходится",
  diff: "Расходится",
  journal: "Нет в 1С",
  oneC: "Нет в журнале",
};

export const reconcileTone: Record<ReconcileStatus, string> = {
  match: "text-ok",
  diff: "text-bad",
  journal: "text-warn",
  oneC: "text-warn",
};

/** Сумма в сумах без подписи валюты: «1 205 000». */
export const sum = (amount: number, locale = "ru-RU") => new Intl.NumberFormat(locale, { maximumFractionDigits: 0 }).format(amount).replace(/ /g, " ");

/** Количество: до трёх знаков после запятой, без лишних нулей: «10 000», «12,5». */
export const qty = (value: number, locale = "ru-RU") => new Intl.NumberFormat(locale, { maximumFractionDigits: 3 }).format(value).replace(/ /g, " ");

/** Процент с одним знаком: «80 %», «12,5 %»; нет — «—». */
export const percent = (value: number | null | undefined, locale = "ru-RU") =>
  value == null ? "—" : `${new Intl.NumberFormat(locale, { maximumFractionDigits: 1 }).format(value)} %`;

/** Первый и последний день месяца ISO-даты: «2026-11-10» → ["2026-11-01", "2026-11-30"]. */
export function monthRange(iso: string): [string, string] {
  const [y, m] = iso.slice(0, 7).split("-").map(Number);
  const last = new Date(Date.UTC(y, m, 0)).getUTCDate();
  const mm = String(m).padStart(2, "0");
  return [`${y}-${mm}-01`, `${y}-${mm}-${String(last).padStart(2, "0")}`];
}

/** Срок оплаты: дата отгрузки + отсрочка, ISO. */
export function addDays(iso: string, days: number): string {
  const d = new Date(`${iso.slice(0, 10)}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

// ---------- Подписи ----------

export const clientStatusLabels: Record<ClientStatus, string> = {
  Lead: "Потенциальный",
  Active: "Действующий",
  Sleeping: "Спящий",
  Lost: "Потерян",
};

export const clientStatusTone: Record<ClientStatus, string> = {
  Lead: "bg-accent-soft text-accent",
  Active: "bg-ok-soft text-ok",
  Sleeping: "bg-warn-soft text-warn",
  Lost: "bg-muted text-ink-3",
};

export const stageLabels: Record<DealStage, string> = {
  Lead: "Лид",
  Qualification: "Квалификация",
  Proposal: "КП отправлено",
  Negotiation: "Переговоры",
  Contract: "Договор",
  Prepayment: "Предоплата",
  Shipment: "Отгрузка",
  Installation: "Монтаж и запуск",
  Completed: "Завершена",
  Lost: "Проиграна",
};

export const schemeLabels: Record<DealScheme, string> = {
  ThroughUs: "Через нас",
  Direct: "Прямой договор",
};

/** Подсказка под выбором типа договора: кто у кого покупает. */
export const schemeHints: Record<DealScheme, string> = {
  ThroughUs: "Клиент покупает у нас, мы — у завода.",
  Direct: "Клиент покупает у завода, завод платит нам комиссию.",
};

export const stageOrder: DealStage[] = ["Lead", "Qualification", "Proposal", "Negotiation", "Contract", "Prepayment", "Shipment", "Installation", "Completed", "Lost"];
export const openStages: DealStage[] = ["Lead", "Qualification", "Proposal", "Negotiation"];
export const wonStages: DealStage[] = ["Contract", "Prepayment", "Shipment", "Installation", "Completed"];

export const stageTone = (stage: DealStage) =>
  stage === "Lost" ? "bg-bad-soft text-bad" : stage === "Completed" ? "bg-ok-soft text-ok" : wonStages.includes(stage) ? "bg-ok-soft/60 text-ok" : "bg-accent-soft text-accent";

export const activityKindLabels: Record<ActivityKind, string> = {
  Call: "Звонок",
  Meeting: "Встреча",
  Visit: "Визит",
  Email: "Письмо",
  Message: "Сообщение",
  Note: "Заметка",
};

export const warrantyLabels: Record<WarrantyState, string> = {
  none: "Без гарантии",
  expired: "Гарантия кончилась",
  expiring: "Гарантия кончается",
  active: "На гарантии",
};

export const warrantyTone: Record<WarrantyState, string> = {
  none: "text-ink-3",
  expired: "text-ink-3",
  expiring: "text-warn",
  active: "text-ok",
};

export const dictionaryKinds: { kind: DictionaryKind; label: string; hint: string }[] = [
  { kind: "direction", label: "Направления", hint: "С чем клиент работает с компанией и что продаётся: оборудование, клипсы и петли, запчасти, сервис, курица." },
  { kind: "manufacturer", label: "Производители и поставщики", hint: "Марки оборудования и поставщики (клипсы, запчасти) — для сделок, установленной базы и поставщика в настройках товара." },
  { kind: "segment", label: "Сегменты", hint: "Тип клиента: мясокомбинат, птицефабрика, цех…" },
  { kind: "region", label: "Регионы", hint: "Где находится клиент." },
  { kind: "source", label: "Источники", hint: "Откуда пришёл клиент." },
  { kind: "lossReason", label: "Причины проигрыша", hint: "Почему сделка проиграна — для разбора и сводки." },
];

/** Значения справочника для выбора: активные, а уже выбранное (даже отключённое) — тоже, чтобы форма его не потеряла. */
export const options = (form: Pick<FormData, "dictionary">, kind: DictionaryKind, keep?: string | null) =>
  form.dictionary.filter((d) => d.kind === kind && (d.isActive || d.id === keep));

// ---------- Суммы и даты ----------

const currencyDigits: Record<string, number> = { EUR: 0, USD: 0, UZS: 0 };

/** Сумма с валютой: «120 000 EUR», «50 000 000 UZS». */
export function money(amount: number, currency: string, locale = "ru-RU"): string {
  const digits = currencyDigits[currency] ?? 2;
  const text = new Intl.NumberFormat(locale, { maximumFractionDigits: digits, minimumFractionDigits: 0 }).format(amount);
  return `${text.replace(/ /g, " ")} ${currency}`;
}

/** Суммы в разных валютах — через «·», не складываются; пусто — «—». */
export const moneyList = (items: Money[], locale = "ru-RU") => (items.length === 0 ? "—" : items.map((m) => money(m.amount, m.currency, locale)).join(" · "));

/** Дата ISO (YYYY-MM-DD) — «10.12.2026». */
export function dateLabel(iso: string | null | undefined): string {
  if (!iso) return "—";
  const [y, m, d] = iso.slice(0, 10).split("-");
  return `${d}.${m}.${y}`;
}

/** Момент времени (ISO с поясом, как DateTimeOffset сервера) — дата по Ташкенту (UTC+5), «10.12.2026»: 03:00 по Ташкенту — ещё вчера по UTC. */
export function momentLabel(iso: string | null | undefined): string {
  const ms = iso ? Date.parse(iso) : NaN;
  return Number.isNaN(ms) ? "—" : dateLabel(new Date(ms + 5 * 3600_000).toISOString());
}

/** Месяц ISO (YYYY-MM-01) — «12.2026». */
export const monthLabel = (iso: string | null | undefined) => (iso ? `${iso.slice(5, 7)}.${iso.slice(0, 4)}` : "—");

/** Сегодня по Ташкенту, YYYY-MM-DD. */
export const todayIso = (now = new Date()) => new Date(now.getTime() + 5 * 3600_000).toISOString().slice(0, 10);

/** Сделки канбана по этапам: открытые и выигранные этапы по порядку, проигранные — отдельно в конце. */
export function byStage(deals: DealRow[]): Record<DealStage, DealRow[]> {
  const result = Object.fromEntries(stageOrder.map((s) => [s, [] as DealRow[]])) as Record<DealStage, DealRow[]>;
  for (const deal of deals) result[deal.stage]?.push(deal);
  return result;
}

/** Сумма сделок по валютам (для заголовков колонок канбана). */
export function sumByCurrency(deals: Pick<DealRow, "amount" | "currency">[]): Money[] {
  const map = new Map<string, number>();
  for (const d of deals) map.set(d.currency, (map.get(d.currency) ?? 0) + d.amount);
  const order = ["EUR", "USD", "UZS"];
  return [...map.entries()].map(([currency, amount]) => ({ currency, amount })).sort((a, b) => order.indexOf(a.currency) - order.indexOf(b.currency));
}

export const crmBase = "/crm";
export const clientHref = (id: string) => `/crm/clients/${id}`;
export const dealHref = (id: string) => `/crm/deals/${id}`;
export const salesHref = "/crm/sales";
export const debtsHref = "/crm/debts";
export const requestsHref = "/crm/requests";

/** Параметр адреса: первое значение или undefined. */
export const one = (sp: Record<string, string | string[] | undefined>, key: string) => {
  const v = sp[key];
  return (Array.isArray(v) ? v[0] : v) || undefined;
};

/** Загрузка из таблицы (POST /api/crm/import): лист файла и что с его строками стало. */
export type ImportPart = {
  kind: "clients" | "equipment" | "deals" | "activities" | "sales" | "receipts" | "requests";
  sheet: string;
  columns: string[];
  rows: number;
  created: number;
  updated: number;
  skipped: number;
  errors: string[];
  warnings: string[];
};

export type ImportResult = {
  dryRun: boolean;
  parts: ImportPart[];
  newClients: number;
  newDictionary: string[];
  unknownManagers: string[];
  ignoredSheets: string[];
};

export const importKindLabels: Record<ImportPart["kind"], string> = {
  clients: "Клиенты",
  equipment: "Оборудование у клиентов",
  deals: "Сделки",
  activities: "История",
  sales: "Продажи (отгрузки)",
  receipts: "Оплаты клиентов",
  requests: "Запросы на расходники",
};

/** Будет ли что загружать: на каком-нибудь листе есть новые или дополненные записи. */
export const importReady = (r: ImportResult) => r.parts.some((p) => p.created + p.updated > 0);

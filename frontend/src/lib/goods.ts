// «Товары»: остатки по 1С, когда заказать, план закупок, пересчёт склада, «Заказано», «Не списано в 1С», продажи из файла, выгрузка в Excel.
// Типы ответов api/goods/* и подписи.

import type { Money, Page, Ref } from "./crm";

export type GoodsStatus = "order" | "soon" | "stale" | "ok" | "none";

export type GoodsRow = {
  itemId: string;
  name: string;
  code: string | null;
  article: string | null;
  unit: string | null;
  group: string | null;
  direction: Ref | null;
  supplier: string | null;
  qty: number;
  value: number;
  unitCost: number | null;
  sold: number;
  perMonth: number;
  coverMonths: number | null;
  minQty: number | null;
  leadTimeDays: number;
  leadTimeSet: boolean;
  runOut: string | null;
  orderBy: string | null;
  lastSale: string | null;
  lastPurchase: string | null;
  purchasePrice: number | null;
  currency: string | null;
  priceFrom1C: boolean;
  wearPart: boolean;
  status: GoodsStatus;
  hasSettings: boolean;
  /** Заказано и ещё едет (закупки 1С после заказа его гасят); onOrderBy — ближайшая ожидаемая дата. */
  onOrder?: number;
  onOrderBy?: string | null;
  /** Недостача последнего пересчёта, ещё не списанная в 1С, и её себестоимость: «Хватит на» и план — по остатку без неё. */
  unrecorded?: number;
  unrecordedValue?: number;
  /** Штук в коробке (заказ — целыми коробками). */
  packQty?: number | null;
  /** Страховой запас в месяцах (safetySet — задан у товара, иначе по умолчанию) и в штуках (не меньше минимума). */
  safetyMonths?: number;
  safetySet?: boolean;
  safetyQty?: number;
  /** Лишний запас: сверх 6 месяцев расхода — штук и себестоимость. */
  excess?: number;
  excessValue?: number;
  overstock?: boolean;
  /** Только тому, кто видит маржу: средняя цена продажи, себестоимость единицы, маржа, % и за период, сум. */
  salePrice?: number | null;
  costPrice?: number | null;
  margin?: number | null;
  marginSum?: number | null;
};

/**
 * Итоги по отбору без состояния — они же счётчики вкладок: всего, заказать, скоро, залежалось (и на сколько), ниже минимума, в норме, без
 * движения; не списано в 1С (позиций и себестоимость), лишний запас (позиций и себестоимость сверх 6 месяцев), заказано (позиций).
 */
export type GoodsTotals = {
  items: number;
  value: number;
  toOrder: number;
  soon: number;
  stale: number;
  staleValue: number;
  belowMin: number;
  ok: number;
  none: number;
  unrecorded?: number;
  unrecordedValue?: number;
  overstock?: number;
  overstockValue?: number;
  onOrder?: number;
};

/** Группа 1С в «Складе по категориям»: позиций, себестоимость, доля во всём остатке, %, из неё не списано в 1С. */
export type GoodsCategory = { name: string; items: number; value: number; share: number; unrecordedValue: number };

/** Расход посчитан по продажам из файла (в 1С продаж нет): период файла, строк, когда загружен последний файл. */
export type GoodsFileSales = { from: string; to: string; lines: number; loadedAt: string };

export type GoodsPage = Page<GoodsRow> & {
  totals: GoodsTotals;
  date: string;
  balancesMonth: string | null;
  hasData: boolean;
  months: number;
  staleDays: number;
  defaultLeadDays: number;
  /** Последняя успешная загрузка из 1С (момент с поясом); не было — null. */
  syncedAt: string | null;
  /** Остатки взяты из файла ведомости 1С (1С не подключена); остатки из 1С или их нет — null. */
  fileStock?: GoodsFileStock | null;
  /** В 1С есть продажи и закупки; нет — расход и «залежалось» не определить. */
  movementKnown?: boolean;
  /** Остатки приходят из 1С — загрузка остатков из файла не нужна. */
  stockFrom1C?: boolean;
  /** «Склад по категориям» — группы 1С по отбору (без отбора по группе). */
  categories?: GoodsCategory[] | null;
  /** Видит цену продажи и маржу (себестоимость CRM или ведёт товары). */
  seesMargin?: boolean;
  safetyMonths?: number;
  overstockMonths?: number;
  /** Расход — по продажам из файла; продажи из 1С или файла нет — null. */
  fileSales?: GoodsFileSales | null;
  /** Продажи приходят из 1С — загрузка продаж из файла не нужна. */
  salesFrom1C?: boolean;
};

/** Остатки из файла ведомости 1С: на какую дату, когда загружен (момент с поясом), позиций с остатком. */
export type GoodsFileStock = { date: string; loadedAt: string; positions: number };

/** Файл остатков старше недели — пора загрузить свежий (даты ISO, «сегодня» — по Ташкенту). */
export const fileStockStale = (file: GoodsFileStock, today: string): boolean =>
  (Date.parse(today.slice(0, 10)) - Date.parse(file.date.slice(0, 10))) / 86_400_000 > 7;

export type GoodsOptions = { warehouses: { id: string; name: string }[]; directions: Ref[]; suppliers: Ref[]; currencies: string[] };
export type GoodsItemOption = { id: string; name: string; code: string | null; article: string | null; unit: string | null };

export type GoodsSettings = {
  directionId: string | null;
  supplierId: string | null;
  purchasePrice: number | null;
  currency: string;
  leadTimeDays: number | null;
  minQty: number | null;
  wearPart: boolean;
  notes: string | null;
  updatedAt: string | null;
  updatedBy: Ref | null;
  packQty?: number | null;
  safetyMonths?: number | null;
};

export type GoodsOrderStatus = "Open" | "Received" | "Cancelled";

/** Заказ поставщику («Заказано»): сколько, ещё едет (outstanding), когда заказали и ждём, поставщик, примечание, состояние. */
export type GoodsOrderRow = {
  id: string;
  itemId: string;
  quantity: number;
  outstanding: number;
  orderedOn: string;
  expectedOn: string | null;
  supplier: string | null;
  note: string | null;
  status: GoodsOrderStatus;
  createdBy: Ref | null;
  createdAt: string;
  closedAt: string | null;
};

/** Позиция склада OneBase с тем же артикулом: на складе, в резерве, доступно. */
export type GoodsStoreItem = { id: string; sku: string; name: string; unit: string | null; onHand: number; reserved: number; available: number };

/** Последний проведённый пересчёт товара: посчитано, по 1С, недостача, уже списано в 1С, отмечен ли «Учтено в 1С». */
export type GoodsLastCount = { id: string; date: string; counted: number; book: number; shortage: number; writtenOff: number; recorded: boolean };

export type GoodsItemCard = {
  row: GoodsRow;
  months: { month: string; sold: number; revenue: number; purchased: number }[];
  warehouses: { warehouseId: string | null; warehouse: string; qty: number; value: number }[];
  purchases: { date: string; number: string; supplier: string | null; quantity: number; price: number | null; currency: string }[];
  settings: GoodsSettings | null;
  canEdit: boolean;
  orders?: GoodsOrderRow[] | null;
  store?: GoodsStoreItem[] | null;
  lastCount?: GoodsLastCount | null;
  seesMargin?: boolean;
};

export type GoodsPlanRow = {
  itemId: string;
  name: string;
  code: string | null;
  article: string | null;
  unit: string | null;
  qty: number;
  minQty: number | null;
  perMonth: number;
  leadTimeDays: number;
  need: number;
  price: number | null;
  currency: string | null;
  amount: number | null;
  orderBy: string | null;
  wearPart: boolean;
  status: GoodsStatus;
  /** Уже заказано (вычтено из «Заказать»), штук в коробке и коробок, страховой запас в штуках, поставщик, не списано в 1С. */
  onOrder?: number;
  packQty?: number | null;
  boxes?: number | null;
  safetyQty?: number;
  supplier?: string | null;
  unrecorded?: number;
};

export type GoodsPlanGroup = { supplier: string; rows: GoodsPlanRow[]; totals: Money[] };

/**
 * План закупок: группы по поставщикам (по сумме заказа в сумах, по убыванию; «Поставщик не указан» — последней), суммы по валютам, позиций
 * без цены; suppliers — все поставщики плана без отбора по поставщику; hasData — есть ли данные 1С; syncedAt — последняя загрузка из 1С.
 */
export type GoodsPlan = {
  date: string;
  horizon: number;
  months: number;
  groups: GoodsPlanGroup[];
  totals: Money[];
  rows: number;
  noPrice: number;
  suppliers: string[] | null;
  hasData: boolean;
  syncedAt: string | null;
  fileStock?: GoodsFileStock | null;
  movementKnown?: boolean;
  safetyMonths?: number;
  /** Позиций с заказанным (отбор плана без поставщика). */
  onOrder?: number;
  fileSales?: GoodsFileSales | null;
};

export type CountStatus = "Draft" | "Done";

export type GoodsCountRow = {
  id: string;
  date: string;
  warehouseId: string | null;
  warehouse: string | null;
  status: CountStatus;
  lines: number;
  counted: number;
  diffs: number;
  shortage: number;
  surplus: number;
  createdBy: Ref | null;
  createdAt: string;
  completedAt: string | null;
  completedBy: Ref | null;
  comment: string | null;
  /** «Учтено в 1С»: недостача списана в 1С — «Не списано в 1С» её не показывает. */
  recordedAt?: string | null;
  recordedBy?: Ref | null;
};

export type GoodsCountLine = {
  id: string;
  itemId: string;
  name: string;
  code: string | null;
  article: string | null;
  unit: string | null;
  counted: number | null;
  book: number;
  diff: number | null;
  unitCost: number | null;
  diffValue: number | null;
  note: string | null;
};

export type GoodsCountCard = { count: GoodsCountRow; lines: GoodsCountLine[]; canEdit: boolean };

export type GoodsImportResult = {
  dryRun: boolean;
  sheet: string;
  columns: string[];
  rows: number;
  matched: number;
  updated: number;
  unchanged: number;
  notFound: string[];
  errors: string[];
};

/**
 * Проверка и загрузка остатков из файла: дата остатков, строк, позиций с остатком, нулевых, сложенных повторов, итого количество и сумма;
 * новых товаров, остатков добавлено, изменено, без изменений, убрано; replaces — дата прежних остатков этого месяца (заменятся); ошибки.
 */
export type GoodsStockImportResult = {
  dryRun: boolean;
  sheet: string;
  columns: string[];
  date: string;
  rows: number;
  positions: number;
  zero: number;
  merged: number;
  quantity: number;
  amount: number;
  newItems: number;
  created: number;
  updated: number;
  unchanged: number;
  removed: number;
  replaces: string | null;
  errors: string[];
};

/**
 * Загрузка продаж из файла (пока в 1С продаж нет): период файла, строк, строк с продажами, товаров найдено и новых, количество и выручка,
 * продаж прежних файлов за этот период (заменятся), ошибки.
 */
export type GoodsSalesImportResult = {
  dryRun: boolean;
  sheet: string;
  columns: string[];
  from: string | null;
  to: string | null;
  rows: number;
  lines: number;
  matched: number;
  newItems: number;
  quantity: number;
  revenue: number;
  replaced: number;
  errors: string[];
};

/** Продажи из файла можно загрузить: ошибок нет и строки с продажами есть. */
export const salesImportReady = (r: GoodsSalesImportResult): boolean => r.errors.length === 0 && r.lines > 0;

/** Сумма до тийина: «5 452 946 705,57» — итог файла сверяют с ведомостью 1С. */
export const exactSum = (amount: number): string =>
  new Intl.NumberFormat("ru-RU", { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(amount).replace(/\u00a0|\u202f/g, " ");

/** Остатки из файла можно загрузить: ошибок нет, позиции есть и что-то изменится. */
export const stockImportReady = (r: GoodsStockImportResult): boolean =>
  r.errors.length === 0 && r.positions > 0 && r.created + r.updated + r.removed > 0;

export const goodsStatusLabels: Record<GoodsStatus, string> = {
  order: "Заказать сейчас",
  soon: "Скоро заказать",
  stale: "Залежалось",
  ok: "В норме",
  none: "Нет движения",
};

export const goodsStatusTone: Record<GoodsStatus, string> = {
  order: "bg-bad-soft text-bad",
  soon: "bg-warn-soft text-warn",
  stale: "bg-muted text-ink-2",
  ok: "bg-ok-soft text-ok",
  none: "bg-muted text-ink-3",
};

export const countStatusLabels: Record<CountStatus, string> = { Draft: "Черновик", Done: "Проведён" };

export const goodsBase = "/goods";
export const goodsPlanHref = "/goods/plan";
export const goodsCountsHref = "/goods/counts";
export const goodsCountHref = (id: string) => `/goods/counts/${id}`;
export const goodsItemHref = (id: string) => `/goods?item=${encodeURIComponent(id)}`;

/** Месяцев запаса: «8,0 мес», больше двух лет — «> 24 мес», расхода нет — «—». */
export function coverLabel(months: number | null, locale = "ru-RU"): string {
  if (months === null) return "—";
  if (months > 24) return "> 24";
  return new Intl.NumberFormat(locale, { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(months);
}

/** Сколько дней до даты (минус — прошло); для «заказать до». */
export function daysUntil(iso: string | null, today: string): number | null {
  if (!iso) return null;
  return Math.round((Date.parse(`${iso}T00:00:00Z`) - Date.parse(`${today}T00:00:00Z`)) / 86_400_000);
}

/** Разница пересчёта: «+3», «−10», «0»; не посчитано — «—». */
export function diffLabel(diff: number | null, locale = "ru-RU"): string {
  if (diff === null) return "—";
  const text = new Intl.NumberFormat(locale, { maximumFractionDigits: 3 }).format(Math.abs(diff)).replace(/ /g, " ");
  return diff > 0 ? `+${text}` : diff < 0 ? `−${text}` : "0";
}

// ---------- Редизайн «Остатков» и «Плана закупок»: подача существующих расчётов ----------

/** Дней в среднем месяце — как у сервера (CrmGoodsMath.DaysPerMonth): из расхода в месяц — расход в день. */
export const DAYS_PER_MONTH = 30.4;
/** «Скоро заказать» — заказ понадобится в ближайшие столько дней (CrmGoodsMath.SoonDays). */
export const SOON_DAYS = 30;
/** Шкала полосы «Хватит на»: 0–180 дней. */
export const COVER_SCALE = 180;
/** «Хватит на» длиннее двух лет — подпись «больше 2 лет». */
export const COVER_MAX = 730;

/** «Хватит на», дней: остаток ÷ расход в день (расход в месяц / 30,4), вниз до целых; расхода нет — null; минусовой остаток — 0. */
export function coverDays(qty: number, perMonth: number): number | null {
  if (!(perMonth > 0)) return null;
  return Math.floor((Math.max(qty, 0) / perMonth) * DAYS_PER_MONTH + 1e-9);
}

/** Состояние строки для подписи: «Ниже минимума» — та же «Заказать сейчас», но остаток не выше минимума. */
export type GoodsState = GoodsStatus | "belowmin";

export const goodsState = (r: { status: GoodsStatus; qty: number; minQty: number | null; unrecorded?: number }): GoodsState =>
  r.status === "order" && r.minQty !== null && r.minQty > 0 && actualQty(r) <= r.minQty ? "belowmin" : r.status;

/** Фактический остаток: по 1С минус недостача пересчёта, ещё не списанная в 1С (по нему — «Хватит на» и «ниже минимума»). */
export const actualQty = (r: { qty: number; unrecorded?: number }) => r.qty - (r.unrecorded ?? 0);

/** Подписи плашки состояния: полная (таблица) и короткая (карточка на телефоне). */
export const goodsStateLabels: Record<GoodsState, { full: string; short: string }> = {
  belowmin: { full: "Ниже минимума", short: "Ниже мин." },
  order: { full: "Заказать сейчас", short: "Заказать" },
  soon: { full: "Скоро заказать", short: "Скоро" },
  stale: { full: "Залежалось", short: "Залежалось" },
  ok: { full: "В норме", short: "В норме" },
  none: { full: "Нет движения", short: "Нет движения" },
};

export type Tone = "bad" | "warn" | "ok" | "muted";

/** Цвет плашки: красный — нужно действие (ниже минимума, заказать), жёлтый — скоро, зелёный — в норме, серый — остальное. */
export const goodsStateTone: Record<GoodsState, Tone> = { belowmin: "bad", order: "bad", soon: "warn", stale: "muted", ok: "ok", none: "muted" };

/**
 * Цвет полосы «Хватит на»: красный — запаса меньше срока поставки (или позиция уже «заказать»), жёлтый — заказать в ближайшие 30 дней,
 * зелёный — иначе; расхода нет — «none» (пустой трек).
 */
export function coverTone(days: number | null, lead: number, status: GoodsStatus): Tone | "none" {
  if (days === null) return "none";
  if (days < lead || status === "order") return "bad";
  if (status === "soon" || days - lead <= SOON_DAYS) return "warn";
  return "ok";
}

/** Полоса «Хватит на»: заливка и риска срока поставки — в процентах шкалы 0–180 дней (дальше шкалы — до края). */
export function coverBar(days: number | null, lead: number, scale = COVER_SCALE) {
  const pct = (v: number) => Math.round((Math.min(Math.max(v, 0), scale) / scale) * 1000) / 10;
  return { fill: days === null ? 0 : pct(days), mark: pct(lead) };
}

/** «Заказать до»: «уже пора» (позиция «заказать сейчас»), дата (soon — в ближайшие 30 дней), прочерк — залежалось, без движения, без даты. */
export type OrderByView = { kind: "now" } | { kind: "date"; date: string; soon: boolean } | { kind: "none" };

export function orderByView(r: { status: GoodsStatus; orderBy: string | null }): OrderByView {
  if (r.status === "order") return { kind: "now" };
  if (r.status === "stale" || r.status === "none" || !r.orderBy) return { kind: "none" };
  return { kind: "date", date: r.orderBy, soon: r.status === "soon" };
}

/** Число с пробелом-разделителем тысяч (неразрывным): «1 284», «0,042». */
export const grouped = (value: number, digits = 0, min = 0) =>
  new Intl.NumberFormat("ru-RU", { maximumFractionDigits: digits, minimumFractionDigits: min }).format(value).replace(/\s/g, " ");

/** Сумма в сумах для показателей и таблицы: от миллиона — «3 845,2» и «млн», меньше — полностью: «450 000». */
export function millions(amount: number): { value: string; mn: boolean } {
  return Math.abs(amount) >= 1e6 ? { value: grouped(amount / 1e6, 1, 1), mn: true } : { value: grouped(amount), mn: false };
}

/** Короткая сумма для телефона: «1,2 млрд», «38,4 млн», меньше миллиона — полностью. */
export function shortAmount(amount: number, units: { bn: string; mn: string } = { bn: "млрд", mn: "млн" }): string {
  const abs = Math.abs(amount);
  if (abs >= 1e9) return `${grouped(amount / 1e9, 1)} ${units.bn}`;
  if (abs >= 1e6) return `${grouped(amount / 1e6, 1)} ${units.mn}`;
  return grouped(amount);
}

/** Валюта для подписи: сум — «сум» (переводится), остальные — кодом. */
export const currencyWord = (currency: string) => (currency === "UZS" ? "сум" : currency);

/** Цена за единицу в плане: до четырёх знаков — у расходников цена бывает «0,0205». */
export const unitPrice = (value: number) => grouped(value, 4);

/** Свежесть данных 1С: «20.12.2026, 04:00» по Ташкенту; stale — загрузке больше суток. Загрузок не было — null. */
export function freshness(syncedAt: string | null, now: Date): { label: string; stale: boolean } | null {
  if (!syncedAt) return null;
  const at = new Date(syncedAt);
  if (Number.isNaN(at.getTime())) return null;
  const parts = Object.fromEntries(
    new Intl.DateTimeFormat("en-GB", { timeZone: "Asia/Tashkent", day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit", hourCycle: "h23" })
      .formatToParts(at)
      .map((p) => [p.type, p.value]),
  );
  return { label: `${parts.day}.${parts.month}.${parts.year}, ${parts.hour}:${parts.minute}`, stale: now.getTime() - at.getTime() > 86_400_000 };
}

/** Вкладки состояний «Остатков»: значение status в адресе (null — «Все»), подпись, счётчик из итогов и цвет бейджа. */
export const stockTabs: { status: string | null; label: string; tone: Tone; count: (t: GoodsTotals) => number }[] = [
  { status: null, label: "Все", tone: "muted", count: (t) => t.items },
  { status: "order", label: "Заказать сейчас", tone: "bad", count: (t) => t.toOrder },
  { status: "belowmin", label: "Ниже минимума", tone: "bad", count: (t) => t.belowMin },
  { status: "soon", label: "Скоро заказать", tone: "warn", count: (t) => t.soon },
  { status: "stale", label: "Залежалось", tone: "muted", count: (t) => t.stale },
  { status: "onorder", label: "Заказано", tone: "muted", count: (t) => t.onOrder ?? 0 },
  { status: "unrecorded", label: "Не списано в 1С", tone: "bad", count: (t) => t.unrecorded ?? 0 },
  { status: "overstock", label: "Лишний запас", tone: "warn", count: (t) => t.overstock ?? 0 },
  { status: "ok", label: "В норме", tone: "muted", count: (t) => t.ok },
];

/** Порядок «Остатков»: по умолчанию — по срочности (в адресе sort нет); desc — для сумм и дат, как раньше. */
export const STOCK_SORT_DEFAULT = "urgency";
export const stockSorts: { value: string; label: string }[] = [
  { value: "urgency", label: "срочность" },
  { value: "name", label: "по названию" },
  { value: "orderBy", label: "дата заказа" },
  { value: "cover", label: "запас в месяцах" },
  { value: "value", label: "стоимость запаса" },
  { value: "sold", label: "продажи" },
  { value: "lastSale", label: "последняя продажа" },
  { value: "excess", label: "лишний запас" },
  { value: "margin", label: "маржа" },
];
export const descSorts = ["value", "sold", "lastSale", "excess", "margin"];

/** Порядки «Остатков» для пользователя: «маржа» — только тому, кто её видит. */
export const visibleSorts = (seesMargin: boolean) => stockSorts.filter((s) => s.value !== "margin" || seesMargin);

/** Периоды расхода и горизонты плана — как раньше; по умолчанию: расход в «Остатках» — 6 мес, в плане — 12 мес, горизонт — 3 мес. */
export const stockMonths = [3, 6, 12, 24];
export const planMonths = [3, 6, 12, 24];
export const planHorizons = [1, 2, 3, 6, 12];

/** Группа плана без поставщика (название с сервера). */
export const NO_SUPPLIER = "Поставщик не указан";

/** Ссылка на карточку товара сразу к полю закупочной цены (позиция плана без цены). */
export const goodsItemPriceHref = (id: string) => `${goodsItemHref(id)}&focus=price`;

/** Поставщик в плане: позиций без цены, валюты сумм, срок поставки — одно число или «от–до». */
export function planGroupMeta(g: GoodsPlanGroup) {
  const leads = g.rows.map((r) => r.leadTimeDays);
  const currencies = [...new Set(g.rows.map((r) => r.currency).filter((c): c is string => !!c))];
  return { noPrice: g.rows.filter((r) => r.amount === null).length, currencies, leadMin: Math.min(...leads), leadMax: Math.max(...leads) };
}

/** Сумма заказа плана: основная валюта (первая: EUR, USD, сум) — крупно, остальные — строкой ниже. */
export const planMain = (totals: Money[]) => ({ main: totals[0] ?? null, rest: totals.slice(1) });

/** Ячейка CSV: в кавычках, если есть разделитель, кавычка или перевод строки. */
export const csvCell = (value: string | number | null | undefined) => {
  const text = value === null || value === undefined ? "" : String(value);
  return /[;"\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
};

/** Таблица CSV для Excel: BOM, «;» между ячейками. */
export const csvText = (head: string[], lines: (string | number | null | undefined)[][]) =>
  `﻿${[head.map(csvCell).join(";"), ...lines.map((l) => l.map(csvCell).join(";"))].join("\n")}`;

/** CSV плана закупок (весь план или один поставщик) — те же столбцы, что и раньше. */
export function planCsv(groups: GoodsPlanGroup[], t: (s: string) => string = (s) => s) {
  const head = ["Поставщик", "Товар", "Код", "Артикул", "Ед.", "Остаток", "Минимум", "Расход в мес", "Срок поставки, дней", "Заказать", "Цена", "Валюта", "Сумма", "Заказать до"].map(t);
  return csvText(head, groups.flatMap((g) =>
    g.rows.map((r) => [t(g.supplier), r.name, r.code, r.article, r.unit, r.qty, r.minQty, r.perMonth, r.leadTimeDays, r.need, r.price, r.currency, r.amount, r.orderBy])));
}

/** Имя файла CSV: «plan-zakupok-2026-12-20.csv», для поставщика — с его названием латиницей и цифрами. */
export function planCsvName(date: string, supplier?: string) {
  if (!supplier) return `plan-zakupok-${date}.csv`;
  const slug = supplier.normalize("NFKD").replace(/[^\p{L}\p{N}]+/gu, "-").replace(/^-+|-+$/g, "").toLowerCase().slice(0, 40);
  return `plan-zakupok-${slug || "postavshchik"}-${date}.csv`;
}

/** CSV «Остатков» по отбору: товар, остаток, расход, хватит на, срок, заказать до, запас, минимум, поставщик, цена, состояние. */
export function stockCsv(rows: GoodsRow[], t: (s: string) => string = (s) => s) {
  const head = ["Товар", "Код", "Артикул", "Группа", "Направление", "Ед.", "Остаток", "Расход в мес", "Хватит на, дней", "Срок поставки, дней", "Заказать до",
    "Запас, сум", "Минимум", "Поставщик", "Закупочная цена", "Валюта", "Состояние"].map(t);
  return csvText(head, rows.map((r) => [r.name, r.code, r.article, r.group, r.direction?.name, r.unit, r.qty, r.perMonth, coverDays(r.qty, r.perMonth), r.leadTimeDays,
    r.orderBy, r.value, r.minQty, r.supplier, r.purchasePrice, r.currency, t(goodsStateLabels[goodsState(r)].full)]));
}

/** Скачать текст файлом (CSV): ссылка на Blob и щелчок. */
export function downloadText(text: string, name: string, type = "text/csv;charset=utf-8") {
  const link = document.createElement("a");
  link.href = URL.createObjectURL(new Blob([text], { type }));
  link.download = name;
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 0);
}

/** Номера страниц для переключателя: первая, последняя, текущая с соседями; пропуски — null («…»). */
export function pageList(page: number, pages: number): (number | null)[] {
  if (pages <= 7) return Array.from({ length: pages }, (_, i) => i + 1);
  const keep = new Set([1, pages, page - 1, page, page + 1].filter((p) => p >= 1 && p <= pages));
  if (page <= 3) [2, 3, 4].forEach((p) => keep.add(p));
  if (page >= pages - 2) [pages - 3, pages - 2, pages - 1].forEach((p) => keep.add(p));
  const sorted = [...keep].sort((a, b) => a - b);
  return sorted.flatMap((p, i) => (i > 0 && p - sorted[i - 1] > 1 ? [null, p] : [p]));
}

type Get = (key: string) => string | null | undefined;

/** Строк на странице «Остатков» (на телефоне — порция «Показать ещё»). */
export const STOCK_PAGE_SIZE = 50;

/** Запрос /api/goods из адреса страницы: отборы, вкладка (status), страница; порядок по умолчанию — по срочности. */
export function stockQuery(get: Get) {
  const sort = get("sort") || STOCK_SORT_DEFAULT;
  const pick = (k: string) => get(k) || undefined;
  return {
    q: pick("q"), status: pick("status"), direction: pick("direction"), warehouse: pick("warehouse"), months: pick("months"), wear: pick("wear"),
    group: pick("group"), sort, desc: descSorts.includes(sort) ? "true" : undefined, page: pick("page"), pageSize: STOCK_PAGE_SIZE,
  };
}

/** Чистое имя файла: без знаков, которые нельзя в имени, и лишних пробелов. */
export const fileName = (name: string) => name.replace(/[\\/:*?"<>|«»]/g, " ").replace(/\s+/g, " ").trim();

/** Excel «Остатков» по отборам и вкладке (все строки): имя файла — в пути (iOS и браузеры его берут). */
export function stockExportPath(get: Get, date: string) {
  const { page: _page, pageSize: _size, ...query } = stockQuery(get);
  const name = encodeURIComponent(`${fileName(`Остатки товаров ${date}`)}.xlsx`);
  return `/bff/api/goods/export/${name}${toQuery(query)}`;
}

/** Excel плана закупок; supplier — бланк заказа этому поставщику. */
export function planExportPath(get: Get, date: string, supplier?: string) {
  const query = { ...planQuery(get), ...(supplier ? { supplier } : {}) };
  const title = supplier ? `Заказ поставщику ${supplier} ${date}` : `План закупок ${date}`;
  return `/bff/api/goods/plan/export/${encodeURIComponent(`${fileName(title)}.xlsx`)}${toQuery(query)}`;
}

const toQuery = (query: Record<string, string | number | undefined>) => {
  const entries = Object.entries(query).filter((e): e is [string, string | number] => e[1] !== undefined && e[1] !== "");
  return entries.length ? `?${new URLSearchParams(entries.map(([k, v]) => [k, String(v)]))}` : "";
};

/** Скачать файл с сервера (Excel): ошибка — исключением с текстом сервера (ключ для перевода). */
export async function downloadFile(path: string, name: string): Promise<void> {
  const response = await fetch(path);
  if (!response.ok) {
    const text = await response.text();
    let error = text;
    try {
      const json = JSON.parse(text);
      error = json.error ?? json.detail ?? json.title ?? text;
    } catch {
      // не JSON
    }
    throw new Error(response.status === 403 ? "Недостаточно прав." : error || `Ошибка ${response.status}`);
  }
  const url = URL.createObjectURL(await response.blob());
  const link = Object.assign(document.createElement("a"), { href: url, download: name });
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
}

/** Позиция для отметки «Заказано» из плана: товар, сколько, поставщик. */
export const planOrderLines = (g: GoodsPlanGroup) =>
  g.rows.filter((r) => r.need > 0).map((r) => ({ itemId: r.itemId, quantity: r.need, supplier: g.supplier === NO_SUPPLIER ? null : g.supplier }));

/** Позиция заявки из плана: название (с артикулом), единица, количество и цена (в сумах — только если цена в сумах). */
export type GoodsRequestLine = { name: string; sku: string | null; unitCode: string; quantity: number; price: number | null };

/** Черновик заявки на закупку у поставщика из плана: название, причина, позиции; цену в валюте в заявку не переносим (там — сумы). */
export function planRequest(g: GoodsPlanGroup, date: string, t: (s: string, v?: Record<string, string | number>) => string = (s) => s) {
  const supplier = g.supplier === NO_SUPPLIER ? null : g.supplier;
  const lines: GoodsRequestLine[] = g.rows
    .filter((r) => r.need > 0)
    .map((r) => ({
      name: (r.article && !r.name.includes(r.article) ? `${r.name} (${r.article})` : r.name).slice(0, 200),
      sku: r.article ?? r.code,
      unitCode: r.unit ?? "шт",
      quantity: r.need,
      price: r.currency === "UZS" ? r.price : null,
    }));
  return {
    title: (supplier ? t("Закупка товаров: {supplier}", { supplier }) : t("Закупка товаров по плану")).slice(0, 200),
    reason: t("План закупок от {date}: позиций — {n}. Заказать до прихода, чтобы хватило на горизонт плана.", { date, n: lines.length }).slice(0, 1000),
    lines,
  };
}

/** Черновик заявки из плана (planRequest): переносится на «Новую заявку» (components/goods/GoodsRequest). */
export type GoodsRequestDraft = { title: string; reason: string; lines: GoodsRequestLine[] };

/** Единица товара (шт, кг…) — среди единиц заявки по коду или названию без регистра и точки; не нашлась — «шт» или первая. */
export function requestUnit(unit: string, units: { code: string; name: string }[]): string {
  const norm = (s: string) => s.trim().toLowerCase().replace(/\.$/, "");
  const u = norm(unit);
  const hit = units.find((x) => norm(x.code) === u || norm(x.name) === u);
  return hit?.code ?? units.find((x) => x.code === "шт")?.code ?? units[0]?.code ?? "шт";
}

/**
 * Заполнение новой заявки из черновика плана: обычная закупка, обычный приоритет, нужна сегодня; позиции не из каталога (название с
 * артикулом); категория — если подходящая для обычной закупки одна, иначе выбрать у позиций. Не больше 200 позиций.
 */
export function goodsPrefill(
  draft: GoodsRequestDraft,
  form: { categories: { id: string; isActive: boolean; isProduction?: boolean }[]; units: { code: string; name: string }[] },
  today: string,
) {
  const regular = form.categories.filter((c) => c.isActive && !c.isProduction);
  const categoryId = regular.length === 1 ? regular[0].id : "";
  return {
    title: draft.title.slice(0, 200),
    reason: draft.reason.slice(0, 1000),
    priority: "Normal" as const,
    desiredDate: today,
    items: draft.lines.slice(0, 200).map((l) => ({
      itemId: null,
      sku: l.sku,
      name: l.name.slice(0, 200),
      categoryId,
      unitCode: requestUnit(l.unitCode, form.units),
      available: null,
      quantity: l.quantity,
      price: l.price,
    })),
  };
}

/** Запрос /api/goods/plan из адреса страницы: поиск, горизонт, период расхода, направление, поставщик, износные. */
export const planQuery = (get: Get) => Object.fromEntries(["q", "horizon", "months", "direction", "supplier", "wear"].map((k) => [k, get(k) || undefined]));

/** Отборы, которые сбрасывает «Сбросить фильтры» (вкладка состояния и порядок — тоже). */
export const stockFilterKeys = ["q", "status", "direction", "warehouse", "months", "wear", "group", "sort"];
export const planFilterKeys = ["q", "horizon", "months", "direction", "supplier", "wear"];

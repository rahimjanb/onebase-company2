/** «ДМП» (GET /api/sales/dmp): стеллажи в магазинах — приход на склады дилеров, остатки, установки и заказы магазинов. Даты — «ГГГГ-ММ-ДД». */

/** Заказы магазина за окно: число заказов, вес и вес категории стеллажа (возвраты вычтены). */
export type DmpOrders = { orders: number; kg: number; focusKg: number; sum?: number; focusSum?: number };

/** Период ДМП: месяц key «ГГГГ-ММ» с 5-го по 4-е следующего; from = null — с начала. */
export type DmpPeriod = { key: string; year: number; month: number; from: string | null; to: string };

/** Неделя месяца даты данных: before — до установки, done — прошла или идёт, future — ещё не началась. */
export type DmpWeek = { from: string; to: string; state: "before" | "done" | "future"; orders: DmpOrders };

/** «ДМП на маршруте» за день: регион, ТП (кто ставил стеллаж) и счётчики магазинов со стеллажом. */
export type DmpRouteRow = {
  day: string;
  region: string;
  agent: string;
  plan: number;
  onPlan: number;
  offPlan: number;
  visited: number;
  orders: number;
  focus: number;
  ordersOnVisit: number;
};

export type DmpMonthKg = {
  year: number;
  month: number;
  kg: number;
  focusKg: number;
};

export type DmpRegion = {
  region: string;
  received: number;
  receivedDates: string[];
  left: number;
  installed: number;
  issued: number;
  shops: number;
  /** Получено на конец периода (база «% установлено»). */
  receivedTotal?: number;
  /** «Не сходится» — получено − на складе − установлено − выдано (только за всё время). */
  mismatch?: number | null;
};

export type DmpShop = {
  marketId: number;
  market: string;
  region: string;
  agentId: number | null;
  agent: string | null;
  /** Первая установка (без неё — первая выдача). */
  date: string;
  /** Установлено за вычетом возвратов. */
  qty: number;
  /** Выдано, доставка не подтверждена. */
  issued: number;
  /** Заказ, которым привезли стеллаж. */
  fill: DmpOrders;
  /** Дней от установки до даты данных — длина окон «до» и «после». */
  days: number;
  before: DmpOrders;
  after: DmpOrders;
  lastOrder: string | null;
  idleDays: number | null;
  months: DmpMonthKg[];
  weeks?: DmpWeek[] | null;
  /** С начала — с заказа со стеллажом: заказы, кг, сумма. */
  since?: DmpOrders | null;
  /** Закупов в месяц после установки и «раз в N дней». */
  perMonth?: number | null;
  everyDays?: number | null;
};

export type DmpView = {
  asOf: string;
  products: string[];
  /** Категория отчёта, под которую стоит стеллаж (Twizos — «Придзел»); null — не настроена. */
  focusCategory: string | null;
  received: number;
  left: number;
  factoryLeft: number;
  installed: number;
  issued: number;
  shops: number;
  regions: DmpRegion[];
  shopRows: DmpShop[];
  months: DmpMonthKg[];
  periods?: DmpPeriod[] | null;
  /** Выбранный период (null — всё время). */
  period?: string | null;
  receivedTotal?: number;
  mismatch?: number | null;
  route?: DmpRouteRow[] | null;
  routeFrom?: string | null;
  routeTo?: string | null;
  visitsThrough?: string | null;
};

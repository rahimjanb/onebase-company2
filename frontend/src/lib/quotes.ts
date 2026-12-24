// Коммерческие предложения (КП) в CRM: типы, подписи, расчёт цены (тот же, что на сервере — CrmQuoteMath), сумма прописью, форматы.
// Без импортов: проверяется node --test (src/lib/quotes.test.mjs).

export type QuoteStatus = "Draft" | "Sent" | "Accepted" | "Rejected" | "Cancelled";
export type LineSource = "Stock" | "Order" | "Manual";
export type Currency = "UZS" | "EUR" | "USD";

type Ref = { id: string; name: string };

export type QuoteSupplier = {
  name: string | null;
  inn: string | null;
  legalAddress: string | null;
  bankAccount: string | null;
  bankName: string | null;
  mfo: string | null;
  officeAddress: string | null;
  phone: string | null;
  email: string | null;
  website: string | null;
  signerName: string | null;
  signerTitle: string | null;
  logo: string | null;
  accentColor: string;
};

export type QuoteSettings = {
  supplier: QuoteSupplier;
  vatPercent: number;
  marginPercent: number;
  dutyPercent: number;
  roundTo: number;
  paymentTerms: string | null;
  deliveryTime: string | null;
  deliveryTerms: string | null;
  validDays: number | null;
  eurRate: number | null;
  usdRate: number | null;
  canEdit: boolean;
  warranty?: string | null;
};

export type QuoteLine = {
  id: string;
  lineNo: number;
  source: LineSource;
  itemId: string | null;
  sku: string | null;
  article: string | null;
  name: string;
  quantity: number;
  unit: string;
  unitCost: number | null;
  costCurrency: Currency;
  marginPercent: number | null;
  priceOverride: number | null;
  landedCost: number | null;
  price: number;
  amount: number;
  margin: number | null;
  /** Прибыль строки (сумма − себестоимость × кол-во); null — без себестоимости или без права её видеть. */
  profit?: number | null;
  /** Без права видеть себестоимость: нижняя граница цены — цена с маржой КП. */
  priceFloor?: number | null;
  /** Для какой единицы оборудования клиента позиция; null — без привязки. */
  equipmentId?: string | null;
};

export type ChangeRow = { id: string; at: string; actor: Ref | null; entity: string; entityId: string; action: string; reason: string; before: string | null; after: string | null };

export type Quote = {
  id: string;
  number: string;
  date: string;
  validUntil: string;
  status: QuoteStatus;
  client: Ref;
  /** Первая единица оборудования КП (для прежних клиентов API); все единицы — units. */
  equipmentId: string | null;
  buyerName: string;
  buyerCity: string | null;
  equipmentText: string | null;
  vatPercent: number;
  marginPercent: number;
  dutyPercent: number;
  roundTo: number;
  eurRate: number | null;
  usdRate: number | null;
  orderOverhead: number;
  overheadCurrency: Currency;
  paymentTerms: string | null;
  deliveryTime: string | null;
  deliveryTerms: string | null;
  notes: string | null;
  subtotal: number;
  vatAmount: number;
  total: number;
  costTotal: number;
  margin: number | null;
  supplier: QuoteSupplier;
  manager: Ref | null;
  createdBy: Ref | null;
  createdAt: string;
  sentAt: string | null;
  cancelledAt: string | null;
  cancelledBy: Ref | null;
  cancelReason: string | null;
  copiedFrom: Ref | null;
  canEdit: boolean;
  lines: QuoteLine[];
  changes: ChangeRow[];
  /** Гарантия и примечание для клиента — печатаются в «Условиях». */
  warranty?: string | null;
  remark?: string | null;
  /** КП из заявки сервиса: состав строк меняется только там. */
  serviceTicket?: Ref | null;
  /** Видит ли пользователь себестоимость, маржу и прибыль (право «Себестоимость и маржа в КП»). */
  seesCost?: boolean;
  profit?: number | null;
  markup?: number | null;
  /** Оборудование клиента, для которого КП, — по порядку выбора. */
  units?: QuoteEquipment[] | null;
  /** Инвойсы поставщиков, по которым считана закупка («REX-Technologie № AN-1000101, 03.11.2026»): для своих, в PDF не печатается. */
  supplierInvoice?: string | null;
  /** Сделка клиента, в ходе которой КП (видно в карточке и истории сделки). */
  deal?: Ref | null;
};

export type QuoteRow = {
  id: string;
  number: string;
  date: string;
  validUntil: string;
  status: QuoteStatus;
  client: Ref;
  equipmentText: string | null;
  total: number;
  manager: Ref | null;
  lines: number;
  expired: boolean;
  deal?: Ref | null;
};

/**
 * Оборудование клиента: text — «Производитель Модель, S/N …»; label — «Модель · S/N …» для выбора; print — «тип модель» в «Оборудование в КП»;
 * serial — серийный номер; inUse — в работе у клиента.
 */
export type QuoteEquipment = {
  id: string;
  text: string;
  warrantyUntil: string | null;
  label?: string | null;
  print?: string | null;
  serial?: string | null;
  inUse?: boolean;
};

/** История КП по единице оборудования (карточка клиента): КП для неё, кроме отменённых, — её позиции и для каких ещё единиц КП. */
export type EquipmentQuotes = { equipment: QuoteEquipment; client: Ref; quotes: EquipmentQuote[] };

export type EquipmentQuote = {
  id: string;
  number: string;
  date: string;
  status: QuoteStatus;
  expired: boolean;
  /** Итог КП с НДС. */
  total: number;
  /** Позиции для этой единицы: сумма без НДС. */
  amount: number;
  /** Позиций в КП всего. */
  lines: number;
  items: { article: string | null; name: string; quantity: number; unit: string; price: number; amount: number }[];
  others: string[];
};

/** Карточка клиента в КП. */
export type QuoteClientCard = {
  id: string;
  name: string;
  legalName: string | null;
  inn: string | null;
  city: string | null;
  status: string;
  equipmentCount: number;
  lastQuote: string | null;
  equipment: QuoteEquipment[];
  /** Сделки клиента для привязки КП: открытые — выше, закрытые (завершена, проиграна) — ниже. */
  deals?: QuoteDealOption[];
};

export type QuoteDealOption = { id: string; title: string; stage: string; amount: number; currency: string; closed: boolean };

/** КП в карточке сделки; deal — к какой сделке привязано (у КП для привязки). */
export type DealQuoteRow = {
  id: string;
  number: string;
  date: string;
  validUntil: string;
  status: QuoteStatus;
  total: number;
  sentAt: string | null;
  expired: boolean;
  deal?: Ref | null;
};

export type DealQuoteEventKind = "created" | "sent" | "accepted" | "rejected" | "draft" | "cancelled" | "updated" | "linked" | "unlinked";

/** Событие КП в «Истории по сделке»: reason — причина из журнала КП (у created — номер КП, с которого сделана копия). */
export type DealQuoteEvent = { quoteId: string; number: string; at: string; kind: DealQuoteEventKind; reason: string | null; actor: Ref | null };

/** КП по сделке: привязанные, события для истории (новые — выше), КП клиента для привязки, можно ли привязывать. */
export type DealQuotes = { quotes: DealQuoteRow[]; events: DealQuoteEvent[]; candidates: DealQuoteRow[]; canLink: boolean };

export type QuoteRate = { rate: number; date: string };
export type QuoteRates = { date: string; eur: QuoteRate | null; usd: QuoteRate | null };
export type QuoteTerms = { payment: string[]; delivery: string[]; deliveryTerms: string[]; warranty: string[] };
/** Подсказка «под заказ»: модель из каталога оборудования, запчасть каталога, позиция справочника закупок. */
export type QuoteCatalogItem = {
  kind: "model" | "part" | "item";
  itemId: string | null;
  article: string | null;
  name: string;
  unit: string | null;
  purchasePrice: number | null;
  currency: string | null;
  note: string | null;
};

/** Вид строки распознанного инвойса: позиция или расход (фрахт, упаковка, сертификат, прочий сбор). */
export type InvoiceKind = "Item" | "Freight" | "Packing" | "Certificate" | "Fee";

/**
 * Строка распознанного инвойса поставщика (POST crm/quotes/invoice): name — как в инвойсе, catalogName — русское название из каталога
 * запчастей по артикулу; unit — единица КП; unitPrice — цена поставщика, discount — скидка, %; unitCost — закупка за единицу после скидки;
 * total — сумма строки; mismatch — кол-во × цена со скидкой не равно сумме строки.
 */
export type InvoiceLine = {
  pos: number;
  group: number | null;
  kind: InvoiceKind;
  article: string | null;
  name: string;
  catalogName: string | null;
  quantity: number;
  unit: string;
  unitPrice: number;
  discount: number | null;
  unitCost: number;
  total: number;
  note: string | null;
  mismatch: boolean;
};

/** Группа строк инвойса — оборудование («RVF 327») и его серийный номер. */
export type InvoiceGroup = { index: number; label: string; serial: string | null };

/** Распознанный инвойс: поставщик, номер, дата, валюта, итог по документу и сумма строк (должны совпасть), условия, группы, строки. */
export type QuoteInvoice = {
  format: string;
  supplier: string | null;
  number: string | null;
  date: string | null;
  currency: string | null;
  total: number | null;
  linesTotal: number;
  paymentTerms: string | null;
  deliveryTerms: string | null;
  groups: InvoiceGroup[];
  lines: InvoiceLine[];
};

export type QuoteDraft = {
  number: string;
  date: string;
  validUntil: string;
  client: Ref | null;
  buyerName: string | null;
  buyerCity: string | null;
  equipment: QuoteEquipment[];
  settings: QuoteSettings;
  clientCard?: QuoteClientCard | null;
  seesCost?: boolean;
  /** Новое КП из карточки сделки. */
  deal?: Ref | null;
};

export const quoteStatuses: QuoteStatus[] = ["Draft", "Sent", "Accepted", "Rejected", "Cancelled"];

export const quoteStatusLabels: Record<QuoteStatus, string> = {
  Draft: "Черновик",
  Sent: "Выставлено",
  Accepted: "Принято",
  Rejected: "Отказ",
  Cancelled: "Отменено",
};

export const quoteStatusTone: Record<QuoteStatus, string> = {
  Draft: "bg-muted text-ink-2",
  Sent: "bg-accent/10 text-accent",
  Accepted: "bg-ok-soft text-ok",
  Rejected: "bg-bad-soft text-bad",
  Cancelled: "bg-muted text-ink-3 line-through",
};

export const lineSources: LineSource[] = ["Stock", "Order", "Manual"];

export const lineSourceLabels: Record<LineSource, string> = {
  Stock: "В наличии",
  Order: "Под заказ",
  Manual: "Работа, услуга",
};

/** Источник строки в «Новом КП»: чипы таблицы и кнопки добавления. */
export const quoteSourceLabels: Record<LineSource, string> = {
  Stock: "Со склада",
  Order: "Под заказ",
  Manual: "Услуга",
};

export const currencies: Currency[] = ["UZS", "EUR", "USD"];

// ---------- Расчёт цены ----------

export type CalcParams = {
  marginPercent: number;
  dutyPercent: number;
  roundTo: number;
  vatPercent: number;
  eurRate: number | null;
  usdRate: number | null;
  orderOverhead: number;
  overheadCurrency: Currency;
};

export type CalcLine = { source: LineSource; quantity: number; unitCost: number | null; costCurrency: Currency; marginPercent: number | null; priceOverride: number | null };

export type CalcLineResult = { landedCost: number | null; price: number; amount: number; margin: number | null; profit: number | null };

export type CalcResult = {
  lines: (CalcLineResult | null)[];
  errors: (string | null)[];
  subtotal: number;
  vatAmount: number;
  total: number;
  costTotal: number;
  /** Маржа КП по строкам с себестоимостью: (выручка − себестоимость) ÷ выручка. */
  margin: number | null;
  profit: number | null;
  /** Наценка: (выручка − себестоимость) ÷ себестоимость. */
  markup: number | null;
  error: string | null;
};

/** Маржа строки: от −100 (в убыток) до 95 %; маржа КП — от 0 до 95 %. */
export const MIN_LINE_MARGIN = -100;
export const MAX_MARGIN = 95;

const round = (value: number, digits = 0) => {
  const f = 10 ** digits;
  return Math.sign(value) * Math.round(Math.abs(value) * f + 1e-9) / f;
};

const rateOf = (currency: Currency, p: CalcParams): number | null => (currency === "UZS" ? 1 : currency === "EUR" ? p.eurRate : p.usdRate);

/** Цена от маржи: себестоимость ÷ (1 − маржа), вверх до шага округления (0 — до сума). */
export function priceAt(landed: number, margin: number, roundTo: number): number {
  const step = roundTo > 0 ? roundTo : 1;
  return Math.ceil(landed / (1 - margin / 100) / step - 1e-9) * step;
}

/**
 * Цена КП — как на сервере (CrmQuoteMath, ТЗ «Новое КП»): себестоимость = закупка × курс; под заказ — + пошлина от закупки и доля
 * сертификата и логистики (пропорционально закупке × количество) на единицу; цена = себестоимость ÷ (1 − маржа строки), вверх до шага;
 * цена вручную — как есть, маржа считается от неё; сумма = цена × количество; НДС сверху. Ошибка строки — в errors (строка не считается),
 * ошибка КП — в error.
 */
export function calcQuote(p: CalcParams, lines: CalcLine[]): CalcResult {
  const errors: (string | null)[] = lines.map(() => null);
  const unit = lines.map((l, i) => {
    if (l.unitCost === null) return null;
    const rate = rateOf(l.costCurrency, p);
    if (!rate || rate <= 0) {
      errors[i] = `Укажите курс ${l.costCurrency} к суму на дату КП.`;
      return null;
    }
    return l.unitCost * rate;
  });
  const orderBase = lines.reduce((s, l, i) => (l.source === "Order" && unit[i] !== null ? s + (unit[i] as number) * l.quantity : s), 0);
  let error: string | null = null;
  let overhead = 0;
  if (p.orderOverhead > 0) {
    const rate = rateOf(p.overheadCurrency, p);
    if (!rate || rate <= 0) error = `Сертификат и логистика: укажите курс ${p.overheadCurrency} к суму на дату КП.`;
    else if (orderBase === 0) error = "Сертификат и логистика делятся на позиции под заказ — добавьте позицию «под заказ» с закупкой.";
    else overhead = p.orderOverhead * rate;
  }
  let subtotal = 0;
  let costTotal = 0;
  let costed = 0;
  const results = lines.map((l, i): CalcLineResult | null => {
    if (errors[i]) return null;
    let landed = unit[i];
    if (l.source === "Order" && landed !== null) {
      const share = overhead > 0 ? (landed * overhead) / orderBase : 0;
      landed = landed + (landed * p.dutyPercent) / 100 + share;
    }
    const margin = l.marginPercent ?? p.marginPercent;
    if (!(margin >= MIN_LINE_MARGIN && margin <= MAX_MARGIN)) {
      errors[i] = `Маржа — от ${MIN_LINE_MARGIN} до ${MAX_MARGIN} %.`;
      return null;
    }
    let price: number;
    if (l.priceOverride !== null) price = round(l.priceOverride);
    else if (landed !== null) price = priceAt(landed, margin, p.roundTo);
    else {
      errors[i] = "Укажите себестоимость или цену.";
      return null;
    }
    if (!(price > 0) || !(l.quantity > 0)) {
      errors[i] = !(l.quantity > 0) ? "Количество — больше нуля." : "Цена — больше нуля.";
      return null;
    }
    const amount = round(price * l.quantity);
    subtotal += amount;
    let actual: number | null = null;
    let profit: number | null = null;
    if (landed !== null) {
      costTotal += landed * l.quantity;
      costed += amount;
      actual = round(((price - landed) / price) * 100, 1);
      profit = round(amount - landed * l.quantity, 2);
    }
    return { landedCost: landed === null ? null : round(landed, 2), price, amount, margin: actual, profit };
  });
  const vatAmount = round((subtotal * p.vatPercent) / 100);
  return {
    lines: results,
    errors,
    subtotal,
    vatAmount,
    total: subtotal + vatAmount,
    costTotal: round(costTotal, 2),
    margin: costed > 0 ? round(((costed - costTotal) / costed) * 100, 1) : null,
    profit: costed > 0 ? round(costed - costTotal, 2) : null,
    markup: costed > 0 && costTotal > 0 ? round(((costed - costTotal) / costTotal) * 100, 1) : null,
    error,
  };
}

/** Отклонение от плановой маржи: в п. п. и сколько прибыли не хватает (+) или сверх плана (−) при той же выручке. */
export function planGap(r: Pick<CalcResult, "margin" | "profit" | "subtotal">, plan: number): { pp: number; sum: number } | null {
  if (r.margin === null || r.profit === null) return null;
  return { pp: round(r.margin - plan, 1), sum: round((r.subtotal * plan) / 100 - r.profit) };
}

/** Тон маржи: не ниже плана — ok, ниже плана — warn, ниже нуля — bad. */
export function marginTone(margin: number | null, plan: number): "ok" | "warn" | "bad" | null {
  if (margin === null) return null;
  return margin < 0 ? "bad" : margin + 1e-9 < plan ? "warn" : "ok";
}

/** «45 807 000» → «45,8 млн»; до миллиона — «850 тыс.»; меньше — как есть. */
export function shortMoney(value: number): string {
  const a = Math.abs(value);
  const sign = value < 0 ? "−" : "";
  if (a >= 1e9) return `${sign}${String(round(a / 1e9, 1)).replace(".", ",")} млрд`;
  if (a >= 1e6) return `${sign}${String(round(a / 1e6, 1)).replace(".", ",")} млн`;
  if (a >= 1e3) return `${sign}${String(round(a / 1e3, 0))} тыс.`;
  return `${sign}${round(a)}`;
}

/** Процент: «37,2 %», «−2,8». */
export function pctText(value: number, digits = 1): string {
  const r = round(value, digits);
  return `${r < 0 ? "−" : ""}${String(Math.abs(r)).replace(".", ",")}`;
}

// ---------- Форматы ----------

/** Сумма в сумах для КП: «64 923 000» (неразрывные пробелы между разрядами), дробная часть — только если есть. */
export function sumText(value: number): string {
  const negative = value < 0;
  const [whole, frac] = Math.abs(round(value, 2)).toFixed(2).split(".");
  const grouped = whole.replace(/\B(?=(\d{3})+(?!\d))/g, " ");
  return `${negative ? "−" : ""}${grouped}${frac === "00" ? "" : `,${frac}`}`;
}

/** Количество: «1», «2,5». */
export function qtyText(value: number): string {
  return String(round(value, 3)).replace(".", ",");
}

const months = ["января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября", "ноября", "декабря"];

/** «2026-12-15» → «15 декабря 2026 г.» */
export function longDate(iso: string): string {
  const [y, m, d] = iso.split("-").map(Number);
  return `${d} ${months[m - 1]} ${y} г.`;
}

/** «2026-12-31» → «31.12.2026» */
export function shortDate(iso: string): string {
  const [y, m, d] = iso.split("-");
  return `${d}.${m}.${y}`;
}

// ---------- Сумма прописью ----------

const ones = ["", "один", "два", "три", "четыре", "пять", "шесть", "семь", "восемь", "девять"];
const onesFemale = ["", "одна", "две", "три", "четыре", "пять", "шесть", "семь", "восемь", "девять"];
const teens = ["десять", "одиннадцать", "двенадцать", "тринадцать", "четырнадцать", "пятнадцать", "шестнадцать", "семнадцать", "восемнадцать", "девятнадцать"];
const tens = ["", "", "двадцать", "тридцать", "сорок", "пятьдесят", "шестьдесят", "семьдесят", "восемьдесят", "девяносто"];
const hundreds = ["", "сто", "двести", "триста", "четыреста", "пятьсот", "шестьсот", "семьсот", "восемьсот", "девятьсот"];

/** Форма слова по числу: 1 сум, 2 сума, 5 сумов. */
export function plural(n: number, one: string, few: string, many: string): string {
  const n100 = n % 100;
  const n10 = n % 10;
  if (n100 >= 11 && n100 <= 14) return many;
  if (n10 === 1) return one;
  if (n10 >= 2 && n10 <= 4) return few;
  return many;
}

function triple(n: number, female: boolean): string[] {
  const words: string[] = [];
  if (n >= 100) words.push(hundreds[Math.floor(n / 100)]);
  const rest = n % 100;
  if (rest >= 10 && rest < 20) words.push(teens[rest - 10]);
  else {
    if (rest >= 20) words.push(tens[Math.floor(rest / 10)]);
    if (rest % 10) words.push((female ? onesFemale : ones)[rest % 10]);
  }
  return words;
}

const scales: [one: string, few: string, many: string, female: boolean][] = [
  ["тысяча", "тысячи", "тысяч", true],
  ["миллион", "миллиона", "миллионов", false],
  ["миллиард", "миллиарда", "миллиардов", false],
  ["триллион", "триллиона", "триллионов", false],
];

/** Целая сумма прописью с «сум»: 93 766 400 → «Девяносто три миллиона семьсот шестьдесят шесть тысяч четыреста сумов». */
export function sumInWords(value: number): string {
  const n = Math.floor(Math.abs(round(value)));
  if (n === 0) return "Ноль сумов";
  const words: string[] = [];
  const groups: number[] = [];
  for (let rest = n; rest > 0; rest = Math.floor(rest / 1000)) groups.push(rest % 1000);
  for (let i = groups.length - 1; i >= 0; i--) {
    const g = groups[i];
    if (g === 0) continue;
    if (i === 0) words.push(...triple(g, false));
    else {
      const [one, few, many, female] = scales[i - 1];
      words.push(...triple(g, female), plural(g, one, few, many));
    }
  }
  words.push(plural(n, "сум", "сума", "сумов"));
  const text = words.join(" ");
  return text[0].toUpperCase() + text.slice(1);
}

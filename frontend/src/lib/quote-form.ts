// «Новое КП» (ТЗ 21.12.2026): форма редактора — состояние из КП или заготовки, расчёт, проверки перед сохранением, тело запроса, разбивка
// себестоимости. Без импортов, кроме ./quotes.ts: проверяется node --test (src/lib/quote-form.test.mjs).

import {
  calcQuote,
  MAX_MARGIN,
  MIN_LINE_MARGIN,
  type CalcResult,
  type Currency,
  type LineSource,
  type Quote,
  type QuoteDraft,
  type QuoteEquipment,
} from "./quotes.ts";

type Ref = { id: string; name: string };

/** Строка формы: числа — строками, как в полях ввода. price — цена вручную («» — расчётная по марже строки). */
export type LineForm = {
  key: string;
  /** Id сохранённой строки: без права видеть себестоимость сервер берёт по нему прежнюю закупку и маржу. */
  id: string | null;
  source: LineSource;
  itemId: string | null;
  sku: string | null;
  article: string;
  name: string;
  quantity: string;
  unit: string;
  unitCost: string;
  costCurrency: Currency;
  margin: string;
  price: string;
  /** Остаток на складе (доступно) — для строк со склада, если известен. */
  available: number | null;
  /** Цена и нижняя граница с сервера (последнее сохранение) — тому, кто не видит себестоимость. */
  savedPrice: number | null;
  priceFloor: number | null;
  /** Для какой единицы оборудования клиента позиция (одна из equipmentIds КП); null — без привязки. */
  equipmentId: string | null;
};

export type QuoteForm = {
  client: Ref | null;
  /** Номер: «» — следующий за день (сервер). */
  number: string;
  date: string;
  validUntil: string;
  buyerName: string;
  buyerCity: string;
  /** Оборудование клиента, для которого КП, — по порядку выбора. */
  equipmentIds: string[];
  equipmentText: string;
  vat: string;
  margin: string;
  duty: string;
  roundTo: string;
  eur: string;
  usd: string;
  overhead: string;
  overheadCurrency: Currency;
  paymentTerms: string;
  deliveryTime: string;
  deliveryTerms: string;
  warranty: string;
  remark: string;
  notes: string;
  /** Инвойсы поставщиков, по которым считана закупка (для своих, в PDF не печатается). */
  supplierInvoice: string;
  /**
   * Сделка клиента, в ходе которой КП. У нового КП уходит вместе с созданием; у сохранённого меняется отдельным запросом (с записью в журнал),
   * поэтому в «есть несохранённые правки» не входит.
   */
  dealId: string | null;
  lines: LineForm[];
};

/** Число из поля: пробелы между разрядами и запятая допускаются; пусто или не число — null. */
export function parseNum(value: string): number | null {
  const clean = value.replace(/[\s  ]/g, "").replace(",", ".").replace("−", "-");
  if (clean === "" || clean === "-") return null;
  const n = Number(clean);
  return Number.isFinite(n) ? n : null;
}

/** Число в поле: «1,5», без разрядов. */
export const numText = (value: number | null | undefined) => (value === null || value === undefined ? "" : String(value).replace(".", ","));

/** Число в поле с разрядами: «45 807 000», «1 850,5». */
export function groupedText(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return "";
  const negative = value < 0;
  const [whole, frac] = String(Math.abs(value)).split(".");
  return `${negative ? "−" : ""}${whole.replace(/\B(?=(\d{3})+(?!\d))/g, " ")}${frac ? `,${frac}` : ""}`;
}

/** Ключ новой строки (только в браузере); у сохранённых — «s» + id строки. */
let seq = 0;
export const lineKey = () => `l${++seq}`;

/** Новая строка: маржа — маржа КП (план), количество 1; услуга — себестоимость в сумах, под заказ — в евро. */
export function newLine(source: LineSource, plan: string, patch: Partial<LineForm> = {}): LineForm {
  return {
    key: lineKey(),
    id: null,
    source,
    itemId: null,
    sku: null,
    article: "",
    name: "",
    quantity: "1",
    unit: source === "Manual" ? "усл." : "шт.",
    unitCost: "",
    costCurrency: source === "Order" ? "EUR" : "UZS",
    margin: plan,
    price: "",
    available: null,
    savedPrice: null,
    priceFloor: null,
    equipmentId: null,
    ...patch,
  };
}

/**
 * Форма сохранённого КП. Маржа строки — своя или маржа КП (сервер уже подставил); строка старого КП, у которой цена не совпала с расчётом,
 * приходит «ценой вручную» — цены не меняются.
 */
export function formFromQuote(q: Quote): QuoteForm {
  return {
    client: q.client,
    number: q.number,
    date: q.date,
    validUntil: q.validUntil,
    buyerName: q.buyerName,
    buyerCity: q.buyerCity ?? "",
    equipmentIds: q.units ? q.units.map((u) => u.id) : q.equipmentId ? [q.equipmentId] : [],
    equipmentText: q.equipmentText ?? "",
    vat: numText(q.vatPercent),
    margin: numText(q.marginPercent),
    duty: numText(q.dutyPercent),
    roundTo: numText(q.roundTo),
    eur: numText(q.eurRate),
    usd: numText(q.usdRate),
    overhead: q.orderOverhead ? numText(q.orderOverhead) : "",
    overheadCurrency: q.overheadCurrency,
    paymentTerms: q.paymentTerms ?? "",
    deliveryTime: q.deliveryTime ?? "",
    deliveryTerms: q.deliveryTerms ?? "",
    warranty: q.warranty ?? "",
    remark: q.remark ?? "",
    notes: q.notes ?? "",
    supplierInvoice: q.supplierInvoice ?? "",
    dealId: q.deal?.id ?? null,
    lines: q.lines.map((l) => ({
      key: `s${l.id}`, // от id строки: одинаковый на сервере и в браузере (счётчик давал разные id элементов — ошибка гидратации)
      id: l.id,
      source: l.source,
      itemId: l.itemId,
      sku: l.sku,
      article: l.article ?? "",
      name: l.name,
      quantity: numText(l.quantity),
      unit: l.unit,
      unitCost: numText(l.unitCost),
      costCurrency: l.costCurrency,
      margin: numText(l.marginPercent ?? q.marginPercent),
      price: numText(l.priceOverride),
      available: null,
      savedPrice: l.price,
      priceFloor: l.priceFloor ?? null,
      equipmentId: l.equipmentId ?? null,
    })),
  };
}

/**
 * Форма нового КП из заготовки: номер — авто, оборудование — выбранная единица клиента (unit, из карточки клиента), иначе первая у клиента
 * («тип модель» в «Оборудование в КП»).
 */
export function formFromDraft(d: QuoteDraft, unit: string | null = null): QuoteForm {
  const s = d.settings;
  const all = d.clientCard?.equipment ?? d.equipment;
  const equipment = all.find((e) => e.id === unit) ?? all[0] ?? null;
  return {
    client: d.client,
    number: "",
    date: d.date,
    validUntil: d.validUntil,
    buyerName: d.buyerName ?? "",
    buyerCity: d.buyerCity ?? "",
    equipmentIds: equipment ? [equipment.id] : [],
    equipmentText: equipment ? equipmentPrint(equipment) : "",
    vat: numText(s.vatPercent),
    margin: numText(s.marginPercent),
    duty: numText(s.dutyPercent),
    roundTo: numText(s.roundTo),
    eur: numText(s.eurRate),
    usd: numText(s.usdRate),
    overhead: "",
    overheadCurrency: "EUR",
    paymentTerms: s.paymentTerms ?? "",
    deliveryTime: s.deliveryTime ?? "",
    deliveryTerms: s.deliveryTerms ?? "",
    warranty: s.warranty ?? "",
    remark: "",
    notes: "",
    supplierInvoice: "",
    dealId: d.deal?.id ?? null,
    lines: [],
  };
}

/** «Оборудование в КП» из оборудования клиента: тип и модель из каталога, иначе «Производитель Модель, S/N …». */
export const equipmentPrint = (e: QuoteEquipment) => e.print ?? e.text;

/** Единица на экране: «Модель · S/N …». */
export const unitLabel = (e: QuoteEquipment) => e.label ?? e.text;

/** Единица в PDF над её позициями: «тип модель, S/N …». */
export const unitTitle = (e: QuoteEquipment) => (e.print ? (e.serial ? `${e.print}, S/N ${e.serial}` : e.print) : e.text);

/** «Оборудование в КП» по выбранным единицам: «тип модель» через «; ». */
export const unitsPrint = (ids: string[], all: QuoteEquipment[]) =>
  ids.flatMap((id) => all.filter((e) => e.id === id).map(equipmentPrint)).join("; ");

/** Оборудование для выбора: клиента (из карточки) и единицы КП, которых в карточке уже нет (перенесли к другому клиенту). */
export function mergeUnits(card: QuoteEquipment[], quote: QuoteEquipment[]): QuoteEquipment[] {
  const known = new Set(card.map((e) => e.id));
  return [...card, ...quote.filter((e) => !known.has(e.id))];
}

/**
 * Выбрать или снять единицу оборудования КП. Снятая — снимается и с позиций. «Оборудование в КП» пересобирается, если оно пустое или
 * собрано из прежнего выбора (введённое вручную не трогается).
 */
export function toggleUnit(f: QuoteForm, id: string, all: QuoteEquipment[]): Pick<QuoteForm, "equipmentIds" | "equipmentText" | "lines"> {
  const on = f.equipmentIds.includes(id);
  const equipmentIds = on ? f.equipmentIds.filter((x) => x !== id) : [...f.equipmentIds, id];
  const auto = !f.equipmentText.trim() || f.equipmentText.trim() === unitsPrint(f.equipmentIds, all);
  return {
    equipmentIds,
    equipmentText: auto ? unitsPrint(equipmentIds, all) : f.equipmentText,
    lines: on ? f.lines.map((l) => (l.equipmentId === id ? { ...l, equipmentId: null } : l)) : f.lines,
  };
}

/** Порядок группы позиции: по порядку единиц КП, без привязки — после всех. */
const unitRank = (ids: string[], id: string | null) => {
  const i = id === null ? -1 : ids.indexOf(id);
  return i < 0 ? ids.length : i;
};

/** Поставить позицию в группу её единицы: после последней позиции той же или более ранней группы (без привязки — в конец). */
export function placeLine(lines: LineForm[], line: LineForm, ids: string[]): LineForm[] {
  const rest = lines.filter((l) => l.key !== line.key);
  const rank = unitRank(ids, line.equipmentId);
  let at = rest.length;
  if (line.equipmentId !== null) {
    at = 0;
    rest.forEach((l, i) => {
      if (unitRank(ids, l.equipmentId) <= rank) at = i + 1;
    });
  }
  return [...rest.slice(0, at), line, ...rest.slice(at)];
}

/** Привязать позицию к единице (null — снять) и переставить её в группу единицы. */
export function setLineUnit(f: QuoteForm, key: string, equipmentId: string | null): LineForm[] {
  const line = f.lines.find((l) => l.key === key);
  if (!line || line.equipmentId === equipmentId) return f.lines;
  return placeLine(f.lines, { ...line, equipmentId }, f.equipmentIds);
}

/** Заголовки групп по оборудованию: перед позицией, где меняется единица, — если хоть одна позиция привязана. */
export function unitHeads(lines: Pick<LineForm, "equipmentId">[]): boolean[] {
  const any = lines.some((l) => l.equipmentId !== null);
  return lines.map((l, i) => any && (i === 0 || l.equipmentId !== lines[i - 1].equipmentId));
}

/** Ставки расчёта из формы. */
export function calcParams(f: QuoteForm) {
  return {
    marginPercent: parseNum(f.margin) ?? 0,
    dutyPercent: parseNum(f.duty) ?? 0,
    roundTo: parseNum(f.roundTo) ?? 0,
    vatPercent: parseNum(f.vat) ?? 0,
    eurRate: parseNum(f.eur),
    usdRate: parseNum(f.usd),
    orderOverhead: parseNum(f.overhead) ?? 0,
    overheadCurrency: f.overheadCurrency,
  };
}

/**
 * Расчёт формы. Видит себестоимость — как на сервере (calcQuote). Не видит — цены вручную и цены последнего сохранения (себестоимости в
 * браузере нет): сумма = цена × количество, маржи и прибыли нет; строка без цены считается после сохранения.
 */
export function calcForm(f: QuoteForm, seesCost: boolean): CalcResult {
  const p = calcParams(f);
  if (seesCost) {
    return calcQuote(
      p,
      f.lines.map((l) => ({
        source: l.source,
        quantity: parseNum(l.quantity) ?? 0,
        unitCost: parseNum(l.unitCost),
        costCurrency: l.costCurrency,
        marginPercent: parseNum(l.margin) ?? p.marginPercent,
        priceOverride: parseNum(l.price),
      })),
    );
  }
  let subtotal = 0;
  const errors: (string | null)[] = [];
  const lines = f.lines.map((l) => {
    const price = parseNum(l.price) ?? l.savedPrice;
    const qty = parseNum(l.quantity) ?? 0;
    if (price === null || !(price > 0) || !(qty > 0)) {
      errors.push(price === null ? null : !(qty > 0) ? "Количество — больше нуля." : "Цена — больше нуля.");
      return null;
    }
    errors.push(null);
    const rounded = Math.round(price);
    const amount = Math.round(rounded * qty);
    subtotal += amount;
    return { landedCost: null, price: rounded, amount, margin: null, profit: null };
  });
  const vatAmount = Math.round((subtotal * p.vatPercent) / 100);
  return { lines, errors, subtotal, vatAmount, total: subtotal + vatAmount, costTotal: 0, margin: null, profit: null, markup: null, error: null };
}

/** Что мешает сохранить КП: поле формы (или строка и её поле) и текст. Пустой список — можно сохранять. */
export type Problem = { field: string; line?: string; text: string };

export function problems(f: QuoteForm, calc: CalcResult, seesCost: boolean): Problem[] {
  const out: Problem[] = [];
  if (!f.client) out.push({ field: "client", text: "Выберите клиента." });
  if (!f.date) out.push({ field: "date", text: "Укажите дату КП." });
  if (!f.validUntil) out.push({ field: "validUntil", text: "Укажите, до какой даты действует КП." });
  else if (f.date && f.validUntil < f.date) out.push({ field: "validUntil", text: "«Действует до» — не раньше даты КП." });
  if (f.lines.length === 0) out.push({ field: "lines", text: "Добавьте хотя бы одну позицию." });
  const margin = parseNum(f.margin);
  if (seesCost && (margin === null || margin < 0 || margin > MAX_MARGIN)) out.push({ field: "margin", text: `Маржа КП — от 0 до ${MAX_MARGIN} %.` });
  const vat = parseNum(f.vat);
  if (vat === null || vat < 0 || vat > 50) out.push({ field: "vat", text: "НДС — от 0 до 50 %." });
  const used = new Set<Currency>();
  f.lines.forEach((l, i) => {
    const n = i + 1;
    if (!l.name.trim()) out.push({ field: "name", line: l.key, text: `Строка ${n}: укажите наименование.` });
    const qty = parseNum(l.quantity);
    if (qty === null || qty <= 0) out.push({ field: "quantity", line: l.key, text: `Строка ${n}: укажите количество.` });
    const cost = parseNum(l.unitCost);
    const price = parseNum(l.price);
    if (seesCost) {
      if (cost !== null && cost > 0) used.add(l.costCurrency);
      if ((cost === null || cost <= 0) && price === null) out.push({ field: "cost", line: l.key, text: `Строка ${n}: укажите себестоимость или цену.` });
      const m = parseNum(l.margin);
      if (price === null && (m === null || m < MIN_LINE_MARGIN || m > MAX_MARGIN))
        out.push({ field: "margin", line: l.key, text: `Строка ${n}: маржа — от ${MIN_LINE_MARGIN} до ${MAX_MARGIN} %.` });
    } else {
      // Новая позиция без закупки (под заказ, услуга) — только с ценой; со склада сервер возьмёт последнюю цену прихода.
      if (price === null && l.savedPrice === null && !(l.source === "Stock" && l.itemId)) out.push({ field: "price", line: l.key, text: `Строка ${n}: укажите цену.` });
      if (price !== null && l.priceFloor !== null && price < l.priceFloor && price !== l.savedPrice)
        out.push({ field: "price", line: l.key, text: `Строка ${n}: цена — не ниже ${groupedText(l.priceFloor)} сум.` });
    }
    if (price !== null && price <= 0) out.push({ field: "price", line: l.key, text: `Строка ${n}: цена — больше нуля.` });
  });
  if (seesCost && (parseNum(f.overhead) ?? 0) > 0) used.add(f.overheadCurrency);
  for (const c of ["EUR", "USD"] as const) {
    const rate = parseNum(c === "EUR" ? f.eur : f.usd);
    if (used.has(c) && (rate === null || rate <= 0)) out.push({ field: c === "EUR" ? "eur" : "usd", text: `Укажите курс ${c}.` });
  }
  if (seesCost && calc.error && calc.error.includes("под заказ")) out.push({ field: "overhead", text: calc.error });
  return out;
}

/** Строки в убыток (маржа ниже нуля): номера для подтверждения перед сохранением. */
export function lossLines(calc: CalcResult): number[] {
  return calc.lines.flatMap((r, i) => (r && r.margin !== null && r.margin < 0 ? [i + 1] : []));
}

/** Тело PUT/POST «crm/quotes» (CrmQuoteInput). Не видит себестоимость — без закупки и маржи (сервер их не меняет). */
export function quoteBody(f: QuoteForm, seesCost: boolean, reason: string | null = null) {
  return {
    clientId: f.client?.id ?? null,
    equipmentId: f.equipmentIds[0] ?? null,
    equipmentIds: f.equipmentIds,
    number: f.number.trim() || null,
    date: f.date,
    validUntil: f.validUntil,
    buyerName: f.buyerName,
    buyerCity: f.buyerCity,
    equipmentText: f.equipmentText,
    vatPercent: parseNum(f.vat),
    marginPercent: seesCost ? parseNum(f.margin) : null,
    dutyPercent: seesCost ? parseNum(f.duty) : null,
    roundTo: seesCost ? parseNum(f.roundTo) : null,
    eurRate: parseNum(f.eur),
    usdRate: parseNum(f.usd),
    orderOverhead: seesCost ? parseNum(f.overhead) : null,
    overheadCurrency: f.overheadCurrency,
    paymentTerms: f.paymentTerms,
    deliveryTime: f.deliveryTime,
    deliveryTerms: f.deliveryTerms,
    warranty: f.warranty,
    remark: f.remark,
    notes: f.notes,
    supplierInvoice: f.supplierInvoice,
    dealId: f.dealId,
    reason,
    lines: f.lines.map((l) => ({
      id: l.id,
      itemId: l.itemId,
      source: l.source,
      article: l.article,
      name: l.name,
      quantity: parseNum(l.quantity),
      unit: l.unit,
      unitCost: seesCost ? parseNum(l.unitCost) : null,
      costCurrency: l.costCurrency,
      marginPercent: seesCost ? parseNum(l.margin) : null,
      priceOverride: parseNum(l.price),
      equipmentId: l.equipmentId,
    })),
  };
}

/** Снимок формы для «есть несохранённые изменения»: без ключей строк и сведений с сервера (остаток, цена и граница последнего сохранения). */
export function formSnapshot(f: QuoteForm): string {
  return JSON.stringify({ ...f, dealId: null, lines: f.lines.map((l) => ({ ...l, key: "", available: null, savedPrice: null, priceFloor: null, id: null })) });
}

/**
 * Разбивка себестоимости единицы под суммой: закупка × курс; под заказ — + пошлина и доля сертификата и логистики. Суммы — в сумах,
 * null — нет закупки или курса.
 */
export function costParts(f: QuoteForm, line: LineForm, landed: number | null): { purchase: number; duty: number; logistics: number } | null {
  const cost = parseNum(line.unitCost);
  if (cost === null || landed === null) return null;
  const rate = line.costCurrency === "UZS" ? 1 : parseNum(line.costCurrency === "EUR" ? f.eur : f.usd);
  if (!rate) return null;
  const purchase = cost * rate;
  if (line.source !== "Order") return { purchase, duty: 0, logistics: 0 };
  const duty = (purchase * (parseNum(f.duty) ?? 0)) / 100;
  return { purchase, duty, logistics: Math.max(0, landed - purchase - duty) };
}

/** Строки ниже плановой маржи (не в убыток и не выше плана): номер, название, маржа. */
export function belowPlan(f: QuoteForm, calc: CalcResult, plan: number): { n: number; key: string; name: string; margin: number }[] {
  return f.lines.flatMap((l, i) => {
    const m = calc.lines[i]?.margin;
    return m !== null && m !== undefined && m + 1e-9 < plan ? [{ n: i + 1, key: l.key, name: l.name.trim() || `Позиция ${i + 1}`, margin: m }] : [];
  });
}

const utc = (iso: string) => {
  const [y, m, d] = iso.split("-").map(Number);
  return Date.UTC(y, m - 1, d);
};

/** Дата + N дней (ISO). */
export const addDays = (iso: string, days: number) => new Date(utc(iso) + days * 86_400_000).toISOString().slice(0, 10);

/** Дней между датами (ISO). */
export const daysBetween = (from: string, to: string) => Math.round((utc(to) - utc(from)) / 86_400_000);

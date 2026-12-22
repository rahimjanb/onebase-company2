/**
 * Окно «Новая отгрузка» (CRM → Продажи): позиции, суммы, остатки «сейчас → после», проверки, срок оплаты по отсрочке клиента, тело запроса,
 * «изменено ли». Без React и без «@/…»: проверяется node --test (src/lib/crm-sale.test.mjs).
 */
import { addDays } from "./crm.ts";
import type { SaleArticle, SaleDocumentView, SaleRow, StockItem } from "./crm.ts";

/** Позиция отгрузки в окне. Поля чисел — как введены (строки): «1 200 000», «12,5». */
export type SaleLine = {
  key: string;
  /** Пустая строка — после удаления последней позиции и в новой отгрузке: в ней поиск товара. */
  draft: boolean;
  /** Товар склада (списывается при сохранении); null — позиция без склада (услуга, доставка). */
  itemId: string | null;
  name: string;
  code: string | null;
  unit: string;
  quantity: string;
  price: string;
  /** Сумма вручную; пусто — количество × цена. */
  amount: string;
  /** Остаток товара сейчас; null — не со склада или ещё не известен. */
  onHand: number | null;
  available: number | null;
  /** Уже списано этой отгрузкой (исправление): вернётся на склад, поэтому доступно больше. */
  original: number;
  /** Направление строки, когда у позиций продажи они разные (исправление). */
  directionId: string | null;
  /** Примечание строки, когда у позиций продажи они разные (исправление). */
  notes: string | null;
  /** id строки журнала, из которой позиция (исправление). */
  lineId: string | null;
};

/** Состояние окна. termDays — выбранная отсрочка (чип); null — срок оплаты введён вручную. */
export type SaleDraft = {
  clientId: string | null;
  date: string;
  directionId: string | null;
  lines: SaleLine[];
  dueDate: string;
  termDays: number | null;
  documentNumber: string;
  managerId: string | null;
  notes: string;
  reason: string;
};

export const TERM_CHIPS = [0, 14, 30, 45, 60];

const round = (value: number, digits: number) => Math.round(value * 10 ** digits) / 10 ** digits;

/** Русское склонение: plural(5, ["позиция", "позиции", "позиций"]) → «позиций». */
export function plural(n: number, forms: [one: string, few: string, many: string]): string {
  const [mod10, mod100] = [Math.abs(n) % 10, Math.abs(n) % 100];
  if (!Number.isInteger(n)) return forms[1];
  if (mod10 === 1 && mod100 !== 11) return forms[0];
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return forms[1];
  return forms[2];
}

export const positionsWord = (n: number) => plural(n, ["позиция", "позиции", "позиций"]);

/**
 * Число из поля: пробелы — разряды («1 200 000»), «1.200.000» — тоже разряды, запятая — дробная часть («1200,50»); пусто и не число — null.
 * Так же, как numOrNull форм CRM.
 */
export function parseNumber(value: string): number | null {
  let text = value.replace(/[\s  ]/g, "");
  if (text === "") return null;
  if (/^-?\d{1,3}(\.\d{3}){2,}(,\d+)?$/.test(text) || /^-?\d{1,3}(\.\d{3})+,\d+$/.test(text)) text = text.replace(/\./g, "");
  text = text.replace(",", ".");
  if (!/^-?(\d+\.?\d*|\.\d+)$/.test(text)) return null;
  const n = Number(text);
  return Number.isFinite(n) ? n : null;
}

/** Число для поля ввода: разряды обычным пробелом, дробная часть через запятую (до 3 знаков): 1200000.5 → «1 200 000,5». */
export function numberText(value: number | null | undefined): string {
  if (value == null) return "";
  return new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 3, useGrouping: true }).format(value).replace(/[  ]/g, " ");
}

/** Поле, введённое как число, — тем же видом (разряды); не число — как есть, проверка покажет ошибку. */
export const tidyNumber = (value: string) => {
  const n = parseNumber(value);
  return n == null ? value : numberText(n);
};

/** Инициалы для аватара клиента: две буквы — первые буквы двух слов («Promeat Group» → «PG») или первые две одного («Ixlos» → «IX»). */
export function avatarInitials(name: string): string {
  const legal = /^(ооо|оао|зао|пао|ао|ип|чп|ок|ooo|mchj|xk|qk|aj|llc|ltd)$/i;
  let words = name.split(/[\s\-–—«»"'()“”„.,]+/).map((w) => w.replace(/[^\p{L}\p{N}]/gu, "")).filter(Boolean);
  if (words.some((w) => !legal.test(w))) words = words.filter((w) => !legal.test(w));
  if (words.length === 0) return "?";
  const letters = words.length === 1 ? [...words[0]].slice(0, 2) : [[...words[0]][0], [...words[1]][0]];
  return letters.join("").toUpperCase();
}

/** Сумма позиции: вручную — как введена, иначе количество × цена (до копеек); не посчитать — null. */
export function lineSum(line: Pick<SaleLine, "quantity" | "price" | "amount">): number | null {
  if (line.amount.trim() !== "") return parseNumber(line.amount);
  const [q, p] = [parseNumber(line.quantity), parseNumber(line.price)];
  return q != null && p != null ? round(q * p, 2) : null;
}

/** Сумма по количеству и цене — подсказка в поле суммы. */
export function computedSum(line: Pick<SaleLine, "quantity" | "price">): number | null {
  const [q, p] = [parseNumber(line.quantity), parseNumber(line.price)];
  return q != null && p != null ? round(q * p, 2) : null;
}

/** Сколько можно отгрузить позицией: доступно на складе + уже списанное этой отгрузкой; не со склада — null. */
export const freeStock = (line: Pick<SaleLine, "available" | "original" | "itemId">) =>
  line.itemId == null || line.available == null ? null : round(line.available + line.original, 3);

/** Остаток «сейчас → после»: что свободно и что останется после отгрузки (количество не число — как пустое). */
export function stockMove(line: Pick<SaleLine, "available" | "original" | "itemId" | "quantity">): { now: number; after: number } | null {
  const now = freeStock(line);
  if (now == null) return null;
  const q = parseNumber(line.quantity) ?? 0;
  return { now, after: round(now - Math.max(0, q), 3) };
}

export type LineIssue = {
  /** Позиция без склада без названия (после попытки сохранить). */
  name: "empty" | null;
  quantity: "empty" | "number" | "positive" | "over" | null;
  /** Насколько больше остатка. */
  over: number;
  price: "empty" | "number" | "negative" | null;
  amount: "number" | "positive" | null;
};

/**
 * Ошибки позиции. Не число, ноль и больше остатка видны сразу; пустые количество и цена (и суммы вручную нет) — после попытки сохранить.
 * Пустая строка-поиск ошибок не имеет: при сохранении её нет.
 */
export function lineIssues(line: SaleLine, attempted: boolean): LineIssue {
  const issue: LineIssue = { name: null, quantity: null, over: 0, price: null, amount: null };
  if (line.draft) return issue;
  if (line.itemId == null && line.name.trim() === "" && attempted) issue.name = "empty";
  const q = parseNumber(line.quantity);
  if (line.quantity.trim() === "") issue.quantity = attempted ? "empty" : null;
  else if (q == null) issue.quantity = "number";
  else if (q <= 0) issue.quantity = "positive";
  else {
    const free = freeStock(line);
    if (free != null && round(q, 3) > free) [issue.quantity, issue.over] = ["over", round(q - free, 3)];
  }
  const p = parseNumber(line.price);
  if (line.price.trim() === "") issue.price = attempted && line.amount.trim() === "" ? "empty" : null;
  else if (p == null) issue.price = "number";
  else if (p < 0) issue.price = "negative";
  if (line.amount.trim() !== "") {
    const a = parseNumber(line.amount);
    issue.amount = a == null ? "number" : a <= 0 ? "positive" : null;
  }
  return issue;
}

export const hasIssue = (issue: LineIssue) => issue.name != null || issue.quantity != null || issue.price != null || issue.amount != null;

/** Позиции, которые уйдут в отгрузку: без пустых строк-поиска. */
export const filledLines = (lines: SaleLine[]) => lines.filter((l) => !l.draft);

/** Итоги: позиций, количество по единицам («120 шт», «5 кг»), сумма к оплате. */
export function saleTotals(lines: SaleLine[]): { count: number; quantities: { unit: string; quantity: number }[]; amount: number } {
  const filled = filledLines(lines);
  const byUnit = new Map<string, number>();
  for (const line of filled) {
    const unit = line.unit.trim() || "шт";
    byUnit.set(unit, round((byUnit.get(unit) ?? 0) + Math.max(0, parseNumber(line.quantity) ?? 0), 3));
  }
  return {
    count: filled.length,
    quantities: [...byUnit].map(([unit, quantity]) => ({ unit, quantity })),
    amount: round(filled.reduce((total, line) => total + Math.max(0, lineSum(line) ?? 0), 0), 2),
  };
}

/** Строка того же товара — второй раз товар не добавляется, подсвечивается его строка. */
export const duplicateOf = (lines: SaleLine[], itemId: string) => lines.find((l) => !l.draft && l.itemId === itemId)?.key ?? null;

/** Сколько этого товара уже списано исправляемой отгрузкой (строки могли быть удалены в окне — товар всё равно вернётся). */
export const originalOf = (originals: Record<string, number>, itemId: string) => originals[itemId] ?? 0;

/** Можно ли выбрать товар: свободно больше нуля (с учётом списанного этой отгрузкой). */
export const pickable = (item: Pick<StockItem, "id" | "available">, originals: Record<string, number> = {}) => item.available + originalOf(originals, item.id) > 0;

/** Пустая строка-поиск. */
export const draftLine = (key: string): SaleLine => ({
  key, draft: true, itemId: null, name: "", code: null, unit: "", quantity: "", price: "", amount: "", onHand: null, available: null, original: 0,
  directionId: null, notes: null, lineId: null,
});

/** Позиция из товара склада: единица товара, цена — последняя этому клиенту или последняя вообще (как пришло с сервера). */
export const lineFromItem = (key: string, item: StockItem, original = 0): SaleLine => ({
  ...draftLine(key), draft: false, itemId: item.id, name: item.name, code: item.sku, unit: item.unit, price: numberText(item.lastPrice),
  onHand: item.onHand, available: item.available, original,
});

/** Позиция без склада («Доставка», «Пусконаладка»): цена и единица — из прошлых отгрузок клиента с той же позицией, если были. */
export function lineFromArticle(key: string, article: string, hints: SaleArticle[] = []): SaleLine {
  const hint = hints.find((a) => a.article.trim().toLowerCase() === article.trim().toLowerCase());
  return { ...draftLine(key), draft: false, name: hint?.article ?? article.trim(), unit: hint?.unit ?? "", price: numberText(hint?.price ?? null) };
}

/** Новые остатки товара (обновили с сервера) — в позициях этого товара. */
export function withStock(lines: SaleLine[], items: Pick<StockItem, "id" | "onHand" | "available">[]): SaleLine[] {
  const byId = new Map(items.map((i) => [i.id, i]));
  return lines.map((l) => {
    const item = l.itemId ? byId.get(l.itemId) : undefined;
    return item ? { ...l, onHand: item.onHand, available: item.available } : l;
  });
}

/** Чипы отсрочки: 0 · 14 · 30 · 45 · 60 и отсрочка клиента, если её нет среди них; contract — отсрочка по договору клиента. */
export function termChips(term: { termDays: number; ownTerm: boolean } | null): { days: number; contract: boolean }[] {
  const days = term && !TERM_CHIPS.includes(term.termDays) ? [...TERM_CHIPS, term.termDays].sort((a, b) => a - b) : TERM_CHIPS;
  return days.map((d) => ({ days: d, contract: term != null && term.ownTerm && d === term.termDays }));
}

/** Какой чип соответствует сроку оплаты (исправление): сначала отсрочка клиента, потом любой; не совпал — null (срок введён вручную). */
export function chipFor(date: string, due: string, preferred: number | null, chips: { days: number }[]): number | null {
  if (!date || !due) return null;
  if (preferred != null && addDays(date, preferred) === due) return preferred;
  return chips.find((c) => addDays(date, c.days) === due)?.days ?? null;
}

/** Срок оплаты: дата отгрузки + отсрочка. */
export const dueFor = (date: string, days: number) => (date ? addDays(date, days) : "");

/** Ошибки шапки отгрузки: клиент, дата, направление, срок оплаты, причина исправления. Пустое — после попытки; срок раньше даты — сразу. */
export function headerIssues(draft: SaleDraft, opts: { attempted: boolean; directionRequired: boolean; reasonRequired: boolean }) {
  const { attempted } = opts;
  return {
    client: attempted && !draft.clientId,
    date: attempted && !draft.date,
    direction: attempted && opts.directionRequired && !draft.directionId,
    due: (attempted && !draft.dueDate) || (draft.dueDate !== "" && draft.date !== "" && draft.dueDate < draft.date),
    dueEarly: draft.dueDate !== "" && draft.date !== "" && draft.dueDate < draft.date,
    reason: attempted && opts.reasonRequired && !draft.reason.trim(),
    lines: attempted && filledLines(draft.lines).length === 0,
  };
}

/** Можно ли сохранять: ни одной ошибки в шапке и позициях (с учётом попытки сохранить). */
export function canSave(draft: SaleDraft, opts: { attempted: boolean; directionRequired: boolean; reasonRequired: boolean }): boolean {
  const head = headerIssues(draft, opts);
  if (head.client || head.date || head.direction || head.due || head.reason || head.lines) return false;
  return !draft.lines.some((l) => hasIssue(lineIssues(l, opts.attempted)));
}

const orNull = (value: string) => (value.trim() === "" ? null : value.trim());

/**
 * Тело продажи с позициями (POST crm/sale-documents, PUT crm/sale-documents/{id}): шапка — клиент, дата, направление, срок, продавец,
 * накладная, примечание; позиции — товар склада или позиция без склада. Направление строки — общее, если выбрано, иначе её прежнее.
 */
export function saleDocumentBody(draft: SaleDraft, clientKey: string, reason: string | null) {
  return {
    clientId: draft.clientId,
    date: draft.date || null,
    dueDate: draft.dueDate || null,
    directionId: draft.directionId,
    managerId: draft.managerId,
    documentNumber: orNull(draft.documentNumber),
    notes: orNull(draft.notes),
    lines: filledLines(draft.lines).map((l) => ({
      itemId: l.itemId,
      article: l.itemId ? null : orNull(l.name),
      quantity: parseNumber(l.quantity),
      unit: l.itemId ? null : orNull(l.unit),
      price: parseNumber(l.price),
      amount: l.amount.trim() === "" ? null : parseNumber(l.amount),
      directionId: draft.directionId ?? l.directionId,
      notes: l.notes,
    })),
    clientKey,
    reason,
  };
}

/** Тело исправления строки журнала до документов продаж (PUT crm/sales/{id}): одна позиция, склад не трогается. */
export function legacySaleBody(draft: SaleDraft, sale: Pick<SaleRow, "itemId" | "manager">, clientKey: string) {
  const line = filledLines(draft.lines)[0] ?? draftLine("");
  return {
    clientId: draft.clientId,
    directionId: draft.directionId,
    date: draft.date || null,
    article: sale.itemId ? null : orNull(line.name),
    quantity: parseNumber(line.quantity),
    unit: sale.itemId ? null : orNull(line.unit),
    price: parseNumber(line.price),
    amount: line.amount.trim() === "" ? null : parseNumber(line.amount),
    dueDate: draft.dueDate || null,
    documentNumber: orNull(draft.documentNumber),
    managerId: sale.manager?.id ?? null,
    notes: orNull(draft.notes),
    itemId: sale.itemId,
    clientKey,
    reason: draft.reason.trim(),
  };
}

/** Снимок для «изменено ли»: закрыть изменённое окно — только с подтверждением. */
export function draftSnapshot(draft: SaleDraft): string {
  return JSON.stringify({
    ...draft,
    lines: filledLines(draft.lines).map((l) => [l.itemId, l.name.trim(), parseNumber(l.quantity) ?? l.quantity.trim(), parseNumber(l.price) ?? l.price.trim(),
      l.amount.trim() === "" ? null : (parseNumber(l.amount) ?? l.amount.trim()), l.unit.trim()]),
    termDays: undefined,
    reason: draft.reason.trim(),
    notes: draft.notes.trim(),
    documentNumber: draft.documentNumber.trim(),
  });
}

/** Сумма вручную, если она не равна количеству × цене (чтобы при исправлении не потерять сумму, введённую не по цене). */
function manualAmount(quantity: number, price: number | null, amount: number): string {
  return price != null && round(quantity * price, 2) === round(amount, 2) ? "" : numberText(amount);
}

/** Общее значение у всех позиций или null, если разные. */
function common<T>(values: T[]): { same: boolean; value: T | null } {
  const first = values[0] ?? null;
  return { same: values.every((v) => v === first), value: first };
}

/**
 * Окно исправления продажи из документа: шапка — по первой позиции (срок, накладная, продавец у позиций одни); направление и примечание —
 * общие, а если у позиций разные — остаются у позиций. Остатки — из склада (items), к доступному добавляется списанное этой продажей.
 */
export function draftFromDocument(view: SaleDocumentView, items: StockItem[], keyOf: (i: number) => string): { draft: SaleDraft; originals: Record<string, number> } {
  const originals: Record<string, number> = {};
  for (const l of view.lines) if (l.item) originals[l.item.id] = round((originals[l.item.id] ?? 0) + l.quantity, 3);
  const byId = new Map(items.map((i) => [i.id, i]));
  const direction = common(view.lines.map((l) => l.direction?.id ?? null));
  const notes = common(view.lines.map((l) => l.notes ?? ""));
  const first = view.lines[0];
  const lines = view.lines.map((l, i): SaleLine => {
    const item = l.item ? byId.get(l.item.id) : undefined;
    return {
      key: keyOf(i),
      draft: false,
      itemId: l.item?.id ?? null,
      name: item?.name ?? (l.item ? l.item.name : l.article),
      code: item?.sku ?? null,
      unit: l.unit ?? item?.unit ?? "",
      quantity: numberText(l.quantity),
      price: numberText(l.price),
      amount: manualAmount(l.quantity, l.price, l.amount),
      onHand: item ? item.onHand : null,
      available: item ? item.available : null,
      original: l.item ? (originals[l.item.id] ?? 0) : 0,
      directionId: direction.same ? null : (l.direction?.id ?? null),
      notes: notes.same ? null : l.notes,
      lineId: l.id,
    };
  });
  // Один и тот же товар в нескольких позициях: списанное этой продажей делится по позициям — каждая видит своё.
  for (const id of Object.keys(originals)) {
    const same = lines.filter((l) => l.itemId === id);
    if (same.length > 1) same.forEach((l, i) => (l.original = round(view.lines.filter((x) => x.item?.id === id)[i].quantity, 3)));
  }
  return {
    draft: {
      clientId: view.client.id,
      date: view.date,
      directionId: direction.same ? direction.value : null,
      lines,
      dueDate: first?.dueDate ?? "",
      termDays: null,
      documentNumber: first?.documentNumber ?? "",
      managerId: first?.manager?.id ?? null,
      notes: notes.same ? (notes.value ?? "") : "",
      reason: "",
    },
    originals,
  };
}

/** Окно исправления строки журнала до документов продаж: одна позиция, склад не трогается (остатков нет). */
export function draftFromRow(sale: SaleRow, key: string): SaleDraft {
  return {
    clientId: sale.client.id,
    date: sale.date,
    directionId: sale.direction?.id ?? null,
    lines: [{
      ...draftLine(key), draft: false, itemId: sale.itemId, name: sale.article, unit: sale.unit ?? "", quantity: numberText(sale.quantity),
      price: numberText(sale.price), amount: manualAmount(sale.quantity, sale.price, sale.amount), lineId: sale.id,
    }],
    dueDate: sale.dueDate,
    termDays: null,
    documentNumber: sale.documentNumber ?? "",
    managerId: sale.manager?.id ?? null,
    notes: sale.notes ?? "",
    reason: "",
  };
}

// ---------- Накладная ----------

/** Имя файла накладной: «Накладная SL-2026-00012.xlsx»; знаки, недопустимые в имени файла, — пробелами. */
export function waybillFileName(number: string): string {
  const name = `Накладная ${number}`.replace(/[\\/:*?"<>|«»]/g, " ").replace(/\s+/g, " ").trim();
  return `${name}.xlsx`;
}

/** Адрес накладной по продаже (Excel, бланк «Накладной лист»): имя файла — в пути, чтобы его взяли iOS и браузеры. */
export const waybillPath = (saleDocumentId: string, number: string) =>
  `/bff/api/crm/sale-documents/${encodeURIComponent(saleDocumentId)}/waybill/${encodeURIComponent(waybillFileName(number))}`;

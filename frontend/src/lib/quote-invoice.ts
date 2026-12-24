// «Из инвойса» (23.12.2026): распознанный инвойс поставщика → строки КП «под заказ», расходы (сертификат, упаковка, фрахт) — в «Сертификат
// и логистика», ссылка на инвойс — в «Инвойс поставщика». Без импортов, кроме ./quotes.ts и ./quote-form.ts: проверяется node --test
// (src/lib/quote-invoice.test.mjs).

import { newLine, numText, parseNum, placeLine, toggleUnit, type LineForm, type QuoteForm } from "./quote-form.ts";
import { currencies, type Currency, type InvoiceGroup, type InvoiceLine, type QuoteEquipment, type QuoteInvoice } from "./quotes.ts";

/** Что взять из инвойса: номера строк (pos), единица КП для каждой группы инвойса, русские названия из каталога, ссылка на инвойс. */
export type InvoiceChoice = {
  take: Set<number>;
  units: Record<number, string | null>;
  russian: boolean;
  reference: boolean;
};

export type InvoiceApply = { ok: true; form: QuoteForm; added: number; overhead: number } | { ok: false; error: string; params?: Record<string, string> };

/** Для сравнения артикулов и серийных номеров: заглавными, только буквы и цифры («1201 0125» = «12010125», «100.201» = «100201»). */
export const plainKey = (text: string) => text.toUpperCase().replace(/[^\p{L}\p{N}]/gu, "");

/** Ключи артикула: весь и до запятой — без варианта исполнения REX («8OR00006,A1» → «8OR00006A1», «8OR00006»). */
export function articleKeys(article: string): string[] {
  const keys = [plainKey(article)];
  const comma = article.indexOf(",");
  if (comma > 0) keys.push(plainKey(article.slice(0, comma)));
  return [...new Set(keys.filter(Boolean))];
}

export const isFee = (line: InvoiceLine) => line.kind !== "Item";

/** Валюта инвойса, если КП её понимает (UZS, EUR, USD); иначе null. */
export const invoiceCurrency = (inv: QuoteInvoice): Currency | null =>
  inv.currency && (currencies as string[]).includes(inv.currency) ? (inv.currency as Currency) : null;

/** Итог по документу совпал с суммой распознанных строк (до копейки); итога в документе нет — null. */
export const totalMatches = (inv: QuoteInvoice): boolean | null => (inv.total === null ? null : Math.abs(inv.total - inv.linesTotal) <= 0.011);

const round2 = (n: number) => Math.round(n * 100) / 100;

/** Единица оборудования клиента для группы инвойса — по серийному номеру. */
export function matchUnit(group: InvoiceGroup, all: QuoteEquipment[]): string | null {
  if (!group.serial) return null;
  const serial = plainKey(group.serial);
  return serial ? (all.find((e) => e.serial && plainKey(e.serial) === serial)?.id ?? null) : null;
}

/** Позиция уже есть в КП — тот же артикул (с вариантом исполнения или без). */
export function inQuote(lines: Pick<LineForm, "article">[], line: InvoiceLine): boolean {
  if (!line.article) return false;
  const have = new Set(lines.flatMap((l) => (l.article.trim() ? articleKeys(l.article) : [])));
  return articleKeys(line.article).some((k) => have.has(k));
}

/** Поставщик без формы собственности: «REX-Technologie GmbH & Co. KG» → «REX-Technologie». */
export function supplierShort(name: string): string {
  return name
    .replace(/\b(GmbH|AG|KG|Co\.?|Ltd\.?|LLC|Inc\.?|S\.?p\.?A\.?|S\.?r\.?l\.?|B\.?V\.?|S\.?A\.?)(?=\s|,|$)/gi, "")
    .replace(/[\s&,.]+$/g, "")
    .replace(/\s+&\s*$/g, "")
    .replace(/\s{2,}/g, " ")
    .trim();
}

/** Ссылка на инвойс для поля КП: «REX-Technologie № AN-1000101, 03.11.2026»; без номера — null. */
export function invoiceRef(inv: Pick<QuoteInvoice, "supplier" | "number" | "date">): string | null {
  if (!inv.number) return null;
  const date = inv.date ? inv.date.split("-").reverse().join(".") : null;
  const who = inv.supplier ? supplierShort(inv.supplier) : "";
  return `${who ? `${who} ` : ""}№ ${inv.number}${date ? `, ${date}` : ""}`;
}

/** Дописать ссылку в «Инвойс поставщика» через «; », если этого номера там ещё нет (до 500 символов). */
export function appendRef(current: string, ref: string | null, number: string | null): string {
  const text = current.trim();
  if (!ref || (number && text.toLowerCase().includes(number.toLowerCase()))) return current;
  return (text ? `${text}; ${ref}` : ref).slice(0, 500);
}

/**
 * Прибавить расходы к «Сертификат и логистика»: пусто — сумма в валюте инвойса; та же валюта — сложить; другая — пересчитать по курсам КП
 * (нет нужного курса — null).
 */
export function mergeOverhead(
  f: Pick<QuoteForm, "overhead" | "overheadCurrency" | "eur" | "usd">,
  amount: number,
  currency: Currency,
): Pick<QuoteForm, "overhead" | "overheadCurrency"> | null {
  const current = parseNum(f.overhead) ?? 0;
  if (current === 0) return { overhead: numText(round2(amount)), overheadCurrency: currency };
  if (f.overheadCurrency === currency) return { overhead: numText(round2(current + amount)), overheadCurrency: currency };
  const rate = (c: Currency) => (c === "UZS" ? 1 : parseNum(c === "EUR" ? f.eur : f.usd));
  const from = rate(currency);
  const to = rate(f.overheadCurrency);
  if (!from || !to) return null;
  return { overhead: numText(round2(current + (amount * from) / to)), overheadCurrency: f.overheadCurrency };
}

/**
 * Выбор по умолчанию: все позиции, кроме тех, что уже есть в КП (по артикулу), и все расходы; группы — к единице клиента с тем же серийным
 * номером; русские названия — если нашлись в каталоге; ссылка на инвойс — да.
 */
export function invoiceDefaults(f: Pick<QuoteForm, "lines">, inv: QuoteInvoice, all: QuoteEquipment[]): InvoiceChoice {
  return {
    take: new Set(inv.lines.filter((l) => isFee(l) || !inQuote(f.lines, l)).map((l) => l.pos)),
    units: Object.fromEntries(inv.groups.map((g) => [g.index, matchUnit(g, all)])),
    russian: inv.lines.some((l) => l.catalogName),
    reference: true,
  };
}

/**
 * Перенести выбранное в форму КП: позиции — строками «под заказ» (закупка после скидки, валюта инвойса, маржа КП), каждая — в группу своей
 * единицы (единица добавляется в оборудование КП); расходы — в «Сертификат и логистика»; ссылка — в «Инвойс поставщика».
 */
export function applyInvoice(f: QuoteForm, inv: QuoteInvoice, c: InvoiceChoice, all: QuoteEquipment[]): InvoiceApply {
  const currency = invoiceCurrency(inv);
  if (!currency) return { ok: false, error: "Валюта инвойса {c} не поддерживается в КП: только EUR, USD и сум.", params: { c: inv.currency ?? "—" } };
  const items = inv.lines.filter((l) => !isFee(l) && c.take.has(l.pos));
  const fees = round2(inv.lines.filter((l) => isFee(l) && c.take.has(l.pos)).reduce((sum, l) => sum + l.total, 0));
  if (items.length === 0 && fees === 0) return { ok: false, error: "Отметьте позиции, которые добавить в КП." };

  let form: QuoteForm = { ...f };
  if (fees > 0) {
    const merged = mergeOverhead(form, fees, currency);
    if (!merged)
      return {
        ok: false,
        error: "Чтобы добавить расходы к «Сертификат и логистика» в {c}, укажите курс {c} в КП — или снимите отметку с расходов.",
        params: { c: currency === "UZS" ? form.overheadCurrency : currency },
      };
    form = { ...form, ...merged };
  }

  const unitOf = (l: InvoiceLine) => (l.group === null ? null : (c.units[l.group] ?? null));
  const used = [...new Set(items.map(unitOf).filter((id): id is string => id !== null && all.some((e) => e.id === id)))];
  // Пустая спецификация: единица, выбранная сама при выборе клиента, ни к чему не привязана — оставляем только единицы инвойса,
  // иначе в «Оборудование в КП» напечатается чужая машина. Если позиции уже есть, выбор пользователя не трогаем.
  if (f.lines.length === 0 && used.length > 0) {
    for (const id of form.equipmentIds) if (!used.includes(id)) form = { ...form, ...toggleUnit(form, id, all) };
  }
  for (const id of used) {
    if (!form.equipmentIds.includes(id)) form = { ...form, ...toggleUnit(form, id, all) };
  }

  let lines = form.lines;
  for (const l of items) {
    const unit = unitOf(l);
    const line = newLine("Order", form.margin, {
      article: l.article ?? "",
      name: c.russian && l.catalogName ? l.catalogName : l.name,
      quantity: numText(l.quantity),
      unit: l.unit,
      unitCost: numText(l.unitCost),
      costCurrency: currency,
      equipmentId: unit && form.equipmentIds.includes(unit) ? unit : null,
    });
    lines = placeLine(lines, line, form.equipmentIds);
  }

  const supplierInvoice = c.reference ? appendRef(form.supplierInvoice, invoiceRef(inv), inv.number) : form.supplierInvoice;
  return { ok: true, form: { ...form, lines, supplierInvoice }, added: items.length, overhead: fees };
}

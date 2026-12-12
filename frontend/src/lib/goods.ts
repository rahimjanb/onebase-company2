// «Товары»: остатки по 1С, когда заказать, план закупок, пересчёт склада. Типы ответов api/goods/* и подписи.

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
};

export type GoodsTotals = { items: number; value: number; toOrder: number; soon: number; stale: number; staleValue: number; belowMin: number };

export type GoodsPage = Page<GoodsRow> & {
  totals: GoodsTotals;
  date: string;
  balancesMonth: string | null;
  hasData: boolean;
  months: number;
  staleDays: number;
  defaultLeadDays: number;
};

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
};

export type GoodsItemCard = {
  row: GoodsRow;
  months: { month: string; sold: number; revenue: number; purchased: number }[];
  warehouses: { warehouseId: string | null; warehouse: string; qty: number; value: number }[];
  purchases: { date: string; number: string; supplier: string | null; quantity: number; price: number | null; currency: string }[];
  settings: GoodsSettings | null;
  canEdit: boolean;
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
};

export type GoodsPlan = { date: string; horizon: number; months: number; groups: { supplier: string; rows: GoodsPlanRow[]; totals: Money[] }[]; totals: Money[]; rows: number; noPrice: number };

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

export const goodsStatusLabels: Record<GoodsStatus, string> = {
  order: "Заказать",
  soon: "Скоро заказать",
  stale: "Залежалось",
  ok: "Хватает",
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

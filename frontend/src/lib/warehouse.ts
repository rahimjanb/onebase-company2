import type { Tone } from "./goods";

/*
 * «Склад» (api/warehouse): всё, что есть на складе OneBase (позиции склада снабжения, остаток по всем складам), и все детали каталога завода,
 * которых на складе нет, — одним списком. Расчёты и отборы — на сервере; здесь типы, параметры адреса и подписи.
 */

/** Строка: позиция склада (itemId) — с остатком; деталь каталога без карточки склада (partId) — без остатка. */
export type WarehouseRow = {
  itemId: string | null;
  partId: string | null;
  article: string;
  name: string;
  /** Название по каталогу завода, если у позиции склада оно другое. */
  catalogName: string | null;
  /** Название завода у детали каталога (русское — в name). */
  original: string | null;
  maker: string | null;
  partType: string | null;
  category: string | null;
  unit: string | null;
  onHand: number | null;
  reserved: number | null;
  available: number | null;
  minQty: number | null;
  /** Последняя цена закупки, сум — только тому, кто видит закупку. */
  unitCost: number | null;
  models: number;
  modelNames: string[];
};

export type WarehouseTotals = { all: number; inStock: number; low: number; out: number; catalogOnly: number; value: number | null };

export type WarehousePage = { items: WarehouseRow[]; total: number; page: number; pageSize: number; totals: WarehouseTotals; seesCost: boolean };

export type WarehouseOption = { id: string; name: string };

export type WarehouseOptions = { categories: WarehouseOption[]; makers: WarehouseOption[]; models: (WarehouseOption & { makerId: string | null })[] };

export type WarehouseCard = {
  row: WarehouseRow;
  warehouses: { warehouse: string; onHand: number; reserved: number }[];
  parts: { id: string; maker: string | null; article: string; name: string | null; nameRu: string | null; partType: string | null; comment: string | null }[];
  usages: { model: string; maker: string | null; node: string; position: string; quantity: number | null; name: string | null }[];
  usagesTotal: number;
  /** Товар 1С («Товары») с тем же артикулом — ссылка из карточки; нет — null. */
  goodsItemId?: string | null;
};

export const warehouseBase = "/warehouse";
export const warehouseStockHref = "/warehouse/stock";

/** Отборы в адресе (страница — page, карточка — item или part). */
export const warehouseFilterKeys = ["q", "status", "category", "maker", "model"] as const;

/** Параметры запроса списка из адреса: только известные отборы и страница. */
export function warehouseQuery(get: (key: string) => string | null | undefined): Record<string, string | undefined> {
  const out: Record<string, string | undefined> = {};
  for (const key of [...warehouseFilterKeys, "page"]) {
    const value = get(key)?.trim();
    if (value) out[key] = value;
  }
  return out;
}

export type WarehouseStatus = "stock" | "low" | "out" | "catalog";

/** Вкладки: «Все», «На складе» (есть остаток), «Ниже минимума», «Закончились», «Только в каталоге» — со счётчиком из totals. */
export const warehouseTabs: { status: WarehouseStatus | null; label: string; tone: Tone; count: (t: WarehouseTotals) => number }[] = [
  { status: null, label: "Все", tone: "muted", count: (t) => t.all },
  { status: "stock", label: "На складе", tone: "ok", count: (t) => t.inStock },
  { status: "low", label: "Ниже минимума", tone: "warn", count: (t) => t.low },
  { status: "out", label: "Закончились", tone: "bad", count: (t) => t.out },
  { status: "catalog", label: "Только в каталоге", tone: "muted", count: (t) => t.catalogOnly },
];

/** Состояние строки: нет карточки склада — «в каталоге»; остатка нет — «закончилась»; доступно меньше минимума — «ниже минимума». */
export function rowState(r: WarehouseRow): "in" | "low" | "out" | "catalog" {
  if (r.itemId === null) return "catalog";
  if ((r.onHand ?? 0) <= 0) return "out";
  if (r.minQty !== null && r.minQty > 0 && (r.available ?? 0) < r.minQty) return "low";
  return "in";
}

export const rowStateLabels: Record<ReturnType<typeof rowState>, { full: string; short: string; tone: Tone }> = {
  in: { full: "На складе", short: "Есть", tone: "ok" },
  low: { full: "Ниже минимума", short: "Мало", tone: "warn" },
  out: { full: "Закончилась", short: "Нет", tone: "bad" },
  catalog: { full: "Нет на складе", short: "Каталог", tone: "muted" },
};

/** Ключ строки для React и для карточки: позиция склада и деталь каталога не путаются. */
export const rowKey = (r: WarehouseRow) => (r.itemId ? `i:${r.itemId}` : `p:${r.partId}`);

/** Вторая строка: артикул, производитель, категория склада. */
export const rowMeta = (r: WarehouseRow) => [r.article, r.maker, r.category].filter(Boolean).join(" · ");

/** «Подходит к»: первые модели и сколько ещё («RVF 327, RVF 300» и «+5»); не стоит ни на одной — null. */
export function modelsText(r: Pick<WarehouseRow, "models" | "modelNames">): { text: string; more: number } | null {
  if (r.models <= 0 || r.modelNames.length === 0) return null;
  return { text: r.modelNames.join(", "), more: Math.max(0, r.models - r.modelNames.length) };
}

/** Модели для отбора: выбран производитель — только его модели. */
export const modelsOf = (options: WarehouseOptions, makerId: string | null) => (makerId ? options.models.filter((m) => m.makerId === makerId) : options.models);

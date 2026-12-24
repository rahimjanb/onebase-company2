// ВЭД и партии: поставки оборудования по сделкам и партии сырья. Типы ответов api/crm/shipments/* и api/crm/lots/*, подписи этапов и статей.

import type { Money, Ref } from "./crm";

export type ShipmentStage = "ordered" | "transit" | "customs" | "cleared" | "delivered" | "cancelled";
export type ShipmentCostKind = "Freight" | "Duty" | "ImportVat" | "Broker" | "Certification" | "Storage" | "Insurance" | "LocalDelivery" | "Other";

export type ShipmentRow = {
  id: string;
  deal: Ref;
  client: Ref;
  manufacturer: Ref | null;
  manager: Ref | null;
  title: string;
  stage: ShipmentStage;
  late: boolean;
  lateDays: number | null;
  nextDate: string | null;
  invoiceNumber: string | null;
  invoiceAmount: number | null;
  invoiceCurrency: string;
  incoterms: string | null;
  carrier: string | null;
  trackingNumber: string | null;
  customsDeclaration: string | null;
  orderedOn: string | null;
  shipPlanned: string | null;
  shippedOn: string | null;
  arrivalPlanned: string | null;
  arrivedOn: string | null;
  clearedOn: string | null;
  deliveryPlanned: string | null;
  deliveredOn: string | null;
  cancelled: boolean;
  costs: Money[];
  costsUzs: number | null;
  transitDays: number | null;
  notes: string | null;
  canEdit: boolean;
};
export type ShipmentTotals = { ordered: number; transit: number; customs: number; cleared: number; late: number; deliveredThisMonth: number };
/** seesCost — право «CRM: себестоимость, маржа и закупка»: без него инвойса и затрат в строках нет. */
export type ShipmentPage = { items: ShipmentRow[]; total: number; page: number; pageSize: number; totals: ShipmentTotals; seesCost?: boolean };
export type ShipmentCost = { id: string; kind: ShipmentCostKind; amount: number; currency: string; amountUzs: number | null; date: string | null; note: string | null };
export type ShipmentCard = {
  shipment: ShipmentRow;
  costs: ShipmentCost[];
  dealAmount: Money;
  dealUzs: number | null;
  invoiceUzs: number | null;
  costsUzs: number | null;
  landedUzs: number | null;
  marginUzs: number | null;
  missingRates: string[];
  otherShipments: Ref[];
  /** Право «CRM: себестоимость, маржа и закупка»: без него инвойса, затрат, себестоимости и маржи нет. */
  seesCost?: boolean;
};

export type LotRow = {
  id: string;
  number: number;
  product: string;
  supplier: string | null;
  country: string | null;
  contractNumber: string | null;
  direction: Ref | null;
  manager: Ref | null;
  currency: string;
  pricePerKg: number;
  rate: number | null;
  rateFromPlan: boolean;
  contractKg: number;
  truckKg: number;
  arrivedKg: number;
  inTransitKg: number;
  soldKg: number;
  stockKg: number;
  availableKg: number;
  purchaseUzs: number | null;
  logistics: number;
  costPerKg: number | null;
  revenue: number;
  gross: number | null;
  debt: number;
  overdue: number;
  trucks: number;
  orderedOn: string;
  closed: boolean;
  notes: string | null;
  canEdit: boolean;
};
export type LotTotals = { open: number; inTransitKg: number; stockKg: number; soldKgThisMonth: number; debt: number; overdue: number };
export type LotPage = { items: LotRow[]; total: number; page: number; pageSize: number; totals: LotTotals };
export type LotTruck = { id: string; plate: string; kg: number; departedOn: string | null; arrivedOn: string | null; freight: number; customs: number; otherCosts: number; note: string | null };
export type LotSale = { id: string; client: Ref; date: string; kg: number; price: number | null; amount: number; dueDate: string; paid: number; debt: number; overdue: boolean; documentNumber: string | null };
export type LotCard = { lot: LotRow; trucks: LotTruck[]; sales: LotSale[] };

export const shipmentStages: ShipmentStage[] = ["ordered", "transit", "customs", "cleared", "delivered", "cancelled"];
export const shipmentStageLabels: Record<ShipmentStage, string> = {
  ordered: "Заказано у завода",
  transit: "В пути",
  customs: "На таможне",
  cleared: "Растаможено",
  delivered: "Доставлено клиенту",
  cancelled: "Отменено",
};
export const shipmentStageTone: Record<ShipmentStage, string> = {
  ordered: "bg-muted text-ink-2",
  transit: "bg-accent-soft text-accent-strong",
  customs: "bg-warn-soft text-warn",
  cleared: "bg-accent-soft text-accent-strong",
  delivered: "bg-ok-soft text-ok",
  cancelled: "bg-muted text-ink-3",
};

export const costKinds: ShipmentCostKind[] = ["Freight", "Duty", "ImportVat", "Broker", "Certification", "Storage", "Insurance", "LocalDelivery", "Other"];
export const costKindLabels: Record<ShipmentCostKind, string> = {
  Freight: "Фрахт",
  Duty: "Таможенная пошлина",
  ImportVat: "НДС при импорте",
  Broker: "Брокер",
  Certification: "Сертификация",
  Storage: "Хранение (СВХ)",
  Insurance: "Страхование",
  LocalDelivery: "Доставка по Узбекистану",
  Other: "Прочее",
};

/** Шаги поставки для шкалы: факт или план, по порядку. */
export function shipmentSteps(s: Pick<ShipmentRow, "orderedOn" | "shipPlanned" | "shippedOn" | "arrivalPlanned" | "arrivedOn" | "clearedOn" | "deliveryPlanned" | "deliveredOn">) {
  return [
    { key: "ordered", label: "Заказ", done: s.orderedOn, plan: null as string | null },
    { key: "shipped", label: "Отгрузка с завода", done: s.shippedOn, plan: s.shipPlanned },
    { key: "arrived", label: "Прибытие", done: s.arrivedOn, plan: s.arrivalPlanned },
    { key: "cleared", label: "Растаможка", done: s.clearedOn, plan: null as string | null },
    { key: "delivered", label: "Доставка клиенту", done: s.deliveredOn, plan: s.deliveryPlanned },
  ];
}

/** Килограммы числом: целые — с разрядами, дробные — до трёх знаков (подпись «кг» — в переводе: t("{n} кг")). */
export const kgNumber = (value: number, locale = "ru-RU") => new Intl.NumberFormat(locale, { maximumFractionDigits: 3 }).format(value).replace(/ /g, " ");

export const shipmentHref = (id: string) => `/crm/shipments/${id}`;
export const lotHref = (id: string) => `/crm/lots/${id}`;
export const lotNumber = (n: number) => `№ ${n}`;

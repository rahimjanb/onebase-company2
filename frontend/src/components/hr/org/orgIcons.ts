import { BriefcaseBusiness, Headset, Store, Truck } from "lucide-react";
import type { OrgNode } from "@/lib/hr-org";

/** Иконка роли «Сетей и операций» по названию: КАМ — магазин, логистика — грузовик, RITM и операторы — гарнитура, иначе — портфель. */
export function roleIcon(n: OrgNode) {
  const s = `${n.title} ${n.meta ?? ""}`.toLowerCase();
  if (/кам|сет|магазин/.test(s)) return Store;
  if (/логист|отгруз|байер/.test(s)) return Truck;
  if (/ritm|оператор|администратор/.test(s)) return Headset;
  return BriefcaseBusiness;
}

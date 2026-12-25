import { redirect } from "next/navigation";
import { canOpen, homeFor } from "@/lib/navigation";
import { apiSession } from "@/lib/server-api";
import type { Me } from "@/lib/users";

/** Видит склад снабжения (вкладка «Остатки и операции»): кладовщик, снабжение, директор. */
export const stockPermissions = ["procurement.warehouse", "procurement.read", "procurement.manage"];

/**
 * Страницы «Склада»: раздел открыт (lib/navigation) — иначе на стартовую страницу. seesStock — видна вкладка «Остатки и операции»;
 * seesGoods — открыт раздел «Товары» (в карточке позиции — ссылка на товар 1С с тем же артикулом).
 */
export async function requireWarehouse(): Promise<{ seesStock: boolean; seesGoods: boolean }> {
  const me = await apiSession<Me>("/api/auth/me");
  if (me && !canOpen("/warehouse", me.permissions)) redirect(homeFor(me.permissions));
  return { seesStock: me ? stockPermissions.some((p) => me.permissions.includes(p)) : false, seesGoods: me ? canOpen("/goods", me.permissions) : false };
}

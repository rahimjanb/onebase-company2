import { redirect } from "next/navigation";
import type { Crumb } from "@/components/shell/PageHeader";
import type { GoodsOptions } from "@/lib/goods";
import { canOpen, homeFor } from "@/lib/navigation";
import { apiGet, apiSession } from "@/lib/server-api";
import type { Me } from "@/lib/users";

export type GoodsAccess = { options: GoodsOptions; manages: boolean };

/** Страницы «Товаров»: право goods.read; без него — на стартовую страницу. Manages — goods.manage (цены, минимумы, пересчёт). */
export async function requireGoods(path: string): Promise<GoodsAccess> {
  const me = await apiSession<Me>("/api/auth/me");
  if (me && !canOpen("/goods", me.permissions)) redirect(homeFor(me.permissions));
  const options = await apiGet<GoodsOptions>("/api/goods/options", path);
  return { options, manages: me?.permissions.includes("goods.manage") ?? false };
}

/** Крошки «Товаров»: OneBase → Товары → … */
export const goodsCrumbs = (t: (s: string) => string, ...rest: Crumb[]): Crumb[] => [{ label: "OneBase", href: "/" }, { label: t("Товары"), href: "/goods" }, ...rest];

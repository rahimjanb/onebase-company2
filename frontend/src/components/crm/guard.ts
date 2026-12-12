import { redirect } from "next/navigation";
import type { Crumb } from "@/components/shell/PageHeader";
import type { FormData } from "@/lib/crm";
import { canOpen, homeFor } from "@/lib/navigation";
import { apiGet, apiSession } from "@/lib/server-api";
import type { Me } from "@/lib/users";

/** Страницы CRM: право crm.use; без него — на стартовую страницу пользователя. Данные и права на изменения проверяет сервер. */
export async function requireCrm(path: string): Promise<FormData> {
  const me = await apiSession<Me>("/api/auth/me");
  if (me && !canOpen("/crm", me.permissions)) redirect(homeFor(me.permissions));
  return apiGet<FormData>("/api/crm/form", path);
}

/** Крошки страниц CRM: OneBase → CRM → … */
export const crmCrumbs = (t: (s: string) => string, ...rest: Crumb[]): Crumb[] => [{ label: "OneBase", href: "/" }, { label: t("CRM"), href: "/crm" }, ...rest];

import { redirect } from "next/navigation";
import type { Crumb } from "@/components/shell/PageHeader";
import { canOpen, homeFor } from "@/lib/navigation";
import type { ServiceOptions } from "@/lib/service";
import { apiGet, apiSession } from "@/lib/server-api";
import type { Me } from "@/lib/users";

/** Страницы «Сервиса»: право service.use; без него — на стартовую страницу. Инженеры и права пользователя — из api/service/options. */
export async function requireService(path: string): Promise<ServiceOptions> {
  const me = await apiSession<Me>("/api/auth/me");
  if (me && !canOpen("/service", me.permissions)) redirect(homeFor(me.permissions));
  return apiGet<ServiceOptions>("/api/service/options", path);
}

/** Крошки «Сервиса»: OneBase → Сервис → … */
export const serviceCrumbs = (t: (s: string) => string, ...rest: Crumb[]): Crumb[] => [{ label: "OneBase", href: "/" }, { label: t("Сервис"), href: "/service" }, ...rest];

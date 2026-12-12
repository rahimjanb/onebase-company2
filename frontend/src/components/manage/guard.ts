import { redirect } from "next/navigation";
import type { Crumb } from "@/components/shell/PageHeader";
import type { IssueOptions } from "@/lib/manage";
import { canOpen, homeFor } from "@/lib/navigation";
import { apiGet, apiSession } from "@/lib/server-api";
import type { Me } from "@/lib/users";

/** Страницы «Управления»: право issues.use; без него — на стартовую страницу. Сотрудники, области и права — из api/manage/issues/options. */
export async function requireManage(path: string): Promise<IssueOptions> {
  const me = await apiSession<Me>("/api/auth/me");
  if (me && !canOpen("/manage", me.permissions)) redirect(homeFor(me.permissions));
  return apiGet<IssueOptions>("/api/manage/issues/options", path);
}

/** Крошки «Управления»: OneBase → Управление → … */
export const manageCrumbs = (t: (s: string) => string, ...rest: Crumb[]): Crumb[] => [{ label: "OneBase", href: "/" }, { label: t("Управление"), href: "/manage" }, ...rest];

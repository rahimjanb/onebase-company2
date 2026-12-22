import { redirect } from "next/navigation";
import type { Crumb } from "@/components/shell/PageHeader";
import { canOpen, homeFor } from "@/lib/navigation";
import { apiSession } from "@/lib/server-api";
import type { Me } from "@/lib/users";

/**
 * Страницы «AI-финансиста»: раздел — право finagent.use; бот, группы и юрлица — ещё и finagent.manage (без него — на обзор раздела).
 * Данные всё равно проверяет backend.
 */
export async function requireFinanceAgent(manage = false): Promise<{ canManage: boolean }> {
  const me = await apiSession<Me>("/api/auth/me");
  if (me && !canOpen("/finance-agent", me.permissions)) redirect(homeFor(me.permissions));
  const canManage = me?.permissions.includes("finagent.manage") ?? false;
  if (manage && me && !canManage) redirect("/finance-agent");
  return { canManage };
}

/** Крошки: OneBase → AI-финансист → … */
export const financeAgentCrumbs = (t: (s: string) => string, ...rest: Crumb[]): Crumb[] => [
  { label: "OneBase", href: "/" },
  { label: t("AI-финансист"), href: "/finance-agent" },
  ...rest,
];

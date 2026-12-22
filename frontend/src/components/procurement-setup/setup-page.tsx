import { redirect } from "next/navigation";
import { PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { SetupCatalog } from "@/lib/procurement-setup";
import { apiGet } from "@/lib/server-api";
import { has, type Me } from "@/lib/users";

/** Настройки закупок открывает тот, у кого есть хоть одно право настроек: процессы, условия оплаты или настройки снабжения. */
export const setupPermissions = ["procurement.workflow", "procurement.terms", "procurement.settings"];

/** Права и каталог настроек; без прав — «Нет доступа». */
export async function requireSetup(path: string): Promise<SetupCatalog> {
  const me = await apiGet<Me>("/api/auth/me", path);
  if (!setupPermissions.some((p) => has(me, p))) redirect(`/no-access?from=${encodeURIComponent(path)}`);
  return apiGet<SetupCatalog>("/api/procurement/setup/catalog", path);
}

/** Шапка вкладки «Настройки → Закупки». */
export async function SetupHeader({ title, subtitle, back = "/settings" }: { title: string; subtitle: string; back?: string }) {
  const t = await getT();
  return (
    <PageHeader
      title={t("Закупки")}
      subtitle={t(subtitle)}
      back={back}
      breadcrumbs={[
        { label: "OneBase", href: "/" },
        { label: t("Настройки"), href: "/settings" },
        { label: t("Закупки"), href: "/settings/procurement" },
        { label: t(title) },
      ]}
    />
  );
}

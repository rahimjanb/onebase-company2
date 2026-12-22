import { redirect } from "next/navigation";
import { RolesSettings, UsersTabs } from "@/components/settings/RolesSettings";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGet } from "@/lib/server-api";
import { has, type Me, type RolesEditorView } from "@/lib/users";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Роли · Настройки · OneBase") };
}

/** «Настройки → Пользователи и роли → Роли»: свои роли и права системных ролей (право users.manage). */
export default async function RolesSettingsPage() {
  const path = "/settings/users/roles";
  const me = await apiGet<Me>("/api/auth/me", path);
  if (!has(me, "users.manage")) redirect(`/no-access?from=${encodeURIComponent(path)}`);
  const view = await apiGet<RolesEditorView>("/api/users/roles", path);
  const t = await getT();
  return (
    <>
      <PageHeader
        title={t("Пользователи и роли")}
        subtitle={t("Роли и наборы прав")}
        back="/settings"
        breadcrumbs={[{ label: "OneBase", href: "/" }, { label: t("Настройки"), href: "/settings" }, { label: t("Пользователи и роли"), href: "/settings/users" }, { label: t("Роли") }]}
      />
      <PageBody>
        <UsersTabs />
        <RolesSettings view={view} />
      </PageBody>
    </>
  );
}

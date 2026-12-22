import { NotificationRulesSettings } from "@/components/procurement-setup/AutomationSettings";
import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { NotificationRuleRow } from "@/lib/procurement-setup";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Уведомления · Закупки · Настройки · OneBase") };
}

/** «Настройки → Закупки → Уведомления»: кому и о чём приходят уведомления по событиям закупок (OneBase и push на устройство). */
export default async function NotificationRulesPage() {
  const path = "/settings/procurement/notifications";
  const catalog = await requireSetup(path);
  const rules = await apiGet<NotificationRuleRow[]>("/api/procurement/setup/notifications", path);
  return (
    <>
      <SetupHeader title="Уведомления" subtitle="Кому и о чём сообщать по событиям закупок — в OneBase и на устройство" />
      <PageBody>
        <SetupNav />
        <NotificationRulesSettings rules={rules} catalog={catalog} />
      </PageBody>
    </>
  );
}

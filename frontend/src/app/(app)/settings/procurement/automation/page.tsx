import { AutomationRulesSettings } from "@/components/procurement-setup/AutomationSettings";
import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { AutomationRuleRow } from "@/lib/procurement-setup";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Автоматизация · Закупки · Настройки · OneBase") };
}

/** «Настройки → Закупки → Автоматизация»: правила «ЕСЛИ событие и условие → ТО действия» для процессов закупок. */
export default async function AutomationRulesPage() {
  const path = "/settings/procurement/automation";
  const catalog = await requireSetup(path);
  const rules = await apiGet<AutomationRuleRow[]>("/api/procurement/setup/rules", path);
  return (
    <>
      <SetupHeader title="Автоматизация" subtitle="Правила «ЕСЛИ событие и условие → ТО действия» для процессов закупок" />
      <PageBody>
        <SetupNav />
        <AutomationRulesSettings rules={rules} catalog={catalog} />
      </PageBody>
    </>
  );
}

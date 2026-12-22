import { ApprovalRulesSettings } from "@/components/procurement-setup/ApprovalRulesSettings";
import type { ApprovalRuleRow } from "@/lib/procurement-setup";
import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Согласование · Закупки · Настройки · OneBase") };
}

/** «Настройки → Закупки → Согласование»: правила согласования по типу, отделу, поставщику и сумме. */
export default async function ApprovalRulesPage() {
  const path = "/settings/procurement/approvals";
  const catalog = await requireSetup(path);
  const rules = await apiGet<ApprovalRuleRow[]>("/api/procurement/setup/approval-rules", path);
  return (
    <>
      <SetupHeader title="Согласование" subtitle="Кто согласует закупки: условия и уровни согласующих" />
      <PageBody>
        <SetupNav />
        <ApprovalRulesSettings rules={rules} catalog={catalog} />
      </PageBody>
    </>
  );
}

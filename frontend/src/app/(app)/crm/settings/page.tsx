import { redirect } from "next/navigation";
import { CrmSettingsView } from "@/components/crm/CrmSettings";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Настройки CRM · OneBase") };
}

/** «CRM → Настройки»: справочники CRM — только руководитель продаж (crm.manage). */
export default async function CrmSettingsPage() {
  const form = await requireCrm("/crm/settings");
  if (!form.manages) redirect("/crm");
  const t = await getT();
  return (
    <>
      <PageHeader title={t("Настройки CRM")} subtitle={t("Справочники для карточек клиентов, сделок и оборудования")} breadcrumbs={crmCrumbs(t, { label: t("Настройки") })} />
      <PageBody>
        <CrmSettingsView form={form} />
      </PageBody>
    </>
  );
}

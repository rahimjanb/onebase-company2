import { redirect } from "next/navigation";
import { QuoteSettingsPanel } from "@/components/crm/CrmQuotes";
import { CrmSettingsView } from "@/components/crm/CrmSettings";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { QuoteSettings } from "@/lib/quotes";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Настройки CRM · OneBase") };
}

/** «CRM → Настройки»: реквизиты и значения по умолчанию для КП, справочники CRM — только руководитель продаж (crm.manage). */
export default async function CrmSettingsPage() {
  const form = await requireCrm("/crm/settings");
  if (!form.manages) redirect("/crm");
  const t = await getT();
  const quotes = await apiGet<QuoteSettings>("/api/crm/quote-settings", "/crm/settings");
  return (
    <>
      <PageHeader title={t("Настройки CRM")} subtitle={t("Реквизиты для КП и справочники для карточек клиентов, сделок и оборудования")} breadcrumbs={crmCrumbs(t, { label: t("Настройки") })} />
      <PageBody>
        <div className="space-y-4">
          <QuoteSettingsPanel settings={quotes} />
          <CrmSettingsView form={form} />
        </div>
      </PageBody>
    </>
  );
}

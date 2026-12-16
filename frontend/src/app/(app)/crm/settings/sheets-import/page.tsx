import { redirect } from "next/navigation";
import { SheetsImportView } from "@/components/crm/SheetsImport";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { SheetsImportRun } from "@/lib/sheetsImport";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Перенос из Google-таблиц · CRM · OneBase") };
}

/** «CRM → Настройки → Перенос из Google-таблиц» — руководитель продаж (crm.manage): предпросмотр, запись, отчёты загрузок. */
export default async function SheetsImportPage() {
  const form = await requireCrm("/crm/settings/sheets-import");
  if (!form.manages) redirect("/crm");
  const t = await getT();
  const runs = await apiGet<SheetsImportRun[]>("/api/crm/sheets-import/runs", "/crm/settings/sheets-import");
  return (
    <>
      <PageHeader
        title={t("Перенос из Google-таблиц")}
        subtitle={t("Таблица CRM и каталог запчастей: предпросмотр, подтверждение, отчёт")}
        breadcrumbs={crmCrumbs(t, { label: t("Настройки"), href: "/crm/settings" }, { label: t("Перенос из Google-таблиц") })}
      />
      <PageBody>
        <SheetsImportView runs={runs} />
      </PageBody>
    </>
  );
}

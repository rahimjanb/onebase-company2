import { DocumentTypesSettings } from "@/components/procurement-setup/DirectorySettings";
import type { DocumentTypeRow } from "@/lib/procurement-setup";
import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Документы · Закупки · Настройки · OneBase") };
}

/** «Настройки → Закупки → Документы»: виды документов закупки и форматы файлов. */
export default async function DocumentTypesPage() {
  const path = "/settings/procurement/documents";
  const catalog = await requireSetup(path);
  const rows = await apiGet<DocumentTypeRow[]>("/api/procurement/setup/document-types", path);
  return (
    <>
      <SetupHeader title="Документы" subtitle="Виды документов закупки и форматы файлов" />
      <PageBody>
        <SetupNav />
        <DocumentTypesSettings rows={rows} catalog={catalog} />
      </PageBody>
    </>
  );
}

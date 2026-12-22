import { ProcessEditorLoader } from "@/components/procurement-setup/ProcessEditorLoader";
import { requireSetup } from "@/components/procurement-setup/setup-page";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { ProcurementTypeRow, WorkflowDefinitionView } from "@/lib/procurement-setup";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Процесс закупки · Настройки · OneBase") };
}

/** Конструктор процесса типа закупки: схема, проверка, черновик, публикация, версии и откат. На телефоне — список этапов. */
export default async function ProcurementTypeProcessPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const path = `/settings/procurement/types/${id}`;
  const catalog = await requireSetup(path);
  const [type, workflow] = await Promise.all([
    apiGet<ProcurementTypeRow>(`/api/procurement/setup/types/${id}`, path),
    apiGet<WorkflowDefinitionView>(`/api/procurement/setup/types/${id}/workflow`, path),
  ]);
  const t = await getT();
  return (
    <>
      <PageHeader
        title={type.name}
        subtitle={t("Процесс закупки: этапы, ответственные, согласование, сроки и документы")}
        back="/settings/procurement"
        backLabel={t("Закупки")}
        breadcrumbs={[
          { label: "OneBase", href: "/" },
          { label: t("Настройки"), href: "/settings" },
          { label: t("Закупки"), href: "/settings/procurement" },
          { label: type.name },
        ]}
      />
      <PageBody>
        <ProcessEditorLoader typeId={id} typeName={type.name} catalog={catalog} initial={workflow} />
      </PageBody>
    </>
  );
}

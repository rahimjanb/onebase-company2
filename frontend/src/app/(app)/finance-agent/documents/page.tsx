import { DocumentsTable } from "@/components/finance-agent/DocumentsTable";
import { financeAgentCrumbs, requireFinanceAgent } from "@/components/finance-agent/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { FinAgentDocumentPage, FinAgentMe } from "@/lib/finance-agent";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Документы · AI-финансист · OneBase") };
}

/** Документы из Telegram: свои и юрлиц, к которым есть доступ (управляющему — все). Оригинал скачивается через API. */
export default async function FinanceAgentDocumentsPage() {
  await requireFinanceAgent();
  const path = "/finance-agent/documents";
  const [me, documents] = await Promise.all([
    apiGet<FinAgentMe>("/api/finance-agent/me", path),
    apiGet<FinAgentDocumentPage>("/api/finance-agent/documents?take=50", path),
  ]);
  const t = await getT();
  return (
    <>
      <PageHeader title={t("Документы")} subtitle={t("Всё, что сотрудники прислали боту: оригиналы хранятся без изменений")}
        breadcrumbs={financeAgentCrumbs(t, { label: t("Документы") })} />
      <PageBody>
        <DocumentsTable initial={documents} entities={me.legalEntities} />
      </PageBody>
    </>
  );
}

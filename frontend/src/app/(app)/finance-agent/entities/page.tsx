import { EntitiesList } from "@/components/finance-agent/EntitiesList";
import { financeAgentCrumbs, requireFinanceAgent } from "@/components/finance-agent/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { FinLegalEntity, UserOption } from "@/lib/finance-agent";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Юрлица · AI-финансист · OneBase") };
}

/** Свои юрлица и доступ сотрудников к ним. Только finagent.manage. */
export default async function FinanceAgentEntitiesPage() {
  await requireFinanceAgent(true);
  const path = "/finance-agent/entities";
  const [entities, users] = await Promise.all([
    apiGet<FinLegalEntity[]>("/api/finance-agent/legal-entities", path),
    apiGet<UserOption[]>("/api/finance-agent/user-options", path),
  ]);
  const t = await getT();
  return (
    <>
      <PageHeader title={t("Юрлица")} subtitle={t("Юрлица компании и кто по ним присылает, смотрит и подтверждает документы")}
        breadcrumbs={financeAgentCrumbs(t, { label: t("Юрлица") })} />
      <PageBody>
        <EntitiesList initial={entities} users={users} />
      </PageBody>
    </>
  );
}

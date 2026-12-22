import { financeAgentCrumbs, requireFinanceAgent } from "@/components/finance-agent/guard";
import { GroupsList } from "@/components/finance-agent/GroupsList";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { FinAgentGroup, FinAgentOverview, FinLegalEntity, UserOption } from "@/lib/finance-agent";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Группы · AI-финансист · OneBase") };
}

/** Группы Telegram с ботом: подключение к юрлицу, включение, кто присылает документы. Только finagent.manage. */
export default async function FinanceAgentGroupsPage() {
  await requireFinanceAgent(true);
  const path = "/finance-agent/groups";
  const [groups, entities, users, overview] = await Promise.all([
    apiGet<FinAgentGroup[]>("/api/finance-agent/groups", path),
    apiGet<FinLegalEntity[]>("/api/finance-agent/legal-entities", path),
    apiGet<UserOption[]>("/api/finance-agent/user-options", path),
    apiGet<FinAgentOverview>("/api/finance-agent/overview", path),
  ]);
  const t = await getT();
  return (
    <>
      <PageHeader title={t("Группы")} subtitle={t("Рабочие группы Telegram: каждая пишет документы только в своё юрлицо")}
        breadcrumbs={financeAgentCrumbs(t, { label: t("Группы") })} />
      <PageBody>
        <GroupsList initial={groups} entities={entities.map((e) => ({ id: e.id, name: e.name, active: e.active }))} users={users} bot={overview.bot} />
      </PageBody>
    </>
  );
}

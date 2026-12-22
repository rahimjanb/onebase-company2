import { BotSettings } from "@/components/finance-agent/BotSettings";
import { financeAgentCrumbs, requireFinanceAgent } from "@/components/finance-agent/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { FinAgentLinkedUser, FinAgentOverview, FinAgentUpdate } from "@/lib/finance-agent";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Бот · AI-финансист · OneBase") };
}

/** Бот: токен, режим приёма, ограничения файлов, привязанные сотрудники, журнал сообщений. Только finagent.manage. */
export default async function FinanceAgentSettingsPage() {
  await requireFinanceAgent(true);
  const path = "/finance-agent/settings";
  const [overview, users, updates] = await Promise.all([
    apiGet<FinAgentOverview>("/api/finance-agent/overview", path),
    apiGet<FinAgentLinkedUser[]>("/api/finance-agent/users", path),
    apiGet<FinAgentUpdate[]>("/api/finance-agent/updates?take=100", path),
  ]);
  const t = await getT();
  return (
    <>
      <PageHeader title={t("Бот")} subtitle={t("Подключение бота Telegram, приём файлов и журнал")}
        breadcrumbs={financeAgentCrumbs(t, { label: t("Бот") })} />
      <PageBody>
        <BotSettings initial={overview.bot} users={users} updates={updates} />
      </PageBody>
    </>
  );
}

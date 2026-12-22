import Link from "next/link";
import { DocumentsTable } from "@/components/finance-agent/DocumentsTable";
import { financeAgentCrumbs, requireFinanceAgent } from "@/components/finance-agent/guard";
import { MyTelegram } from "@/components/finance-agent/MyTelegram";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { FinAgentDocumentPage, FinAgentMe, FinAgentOverview } from "@/lib/finance-agent";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("AI-финансист · OneBase") };
}

/** «AI-финансист → Обзор»: моя привязка Telegram и юрлица, последние документы; управляющему — состояние бота и групп. */
export default async function FinanceAgentPage() {
  const { canManage } = await requireFinanceAgent();
  const path = "/finance-agent";
  const [me, documents, overview] = await Promise.all([
    apiGet<FinAgentMe>("/api/finance-agent/me", path),
    apiGet<FinAgentDocumentPage>("/api/finance-agent/documents?take=10", path),
    canManage ? apiGet<FinAgentOverview>("/api/finance-agent/overview", path) : Promise.resolve(null),
  ]);
  const t = await getT();
  return (
    <>
      <PageHeader
        title={t("AI-финансист")}
        subtitle={t("Финансовые документы через Telegram: счета, акты, платёжки, чеки — в личке бота и в группах юрлиц")}
        breadcrumbs={financeAgentCrumbs(t)}
      />
      <PageBody>
        {overview && (
          <div className="mb-4 grid grid-cols-2 gap-3 md:grid-cols-4">
            <Stat label={t("Бот")} value={overview.bot.configured ? (overview.bot.mode === "off" ? t("выключен") : `@${overview.bot.username}`) : t("не подключён")}
              href="/finance-agent/settings" warn={!overview.bot.configured || overview.bot.mode === "off" || overview.updatesFailed > 0} />
            <Stat label={t("Группы: работают / ждут")} value={`${overview.groupsActive} / ${overview.groupsPending}`} href="/finance-agent/groups" warn={overview.groupsPending > 0} />
            <Stat label={t("Документов сегодня / всего")} value={`${overview.documentsToday} / ${overview.documentsTotal}`} href="/finance-agent/documents" />
            <Stat label={t("Привязано сотрудников")} value={String(overview.linkedUsers)} href="/finance-agent/settings" />
          </div>
        )}
        <MyTelegram initial={me} />
        <div className="mt-6 mb-2 flex items-center justify-between">
          <h2 className="text-base font-semibold">{t("Последние документы")}</h2>
          <Link href="/finance-agent/documents" className="text-sm text-accent hover:underline">{t("Все документы")}</Link>
        </div>
        <DocumentsTable initial={documents} entities={me.legalEntities} compact />
      </PageBody>
    </>
  );
}

function Stat({ label, value, href, warn = false }: { label: string; value: string; href: string; warn?: boolean }) {
  return (
    <Link href={href} className="rounded-xl border border-line bg-surface p-4 transition-colors hover:bg-muted">
      <div className="text-xs text-ink-3">{label}</div>
      <div className={`mt-1 truncate text-lg font-semibold ${warn ? "text-warn" : ""}`}>{value}</div>
    </Link>
  );
}

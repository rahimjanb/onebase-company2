import { ObligationsView } from "@/components/finance-agent/cash-flow/ObligationsView";
import { financeAgentCrumbs, requireFinanceAgent } from "@/components/finance-agent/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { obligationSearchFrom, queryString, type CashFlowOptions, type ObligationPage, type PageParams } from "@/lib/cash-flow";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Обязательства · AI-финансист · OneBase") };
}

/** Обязательства — плановые платежи к оплате и к получению: остаток после сверки с фактическими оплатами. */
export default async function CashFlowObligationsPage({ searchParams }: { searchParams: Promise<PageParams> }) {
  await requireFinanceAgent();
  const path = "/finance-agent/obligations";
  const search = obligationSearchFrom(await searchParams);
  const [options, page] = await Promise.all([
    apiGet<CashFlowOptions>("/api/finance-agent/cash-flow/options", path),
    apiGet<ObligationPage>(`/api/finance-agent/cash-flow/obligations${queryString({ ...search, take: 50 })}`, path),
  ]);
  const t = await getT();
  return (
    <>
      <PageHeader title={t("Обязательства")} subtitle={t("Что предстоит оплатить и получить: сверка с оплатами закрывает обязательство без двойного учёта")}
        breadcrumbs={financeAgentCrumbs(t, { label: t("Обязательства") })} />
      <PageBody>
        <ObligationsView options={options} initial={page} search={search} />
      </PageBody>
    </>
  );
}

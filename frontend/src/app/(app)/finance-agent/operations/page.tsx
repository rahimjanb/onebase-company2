import { OperationsView } from "@/components/finance-agent/cash-flow/OperationsView";
import { financeAgentCrumbs, requireFinanceAgent } from "@/components/finance-agent/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { operationSearchFrom, queryString, type CashFlowOptions, type OperationPage, type PageParams } from "@/lib/cash-flow";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Операции · AI-финансист · OneBase") };
}

/** Лента фактических операций ДДС: загрузка выписок, разнесение по статьям, подтверждение, сверка с обязательствами. */
export default async function CashFlowOperationsPage({ searchParams }: { searchParams: Promise<PageParams> }) {
  await requireFinanceAgent();
  const path = "/finance-agent/operations";
  const search = operationSearchFrom(await searchParams);
  const [options, page] = await Promise.all([
    apiGet<CashFlowOptions>("/api/finance-agent/cash-flow/options", path),
    apiGet<OperationPage>(`/api/finance-agent/cash-flow/operations${queryString({ ...search, take: 50 })}`, path),
  ]);
  const t = await getT();
  return (
    <>
      <PageHeader title={t("Операции")} subtitle={t("Поступления и списания по счетам и кассам: в факт ДДС входят только подтверждённые")}
        breadcrumbs={financeAgentCrumbs(t, { label: t("Операции") })} />
      <PageBody>
        <OperationsView options={options} initial={page} search={search} />
      </PageBody>
    </>
  );
}

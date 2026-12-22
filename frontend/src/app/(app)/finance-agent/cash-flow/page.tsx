import { ReportView } from "@/components/finance-agent/cash-flow/ReportView";
import { financeAgentCrumbs, requireFinanceAgent } from "@/components/finance-agent/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { queryString, reportParamsFrom, type CashFlowOptions, type CashFlowReport, type PageParams } from "@/lib/cash-flow";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("ДДС · AI-финансист · OneBase") };
}

/** Отчёт о движении денежных средств: факт (подтверждённые операции), обязательства и прогноз по месяцам и статьям. */
export default async function CashFlowReportPage({ searchParams }: { searchParams: Promise<PageParams> }) {
  await requireFinanceAgent();
  const path = "/finance-agent/cash-flow";
  const params = reportParamsFrom(await searchParams);
  const [options, report] = await Promise.all([
    apiGet<CashFlowOptions>("/api/finance-agent/cash-flow/options", path),
    apiGet<CashFlowReport>(`/api/finance-agent/cash-flow/report${queryString(params)}`, path),
  ]);
  const t = await getT();
  return (
    <>
      <PageHeader title={t("Движение денежных средств")} subtitle={t("Факт по подтверждённым оплатам, обязательства и прогноз — по статьям и месяцам")}
        breadcrumbs={financeAgentCrumbs(t, { label: t("ДДС") })} />
      <PageBody>
        <ReportView options={options} initial={report} />
      </PageBody>
    </>
  );
}

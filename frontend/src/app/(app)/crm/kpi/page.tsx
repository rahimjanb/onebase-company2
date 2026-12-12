import { KpiView } from "@/components/crm/CrmKpi";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import { monthParam, type ManagerKpi } from "@/lib/manage";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("KPI менеджеров · CRM · OneBase") };
}

/** «CRM → KPI»: показатели менеджеров продаж за месяц и выполнение плана; план задаёт руководитель продаж. */
export default async function KpiPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/kpi");
  const t = await getT();
  const sp = await searchParams;
  const data = await apiGet<ManagerKpi>(`/api/crm/kpi${qs({ month: monthParam(one(sp, "month")) ?? undefined })}`, "/crm/kpi");
  return (
    <>
      <PageHeader title={t("KPI менеджеров")}
        subtitle={t(form.manages ? "Сделки, продажи, деньги и контакты менеджеров за месяц — и выполнение плана" : "Ваши сделки, продажи, деньги и контакты за месяц — и выполнение плана")}
        breadcrumbs={crmCrumbs(t, { label: t("KPI") })} />
      <PageBody>
        <KpiView data={data} managers={form.managers} />
      </PageBody>
    </>
  );
}

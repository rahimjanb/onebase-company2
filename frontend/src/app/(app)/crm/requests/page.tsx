import { NewRequestButton, RequestsView } from "@/components/crm/CrmSales";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type Page, type RequestRow } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Запросы на расходники · CRM · OneBase") };
}

/** «CRM → Запросы»: запросы клиентов на расходники — от запроса и цены до отгрузки или отказа. */
export default async function RequestsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/requests");
  const t = await getT();
  const sp = await searchParams;
  const keys = ["q", "status", "client", "manufacturer", "manager", "mine", "page"];
  const data = await apiGet<Page<RequestRow>>(`/api/crm/requests${qs({ ...Object.fromEntries(keys.map((k) => [k, one(sp, k)])), pageSize: 100 })}`, "/crm/requests");
  return (
    <>
      <PageHeader title={t("Запросы на расходники")} subtitle={t("Клипсы, петли и другие расходники: что просят клиенты и что с запросом")}
        breadcrumbs={crmCrumbs(t, { label: t("Запросы") })} actions={<NewRequestButton form={form} />} />
      <PageBody>
        <RequestsView data={data} form={form} />
      </PageBody>
    </>
  );
}

import { CrmDashboardView } from "@/components/crm/CrmDashboard";
import { requireCrm } from "@/components/crm/guard";
import { NewClientButton } from "@/components/crm/CrmLists";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type Dashboard } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("CRM · OneBase") };
}

/** «CRM»: обзор за год — воронка, выигранные, выручка по месяцам, менеджеры, мои шаги, гарантии и платежи клиентов. */
export default async function CrmPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm");
  const t = await getT();
  const sp = await searchParams;
  const data = await apiGet<Dashboard>(`/api/crm/dashboard${qs({ year: one(sp, "year") })}`, "/crm");
  return (
    <>
      <PageHeader title={t("CRM")} subtitle={t("Клиенты, сделки, оборудование у клиентов и следующие шаги")} breadcrumbs={[{ label: "OneBase", href: "/" }, { label: t("CRM") }]}
        actions={<NewClientButton form={form} />} />
      <PageBody>
        <CrmDashboardView data={data} manages={form.manages} />
      </PageBody>
    </>
  );
}

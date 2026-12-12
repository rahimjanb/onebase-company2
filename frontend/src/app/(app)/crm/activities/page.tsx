import { ActivitiesView } from "@/components/crm/CrmLists";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type ActivityRow, type Page } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Шаги · CRM · OneBase") };
}

/** «CRM → Шаги»: следующие шаги (просроченные, на сегодня, на неделю) и вся история контактов. */
export default async function ActivitiesPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/activities");
  const t = await getT();
  const sp = await searchParams;
  const view = one(sp, "view") ?? "overdue";
  const all = one(sp, "all") === "true";
  const data = await apiGet<Page<ActivityRow>>(
    `/api/crm/activities${qs({ view, mine: all ? "false" : "true", manager: all ? one(sp, "manager") : undefined, page: one(sp, "page"), pageSize: 100 })}`,
    "/crm/activities",
  );
  return (
    <>
      <PageHeader title={t("Шаги")} subtitle={t("Что сделать по клиентам и что уже сделано")} breadcrumbs={crmCrumbs(t, { label: t("Шаги") })} />
      <PageBody>
        <ActivitiesView data={data} form={form} view={view} />
      </PageBody>
    </>
  );
}

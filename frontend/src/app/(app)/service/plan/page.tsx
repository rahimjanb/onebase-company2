import { requireService, serviceCrumbs } from "@/components/service/guard";
import { ServicePlanView } from "@/components/service/ServicePlan";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import type { ServicePlan } from "@/lib/service";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Плановое ТО · Сервис · OneBase") };
}

/** «Сервис → Плановое ТО»: когда обслуживать оборудование клиентов, заявки на ТО. */
export default async function ServicePlanPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const options = await requireService("/service/plan");
  const t = await getT();
  const sp = await searchParams;
  const data = await apiGet<ServicePlan>(`/api/service/plan${qs({ q: one(sp, "q"), state: one(sp, "state"), manufacturer: one(sp, "manufacturer") })}`, "/service/plan");
  return (
    <>
      <PageHeader title={t("Плановое ТО")} subtitle={t("Следующее обслуживание оборудования клиентов по интервалу")} breadcrumbs={serviceCrumbs(t, { label: t("Плановое ТО") })} />
      <PageBody>
        <ServicePlanView data={data} options={options} />
      </PageBody>
    </>
  );
}

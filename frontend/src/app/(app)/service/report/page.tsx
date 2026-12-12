import { requireService, serviceCrumbs } from "@/components/service/guard";
import { ServiceReportView } from "@/components/service/ServicePlan";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import type { ServiceReport } from "@/lib/service";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Загрузка инженеров · Сервис · OneBase") };
}

/** «Сервис → Инженеры»: выезды, часы, работы и выполненные заявки за период (по умолчанию — текущий месяц). */
export default async function ServiceReportPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  await requireService("/service/report");
  const t = await getT();
  const sp = await searchParams;
  const data = await apiGet<ServiceReport>(`/api/service/report${qs({ from: one(sp, "from"), to: one(sp, "to") })}`, "/service/report");
  return (
    <>
      <PageHeader title={t("Загрузка инженеров")} subtitle={t("Выезды, часы и работы за период")} breadcrumbs={serviceCrumbs(t, { label: t("Инженеры") })} />
      <PageBody>
        <ServiceReportView data={data} />
      </PageBody>
    </>
  );
}

import { requireService, serviceCrumbs } from "@/components/service/guard";
import { ServiceListView } from "@/components/service/ServiceTickets";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import type { ServicePage } from "@/lib/service";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Сервис · OneBase") };
}

/** «Сервис → Заявки»: заявки клиентов по оборудованию; без отбора статуса — открытые. */
export default async function ServicePage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const options = await requireService("/service");
  const t = await getT();
  const sp = await searchParams;
  const query = {
    ...Object.fromEntries(["q", "kind", "priority", "engineer", "overdue", "sort", "desc", "page"].map((k) => [k, one(sp, k)])),
    status: one(sp, "status") ?? "open",
  };
  const data = await apiGet<ServicePage>(`/api/service/tickets${qs(query)}`, "/service");
  return (
    <>
      <PageHeader title={t("Сервис")} subtitle={t("Заявки клиентов: ремонт, ТО, гарантия, пусконаладка")} breadcrumbs={serviceCrumbs(t)} />
      <PageBody>
        <ServiceListView data={data} options={options} />
      </PageBody>
    </>
  );
}

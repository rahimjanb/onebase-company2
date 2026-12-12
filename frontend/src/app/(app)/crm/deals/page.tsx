import { DealsView, NewDealButton } from "@/components/crm/CrmLists";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type ClientRow, type DealRow, type Page } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Сделки · CRM · OneBase") };
}

/** «CRM → Сделки»: воронка по этапам (перенос карточек) или таблица с отборами. */
export default async function DealsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/deals");
  const t = await getT();
  const sp = await searchParams;
  const board = one(sp, "view") !== "table";
  const keys = ["q", "manager", "direction", "client", "mine", "year", "sort", "desc", "page"];
  const filters = Object.fromEntries(keys.map((k) => [k, one(sp, k)]));
  const [data, clients] = await Promise.all([
    apiGet<Page<DealRow>>(`/api/crm/deals${qs({ ...filters, stage: board ? "board" : one(sp, "stage"), pageSize: board ? 500 : 100 })}`, "/crm/deals"),
    apiGet<Page<ClientRow>>(`/api/crm/clients${qs({ pageSize: 500 })}`, "/crm/deals"),
  ]);
  return (
    <>
      <PageHeader title={t("Сделки")} subtitle={t("Воронка продаж: от лида до монтажа и запуска")} breadcrumbs={crmCrumbs(t, { label: t("Сделки") })}
        actions={<NewDealButton form={form} clients={clients.items.map((c) => ({ id: c.id, name: c.name }))} />} />
      <PageBody>
        <DealsView data={data} form={form} board={board} />
      </PageBody>
    </>
  );
}

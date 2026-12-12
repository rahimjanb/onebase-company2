import { EquipmentView } from "@/components/crm/CrmLists";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type EquipmentRow, type Page } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Оборудование у клиентов · CRM · OneBase") };
}

/** «CRM → Оборудование»: установленная база у клиентов — гарантия и обслуживание. */
export default async function EquipmentPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/equipment");
  const t = await getT();
  const sp = await searchParams;
  const keys = ["q", "manufacturer", "warranty", "inUse", "page"];
  const data = await apiGet<Page<EquipmentRow>>(`/api/crm/equipment${qs({ ...Object.fromEntries(keys.map((k) => [k, one(sp, k)])), pageSize: 100 })}`, "/crm/equipment");
  return (
    <>
      <PageHeader title={t("Оборудование у клиентов")} subtitle={t("Установленная база: гарантия и обслуживание")} breadcrumbs={crmCrumbs(t, { label: t("Оборудование") })} />
      <PageBody>
        <EquipmentView data={data} form={form} />
      </PageBody>
    </>
  );
}

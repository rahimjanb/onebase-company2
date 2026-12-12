import { LotsView } from "@/components/crm/CrmTrade";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";
import type { LotPage } from "@/lib/trade";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Партии сырья · CRM · OneBase") };
}

/** «CRM → Партии сырья»: договор на сырьё, фуры, остаток на складе, продажи и долги покупателей. */
export default async function LotsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/lots");
  const t = await getT();
  const sp = await searchParams;
  const keys = ["q", "status", "direction", "page"];
  const data = await apiGet<LotPage>(`/api/crm/lots${qs({ ...Object.fromEntries(keys.map((k) => [k, one(sp, k)])), pageSize: 100 })}`, "/crm/lots");
  return (
    <>
      <PageHeader title={t("Партии сырья")} subtitle={t("Сколько в пути и на складе, себестоимость килограмма, кому продано и кто должен")}
        breadcrumbs={crmCrumbs(t, { label: t("Партии сырья") })} />
      <PageBody>
        <LotsView data={data} form={form} />
      </PageBody>
    </>
  );
}

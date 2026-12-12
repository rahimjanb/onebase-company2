import { ShipmentsView } from "@/components/crm/CrmTrade";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type DealCard, type Ref } from "@/lib/crm";
import { apiGet, apiGetOrNull } from "@/lib/server-api";
import { qs } from "@/lib/tasks";
import type { ShipmentPage } from "@/lib/trade";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("ВЭД · CRM · OneBase") };
}

/** «CRM → ВЭД»: поставки оборудования по сделкам — заказ у завода, путь, таможня, доставка, затраты. */
export default async function ShipmentsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  await requireCrm("/crm/shipments");
  const t = await getT();
  const sp = await searchParams;
  // Отбор по сделке (переход из карточки сделки): название — из найденных поставок, иначе из сделки.
  const dealId = one(sp, "deal")?.match(/^[0-9a-f-]{36}$/i) ? one(sp, "deal") : undefined;
  const keys = ["q", "stage", "late", "mine", "page"];
  const data = await apiGet<ShipmentPage>(`/api/crm/shipments${qs({ ...Object.fromEntries(keys.map((k) => [k, one(sp, k)])), deal: dealId, pageSize: 100 })}`, "/crm/shipments");
  let deal: Ref | null = null;
  if (dealId) {
    const found = data.items.find((s) => s.deal.id === dealId)?.deal;
    deal = found ?? (await apiGetOrNull<DealCard>(`/api/crm/deals/${dealId}`, "/crm/shipments").then((d) => (d ? { id: d.id, name: d.title } : null)));
  }
  return (
    <>
      <PageHeader title={t("ВЭД: поставки оборудования")} subtitle={t("Где груз по каждой сделке, что опаздывает и во что обходится доставка")}
        breadcrumbs={crmCrumbs(t, { label: t("ВЭД") })} />
      <PageBody>
        <ShipmentsView data={data} deal={deal} />
      </PageBody>
    </>
  );
}

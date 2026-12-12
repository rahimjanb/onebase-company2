import { notFound } from "next/navigation";
import { ShipmentCardView } from "@/components/crm/CrmTrade";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGetOrNull } from "@/lib/server-api";
import type { ShipmentCard } from "@/lib/trade";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Поставка · CRM · OneBase") };
}

/** Карточка поставки: этапы с датами, документы, затраты, себестоимость и маржа сделки. */
export default async function ShipmentPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const path = `/crm/shipments/${id}`;
  await requireCrm(path);
  const t = await getT();
  const data = /^[0-9a-f-]{36}$/i.test(id) ? await apiGetOrNull<ShipmentCard>(`/api/crm/shipments/${id}`, path) : null;
  if (!data) notFound();
  const s = data.shipment;
  return (
    <>
      <PageHeader title={s.title} subtitle={`${s.deal.name} · ${s.client.name}`} back="/crm/shipments" backLabel={t("ВЭД")}
        breadcrumbs={crmCrumbs(t, { label: t("ВЭД"), href: "/crm/shipments" }, { label: s.title })} />
      <PageBody>
        <ShipmentCardView data={data} />
      </PageBody>
    </>
  );
}

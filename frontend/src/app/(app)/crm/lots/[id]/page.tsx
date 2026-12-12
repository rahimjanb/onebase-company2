import { notFound } from "next/navigation";
import { LotCardView } from "@/components/crm/CrmTrade";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGetOrNull } from "@/lib/server-api";
import { lotNumber, type LotCard } from "@/lib/trade";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Партия · CRM · OneBase") };
}

/** Карточка партии сырья: вес по договору и фурам, остаток, себестоимость кг, продажи и долги. */
export default async function LotPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const path = `/crm/lots/${id}`;
  const form = await requireCrm(path);
  const t = await getT();
  const data = /^[0-9a-f-]{36}$/i.test(id) ? await apiGetOrNull<LotCard>(`/api/crm/lots/${id}`, path) : null;
  if (!data) notFound();
  const l = data.lot;
  const title = `${t("Партия {n}", { n: lotNumber(l.number) })} · ${l.product}`;
  return (
    <>
      <PageHeader title={title} subtitle={[l.supplier, l.country, l.contractNumber && t("договор {n}", { n: l.contractNumber })].filter(Boolean).join(" · ") || undefined}
        back="/crm/lots" backLabel={t("Партии сырья")}
        breadcrumbs={crmCrumbs(t, { label: t("Партии сырья"), href: "/crm/lots" }, { label: lotNumber(l.number) })} />
      <PageBody>
        <LotCardView data={data} form={form} />
      </PageBody>
    </>
  );
}

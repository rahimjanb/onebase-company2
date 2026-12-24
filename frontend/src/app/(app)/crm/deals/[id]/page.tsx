import { notFound } from "next/navigation";
import { DealCardView } from "@/components/crm/CrmCards";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { DealCard } from "@/lib/crm";
import type { DealQuotes } from "@/lib/quotes";
import { apiGetOrNull } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Сделка · CRM · OneBase") };
}

/** Карточка сделки: этап, суммы и комиссия, даты договора и исполнения, график платежей, КП по сделке, история (с событиями КП). */
export default async function DealPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const path = `/crm/deals/${id}`;
  const form = await requireCrm(path);
  const t = await getT();
  const valid = /^[0-9a-f-]{36}$/i.test(id);
  const [deal, quotes] = valid
    ? await Promise.all([apiGetOrNull<DealCard>(`/api/crm/deals/${id}`, path), apiGetOrNull<DealQuotes>(`/api/crm/deals/${id}/quotes`, path)])
    : [null, null];
  if (!deal) notFound();
  return (
    <>
      <PageHeader title={deal.title} back="/crm/deals" backLabel={t("Сделки")}
        breadcrumbs={crmCrumbs(t, { label: t("Сделки"), href: "/crm/deals" }, { label: deal.title })} />
      <PageBody>
        <DealCardView deal={deal} form={form} quotes={quotes} />
      </PageBody>
    </>
  );
}

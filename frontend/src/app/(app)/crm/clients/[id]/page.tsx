import { notFound } from "next/navigation";
import { ClientCardView } from "@/components/crm/CrmCards";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { ClientCard } from "@/lib/crm";
import { apiGetOrNull } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Клиент · CRM · OneBase") };
}

/** Карточка клиента: реквизиты, шаги, сделки, контакты, оборудование, история. */
export default async function ClientPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const path = `/crm/clients/${id}`;
  const form = await requireCrm(path);
  const t = await getT();
  const client = /^[0-9a-f-]{36}$/i.test(id) ? await apiGetOrNull<ClientCard>(`/api/crm/clients/${id}`, path) : null;
  if (!client) notFound();
  return (
    <>
      <PageHeader title={client.name} subtitle={client.legalName ?? undefined} back="/crm/clients" backLabel={t("Клиенты")}
        breadcrumbs={crmCrumbs(t, { label: t("Клиенты"), href: "/crm/clients" }, { label: client.name })} />
      <PageBody>
        <ClientCardView client={client} form={form} />
      </PageBody>
    </>
  );
}

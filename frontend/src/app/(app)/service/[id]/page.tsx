import { requireService, serviceCrumbs } from "@/components/service/guard";
import { ServiceTicketView } from "@/components/service/ServiceTicket";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { ticketNumber, type ServiceCard } from "@/lib/service";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Заявка · Сервис · OneBase") };
}

/** Карточка сервисной заявки: клиент и оборудование, выезды, запчасти, закрытие. */
export default async function ServiceTicketPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const options = await requireService(`/service/${id}`);
  const t = await getT();
  const data = await apiGet<ServiceCard>(`/api/service/tickets/${id}`, `/service/${id}`);
  const number = ticketNumber(data.ticket.number);
  return (
    <>
      <PageHeader title={`${number} · ${data.ticket.title}`} subtitle={data.client.name} breadcrumbs={serviceCrumbs(t, { label: t("Заявки"), href: "/service" }, { label: number })} />
      <PageBody>
        <ServiceTicketView data={data} options={options} />
      </PageBody>
    </>
  );
}

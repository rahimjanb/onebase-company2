import { notFound } from "next/navigation";
import { QuoteEditor } from "@/components/crm/CrmQuotes";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { longDate, type Quote, type QuoteDraft } from "@/lib/quotes";
import { one } from "@/lib/crm";
import { apiGet, apiGetOrNull } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("КП · CRM · OneBase") };
}

/** КП: id — карточка и правка; new — новое КП (client — клиент из карточки). */
export default async function QuotePage({ params, searchParams }: { params: Promise<{ id: string }>; searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { id } = await params;
  const sp = await searchParams;
  const path = `/crm/quotes/${id}`;
  await requireCrm(path);
  const t = await getT();
  const crumbs = (label: string) => crmCrumbs(t, { label: t("КП"), href: "/crm/quotes" }, { label });
  if (id === "new") {
    const client = one(sp, "client");
    const draft = await apiGet<QuoteDraft>(`/api/crm/quotes/draft${client && /^[0-9a-f-]{36}$/i.test(client) ? `?client=${client}` : ""}`, path);
    return (
      <>
        <PageHeader title={t("Новое КП")} subtitle={t("Номер {n} от {date}", { n: draft.number, date: longDate(draft.date) })} back="/crm/quotes" backLabel={t("КП")}
          breadcrumbs={crumbs(t("Новое КП"))} />
        <PageBody>
          <QuoteEditor quote={null} draft={draft} />
        </PageBody>
      </>
    );
  }
  const quote = /^[0-9a-f-]{36}$/i.test(id) ? await apiGetOrNull<Quote>(`/api/crm/quotes/${id}`, path) : null;
  if (!quote) notFound();
  const title = t("КП № {n}", { n: quote.number });
  return (
    <>
      <PageHeader title={title} subtitle={`${quote.client.name} · ${longDate(quote.date)}`} back="/crm/quotes" backLabel={t("КП")} breadcrumbs={crumbs(title)} />
      <PageBody>
        <QuoteEditor quote={quote} draft={null} />
      </PageBody>
    </>
  );
}

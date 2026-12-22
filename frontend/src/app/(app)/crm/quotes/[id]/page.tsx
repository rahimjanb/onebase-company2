import { notFound } from "next/navigation";
import { requireCrm } from "@/components/crm/guard";
import { QuoteScreen } from "@/components/crm/quote/QuoteScreen";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import type { Quote, QuoteDraft } from "@/lib/quotes";
import { apiGet, apiGetOrNull } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("КП · CRM · OneBase") };
}

/**
 * КП: new — новое КП (client — клиент из карточки, equipment — его единица оборудования), id — правка и просмотр. Шапка — своя (ТЗ «Новое КП»): верхняя строка приложения и
 * навигация CRM не меняются. Загрузка — loading.tsx рядом.
 */
export default async function QuotePage({ params, searchParams }: { params: Promise<{ id: string }>; searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { id } = await params;
  const sp = await searchParams;
  const path = `/crm/quotes/${id}`;
  await requireCrm(path);
  if (id === "new") {
    const client = one(sp, "client");
    const draft = await apiGet<QuoteDraft>(`/api/crm/quotes/draft${client && /^[0-9a-f-]{36}$/i.test(client) ? `?client=${client}` : ""}`, path);
    const equipment = one(sp, "equipment");
    return <QuoteScreen quote={null} draft={draft} unit={equipment && /^[0-9a-f-]{36}$/i.test(equipment) ? equipment : null} />;
  }
  const quote = /^[0-9a-f-]{36}$/i.test(id) ? await apiGetOrNull<Quote>(`/api/crm/quotes/${id}`, path) : null;
  if (!quote) notFound();
  return <QuoteScreen key={quote.id} quote={quote} draft={null} />;
}

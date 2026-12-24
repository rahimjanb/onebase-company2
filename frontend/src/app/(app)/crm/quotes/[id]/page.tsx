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
 * КП: new — новое КП (client — клиент из карточки, equipment — его единица оборудования, deal — сделка клиента), id — правка и просмотр. Шапка — своя (ТЗ «Новое КП»): верхняя строка приложения и
 * навигация CRM не меняются. Загрузка — loading.tsx рядом.
 */
export default async function QuotePage({ params, searchParams }: { params: Promise<{ id: string }>; searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { id } = await params;
  const sp = await searchParams;
  const path = `/crm/quotes/${id}`;
  await requireCrm(path);
  if (id === "new") {
    const client = one(sp, "client");
    const deal = one(sp, "deal");
    const guid = (v: string | undefined | null) => !!v && /^[0-9a-f-]{36}$/i.test(v);
    // deal — новое КП из карточки сделки: сделка того же клиента сразу в КП (сервер проверит, что клиент тот же).
    const query = guid(client) ? `?client=${client}${guid(deal) ? `&deal=${deal}` : ""}` : "";
    const draft = await apiGet<QuoteDraft>(`/api/crm/quotes/draft${query}`, path);
    const equipment = one(sp, "equipment");
    return <QuoteScreen quote={null} draft={draft} unit={equipment && /^[0-9a-f-]{36}$/i.test(equipment) ? equipment : null} />;
  }
  const quote = /^[0-9a-f-]{36}$/i.test(id) ? await apiGetOrNull<Quote>(`/api/crm/quotes/${id}`, path) : null;
  if (!quote) notFound();
  return <QuoteScreen key={quote.id} quote={quote} draft={null} />;
}

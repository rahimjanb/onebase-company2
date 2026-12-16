import Link from "next/link";
import { Plus } from "lucide-react";
import { primary } from "@/components/crm/CrmKit";
import { QuotesView } from "@/components/crm/CrmQuotes";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type Page } from "@/lib/crm";
import type { QuoteRow } from "@/lib/quotes";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("КП · CRM · OneBase") };
}

/** «CRM → КП»: коммерческие предложения клиентам — поиск, статус, менеджер, свои. */
export default async function QuotesPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/quotes");
  const t = await getT();
  const sp = await searchParams;
  const pick = (keys: string[]) => Object.fromEntries(keys.map((k) => [k, one(sp, k)]));
  const data = await apiGet<Page<QuoteRow>>(`/api/crm/quotes${qs({ ...pick(["q", "client", "status", "manager", "mine", "page"]), pageSize: 50 })}`, "/crm/quotes");
  const client = one(sp, "client");
  return (
    <>
      <PageHeader title={t("Коммерческие предложения")} subtitle={t("КП клиентам: цены по марже, НДС, PDF для клиента")} breadcrumbs={crmCrumbs(t, { label: t("КП") })}
        actions={
          <Link href={client ? `/crm/quotes/new?client=${client}` : "/crm/quotes/new"} className={primary}>
            <Plus className="size-4" aria-hidden /> {t("Новое КП")}
          </Link>
        } />
      <PageBody>
        <QuotesView data={data} form={form} />
      </PageBody>
    </>
  );
}

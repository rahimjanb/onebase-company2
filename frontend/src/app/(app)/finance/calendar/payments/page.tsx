import { PaymentsView } from "@/components/finance/FinancePlanViews";
import { FinancePage } from "@/components/finance/FinancePage";
import { requireFinance } from "@/components/finance/guard";
import { getT } from "@/i18n/server";
import { one, type SearchParams } from "@/lib/finance";
import type { PlannedPage, PlanOptions } from "@/lib/financePlan";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Плановые платежи · Финансы · OneBase") };
}

/** «Платёжный календарь → Плановые платежи»: проформы поставщиков, налоги, зарплата, аренда. */
export default async function Page({ searchParams }: { searchParams: Promise<SearchParams> }) {
  await requireFinance();
  const t = await getT();
  const sp = await searchParams;
  const path = "/finance/calendar/payments";
  const query = { status: one(sp, "status"), flow: one(sp, "flow"), from: one(sp, "from"), to: one(sp, "to"), page: one(sp, "page") };
  const [data, options] = await Promise.all([apiGet<PlannedPage>(`/api/finance/plan/payments${qs(query)}`, path), apiGet<PlanOptions>("/api/finance/plan/options", path)]);
  return (
    <FinancePage title="Плановые платежи" subtitle="То, чего нет в сделках и кредитах: проформы, налоги, зарплата, аренда" filters={false}
      crumbs={[{ label: t("Платёжный календарь"), href: "/finance/calendar" }]}>
      <PaymentsView data={data} options={options} />
    </FinancePage>
  );
}

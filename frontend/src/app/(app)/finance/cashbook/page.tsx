import { CashbookView } from "@/components/finance/FinancePlanBooks";
import { FinancePage } from "@/components/finance/FinancePage";
import { requireFinance } from "@/components/finance/guard";
import { getT } from "@/i18n/server";
import { one, type SearchParams } from "@/lib/finance";
import type { CashExpensePage, PlanOptions } from "@/lib/financePlan";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Наличные · Финансы · OneBase") };
}

/** «Финансы → Наличные»: расходы наличными вне 1С. */
export default async function Page({ searchParams }: { searchParams: Promise<SearchParams> }) {
  await requireFinance();
  const sp = await searchParams;
  const path = "/finance/cashbook";
  const query = { q: one(sp, "q"), category: one(sp, "category"), direction: one(sp, "direction"), from: one(sp, "from"), to: one(sp, "to"), page: one(sp, "page") };
  const [data, options] = await Promise.all([apiGet<CashExpensePage>(`/api/finance/plan/cash${qs(query)}`, path), apiGet<PlanOptions>("/api/finance/plan/options", path)]);
  return (
    <FinancePage title="Наличные" subtitle="Расходы наличными, которых нет в 1С: учитываются в P&L направлений и бюджете" filters={false}>
      <CashbookView data={data} options={options} />
    </FinancePage>
  );
}

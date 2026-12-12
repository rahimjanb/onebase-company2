import { BudgetPlanView } from "@/components/finance/FinancePlanBooks";
import { FinancePage } from "@/components/finance/FinancePage";
import { requireFinance } from "@/components/finance/guard";
import { getT } from "@/i18n/server";
import { one, type SearchParams } from "@/lib/finance";
import type { BudgetView } from "@/lib/financePlan";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Бюджет · Финансы · OneBase") };
}

/** «Финансы → Бюджет»: план по статьям на год по месяцам и факт из 1С рядом. */
export default async function Page({ searchParams }: { searchParams: Promise<SearchParams> }) {
  await requireFinance();
  const sp = await searchParams;
  const year = Number(one(sp, "year"));
  const data = await apiGet<BudgetView>(`/api/finance/plan/budget${qs({ year: Number.isInteger(year) && year > 0 ? year : undefined, organization: one(sp, "organization") })}`, "/finance/budget");
  return (
    <FinancePage title="Бюджет" subtitle="План по статьям доходов и расходов и факт из 1С по месяцам" filters={false}>
      <BudgetPlanView data={data} />
    </FinancePage>
  );
}

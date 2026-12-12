import { LoansView } from "@/components/finance/FinancePlanBooks";
import { FinancePage } from "@/components/finance/FinancePage";
import { requireFinance } from "@/components/finance/guard";
import { getT } from "@/i18n/server";
import type { LoanList, PlanOptions } from "@/lib/financePlan";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Кредиты · Финансы · OneBase") };
}

/** «Финансы → Кредиты»: кредиты, займы и лизинг с графиком платежей. */
export default async function Page() {
  await requireFinance();
  const path = "/finance/loans";
  const [data, options] = await Promise.all([apiGet<LoanList>("/api/finance/plan/loans", path), apiGet<PlanOptions>("/api/finance/plan/options", path)]);
  return (
    <FinancePage title="Кредиты" subtitle="Кредиты, займы и лизинг: остаток долга, график, ближайшие платежи" filters={false}>
      <LoansView data={data} options={options} />
    </FinancePage>
  );
}

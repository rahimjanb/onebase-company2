import { LoanCardView } from "@/components/finance/FinancePlanBooks";
import { FinancePage } from "@/components/finance/FinancePage";
import { requireFinance } from "@/components/finance/guard";
import { getT } from "@/i18n/server";
import type { LoanCard, PlanOptions } from "@/lib/financePlan";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Кредит · Финансы · OneBase") };
}

/** Карточка кредита: условия, график платежей, оплаты. */
export default async function Page({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  await requireFinance();
  const t = await getT();
  const path = `/finance/loans/${id}`;
  const [data, options] = await Promise.all([apiGet<LoanCard>(`/api/finance/plan/loans/${id}`, path), apiGet<PlanOptions>("/api/finance/plan/options", path)]);
  const subtitle = [data.loan.contractNumber, `${data.loan.startDate.split("-").reverse().join(".")} — ${data.loan.endDate.split("-").reverse().join(".")}`].filter(Boolean).join(" · ");
  return (
    <FinancePage title={data.loan.lender} subtitle={subtitle} filters={false} crumbs={[{ label: t("Кредиты"), href: "/finance/loans" }]}>
      <LoanCardView data={data} options={options} />
    </FinancePage>
  );
}

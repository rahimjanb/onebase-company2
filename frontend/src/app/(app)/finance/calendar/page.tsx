import { CalendarView } from "@/components/finance/FinancePlanViews";
import { FinancePage } from "@/components/finance/FinancePage";
import { requireFinance } from "@/components/finance/guard";
import { getT } from "@/i18n/server";
import { one, type SearchParams } from "@/lib/finance";
import type { PaymentCalendar, PlanOptions } from "@/lib/financePlan";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Платёжный календарь · Финансы · OneBase") };
}

/** «Финансы → Платёжный календарь»: деньги по 1С, поступления и выплаты по неделям, остаток на конец недели. */
export default async function Page({ searchParams }: { searchParams: Promise<SearchParams> }) {
  await requireFinance();
  const sp = await searchParams;
  const path = "/finance/calendar";
  const weeks = Number(one(sp, "weeks") ?? 8);
  const [data, options] = await Promise.all([
    apiGet<PaymentCalendar>(`/api/finance/plan/calendar${qs({ weeks: Number.isFinite(weeks) ? weeks : 8, from: one(sp, "from") })}`, path),
    apiGet<PlanOptions>("/api/finance/plan/options", path),
  ]);
  return (
    <FinancePage title="Платёжный календарь" subtitle="Оплаты по сделкам, долги клиентов, плановые платежи и кредиты — по неделям" filters={false}>
      <CalendarView data={data} options={options} />
    </FinancePage>
  );
}

import { DirectionsView } from "@/components/finance/FinancePlanViews";
import { FinancePage } from "@/components/finance/FinancePage";
import { financeContext, requireFinance } from "@/components/finance/guard";
import { getT } from "@/i18n/server";
import type { SearchParams } from "@/lib/finance";
import type { DirectionPnl, PlanOptions } from "@/lib/financePlan";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Направления · Финансы · OneBase") };
}

/** «Финансы → Направления»: P&L по направлениям бизнеса — выручка и себестоимость 1С по группам номенклатуры, наличные расходы. */
export default async function Page({ searchParams }: { searchParams: Promise<SearchParams> }) {
  await requireFinance();
  const sp = await searchParams;
  const path = "/finance/directions";
  const ctx = await financeContext(sp, path);
  const [data, options] = await Promise.all([
    apiGet<DirectionPnl>(`/api/finance/plan/directions${qs({ organization: ctx.organization, from: ctx.from, to: ctx.to })}`, path),
    apiGet<PlanOptions>("/api/finance/plan/options", path),
  ]);
  return (
    <FinancePage title="Направления" subtitle="Выручка, себестоимость и валовая прибыль по направлениям бизнеса" ctx={ctx}>
      <DirectionsView data={data} options={options} />
    </FinancePage>
  );
}

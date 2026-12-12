import { PlanGroupsView } from "@/components/finance/FinancePlanViews";
import { FinancePage } from "@/components/finance/FinancePage";
import { requireFinance } from "@/components/finance/guard";
import { getT } from "@/i18n/server";
import type { PlanGroup, PlanOptions } from "@/lib/financePlan";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Группы 1С и направления · Финансы · OneBase") };
}

/** «Направления → Группы 1С»: группы номенклатуры 1С и направления бизнеса для P&L по направлениям. */
export default async function Page() {
  await requireFinance();
  const t = await getT();
  const path = "/finance/directions/groups";
  const [groups, options] = await Promise.all([apiGet<PlanGroup[]>("/api/finance/plan/groups", path), apiGet<PlanOptions>("/api/finance/plan/options", path)]);
  return (
    <FinancePage title="Группы 1С и направления" subtitle="Какая группа номенклатуры к какому направлению относится" filters={false}
      crumbs={[{ label: t("Направления"), href: "/finance/directions" }]}>
      <PlanGroupsView groups={groups} options={options} />
    </FinancePage>
  );
}

import { FinanceView } from "@/components/requests/process/FinanceView";
import { requireRequests } from "@/components/requests/RequestListPage";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { financeQuery, type ProcurementFinance } from "@/lib/procurement-payments";
import type { ProcessFilters } from "@/lib/procurement-process";
import { apiGet, apiTry } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Финансы закупок · OneBase") };
}

type Search = { from?: string; to?: string; typeId?: string; clientId?: string; supplierId?: string; overdue?: string; cn?: string; sn?: string };

/**
 * «Финансы закупок» (право «Закупки: финансы» или «Финансы: план»): по заявкам по типам за период — закупка, себестоимость, продажа,
 * разница и валовая прибыль, предоплаты, оплачено, не оплачено, просрочено, ожидается; просроченные и ближайшие платежи. Без права —
 * страница «Нет доступа» (решает API).
 */
export default async function ProcurementFinancePage({ searchParams }: { searchParams: Promise<Search> }) {
  await requireRequests();
  const t = await getT();
  const params = await searchParams;
  const [data, filters] = await Promise.all([
    apiGet<ProcurementFinance>(`/api/procurement/process/finance${financeQuery(params)}`, "/requests/finance"),
    apiTry<ProcessFilters>("/api/procurement/process/filters"),
  ]);
  return (
    <>
      <PageHeader
        title={t("Финансы закупок")}
        subtitle={t("Закупка, продажа, предоплаты и оплаты по заявкам по типам — в сумах")}
        breadcrumbs={[{ label: "OneBase", href: "/" }, { label: t("Заявки"), href: "/requests" }, { label: t("Финансы закупок") }]}
      />
      <PageBody>
        <FinanceView data={data} types={filters?.types ?? []} />
      </PageBody>
    </>
  );
}

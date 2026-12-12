import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { NewSaleButtons, ReceiptsView, ReconcileView, SalesJournalView, SalesOverviewView, SalesTabs } from "@/components/crm/CrmSales";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type ReceiptPage, type ReconcileReport, type SalePage, type SalesOverview } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Продажи · CRM · OneBase") };
}

/**
 * «CRM → Продажи»: продажи расходников — сводка за период, журнал отгрузок, оплаты клиентов, сверка с реализациями 1С (руководителю).
 * Вкладка — в адресе (view).
 */
export default async function SalesPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/sales");
  const t = await getT();
  const sp = await searchParams;
  const asked = one(sp, "view") ?? "overview";
  const view = ["overview", "journal", "receipts", "reconcile"].includes(asked) && (asked !== "reconcile" || form.manages) ? asked : "overview";
  const pick = (keys: string[]) => Object.fromEntries(keys.map((k) => [k, one(sp, k)]));
  const path = "/crm/sales";
  let body: React.ReactNode;
  if (view === "journal") {
    const data = await apiGet<SalePage>(`/api/crm/sales${qs({ ...pick(["q", "client", "direction", "manager", "mine", "from", "to", "pay", "page"]), pageSize: 100 })}`, path);
    body = <SalesJournalView data={data} form={form} />;
  } else if (view === "receipts") {
    const data = await apiGet<ReceiptPage>(`/api/crm/receipts${qs({ ...pick(["q", "client", "direction", "manager", "mine", "method", "from", "to", "page"]), pageSize: 100 })}`, path);
    body = <ReceiptsView data={data} form={form} />;
  } else if (view === "reconcile") {
    const data = await apiGet<ReconcileReport>(`/api/crm/sales/reconcile${qs(pick(["month", "direction", "item"]))}`, path);
    body = <ReconcileView data={data} form={form} />;
  } else {
    const data = await apiGet<SalesOverview>(`/api/crm/sales/overview${qs(pick(["from", "to"]))}`, path);
    body = <SalesOverviewView data={data} />;
  }
  return (
    <>
      <PageHeader title={t("Продажи")} subtitle={t("Отгрузки расходников, оплаты клиентов и сверка с 1С")} breadcrumbs={crmCrumbs(t, { label: t("Продажи") })}
        actions={<NewSaleButtons form={form} />} />
      <PageBody>
        <SalesTabs view={view} manages={form.manages} />
        {body}
      </PageBody>
    </>
  );
}

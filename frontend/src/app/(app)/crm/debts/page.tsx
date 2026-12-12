import { DebtsView, NewSaleButtons } from "@/components/crm/CrmSales";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type DebtReport } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Долги клиентов · CRM · OneBase") };
}

/** «CRM → Долги»: долги клиентов по журналу продаж на сегодня — просрочка по срокам оплаты, авансы. */
export default async function DebtsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/debts");
  const t = await getT();
  const sp = await searchParams;
  const sort = one(sp, "sort");
  const query = { ...Object.fromEntries(["q", "direction", "manager", "mine", "overdue"].map((k) => [k, one(sp, k)])), sort, desc: sort === "client" ? "false" : undefined };
  const data = await apiGet<DebtReport>(`/api/crm/debts${qs(query)}`, "/crm/debts");
  return (
    <>
      <PageHeader title={t("Долги клиентов")} subtitle={t("Долг и просрочка оплаты отгрузок на сегодня")} breadcrumbs={crmCrumbs(t, { label: t("Долги") })}
        actions={<NewSaleButtons form={form} />} />
      <PageBody>
        <DebtsView data={data} form={form} />
      </PageBody>
    </>
  );
}

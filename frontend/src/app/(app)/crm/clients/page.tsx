import { ClientsView, NewClientButton } from "@/components/crm/CrmLists";
import { crmCrumbs, requireCrm } from "@/components/crm/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type ClientRow, type Page } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Клиенты · CRM · OneBase") };
}

/** «CRM → Клиенты»: список с отборами, следующий шаг и просрочка, новый клиент. */
export default async function ClientsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/clients");
  const t = await getT();
  const sp = await searchParams;
  const keys = ["q", "status", "manager", "segment", "region", "direction", "mine", "archived", "sort", "desc", "page"];
  const data = await apiGet<Page<ClientRow>>(`/api/crm/clients${qs({ ...Object.fromEntries(keys.map((k) => [k, one(sp, k)])), pageSize: 100 })}`, "/crm/clients");
  return (
    <>
      <PageHeader title={t("Клиенты")} subtitle={t("Компании, с которыми работаем и которых ведём")} breadcrumbs={crmCrumbs(t, { label: t("Клиенты") })}
        actions={<NewClientButton form={form} />} />
      <PageBody>
        <ClientsView data={data} form={form} />
      </PageBody>
    </>
  );
}

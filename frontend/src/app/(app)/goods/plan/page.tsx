import { GoodsPlanView } from "@/components/goods/GoodsPlan";
import { goodsCrumbs, requireGoods } from "@/components/goods/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import type { GoodsPlan } from "@/lib/goods";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("План закупок · Товары · OneBase") };
}

/** «Товары → План закупок»: что и сколько заказать у поставщиков, чтобы хватило на горизонт с учётом срока поставки. */
export default async function GoodsPlanPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { options } = await requireGoods("/goods/plan");
  const t = await getT();
  const sp = await searchParams;
  const query = Object.fromEntries(["q", "horizon", "months", "direction", "wear"].map((k) => [k, one(sp, k)]));
  const plan = await apiGet<GoodsPlan>(`/api/goods/plan${qs(query)}`, "/goods/plan");
  return (
    <>
      <PageHeader title={t("План закупок")} subtitle={t("Что и сколько заказать у поставщиков")} breadcrumbs={goodsCrumbs(t, { label: t("План закупок") })} />
      <PageBody>
        <GoodsPlanView plan={plan} options={options} />
      </PageBody>
    </>
  );
}

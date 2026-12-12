import { GoodsImportButton, GoodsStockView } from "@/components/goods/GoodsStock";
import { goodsCrumbs, requireGoods } from "@/components/goods/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import type { GoodsPage } from "@/lib/goods";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Товары · OneBase") };
}

/** «Товары → Остатки»: остатки по 1С, расход, сколько хватит, когда заказать, залежавшиеся позиции; карточка товара — ?item=. */
export default async function GoodsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { options, manages } = await requireGoods("/goods");
  const t = await getT();
  const sp = await searchParams;
  const sort = one(sp, "sort");
  const query = {
    ...Object.fromEntries(["q", "status", "direction", "warehouse", "months", "wear", "page"].map((k) => [k, one(sp, k)])),
    sort,
    desc: sort === "value" || sort === "sold" || sort === "lastSale" ? "true" : undefined,
  };
  const data = await apiGet<GoodsPage>(`/api/goods${qs(query)}`, "/goods");
  return (
    <>
      <PageHeader title={t("Товары")} subtitle={t("Остатки по 1С, сколько хватит и когда заказать")} breadcrumbs={goodsCrumbs(t)}
        actions={manages ? <GoodsImportButton /> : undefined} />
      <PageBody>
        <GoodsStockView data={data} options={options} manages={manages} />
      </PageBody>
    </>
  );
}

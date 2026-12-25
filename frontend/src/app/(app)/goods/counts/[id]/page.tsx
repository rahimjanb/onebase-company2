import { GoodsCountView } from "@/components/goods/GoodsCounts";
import { goodsCrumbs, requireGoods } from "@/components/goods/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { dateLabel } from "@/lib/crm";
import { countStatusLabels, goodsCountsHref, type GoodsCountCard } from "@/lib/goods";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Пересчёт склада · Товары · OneBase") };
}

/** Пересчёт склада: ввод фактических остатков, расхождения с 1С, проведение. */
export default async function GoodsCountPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const { counts, manages } = await requireGoods(`/goods/counts/${id}`);
  const t = await getT();
  const data = await apiGet<GoodsCountCard>(`/api/goods/counts/${id}`, `/goods/counts/${id}`);
  const title = t("Пересчёт на {date}", { date: dateLabel(data.count.date) });
  return (
    <>
      <PageHeader title={title} subtitle={[data.count.warehouse ?? t("Все склады"), t(countStatusLabels[data.count.status]), data.count.comment].filter(Boolean).join(" · ")}
        breadcrumbs={goodsCrumbs(t, { label: t("Пересчёт"), href: goodsCountsHref }, { label: dateLabel(data.count.date) })} />
      <PageBody>
        <GoodsCountView data={data} manages={counts} records={manages} />
      </PageBody>
    </>
  );
}

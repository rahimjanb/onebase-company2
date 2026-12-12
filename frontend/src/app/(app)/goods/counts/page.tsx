import { GoodsCountsView } from "@/components/goods/GoodsCounts";
import { goodsCrumbs, requireGoods } from "@/components/goods/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one, type Page } from "@/lib/crm";
import type { GoodsCountRow } from "@/lib/goods";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Пересчёт склада · Товары · OneBase") };
}

/** «Товары → Пересчёт»: пересчёты склада и расхождения с 1С. */
export default async function GoodsCountsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { options, manages } = await requireGoods("/goods/counts");
  const t = await getT();
  const sp = await searchParams;
  const page = await apiGet<Page<GoodsCountRow>>(`/api/goods/counts${qs({ status: one(sp, "status"), page: one(sp, "page") })}`, "/goods/counts");
  return (
    <>
      <PageHeader title={t("Пересчёт склада")} subtitle={t("Фактические остатки и расхождения с 1С")} breadcrumbs={goodsCrumbs(t, { label: t("Пересчёт") })} />
      <PageBody>
        <GoodsCountsView page={page} options={options} manages={manages} />
      </PageBody>
    </>
  );
}

import { unstable_rethrow } from "next/navigation";
import { requireGoods } from "@/components/goods/guard";
import { StockScreen } from "@/components/goods/StockScreen";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import { stockQuery, type GoodsPage } from "@/lib/goods";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Товары · OneBase") };
}

/**
 * «Товары → Остатки»: остатки по 1С, расход, сколько хватит, когда заказать, залежавшиеся позиции; карточка товара — ?item=. Шапка страницы —
 * своя (ТЗ редизайна), верхняя строка модуля не меняется. Отборы, вкладка состояния и страница — в адресе; порядок по умолчанию — по
 * срочности. Остатки не загрузились — экран с шапкой и отборами и сообщением «Повторить» на месте данных (null); загрузка — loading.tsx.
 */
export default async function GoodsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { options, manages } = await requireGoods("/goods");
  const sp = await searchParams;
  let data: GoodsPage | null = null;
  try {
    data = await apiGet<GoodsPage>(`/api/goods${qs(stockQuery((k) => one(sp, k)))}`, "/goods");
  } catch (error) {
    // Переход на вход или «нет доступа» — дальше; ошибка сервера — сообщение на месте данных.
    unstable_rethrow(error);
  }
  return <StockScreen data={data} options={options} manages={manages} />;
}

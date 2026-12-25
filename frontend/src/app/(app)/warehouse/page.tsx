import { unstable_rethrow } from "next/navigation";
import { requireWarehouse } from "@/components/warehouse/guard";
import { WarehouseScreen } from "@/components/warehouse/WarehouseScreen";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";
import { warehouseQuery, type WarehouseOptions, type WarehousePage } from "@/lib/warehouse";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Склад · OneBase") };
}

/**
 * «Склад → Все позиции»: всё, что есть на складе OneBase (остаток по всем складам), и все детали каталога завода, которых на складе нет, —
 * одним списком; карточка — ?item= (позиция склада) или ?part= (деталь каталога). Отборы, вкладка и страница — в адресе. Список не
 * загрузился — экран с шапкой и отборами и «Повторить» на месте данных (null); загрузка — loading.tsx.
 */
export default async function WarehousePage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { seesStock, seesGoods } = await requireWarehouse();
  const sp = await searchParams;
  const options = await apiGet<WarehouseOptions>("/api/warehouse/options", "/warehouse");
  let data: WarehousePage | null = null;
  try {
    data = await apiGet<WarehousePage>(`/api/warehouse${qs(warehouseQuery((k) => one(sp, k)))}`, "/warehouse");
  } catch (error) {
    // Переход на вход или «нет доступа» — дальше; ошибка сервера — сообщение на месте данных.
    unstable_rethrow(error);
  }
  return <WarehouseScreen data={data} options={options} seesStock={seesStock} seesGoods={seesGoods} />;
}

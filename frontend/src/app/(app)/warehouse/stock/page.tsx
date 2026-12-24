import { StockPage, type StockSearchParams } from "@/components/procurement/StockPage";
import { requireWarehouse } from "@/components/warehouse/guard";
import { getT } from "@/i18n/server";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Остатки и операции · Склад · OneBase") };
}

/**
 * «Склад → Остатки и операции»: экран склада снабжения (остатки по складам, приход, выдача, списание, инвентаризация, перемещение) — тот же,
 * что «Снабжение → Склад». Кому склад снабжения не виден — во «Все позиции».
 */
export default async function WarehouseStockPage({ searchParams }: { searchParams: Promise<StockSearchParams> }) {
  await requireWarehouse();
  const t = await getT();
  const sp = await searchParams;
  return (
    <StockPage
      sp={sp}
      path="/warehouse/stock"
      title={t("Остатки и операции")}
      crumbs={[{ label: "OneBase", href: "/" }, { label: t("Склад"), href: "/warehouse" }, { label: t("Остатки и операции") }]}
      noStock="/warehouse"
    />
  );
}

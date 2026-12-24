import { StockPage as StockScreen, type StockSearchParams } from "@/components/procurement/StockPage";
import { requireRequests } from "@/components/requests/RequestListPage";
import { getT } from "@/i18n/server";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Склад · OneBase") };
}

/**
 * «Снабжение → Склад»: остатки и каталог — на складе, в резерве заявок, доступно, минимум; по выбранному складу или (?warehouse не задан)
 * по всем складам вместе. Видят кладовщик, снабжение и директор; операции (приход, выдача, списание, инвентаризация, перемещение) —
 * кладовщик, каталог — кладовщик и снабжение. Тот же экран — «Склад → Остатки и операции».
 */
export default async function StockPage({ searchParams }: { searchParams: Promise<StockSearchParams> }) {
  await requireRequests();
  const t = await getT();
  const sp = await searchParams;
  return (
    <StockScreen
      sp={sp}
      path="/procurement/stock"
      title={t("Склад")}
      crumbs={[{ label: "OneBase", href: "/" }, { label: t("Отделы"), href: "/departments" }, { label: t("Снабжение"), href: "/procurement" }, { label: t("Склад") }]}
      noStock="/requests"
    />
  );
}

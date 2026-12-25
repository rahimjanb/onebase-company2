import { unstable_rethrow } from "next/navigation";
import { requireGoods } from "@/components/goods/guard";
import { PlanScreen } from "@/components/goods/PlanScreen";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import { planQuery, type GoodsPlan } from "@/lib/goods";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("План закупок · Товары · OneBase") };
}

/**
 * «Товары → План закупок»: что и сколько заказать у поставщиков, чтобы хватило на горизонт с учётом срока поставки; поставщики — карточками
 * (на телефоне — аккордеонами); тем, кто ведёт товары (goods.manage), — «Отметить заказ» и «Создать заявку». Шапка — своя (ТЗ редизайна), верхняя строка модуля не меняется. План не загрузился — экран с шапкой и
 * отборами и «Повторить» на месте данных (null); загрузка — loading.tsx.
 */
export default async function GoodsPlanPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { options, manages } = await requireGoods("/goods/plan");
  const sp = await searchParams;
  let plan: GoodsPlan | null = null;
  try {
    plan = await apiGet<GoodsPlan>(`/api/goods/plan${qs(planQuery((k) => one(sp, k)))}`, "/goods/plan");
  } catch (error) {
    // Переход на вход или «нет доступа» — дальше; ошибка сервера — сообщение на месте данных.
    unstable_rethrow(error);
  }
  return <PlanScreen plan={plan} options={options} manages={manages} />;
}

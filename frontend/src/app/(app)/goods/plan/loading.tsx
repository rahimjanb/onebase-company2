import { PlanSkeleton } from "@/components/goods/GoodsSkeletons";

/** «План закупок» загружается: заготовка той же формы (шапка, отборы, показатели, карточки поставщиков). */
export default function PlanLoading() {
  return <PlanSkeleton />;
}

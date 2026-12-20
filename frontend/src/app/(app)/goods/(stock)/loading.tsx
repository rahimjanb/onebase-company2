import { StockSkeleton } from "@/components/goods/GoodsSkeletons";

/** «Остатки» загружаются: заготовка той же формы (шапка, показатели, вкладки и отборы, строки таблицы; на телефоне — плитки и карточки). */
export default function StockLoading() {
  return <StockSkeleton />;
}

import { StockSkeleton } from "@/components/goods/GoodsSkeletons";

/** «Склад» загружается: заготовка той же формы, что у «Остатков» товаров (шапка, показатели, вкладки и отборы, строки; на телефоне — карточки). */
export default function WarehouseLoading() {
  return <StockSkeleton />;
}

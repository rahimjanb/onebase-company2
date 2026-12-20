"use client";

import { GoodsScreenError } from "@/components/goods/GoodsSkeletons";

/** «Остатки» не открылись (например, не загрузились справочники отборов): сообщение и «Повторить» — данные запрашиваются заново (retry). */
export default function StockError({ error, retry }: { error: Error & { digest?: string }; retry: () => void }) {
  return <GoodsScreenError title="Остатки" message="Не удалось загрузить остатки" digest={error.digest} retry={retry} />;
}

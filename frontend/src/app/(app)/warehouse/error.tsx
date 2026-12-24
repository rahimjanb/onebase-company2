"use client";

import { GoodsScreenError } from "@/components/goods/GoodsSkeletons";

/** «Склад» не открылся (например, не загрузились справочники отборов): сообщение и «Повторить» — данные запрашиваются заново. */
export default function WarehouseError({ error, retry }: { error: Error & { digest?: string }; retry: () => void }) {
  return <GoodsScreenError title="Склад" message="Не удалось загрузить склад" digest={error.digest} retry={retry} />;
}

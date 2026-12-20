"use client";

import { GoodsScreenError } from "@/components/goods/GoodsSkeletons";

/** «План закупок» не открылся (например, не загрузились справочники отборов): сообщение и «Повторить» (retry). */
export default function PlanError({ error, retry }: { error: Error & { digest?: string }; retry: () => void }) {
  return <GoodsScreenError title="План закупок" message="Не удалось загрузить план закупок" digest={error.digest} retry={retry} />;
}

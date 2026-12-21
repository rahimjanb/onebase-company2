import { QuoteSkeleton } from "@/components/crm/quote/QuoteSkeleton";

/** КП загружается: заготовка той же формы (шапка, покупатель, спецификация, параметры и итог; на телефоне — шаги). */
export default function QuoteLoading() {
  return <QuoteSkeleton />;
}

import { DealsSkeleton } from "@/components/crm/deals/DealsSkeleton";

/** «Сделки» загружаются: заготовка той же формы (шапка, отборы, полоса этапов и доска; на телефоне — плашки этапов и карточки). */
export default function DealsLoading() {
  return <DealsSkeleton />;
}

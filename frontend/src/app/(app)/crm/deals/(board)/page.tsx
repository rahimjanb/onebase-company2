import { DealsScreen, type BoardData } from "@/components/crm/deals/DealsScreen";
import { requireCrm } from "@/components/crm/guard";
import { getT } from "@/i18n/server";
import { one, stageOrder, type DealRow, type Page } from "@/lib/crm";
import { COLUMN_PAGE, type StageTotal } from "@/lib/crm-deals";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Сделки · CRM · OneBase") };
}

/**
 * «CRM → Сделки». Воронка: итоги этапов (все сделки этапа с отборами страницы — полоса этапов, заголовки колонок, итог этапа на телефоне)
 * и первые 20 карточек каждой колонки — параллельно; остальные карточки колонка догружает сама («ещё N»). Таблица — страницами по 100.
 * Шапка — своя (ТЗ редизайна), верхняя строка приложения не меняется. Загрузка — loading.tsx, ошибка — error.tsx рядом.
 */
export default async function DealsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm/deals");
  const sp = await searchParams;
  const filters = Object.fromEntries(["q", "manager", "direction", "client", "mine", "year", "sort", "desc"].map((k) => [k, one(sp, k)]));

  if (one(sp, "view") === "table") {
    const table = await apiGet<Page<DealRow>>(`/api/crm/deals${qs({ ...filters, stage: one(sp, "stage"), page: one(sp, "page"), pageSize: 100 })}`, "/crm/deals");
    return <DealsScreen form={form} board={null} table={table} />;
  }

  const [totals, columns] = await Promise.all([
    apiGet<StageTotal[]>(`/api/crm/deals/stages${qs({ ...filters, sort: null, desc: null })}`, "/crm/deals"),
    Promise.all(stageOrder.map((stage) => apiGet<Page<DealRow>>(`/api/crm/deals${qs({ ...filters, stage: `board:${stage}`, pageSize: COLUMN_PAGE })}`, "/crm/deals"))),
  ]);
  const board: BoardData = { totals, pages: Object.fromEntries(stageOrder.map((stage, i) => [stage, columns[i].items])) };
  return <DealsScreen form={form} board={board} table={null} />;
}

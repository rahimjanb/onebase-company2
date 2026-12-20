import { CrmOverview } from "@/components/crm/CrmOverview";
import { requireCrm } from "@/components/crm/guard";
import { getT } from "@/i18n/server";
import { one, type Dashboard } from "@/lib/crm";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("CRM · OneBase") };
}

/**
 * «Обзор CRM» за год: долг клиентов и показатели, воронка по этапам, клиенты, долги клиентов, выручка по месяцам; ниже — мои шаги, платежи
 * клиентов, менеджеры и гарантии. Шапка страницы — своя (ТЗ редизайна), верхняя строка приложения не меняется. Загрузка — RouteSkeleton
 * (адрес /crm), ошибка — error.tsx рядом.
 */
export default async function CrmPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const form = await requireCrm("/crm");
  const sp = await searchParams;
  const data = await apiGet<Dashboard>(`/api/crm/dashboard${qs({ year: one(sp, "year") })}`, "/crm");
  return <CrmOverview data={data} form={form} />;
}

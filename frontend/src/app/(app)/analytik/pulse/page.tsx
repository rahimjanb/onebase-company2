import { requireAnalytik, one, type SearchParams } from "@/components/analytik/guard";
import { PulsePage } from "@/components/pulse/PulsePage";
import { getT } from "@/i18n/server";
import { canOpen } from "@/lib/navigation";
import type { PulseView } from "@/lib/pulse";
import { apiGetOrNull } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Пульс компании · OneBase") };
}

/**
 * «Аналитик → Пульс компании»: события дня по всем отделам (?date= — день пульса, без него — последний; ?event= — прокрутить к событию
 * и подсветить его, так открывает карусель сайдбара). События — по правам пользователя (решает сервер). На телефоне и планшете — своя
 * шапка (TopbarFrame).
 */
export default async function Page({ searchParams }: { searchParams: Promise<SearchParams> }) {
  const me = await requireAnalytik();
  const sp = await searchParams;
  const date = one(sp, "date");
  const valid = date && /^\d{4}-\d{2}-\d{2}$/.test(date) ? date : undefined;
  const view = await apiGetOrNull<PulseView>(`/api/analytik/pulse${valid ? `?date=${valid}` : ""}`, "/analytik/pulse");
  return <PulsePage view={view} canTasks={canOpen("/tasks", me?.permissions ?? [])} initialEvent={one(sp, "event") ?? null} />;
}

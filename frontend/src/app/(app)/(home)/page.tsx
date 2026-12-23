import { redirect } from "next/navigation";
import { HomeOverview, type HomeAccess } from "@/components/home-overview/HomeOverview";
import { WorkHome } from "@/components/home/WorkHome";
import { MyDay } from "@/components/me/MyDay";
import { formatDate } from "@/i18n/core";
import { getLocale, getT } from "@/i18n/server";
import type { HomeView } from "@/lib/arrivals";
import { canOpen, homeFor, screenPermissions } from "@/lib/navigation";
import { apiSession, apiTry } from "@/lib/server-api";
import type { Me } from "@/lib/users";

type SearchParams = Record<string, string | string[] | undefined>;

export async function generateMetadata({ searchParams }: { searchParams: Promise<SearchParams> }) {
  const [t, me, sp] = await Promise.all([getT(), apiSession<Me>("/api/auth/me"), searchParams]);
  const work = me?.home === "work" && sp.view !== "company";
  return { title: t(me?.home === "my_day" ? "Мой день · OneBase" : work ? "Рабочий стол · OneBase" : "Обзор · OneBase") };
}

/**
 * Главная «Обзор» — сводка по компании (components/home-overview): «Требует внимания» из всех разделов, показатели, продажи, деньги (Финансы · 1С),
 * операции, люди и задачи, вопросы руководства, лента дня. Каждый блок грузится своим запросом из браузера (api/home/* и API разделов), без права —
 * не рисуется; страница не ждёт самый медленный раздел. Верхняя строка приложения и нижнее меню телефона — общие (layout), здесь не меняются.
 * Роль «Сотрудник» (me.home = my_day) видит здесь «Мой день»; кладовщик, лаборатория, снабжение и аналитик (me.home = work) — «Рабочий стол»
 * (components/home), «Обзор» компании им открыт ссылкой (?view=company).
 */
export default async function DashboardPage({ searchParams }: { searchParams: Promise<SearchParams> }) {
  // Кто вошёл — тот же ответ, что уже получил layout (apiSession кэширует его на запрос).
  const [me, locale, sp] = await Promise.all([apiSession<Me>("/api/auth/me"), getLocale(), searchParams]);
  if (me?.home === "my_day") return <MyDay me={me} now={new Date()} locale={locale} />;
  if (me?.home === "work" && sp.view !== "company") {
    const data = await apiTry<HomeView>("/api/procurement/home");
    if (data) {
      const now = new Date();
      const dateLabel = formatDate(now, locale, { weekday: "long", day: "numeric", month: "long", timeZone: "Asia/Tashkent" });
      return (
        <WorkHome
          data={data}
          name={me.firstName || me.name || me.login || ""}
          dateLabel={dateLabel.charAt(0).toUpperCase() + dateLabel.slice(1)}
          companyHref={canOpen("/", me.permissions) ? "/?view=company" : null}
        />
      );
    }
  }
  // Роль без общих разделов (например, «Админ 2») начинает со своего первого раздела.
  if (me && !canOpen("/", me.permissions)) redirect(homeFor(me.permissions));
  return <HomeOverview name={me?.firstName || me?.name || me?.login || ""} access={accessOf(me)} initialNow={new Date().toISOString()} />;
}

/** Что открыто: разделы по правам и включённым модулям (lib/navigation). me = null (API не ответил) — всё; разделы ответят сами. */
function accessOf(me: Me | null): HomeAccess {
  const p = me ? screenPermissions(me) : null;
  const open = (href: string) => (p ? canOpen(href, p) : true);
  return {
    crm: open("/crm"),
    finance: open("/finance"),
    goods: open("/goods"),
    service: open("/service"),
    issues: open("/manage"),
    tasks: open("/tasks"),
    consultant: open("/consultant"),
    analytik: open("/analytik"),
    requests: open("/requests"),
  };
}

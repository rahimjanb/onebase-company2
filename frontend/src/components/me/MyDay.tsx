import { Suspense } from "react";
import { getT } from "@/i18n/server";
import { headerClock } from "@/lib/dashboardClock";
import { shortDayLabel, todayIn, type CalendarItem, type MyTasks } from "@/lib/my-day";
import { apiTry } from "@/lib/server-api";
import { initials, type Me } from "@/lib/users";
import { AiPlanCard } from "./AiPlanCard";
import { CalendarBlock } from "./CalendarBlock";
import { DocumentsBlock } from "./DocumentsBlock";
import { MyDayHeader } from "./MyDayHeader";
import { NotificationsBlock } from "./NotificationsBlock";
import { BlockSkeleton } from "./parts";
import { TasksSkeleton } from "./Skeletons";
import { EfficiencyBlock, TasksBlock } from "./TasksBlock";

/**
 * «Мой день» сотрудника (ТЗ employee-dashboard): шапка с приветствием; слева — мои задачи, личная эффективность; справа (400 px) — план
 * на день от AI, календарь, уведомления, мои документы. На телефоне — одна колонка в порядке макета: AI, задачи, эффективность, календарь,
 * уведомления, документы. Каждый блок грузится сам по себе (свой запрос /api/me/* и своя заготовка): медленный блок не держит остальные, ошибка одного — «Повторить» только в нём. Данные — только текущего пользователя.
 */
export async function MyDay({ me, now, locale }: { me: Me | null; now: Date; locale: string }) {
  const t = await getT();
  const loading = t("Загрузка");
  const tasks = apiTry<MyTasks>("/api/me/tasks");
  const calendar = apiTry<CalendarItem[]>("/api/me/calendar");
  const today = todayIn(now);
  const name = me?.firstName || me?.name || me?.login || "";
  const fullName = me ? [me.lastName, me.firstName].filter(Boolean).join(" ") : "";

  return (
    <div data-mobile-home className="me-ui min-h-full">
      <div className="mx-auto flex max-w-[1440px] flex-col gap-4 px-4 pb-10 pt-2 sm:px-6 lg:gap-5 lg:px-8 lg:pb-12 lg:pt-8">
        <MyDayHeader
          name={name}
          fullName={fullName}
          position={me?.position ?? null}
          department={me?.departmentName ?? null}
          initials={me ? initials(me) : ""}
          initial={headerClock(now, locale)}
          initialShort={shortDayLabel(now, locale)}
          locale={locale}
        />

        <div className="grid grid-cols-1 gap-4 lg:grid-cols-[minmax(0,1fr)_400px] lg:items-start lg:gap-5">
          <div className="contents lg:flex lg:min-w-0 lg:flex-col lg:gap-5">
            <div className="order-2 min-w-0 lg:order-none">
              <Suspense fallback={<TasksSkeleton label={loading} />}>
                <TasksBlock data={tasks} today={today} locale={locale} t={t} />
              </Suspense>
            </div>
            <div className="order-3 min-w-0 empty:hidden lg:order-none">
              <Suspense fallback={<BlockSkeleton rows={2} label={loading} />}>
                <EfficiencyBlock data={tasks} t={t} />
              </Suspense>
            </div>
          </div>
          <div className="contents lg:flex lg:min-w-0 lg:flex-col lg:gap-5">
            <div className="order-1 min-w-0 lg:order-none">
              <AiPlanCard />
            </div>
            <div className="order-4 min-w-0 lg:order-none">
              <Suspense fallback={<BlockSkeleton rows={3} label={loading} />}>
                <CalendarBlock data={calendar} today={today} locale={locale} t={t} />
              </Suspense>
            </div>
            <div className="order-5 min-w-0 lg:order-none">
              <NotificationsBlock />
            </div>
            <div className="order-6 min-w-0 lg:order-none">
              <DocumentsBlock />
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

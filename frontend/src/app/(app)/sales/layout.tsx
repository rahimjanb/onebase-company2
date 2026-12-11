import { Suspense } from "react";
import { MonthExitProvider } from "@/components/sales/MonthExit";
import { PlanAvailabilityProvider } from "@/components/sales/PlanAvailability";
import { SalesNav } from "@/components/sales/SalesNav";
import { SalesAccessProvider } from "@/components/sales/SalesAccess";
import { apiGet, apiSession } from "@/lib/server-api";
import type { Me } from "@/lib/users";
import { isLimited } from "@/lib/sales/access";
import type { SalesMonth, SyncStatus } from "@/lib/sales/types";

/**
 * Общая часть раздела «Продажи». Layout не перерисовывается при переходах между страницами раздела,
 * поэтому панель остаётся на месте, а статус и список месяцев не запрашиваются на каждый клик.
 * Какие планы заведены на месяц и куда уходить при смене месяца (страницы ТП и магазина), панели сообщает сама страница
 * (PlanAvailabilityProvider, MonthExitProvider).
 */
export default async function SalesLayout({ children }: { children: React.ReactNode }) {
  const [status, months, me] = await Promise.all([
    apiGet<SyncStatus>("/api/sales/status", "/sales"),
    apiGet<SalesMonth[]>("/api/sales/months", "/sales"),
    apiSession<Me>("/api/auth/me"),
  ]);

  return (
    // Выгрузки Excel и акт — только всей организации (сервер: SalesOrganizationOnly); РМ видит «Рек. остаток» своих регионов без них.
    <SalesAccessProvider canExport={!!me?.permissions.includes("sales.export") && !isLimited(me?.salesScope)} limited={isLimited(me?.salesScope)}>
    <PlanAvailabilityProvider>
      <MonthExitProvider>
        {/* data-sales-bar — на «Вторичке» полоса в палитре ТЗ (globals.css); страница без полосы на телефоне («График отгрузок») помечает
            её содержимое data-sales-bar-mobile-off. */}
        <div data-sales-bar className="border-b border-line bg-surface max-lg:has-[[data-sales-bar-mobile-off]]:hidden">
          <div className="mx-auto max-w-[1800px] px-4 py-3 sm:px-6">
            <Suspense fallback={<div className="h-9" />}>
              <SalesNav months={months} status={status} />
            </Suspense>
          </div>
        </div>
        {children}
      </MonthExitProvider>
    </PlanAvailabilityProvider>
    </SalesAccessProvider>
  );
}

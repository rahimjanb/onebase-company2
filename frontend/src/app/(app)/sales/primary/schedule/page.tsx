import { ScheduleActions, ShipmentSchedule } from "@/components/sales/primary/ShipmentSchedule";
import { SalesFrame } from "@/components/sales/SalesFrame";
import { getT } from "@/i18n/server";
import { apiGet, apiSession } from "@/lib/server-api";
import { apiQuery, periodQuery, withQuery, type SalesSearchParams } from "@/lib/sales/query";
import { calendarTsv } from "@/lib/sales/shipments";
import type { ShipmentScheduleView, SyncStatus } from "@/lib/sales/types";
import { has, type Me } from "@/lib/users";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("График отгрузок · Первичка · Продажи") };
}

/**
 * «Первичка → График отгрузок» (макет «Продажи · График отгрузок», палитра ТЗ): месяц целиком, ближайшая неделя и дефицит по SKU,
 * календарь дилеры × дни (десктоп) или лента дней и полоски дилеров (телефон). ?year=…&month=… — прошлый, текущий или следующий месяц.
 * «Копировать таблицу» — календарь TSV, собранный здесь же (без мелких дилеров, как в итоге).
 */
export default async function ShipmentSchedulePage({ searchParams }: { searchParams: Promise<SalesSearchParams> }) {
  const t = await getT();
  const sp = await searchParams;
  const [data, me, status] = await Promise.all([
    apiGet<ShipmentScheduleView>(`/api/sales/primary/schedule${apiQuery(sp)}`, "/sales/primary/schedule"),
    apiSession<Me>("/api/auth/me"),
    apiGet<SyncStatus>("/api/sales/status", "/sales/primary/schedule"),
  ]);
  const q = periodQuery(sp);
  const canManage = has(me, "sales.manage");
  const tsv = calendarTsv(
    { dealer: t("Дилер"), fact: t("Факт"), schedule: t("График"), plan: t("План"), total: t("Итого за день") },
    data.days,
    data.dealers,
    data.totals,
  );

  return (
    <div data-palette="sales-secondary" className="min-h-full">
      <SalesFrame
        title={t("График отгрузок")}
        subtitle={t("Постоянные дилеры: в какие дни едут машины, сколько тонн и что нужно произвести")}
        crumbs={[{ label: t("Первичка"), href: withQuery("/sales/primary", q) }, { label: t("График отгрузок") }]}
        back={withQuery("/sales/primary", q)}
        backLabel="Первичка"
        aside={data.configured ? <ScheduleActions tsv={tsv} canManage={canManage} /> : undefined}
        display
        sp={sp}
      >
        <ShipmentSchedule key={`${data.year}-${data.month}`} data={data} canManage={canManage} status={status} />
      </SalesFrame>
    </div>
  );
}

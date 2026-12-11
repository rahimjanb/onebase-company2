import { ShipmentScheduleSetupForm } from "@/components/sales/primary/ShipmentScheduleSetup";
import { SalesFrame } from "@/components/sales/SalesFrame";
import { getT } from "@/i18n/server";
import { apiGet, apiSession } from "@/lib/server-api";
import { type SalesSearchParams } from "@/lib/sales/query";
import type { ShipmentScheduleSetup } from "@/lib/sales/types";
import { has, type Me } from "@/lib/users";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Изменить график отгрузок · Первичка · Продажи") };
}

/** «График отгрузок → Изменить»: постоянные дилеры, контрагент первички, дни машин в 4-недельном цикле Пн–Сб, машина мин–макс. */
export default async function ShipmentScheduleSetupPage({ searchParams }: { searchParams: Promise<SalesSearchParams> }) {
  const t = await getT();
  const sp = await searchParams;
  const [data, me] = await Promise.all([
    apiGet<ShipmentScheduleSetup>("/api/sales/primary/schedule/setup", "/sales/primary/schedule/setup"),
    apiSession<Me>("/api/auth/me"),
  ]);

  return (
    <SalesFrame
      title={t("Изменить график")}
      subtitle={t("Дни машин постоянных дилеров: 4 недели Пн–Сб, как в файле «Доимий график»")}
      crumbs={[{ label: t("Первичка"), href: "/sales/primary" }, { label: t("График отгрузок"), href: "/sales/primary/schedule" }, { label: t("Изменить график") }]}
      back="/sales/primary/schedule"
      sp={sp}
    >
      <ShipmentScheduleSetupForm initial={data} canManage={has(me, "sales.manage")} />
    </SalesFrame>
  );
}

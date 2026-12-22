import { HolidaysSettings } from "@/components/procurement-setup/DirectorySettings";
import type { HolidayRow } from "@/lib/procurement-setup";
import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Календарь · Закупки · Настройки · OneBase") };
}

/** «Настройки → Закупки → Календарь»: нерабочие дни для сроков в рабочих днях. Год — из адреса (?year=), по умолчанию текущий по Ташкенту. */
export default async function HolidaysPage({ searchParams }: { searchParams: Promise<{ year?: string }> }) {
  const path = "/settings/procurement/calendar";
  const catalog = await requireSetup(path);
  const asked = Number((await searchParams).year);
  const now = Number(new Intl.DateTimeFormat("en-CA", { timeZone: "Asia/Tashkent", year: "numeric" }).format(new Date()));
  const year = Number.isInteger(asked) && asked >= 2000 && asked <= 2100 ? asked : now;
  const rows = await apiGet<HolidayRow[]>(`/api/procurement/setup/holidays?year=${year}`, path);
  return (
    <>
      <SetupHeader title="Календарь" subtitle="Нерабочие дни для сроков этапов и платежей" />
      <PageBody>
        <SetupNav />
        <HolidaysSettings key={year} year={year} rows={rows} catalog={catalog} />
      </PageBody>
    </>
  );
}

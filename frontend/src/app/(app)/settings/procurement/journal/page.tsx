import { JournalSettings } from "@/components/procurement-setup/DirectorySettings";
import type { JournalRow, PageResult } from "@/lib/procurement-setup";
import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("История · Закупки · Настройки · OneBase") };
}

/** «Настройки → Закупки → История»: журнал изменений настроек с «до и после» и возвратом. */
export default async function SetupJournalPage({ searchParams }: { searchParams: Promise<{ entity?: string; page?: string }> }) {
  const path = "/settings/procurement/journal";
  const catalog = await requireSetup(path);
  const params = await searchParams;
  const entity = params.entity && /^[a-z_]{1,40}$/.test(params.entity) ? params.entity : "";
  const page = Math.max(1, Number(params.page) || 1);
  const data = await apiGet<PageResult<JournalRow>>(
    `/api/procurement/setup/journal?${new URLSearchParams({ ...(entity ? { entity } : {}), page: String(page), pageSize: "50" })}`,
    path,
  );
  return (
    <>
      <SetupHeader title="История" subtitle="Кто и что менял в настройках закупок" />
      <PageBody>
        <SetupNav />
        <JournalSettings page={data} entity={entity} catalog={catalog} />
      </PageBody>
    </>
  );
}

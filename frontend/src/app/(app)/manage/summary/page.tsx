import { SummaryView } from "@/components/manage/ManageSummary";
import { manageCrumbs, requireManage } from "@/components/manage/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { ManagementSummary } from "@/lib/manage";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Сводка · Управление · OneBase") };
}

/** «Управление → Сводка»: главное по разделам на сегодня и утренняя сводка в Telegram. */
export default async function SummaryPage() {
  await requireManage("/manage/summary");
  const t = await getT();
  const data = await apiGet<ManagementSummary>("/api/manage/summary", "/manage/summary");
  return (
    <>
      <PageHeader title={t("Сводка руководителю")} subtitle={t("Главное по всем разделам на сегодня: сделки, долги, поставки, сервис, склад, деньги, вопросы")}
        breadcrumbs={manageCrumbs(t, { label: t("Сводка") })} />
      <PageBody>
        <SummaryView data={data} />
      </PageBody>
    </>
  );
}

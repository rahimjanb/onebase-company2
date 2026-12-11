import { HrHeader } from "@/components/hr/HrPage";
import { OrgStructure } from "@/components/hr/org/OrgStructure";
import { PageBody } from "@/components/shell/PageHeader";
import { getLang, getT } from "@/i18n/server";
import { formatDate, localeOf } from "@/i18n/core";
import type { OrgTree } from "@/lib/hr-org";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Оргструктура · HR · OneBase") };
}

/**
 * HR → «Оргструктура»: штатное расписание OneBase — кто кому подчиняется, сколько ставок, занято и открытых вакансий на каждом уровне.
 * Видят HR и руководители отделов (решает backend, иначе — «Нет доступа»), правит HR.
 */
export default async function HrOrgPage() {
  const tree = await apiGet<OrgTree>("/api/hr/org", "/hr/org");
  const t = await getT();
  const locale = localeOf(await getLang());
  const now = new Date();
  const month = `${formatDate(now, locale, { month: "long" })} ${now.getFullYear()}`;
  return (
    <>
      <HrHeader title="Оргструктура" subtitle={t("Управляющая команда и коммерческий блок · штатное расписание на {month}", { month })} />
      <PageBody>
        <OrgStructure initial={tree} />
      </PageBody>
    </>
  );
}

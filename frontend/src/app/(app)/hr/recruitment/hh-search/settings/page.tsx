import { HhSearchSettingsView } from "@/components/recruitment/hhsearch/HhSearchSettings";
import { RecruitmentFrame, loadRecruitment } from "@/components/recruitment/RecruitmentPage";
import { getT } from "@/i18n/server";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Настройки поиска HH · Подбор · OneBase") };
}

export default async function HhSearchSettingsPage() {
  const ctx = await loadRecruitment("/hr/recruitment/hh-search/settings");
  return (
    <RecruitmentFrame title="Настройки поиска HH" subtitle="Расписание, лимиты, веса и запросы по вакансиям, история запусков" ctx={ctx}
      parent={{ label: "HeadHunter AI Search", href: "/hr/recruitment/hh-search" }}>
      <HhSearchSettingsView />
    </RecruitmentFrame>
  );
}

import { Suspense } from "react";
import { HhSearchSkeleton, HhSearchView } from "@/components/recruitment/hhsearch/HhSearchView";
import { RecruitmentFrame, loadRecruitment } from "@/components/recruitment/RecruitmentPage";
import { getT } from "@/i18n/server";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("HeadHunter AI Search · Подбор · OneBase") };
}

/** HeadHunter AI Search: кандидаты из базы резюме hh.uz под открытые вакансии — процент соответствия, вывод AI, фильтры. */
export default async function HhSearchPage() {
  const ctx = await loadRecruitment("/hr/recruitment/hh-search");
  return (
    <RecruitmentFrame title="HeadHunter AI Search" subtitle="Кандидаты из базы резюме hh.uz под открытые вакансии: процент соответствия и объяснение AI" ctx={ctx}>
      <Suspense fallback={<HhSearchSkeleton />}>
        <HhSearchView />
      </Suspense>
    </RecruitmentFrame>
  );
}

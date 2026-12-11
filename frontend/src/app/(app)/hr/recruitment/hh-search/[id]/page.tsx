import { Suspense } from "react";
import { HhProspectView } from "@/components/recruitment/hhsearch/HhProspectView";
import { RecruitmentFrame, loadRecruitment } from "@/components/recruitment/RecruitmentPage";
import { getT } from "@/i18n/server";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Кандидат из HH · Подбор · OneBase") };
}

export default async function HhProspectPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const ctx = await loadRecruitment(`/hr/recruitment/hh-search/${id}`);
  return (
    <RecruitmentFrame title="Кандидат из HH" ctx={ctx} parent={{ label: "HeadHunter AI Search", href: "/hr/recruitment/hh-search" }}>
      <Suspense>
        <HhProspectView id={id} />
      </Suspense>
    </RecruitmentFrame>
  );
}

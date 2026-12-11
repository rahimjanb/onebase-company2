import { Suspense } from "react";
import { RecruitmentFrame, loadRecruitment } from "@/components/recruitment/RecruitmentPage";
import { RequestsView } from "@/components/recruitment/Requests";
import { getT } from "@/i18n/server";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Заявки на сотрудника · HR · OneBase") };
}

/** Заявки на сотрудника: вакансии оргструктуры (HR открывает, руководитель просит по ставке) и заявки отделов (руководители подают, HR решает). */
export default async function HiringRequestsPage() {
  const ctx = await loadRecruitment("/hr/recruitment/requests", false);
  return (
    <RecruitmentFrame title="Заявки на сотрудника" subtitle="Вакансии оргструктуры и заявки отделов — HR одобряет и открывает вакансию" ctx={ctx} nav={false}>
      <Suspense>
        <RequestsView ctx={ctx} />
      </Suspense>
    </RecruitmentFrame>
  );
}

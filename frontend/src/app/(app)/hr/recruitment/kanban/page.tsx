import { Suspense } from "react";
import { RecruitmentFrame, loadRecruitment } from "@/components/recruitment/RecruitmentPage";
import { KanbanBoardView } from "@/components/recruitment/kanban/KanbanBoard";
import { getT } from "@/i18n/server";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Kanban · Подбор · OneBase") };
}

export default async function Page() {
  const ctx = await loadRecruitment("/hr/recruitment/kanban");
  return (
    <RecruitmentFrame title="Kanban" subtitle="Все заявки по этапам найма: отклики HH и Telegram, AI-рекрутер, собеседования, офферы и стажировки" ctx={ctx}>
      <Suspense>
        <KanbanBoardView />
      </Suspense>
    </RecruitmentFrame>
  );
}

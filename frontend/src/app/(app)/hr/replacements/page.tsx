import { Suspense } from "react";
import { HrHeader } from "@/components/hr/HrPage";
import { ReplacementRequests, type ReplacementsView } from "@/components/hr/replacements/ReplacementRequests";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Заявки на замену · HR · OneBase") };
}

/**
 * HR → «Заявки на замену»: ТП, которые три закрытых месяца подряд выполнили план меньше чем на 30% (предложение OneBase), и сотрудники,
 * которых руководители выдвинули на замену в «Оргструктуре». HR подтверждает, открывает вакансию и запускает поиск — или отклоняет.
 */
export default async function HrReplacementsPage() {
  const data = await apiGet<ReplacementsView>("/api/hr/replacements", "/hr/replacements");
  return (
    <>
      <HrHeader
        title="Заявки на замену"
        subtitle="Агенты, которые три месяца подряд не выполняют 30% плана, и сотрудники, которых руководители выдвинули на замену"
      />
      <PageBody>
        <Suspense>
          <ReplacementRequests initial={data} />
        </Suspense>
      </PageBody>
    </>
  );
}

import { notFound } from "next/navigation";
import { IssueCardView } from "@/components/manage/ManageIssues";
import { manageCrumbs, requireManage } from "@/components/manage/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { issueNumber, type IssueCard } from "@/lib/manage";
import { apiGetOrNull } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Вопрос · Управление · OneBase") };
}

/** Карточка вопроса: подробности, решение, ход по заметкам. */
export default async function IssuePage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const path = `/manage/issues/${id}`;
  const options = await requireManage(path);
  const t = await getT();
  const data = /^[0-9a-f-]{36}$/i.test(id) ? await apiGetOrNull<IssueCard>(`/api/manage/issues/${id}`, path) : null;
  if (!data) notFound();
  const i = data.issue;
  return (
    <>
      <PageHeader title={i.title} subtitle={`${issueNumber(i.number)}${i.area ? ` · ${t(i.area)}` : ""}`} back="/manage" backLabel={t("Вопросы")}
        breadcrumbs={manageCrumbs(t, { label: t("Вопросы"), href: "/manage" }, { label: issueNumber(i.number) })} />
      <PageBody>
        <IssueCardView data={data} options={options} />
      </PageBody>
    </>
  );
}

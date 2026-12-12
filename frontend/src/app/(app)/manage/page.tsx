import { IssuesView } from "@/components/manage/ManageIssues";
import { manageCrumbs, requireManage } from "@/components/manage/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { one } from "@/lib/crm";
import type { IssuePage } from "@/lib/manage";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Вопросы руководства · OneBase") };
}

/** «Управление → Вопросы»: что решить руководству — срочность, область, ответственный, срок, решение. */
export default async function ManagePage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const options = await requireManage("/manage");
  const t = await getT();
  const sp = await searchParams;
  // Отбор по ответственному (из строки списка): имя — из справочника сотрудников.
  const ownerId = one(sp, "owner")?.match(/^[0-9a-f-]{36}$/i) ? one(sp, "owner") : undefined;
  const keys = ["q", "status", "urgency", "area", "mine", "overdue", "page"];
  const data = await apiGet<IssuePage>(`/api/manage/issues${qs({ ...Object.fromEntries(keys.map((k) => [k, one(sp, k)])), owner: ownerId, pageSize: 100 })}`, "/manage");
  const owner = ownerId ? (options.users.find((u) => u.id === ownerId) ?? { id: ownerId, name: t("сотрудник") }) : null;
  return (
    <>
      <PageHeader title={t("Вопросы руководства")} subtitle={t("Что решить, кто отвечает и к какому сроку — и что в итоге решили")}
        breadcrumbs={manageCrumbs(t, { label: t("Вопросы") })} />
      <PageBody>
        <IssuesView data={data} options={options} owner={owner} />
      </PageBody>
    </>
  );
}

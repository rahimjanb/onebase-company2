import Link from "next/link";
import { notFound, redirect } from "next/navigation";
import { LayoutGrid } from "lucide-react";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { NewTaskButton } from "@/components/tasks/TaskForm";
import { taskOptions } from "@/components/tasks/TaskListPage";
import { TaskFilters, TaskTable } from "@/components/tasks/TaskTable";
import { getT } from "@/i18n/server";
import { apiGet, apiTry } from "@/lib/server-api";
import { taskFilterKeys, type DepartmentTasks, type PageResult, type WorkTask } from "@/lib/tasks";

type SearchParams = Record<string, string | string[] | undefined>;

const one = (sp: SearchParams, key: string) => {
  const v = sp[key];
  return (Array.isArray(v) ? v[0] : v) || undefined;
};

const qs = (params: Record<string, string | number | undefined | null | false>) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== false && v !== "") p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : "";
};

export async function generateMetadata({ params }: { params: Promise<{ code: string }> }) {
  const { code } = await params;
  const departments = await apiTry<DepartmentTasks[]>("/api/work/departments");
  const name = departments?.find((d) => d.code === code)?.name;
  const t = await getT();
  return { title: name ? t("{name} · Задачи · OneBase", { name }) : t("Задачи · OneBase") };
}

/** Отдел в разделе «Задачи»: задачи отдела. */
export default async function DepartmentTasksPage({ params, searchParams }: { params: Promise<{ code: string }>; searchParams: Promise<SearchParams> }) {
  const { code } = await params;
  const sp = await searchParams;
  const returnTo = `/tasks/${code}`;
  const departments = await apiGet<DepartmentTasks[]>("/api/work/departments", returnTo);
  const department = departments.find((d) => d.code === code);
  if (!department) notFound();
  if (!department.canOpen) redirect(`/no-access?from=${encodeURIComponent(returnTo)}`);
  const t = await getT();
  const tabs = department.hasTasks ? [{ key: "office", label: t("Задачи") }] : [];
  const requested = one(sp, "tab");
  const tab = tabs.find((t) => t.key === requested)?.key ?? tabs[0]?.key;

  return (
    <>
      <PageHeader
        title={department.name}
        subtitle={t("Задачи отдела")}
        back="/tasks"
        breadcrumbs={[{ label: "OneBase", href: "/" }, { label: t("Задачи"), href: "/tasks" }, { label: department.name }]}
      />
      <PageBody>
        <div className="space-y-4">
          {tabs.length > 1 && (
            <nav aria-label={t("Разделы отдела")} className="flex gap-1 overflow-x-auto border-b border-line">
              {tabs.map((t) => (
                <Link
                  key={t.key}
                  href={`${returnTo}${qs({ tab: t.key })}`}
                  aria-current={t.key === tab ? "page" : undefined}
                  className={`-mb-px shrink-0 border-b-2 px-3 py-2.5 text-sm font-medium ${t.key === tab ? "border-accent text-accent-strong" : "border-transparent text-ink-2 hover:text-ink"}`}
                >
                  {t.label}
                </Link>
              ))}
            </nav>
          )}
          {tab === "office" && <OfficeTab code={code} sp={sp} returnTo={returnTo} />}
          {!tab && <div className="rounded-xl border border-dashed border-line bg-surface/60 px-6 py-10 text-center text-sm text-ink-3">{t("Задач у отдела пока нет")}</div>}
        </div>
      </PageBody>
    </>
  );
}

/** Задачи отдела OneBase: те же фильтры и таблица, что в «Все задачи», только по этому отделу. */
async function OfficeTab({ code, sp, returnTo }: { code: string; sp: SearchParams; returnTo: string }) {
  const t = await getT();
  const { departments, projects } = await taskOptions(returnTo);
  const filters = Object.fromEntries(taskFilterKeys.map((k) => [k, one(sp, k)]));
  const data = await apiGet<PageResult<WorkTask>>(`/api/work/tasks${qs({ ...filters, scope: "department", department: code, pageSize: 25 })}`, returnTo);
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center justify-end gap-2">
        <Link href={`/tasks/board${qs({ department: code })}`} className="inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink hover:bg-muted">
          <LayoutGrid className="size-4" /> {t("Канбан отдела")}
        </Link>
        <NewTaskButton departments={departments} projects={projects} defaultDepartment={code} />
      </div>
      <TaskFilters departments={departments} show={{ assignee: true, status: "all", dateField: true }} fixedDepartment={code} />
      <TaskTable data={data} empty="Задач отдела по этому фильтру нет." />
    </div>
  );
}

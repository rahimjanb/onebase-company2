import Link from "next/link";
import { redirect } from "next/navigation";
import { Workflow } from "lucide-react";
import { CategoriesView } from "@/components/requests/CategoriesView";
import { requireRequests } from "@/components/requests/RequestListPage";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { RequestCategory, RequestNav } from "@/lib/procurement";
import { apiGet } from "@/lib/server-api";
import { has, type Me } from "@/lib/users";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Категории закупок · OneBase") };
}

/** Категории закупок — настраивают директор и администратор (procurement.settings); остальным — в обзор раздела. */
export default async function RequestCategoriesPage() {
  await requireRequests();
  const t = await getT();
  const nav = await apiGet<RequestNav>("/api/procurement/nav", "/requests/categories");
  if (!nav.configures) redirect("/requests");
  const [categories, me] = await Promise.all([
    apiGet<RequestCategory[]>("/api/procurement/categories?all=true", "/requests/categories"),
    apiGet<Me>("/api/auth/me", "/requests/categories"),
  ]);
  const setup = ["procurement.workflow", "procurement.terms", "procurement.settings"].some((p) => has(me, p));
  return (
    <>
      <PageHeader
        title={t("Настройки заявок")}
        subtitle={t("Категории закупок; маршрут согласования и правила — в «Настройки → Отделы → Снабжение»")}
        breadcrumbs={[{ label: "OneBase", href: "/" }, { label: t("Заявки"), href: "/requests" }, { label: t("Настройки") }]}
        actions={
          setup ? (
            <Link
              href="/settings/procurement"
              className="inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink hover:bg-muted"
            >
              <Workflow className="size-4" aria-hidden />
              {t("Типы и процессы закупок")}
            </Link>
          ) : undefined
        }
      />
      <PageBody>
        <CategoriesView categories={categories} />
      </PageBody>
    </>
  );
}

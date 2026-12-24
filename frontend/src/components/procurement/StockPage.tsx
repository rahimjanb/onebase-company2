import { redirect } from "next/navigation";
import { StockActions, StockView } from "@/components/procurement/StockView";
import { PageBody, PageHeader, type Crumb } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { activeWarehouses, type Page, type RequestDepartment, type RequestFormData, type RequestNav, type StockRow, type StockSummary, type WarehousesView } from "@/lib/procurement";
import { apiGet } from "@/lib/server-api";
import { qs } from "@/lib/tasks";

export type StockSearchParams = Record<string, string | string[] | undefined>;

const one = (sp: StockSearchParams, key: string) => {
  const v = sp[key];
  return (Array.isArray(v) ? v[0] : v) || undefined;
};

/**
 * Экран склада снабжения: остатки и каталог — на складе, в резерве заявок, доступно, минимум; по выбранному складу или (?warehouse не
 * задан) по всем складам вместе. Видят кладовщик, снабжение и директор; операции (приход, выдача, списание, инвентаризация, перемещение) —
 * кладовщик, каталог — кладовщик и снабжение. Открывается из «Снабжения» и из «Склада»: path — адрес страницы (возврат после входа),
 * title и crumbs — шапка, noStock — куда вести того, кому склад снабжения не виден.
 */
export async function StockPage({ sp, path, title, crumbs, noStock }: { sp: StockSearchParams; path: string; title: string; crumbs: Crumb[]; noStock: string }) {
  const t = await getT();
  const nav = await apiGet<RequestNav>("/api/procurement/nav", path);
  if (!nav.seesStock) redirect(noStock);
  const warehouse = one(sp, "warehouse");
  const [data, summary, form, departments, stores] = await Promise.all([
    apiGet<Page<StockRow>>(
      `/api/procurement/stock${qs({
        q: one(sp, "q"),
        category: one(sp, "category"),
        filter: one(sp, "filter"),
        sort: one(sp, "sort"),
        desc: one(sp, "desc") === "1" ? "true" : undefined,
        hideEmpty: one(sp, "hideEmpty") === "1" ? "true" : undefined,
        page: one(sp, "page"),
        pageSize: 50,
        warehouse,
      })}`,
      path,
    ),
    apiGet<StockSummary>(`/api/procurement/stock/summary${qs({ warehouse })}`, path),
    apiGet<RequestFormData>("/api/procurement/form", path),
    apiGet<RequestDepartment[]>("/api/procurement/stock/departments", path),
    apiGet<WarehousesView>("/api/procurement/warehouses", path),
  ]);
  const catalog = nav.warehouse || nav.manages;
  const several = activeWarehouses(stores.warehouses).length > 1;
  return (
    <>
      <PageHeader
        title={title}
        subtitle={
          // На телефоне подзаголовка нет (макет): место — плиткам операций.
          <span className="max-lg:hidden">{several ? t("Остатки, резерв заявок, доступно и минимум — по складу или по всем") : t("Остатки, резерв заявок, доступно и минимум")}</span>
        }
        breadcrumbs={crumbs}
        actions={
          <StockActions
            warehouse={nav.warehouse}
            catalog={catalog}
            departments={departments}
            categories={form.categories}
            units={form.units}
            warehouses={stores.warehouses}
            warehouseId={warehouse ?? null}
          />
        }
      />
      <PageBody>
        <StockView
          data={data}
          summary={summary}
          categories={form.categories}
          units={form.units}
          departments={departments}
          warehouse={nav.warehouse}
          catalog={catalog}
          warehouses={stores.warehouses}
          quality={Boolean(nav.quality)}
          prices={nav.readsAll || nav.isDirector}
        />
      </PageBody>
    </>
  );
}

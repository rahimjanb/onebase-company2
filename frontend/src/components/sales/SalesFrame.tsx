import { PageBody, PageHeader, type Crumb } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { ReportPlans } from "./PlanAvailability";
import { date, dayMonth } from "@/lib/sales/format";
import { periodQuery, type SalesSearchParams } from "@/lib/sales/query";
import type { Period } from "@/lib/sales/types";

/** Чип «данные по ДД.ММ» — отчётный день идущего месяца (может быть сегодняшним — на время синхронизации); у закрытого месяца не показывается. */
async function DataThroughChip({ through }: { through: string }) {
  const t = await getT();
  return (
    <span
      className="rounded-full border border-line bg-surface px-3 py-1 text-xs tabular-nums text-ink-2 max-lg:py-1.5"
      title={t("Отчёт — по {date} включительно; за сегодняшний день — данные на время последней синхронизации Linko (каждые 30 минут)", { date: date(through) })}
    >
      {t("данные по {date}", { date: dayMonth(through) })}
    </span>
  );
}

/**
 * Заголовок и тело страницы раздела «Продажи»: «← Назад» слева, крошки, название.
 * Разделы — в верхней панели, период и «Обновить» — в полосе раздела (sales/layout.tsx).
 * period — у страниц вторички: чип «данные по ДД.ММ» справа в шапке, пока месяц идёт; какие планы заведены на месяц — переключателю плана.
 * through — тот же чип у страниц со своим периодом (обзор «Первички»): по какой день данные.
 * aside — своё содержимое справа в шапке вместо чипа («Вторичка» — «Данные по 07.11 · прошло 7 из 30 дней» с мини-полосой).
 * display — шапка и отступы по макету страницы-сводки (PageHeader variant="display"; «Вторичка»).
 * Серверный (подключают только страницы): перевод — getT(); заголовок и крошки переводит PageHeader.
 */
export async function SalesFrame({
  title,
  subtitle,
  crumbs = [],
  back,
  backLabel,
  sp,
  period,
  through,
  aside,
  display,
  children,
}: {
  title: string;
  subtitle?: React.ReactNode;
  crumbs?: Crumb[];
  back?: string;
  /** Подпись «назад» на телефоне («Первичка»). */
  backLabel?: string;
  sp: SalesSearchParams;
  period?: Period;
  through?: string | null;
  aside?: React.ReactNode;
  display?: boolean;
  children: React.ReactNode;
}) {
  const t = await getT();
  const query = periodQuery(sp);

  return (
    <>
      <PageHeader
        title={title}
        subtitle={subtitle}
        breadcrumbs={[{ label: "OneBase", href: "/" }, { label: t("Отделы"), href: "/departments" }, { label: t("Продажи"), href: query ? `/sales?${query}` : "/sales" }, ...crumbs]}
        back={back}
        backLabel={backLabel}
        variant={display ? "display" : undefined}
        actions={
          aside ?? (period && !period.closed ? <DataThroughChip through={period.dataThrough} /> : through ? <DataThroughChip through={through} /> : undefined)
        }
      />
      {period && <ReportPlans year={period.year} month={period.month} plans={period.availablePlans} />}
      <PageBody variant={display ? "display" : undefined}>{children}</PageBody>
    </>
  );
}

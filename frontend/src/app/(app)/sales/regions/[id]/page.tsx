import { notFound } from "next/navigation";
import { AkbMonthsCard } from "@/components/sales/AkbMonthsCard";
import { CollapsedSections } from "@/components/sales/bits";
import { DataQualityNotes, KpiRow, NextMonthCard, PlanFactMonths, UnassignedWarning, VolumeMix } from "@/components/sales/blocks";
import { CategoryPlanCard } from "@/components/sales/category-plan";
import { MonthCalendarTable, VisitCalendarTable } from "@/components/sales/calendars";
import { CategoryCards } from "@/components/sales/categories";
import { SalesFrame } from "@/components/sales/SalesFrame";
import { VolumeTable } from "@/components/sales/volume";
import { NotBoughtTable, NotInDirectoryTable, SameDaysTable, TeamTable } from "@/components/sales/tables";
import { getT } from "@/i18n/server";
import { apiGetOrNull } from "@/lib/server-api";
import { visibleBack, visibleCrumbs } from "@/lib/sales/access";
import { mySalesScope } from "@/lib/sales/scope-server";
import { monthGenitive, monthName } from "@/lib/sales/format";
import { apiQuery, param, periodQuery, queryWith, withQuery, type SalesSearchParams } from "@/lib/sales/query";
import type { RegionView } from "@/lib/sales/types";

export default async function RegionPage({
  params,
  searchParams,
}: {
  params: Promise<{ id: string }>;
  searchParams: Promise<SalesSearchParams>;
}) {
  const t = await getT();
  const scope = await mySalesScope(); // крошки и «Назад» — без страниц, закрытых охвату
  const [{ id }, sp] = await Promise.all([params, searchParams]);
  const path = `/sales/regions/${id}`;
  const data = await apiGetOrNull<RegionView>(`/api/sales/regions/${id}${apiQuery(sp, ["from", "to", "metric", "category"])}`, path);
  if (!data) notFound();

  const q = periodQuery(sp);
  const { period } = data;
  const from = Number(param(sp, "from") ?? 1);
  const to = Number(param(sp, "to") ?? Math.max(1, period.workedDays));
  const prevMonth = period.month === 1 ? 12 : period.month - 1;
  const cutoffDay = Number(period.previousCutoff.slice(8, 10));

  // Регион без РМ: крошки «Республика → Регион», без служебной группы «Без направления».
  const republic = { label: t("Республика"), href: withQuery("/sales/republic", q) };
  const parent = data.directionId
    ? { label: data.directionName ?? t("Направление"), href: withQuery(`/sales/directions/${data.directionId}`, q) }
    : null;

  // СВР и дилер — оргструктура OneBase («Настройки продаж»): в Linko их нет.
  const people = [data.supervisor && t("СВР: {name}", { name: data.supervisor }), data.dealer && t("дилер: {name}", { name: data.dealer })].filter(Boolean).join(", ");

  return (
    <SalesFrame
      title={data.name}
      subtitle={people || (data.isChannel ? undefined : t("СВР и дилер не указаны — их можно задать в настройках продаж"))}
      crumbs={visibleCrumbs([republic, ...(parent ? [parent] : []), { label: data.name }], scope, t("Мои регионы"))}
      back={visibleBack((parent ?? republic).href, scope)}
      sp={sp}
      period={period}
    >
      <KpiRow kpi={data.kpi} period={period} />
      <UnassignedWarning kgValue={data.unassigned.kg} share={data.unassigned.share} />

      <PlanFactMonths months={data.months} current={period.month} />
      {/* «Из чего складывается объём» — таблица по категориям (план, факт, АКБ, охват); старый ответ без неё — доли выручки полосой. */}
      {data.volume ? <VolumeTable volume={data.volume} closed={period.closed} /> : <VolumeMix categories={data.categories} />}
      {data.nextMonth && <NextMonthCard plan={data.nextMonth} rowsTitle={t("Категория")} />}
      <CategoryCards cards={data.categoryCards} scope={t("регионе")} query={queryWith(q, { region: id })} plans={data.categoryPlans} rest={data.categoryRest} />

      {/* План и факт по категориям и АКБ по месяцам — сразу под карточками, на широком экране рядом. */}
      <div key={`charts-${period.year}-${period.month}`} className={`grid grid-cols-1 items-start gap-x-6 ${data.categoryPlans.length > 0 ? "2xl:grid-cols-2" : ""}`}>
        <CategoryPlanCard rows={data.categoryPlans} total={data.categoryPlanTotal} source={data.kpi.planSource} plan={period.plan} />
        <AkbMonthsCard data={data.akbMonths} />
      </div>

      {/* Ключ по месяцу: смена месяца сбрасывает раскрытые секции, сортировки и раскрытые строки (DOC-filters §12). */}
      <CollapsedSections key={`${period.year}-${period.month}`}>
        <MonthCalendarTable
          calendar={data.calendar}
          year={period.year}
          month={period.month}
          categories={data.categories.filter((c) => c.categoryId != null).map((c) => ({ id: c.categoryId!, name: c.name }))}
        />
        <VisitCalendarTable
          rows={data.visitCalendar}
          flatten
          totalName={data.name}
          from={from}
          to={to}
          maxDay={period.daysInMonth}
          factDays={period.workedDays}
          year={period.year}
          month={period.month}
        />
        <TeamTable rows={data.team} query={q} />
        <SameDaysTable rows={data.sameDays} nameLabel={t("ТП")} hint={t("{month}, 1–{day} числа", { month: t(monthGenitive(prevMonth, t)), day: cutoffDay })} link="agent" query={q} />
        <NotBoughtTable
          rows={data.notBought}
          total={data.notBoughtTotal}
          nameLabel={t("ТП")}
          hint={t("база — {month}, кто пока молчит", { month: t(monthName(prevMonth, t)) })}
          workedDays={period.workedDays}
          daysInMonth={period.daysInMonth}
          expandable
          drill={{ query: q, regionId: id }}
        />
        {data.notInDirectory.length > 0 && <NotInDirectoryTable rows={data.notInDirectory} query={q} />}
        <DataQualityNotes quality={data.quality} period={period} republicWide />
      </CollapsedSections>
    </SalesFrame>
  );
}

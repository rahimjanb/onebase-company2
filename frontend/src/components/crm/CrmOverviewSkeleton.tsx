"use client";

import { useT } from "@/i18n/client";
import styles from "./CrmPalette.module.css";

/** Рамка содержимого «Обзора CRM»: палитра страницы и отступы (десктоп 28/32/40/32, телефон 16), между блоками 20 и 16 px. */
export const overviewFrame = `${styles.palette} min-h-full`;
export const overviewBody = "mx-auto flex max-w-[1800px] flex-col gap-4 px-4 pb-10 pt-4 md:gap-5 md:px-8 md:pt-7";
export const overviewCard = "rounded-2xl border border-line bg-surface md:rounded-xl";

const Sk = ({ className = "" }: { className?: string }) => <div className={`${styles.sk} ${className}`} />;

function CardHead({ wide = "w-40" }: { wide?: string }) {
  return (
    <div className="flex h-[52px] items-center justify-between border-b border-[var(--ov-divider)] px-5 md:h-14 md:px-6">
      <Sk className={`h-4 ${wide}`} />
      <Sk className="h-3.5 w-20" />
    </div>
  );
}

/** Блоки обзора на время загрузки (и смены года): те же карточки и ряды, на месте цифр — плашки. */
export function OverviewBlocksSkeleton() {
  return (
    <>
      {/* Долг и показатели */}
      <div className="grid gap-4 md:gap-5 xl:grid-cols-[460px_minmax(0,1fr)]">
        <div className={`${overviewCard} p-5 md:p-6`}>
          <Sk className="h-4 w-36" />
          <Sk className="mt-6 h-9 w-64 max-w-full" />
          <Sk className="mt-6 h-2 w-full rounded-full" />
          <div className="mt-5 flex justify-between">
            <Sk className="h-10 w-32" />
            <Sk className="h-10 w-28" />
          </div>
        </div>
        <div className="@container min-w-0">
          <div className="grid h-full grid-cols-2 gap-2.5 md:gap-px md:overflow-hidden md:rounded-xl md:border md:border-line md:bg-line @min-[880px]:grid-cols-4">
            {[0, 1, 2, 3].map((i) => (
              <div key={i} className={`${overviewCard} min-h-[150px] p-4 md:rounded-none md:border-0 md:p-5 @min-[880px]:min-h-[210px] @min-[880px]:p-6`}>
                <Sk className="h-3.5 w-24" />
                <Sk className="mt-5 h-6 w-32 max-w-full" />
                <Sk className="mt-2 h-4 w-24" />
              </div>
            ))}
          </div>
        </div>
      </div>

      {/* Воронка и клиенты */}
      <div className="grid gap-4 md:gap-5 xl:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
        <div className={overviewCard}>
          <CardHead wide="w-44" />
          {[0, 1, 2, 3, 4].map((i) => (
            <div key={i} className="flex items-center gap-4 border-b border-[var(--ov-divider)] px-5 py-5 last:border-0 md:px-6">
              <Sk className="h-4 w-36" />
              <Sk className="h-2 flex-1 rounded-full max-md:hidden" />
              <Sk className="ml-auto h-4 w-24" />
            </div>
          ))}
        </div>
        <div className={overviewCard}>
          <CardHead wide="w-24" />
          <div className="p-5 md:p-6">
            <Sk className="h-10 w-48" />
            <Sk className="mt-5 h-2.5 w-full rounded-full" />
            {[0, 1, 2, 3].map((i) => (
              <Sk key={i} className="mt-4 h-4 w-full" />
            ))}
          </div>
        </div>
      </div>

      {/* Долги и выручка */}
      <div className="grid gap-4 md:gap-5 xl:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
        <div className={overviewCard}>
          <CardHead wide="w-36" />
          {[0, 1, 2, 3, 4, 5].map((i) => (
            <div key={i} className="flex h-[58px] items-center gap-3 border-b border-[var(--ov-divider)] px-5 last:border-0 md:h-[50px] md:px-6">
              <Sk className="size-8 rounded-lg md:size-7" />
              <Sk className="h-4 w-40" />
              <Sk className="ml-auto h-4 w-24" />
            </div>
          ))}
        </div>
        <div className={overviewCard}>
          <CardHead wide="w-44" />
          <div className="flex h-[180px] items-end gap-2 p-6 md:h-[300px]">
            {Array.from({ length: 12 }, (_, i) => (
              <Sk key={i} className="flex-1" />
            ))}
          </div>
        </div>
      </div>
    </>
  );
}

/** Вся страница на время перехода в «Обзор CRM» (RouteSkeleton по адресу /crm): шапка и блоки. */
export function CrmOverviewSkeleton() {
  const t = useT();
  return (
    <div className={overviewFrame} aria-busy="true" aria-label={t("Загрузка")}>
      <div className={overviewBody}>
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div>
            <Sk className="h-3 w-24 max-lg:hidden" />
            <Sk className="mt-2 h-7 w-48" />
            <Sk className="mt-2 h-4 w-80 max-w-full max-md:hidden" />
          </div>
          <div className="flex gap-2">
            <Sk className="h-9 w-44 max-md:hidden" />
            <Sk className="h-9 w-28 max-md:hidden" />
            <Sk className="h-9 w-40" />
          </div>
        </div>
        <OverviewBlocksSkeleton />
      </div>
    </div>
  );
}

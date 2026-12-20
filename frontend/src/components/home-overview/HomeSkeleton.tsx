"use client";

import crmPalette from "@/components/crm/CrmPalette.module.css";
import { useT } from "@/i18n/client";
import { card, Sk, SkeletonCard } from "./kit";
import styles from "./home.module.css";

/** Переход на главную: сразу макет «Обзора» (те же отступы и формы блоков), данные приходят следом — без общего индикатора. */
export function HomeSkeleton() {
  const t = useT();
  const kpi = (i: number) => (
    <div key={i} aria-hidden className={`${card} flex min-h-[176px] flex-col gap-3 p-5 ${i >= 4 ? "max-xl:hidden" : ""}`}>
      <Sk className="h-3.5 w-28" />
      <Sk className="h-7 w-32" />
      <Sk className="h-2 w-full rounded-full" />
      <Sk className="h-3 w-3/4" />
    </div>
  );
  return (
    <div data-mobile-home className={`${crmPalette.palette} min-h-full`} role="status" aria-label={t("Загрузка")}>
      <div className={`${styles.home} mx-auto flex w-full max-w-[1800px] flex-col gap-4 overflow-x-clip px-4 pb-10 pt-4 md:gap-5 md:px-8 md:pb-12 md:pt-7`}>
        <div className="flex flex-col gap-2">
          <Sk className="h-3 w-56" />
          <Sk className="h-8 w-72 max-w-full" />
          <Sk className="h-3.5 w-52 max-md:hidden" />
        </div>
        <div className={`${card} flex flex-col gap-3 p-5`}>
          <Sk className="h-4 w-44" />
          <Sk className="h-3 w-64 max-w-full" />
          <div className="mt-2 grid grid-cols-1 gap-4 md:grid-cols-2 min-[1400px]:grid-cols-3">
            {Array.from({ length: 6 }, (_, i) => (
              <div key={i} className={`flex items-center gap-3 ${i >= 3 ? "max-md:hidden" : ""}`}>
                <Sk className="size-8 rounded-lg" />
                <div className="flex flex-1 flex-col gap-1.5">
                  <Sk className="h-3.5 w-3/4" />
                  <Sk className="h-3 w-1/2" />
                </div>
              </div>
            ))}
          </div>
        </div>
        <div className="grid grid-cols-2 gap-3 md:gap-4 lg:grid-cols-3 xl:grid-cols-5 xl:gap-5">{[0, 1, 2, 3, 4].map(kpi)}</div>
        <div className="grid grid-cols-1 gap-4 xl:grid-cols-[540px_minmax(0,1fr)] xl:gap-5">
          <SkeletonCard rows={5} tall />
          <SkeletonCard rows={5} tall className="max-md:hidden" />
        </div>
      </div>
    </div>
  );
}

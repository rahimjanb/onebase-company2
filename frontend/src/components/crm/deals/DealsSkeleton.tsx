"use client";

import { useT } from "@/i18n/client";
import palette from "../CrmPalette.module.css";
import styles from "./deals.module.css";

const Sk = ({ className = "" }: { className?: string }) => <div className={`${palette.sk} ${className}`} />;

/** Карточка-заготовка: название, клиент, сумма и вероятность. */
function CardSk({ mobile = false }: { mobile?: boolean }) {
  return (
    <div className={`border border-line bg-surface ${mobile ? "rounded-[14px] p-3.5" : "rounded-[10px] p-3"}`}>
      <Sk className="h-3.5 w-[85%]" />
      <Sk className="mt-2 h-3 w-1/2" />
      <div className="mt-3 flex items-center justify-between border-t border-[var(--ov-divider)] pt-3">
        <Sk className="h-3.5 w-24" />
        <Sk className="h-4 w-9" />
      </div>
    </div>
  );
}

/**
 * «Сделки» на время загрузки: та же рамка, шапка, отборы, полоса этапов и колонки доски (десктоп), плашки этапов, итог этапа и карточки
 * (телефон) — на месте данных плашки.
 */
export function DealsSkeleton() {
  const t = useT();
  return (
    <div className={`${palette.palette} ${styles.deals} min-h-full`} aria-busy="true">
      <div className="mx-auto flex w-full max-w-[1800px] flex-col gap-3.5 px-4 pb-10 pt-4 lg:gap-5 lg:px-8 lg:pt-7">
        <span className="sr-only" role="status">
          {t("Загрузка…")}
        </span>
        <header className="flex items-center justify-between gap-6 lg:items-end">
          <div>
            <Sk className="mb-2.5 h-3 w-36 max-lg:hidden" />
            <h1 className="text-[24px] font-semibold leading-tight tracking-[-0.5px] text-ink lg:text-[28px]">{t("Сделки")}</h1>
            <Sk className="mt-2.5 h-3.5 w-72 max-lg:hidden" />
          </div>
          <div className="flex items-center gap-3">
            <Sk className="h-9 w-28 rounded-[10px] max-lg:hidden" />
            <Sk className="h-9 w-40 rounded-[10px] max-lg:hidden" />
            <Sk className="size-10 rounded-full lg:hidden" />
          </div>
        </header>

        {/* Десктоп */}
        <div className="flex flex-col gap-5 max-lg:hidden">
          <div className="flex items-center gap-2.5">
            <Sk className="h-9 w-[340px] rounded-[10px] max-xl:w-[280px]" />
            <Sk className="h-9 w-[200px] rounded-[10px]" />
            <Sk className="h-9 w-[200px] rounded-[10px]" />
            <Sk className="h-6 w-32" />
            <Sk className="ml-auto h-9 w-[210px] rounded-[10px]" />
          </div>
          <div className="grid grid-cols-10 overflow-hidden rounded-xl border border-line bg-surface">
            {Array.from({ length: 10 }, (_, i) => (
              <div key={i} className="border-l border-line px-4 pb-3.5 pt-3 first:border-l-0">
                <Sk className="h-1 w-full rounded-full" />
                <Sk className="mt-3 h-3 w-3/4" />
                <Sk className="mt-3 h-5 w-10" />
                <Sk className="mt-2 h-3 w-4/5" />
              </div>
            ))}
          </div>
          <div className="flex h-[560px] gap-3 overflow-hidden">
            {[4, 3, 3, 2, 2, 1, 1].map((n, i) => (
              <div key={i} className="flex w-[248px] shrink-0 flex-col gap-2 rounded-xl bg-[var(--dl-column)] p-2">
                <div className="flex items-center justify-between px-1 py-1.5">
                  <Sk className="h-3.5 w-28" />
                  <Sk className="h-5 w-7" />
                </div>
                <Sk className="mx-1 mb-1 h-3 w-36" />
                {Array.from({ length: n }, (_, j) => (
                  <CardSk key={j} />
                ))}
              </div>
            ))}
          </div>
        </div>

        {/* Телефон */}
        <div className="flex flex-col gap-3.5 lg:hidden">
          <div className="flex gap-2">
            <Sk className="h-[42px] flex-1 rounded-xl" />
            <Sk className="size-[42px] rounded-xl" />
          </div>
          <div className="flex gap-2 overflow-hidden">
            <Sk className="h-8 w-28 shrink-0 rounded-2xl" />
            <Sk className="h-8 w-28 shrink-0 rounded-2xl" />
            <Sk className="h-8 w-32 shrink-0 rounded-2xl" />
          </div>
          <div className="-mx-4 flex gap-2 overflow-hidden px-4">
            {[0, 1, 2, 3].map((i) => (
              <Sk key={i} className="h-16 w-32 shrink-0 rounded-xl" />
            ))}
          </div>
          <div className="rounded-xl border border-line bg-surface p-4">
            <Sk className="h-3.5 w-40" />
            <Sk className="mt-4 h-7 w-44" />
            <div className="mt-4 grid grid-cols-2 gap-3 border-t border-[var(--ov-divider)] pt-3">
              <Sk className="h-8 w-24" />
              <Sk className="ml-auto h-8 w-28" />
            </div>
          </div>
          <Sk className="mt-1 h-4 w-24" />
          {[0, 1, 2].map((i) => (
            <CardSk key={i} mobile />
          ))}
        </div>
      </div>
    </div>
  );
}

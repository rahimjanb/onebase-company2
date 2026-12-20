"use client";

import { RotateCw, TriangleAlert } from "lucide-react";
import { useT } from "@/i18n/client";
import { card, EmptyCard, GoodsFrame, primaryButton, Sk } from "./kit";

/*
 * Заготовки «Остатков» и «Плана закупок» на время загрузки (loading.tsx): та же форма, что у страниц — шапка, показатели, вкладки и отборы,
 * строки таблицы или карточки поставщиков; на телефоне — свежесть 1С, плитки, поиск, чипы и карточки.
 */

function HeaderSkeleton({ actions }: { actions: number[] }) {
  return (
    <>
      <div className="flex items-end justify-between gap-4 max-lg:hidden">
        <div>
          <Sk className="h-3 w-40" />
          <Sk className="mt-3 h-7 w-44" />
          <Sk className="mt-2.5 h-4 w-[420px]" />
        </div>
        <div className="flex gap-2.5">
          {actions.map((w, i) => (
            <Sk key={i} className="h-9" style={{ width: w }} />
          ))}
        </div>
      </div>
      <div className="flex items-center justify-between lg:hidden">
        <Sk className="h-7 w-48 rounded-full" />
        <Sk className="h-9 w-24" />
      </div>
    </>
  );
}

/** Карточки показателей: на компьютере — в ряд; на телефоне — плитки 2×2 («Остатки») или одна сводка («План закупок»). */
function KpiSkeleton({ count, summary = false }: { count: number; summary?: boolean }) {
  return (
    <>
      <div className="grid gap-4 max-lg:hidden" style={{ gridTemplateColumns: `repeat(${count}, minmax(0, 1fr))` }}>
        {Array.from({ length: count }, (_, i) => (
          <div key={i} className="rounded-xl border border-line bg-surface p-5">
            <div className="flex items-center gap-2.5">
              <Sk className="size-[26px]" />
              <Sk className="h-3.5 w-32" />
            </div>
            <Sk className="mt-4 h-[26px] w-36" />
            <Sk className="mt-3 h-3 w-44" />
          </div>
        ))}
      </div>
      {summary ? (
        <div className="rounded-2xl border border-line bg-surface p-4 lg:hidden">
          <Sk className="h-3.5 w-28" />
          <Sk className="mt-3 h-8 w-40" />
          <Sk className="mt-2.5 h-3 w-56 max-w-full" />
          <div className="mt-4 grid grid-cols-3 gap-3 border-t border-[var(--gd-divider)] pt-3.5">
            {Array.from({ length: 3 }, (_, i) => (
              <div key={i}>
                <Sk className="h-3 w-16" />
                <Sk className="mt-2 h-5 w-10" />
              </div>
            ))}
          </div>
        </div>
      ) : (
      <div className="grid grid-cols-2 gap-2.5 lg:hidden">
        {Array.from({ length: 4 }, (_, i) => (
          <div key={i} className="rounded-[14px] border border-line bg-surface p-3.5">
            <Sk className="h-3.5 w-20" />
            <Sk className="mt-2.5 h-6 w-24" />
            <Sk className="mt-2 h-3 w-28" />
          </div>
        ))}
      </div>
      )}
    </>
  );
}

/** «Остатки» загружаются. */
export function StockSkeleton() {
  return (
    <GoodsFrame busy>
      <HeaderSkeleton actions={[176, 110]} />
      <KpiSkeleton count={4} />
      <div className="flex flex-col gap-[18px] max-lg:hidden">
        <div className="flex h-11 items-center gap-8 border-b border-line">
          {[70, 150, 140, 140, 120, 100].map((w, i) => (
            <Sk key={i} className="h-4" style={{ width: w }} />
          ))}
        </div>
        <div className="flex gap-2.5">
          {[320, 190, 170, 200, 180].map((w, i) => (
            <Sk key={i} className="h-9" style={{ width: w }} />
          ))}
        </div>
      </div>
      <div className="flex flex-col gap-3 lg:hidden">
        <Sk className="h-[42px] w-full rounded-xl" />
        <div className="flex gap-2 overflow-hidden">
          {[90, 170, 150].map((w, i) => (
            <Sk key={i} className="h-9 shrink-0 rounded-full" style={{ width: w }} />
          ))}
        </div>
      </div>
      <div className={`${card} overflow-hidden max-lg:hidden`}>
        <div className="h-10 border-b border-line bg-[var(--gd-head)]" />
        {Array.from({ length: 8 }, (_, i) => (
          <div key={i} className="flex h-14 items-center gap-6 border-b border-[var(--gd-divider)] px-5 last:border-0">
            <div className="w-[300px]">
              <Sk className="h-4 w-56" />
              <Sk className="mt-1.5 h-3 w-32" />
            </div>
            <Sk className="ml-auto h-4 w-20" />
            <Sk className="h-4 w-16" />
            <Sk className="h-2 w-[120px] rounded-full" />
            <Sk className="h-4 w-14" />
            <Sk className="h-4 w-20" />
            <Sk className="h-4 w-16" />
            <Sk className="h-6 w-28 rounded-md" />
          </div>
        ))}
      </div>
      <div className="flex flex-col gap-2.5 lg:hidden">
        {Array.from({ length: 4 }, (_, i) => (
          <div key={i} className={`${card} p-3.5`}>
            <div className="flex justify-between gap-3">
              <Sk className="h-4 w-52" />
              <Sk className="h-6 w-16 rounded-md" />
            </div>
            <Sk className="mt-2 h-3 w-32" />
            <Sk className="mt-3 h-2 w-full rounded-full" />
            <div className="mt-3 grid grid-cols-3 gap-2">
              {[0, 1, 2].map((j) => (
                <Sk key={j} className="h-8" />
              ))}
            </div>
          </div>
        ))}
      </div>
    </GoodsFrame>
  );
}

/** «План закупок» загружается. */
export function PlanSkeleton() {
  return (
    <GoodsFrame busy>
      <HeaderSkeleton actions={[140]} />
      <div className="flex gap-2.5 max-lg:hidden">
        {[300, 250, 170, 190, 180, 180].map((w, i) => (
          <Sk key={i} className="h-9" style={{ width: w }} />
        ))}
      </div>
      <Sk className="h-[42px] rounded-xl lg:hidden" />
      <div className="flex gap-2 overflow-hidden lg:hidden">
        {[120, 130, 130].map((w, i) => (
          <Sk key={i} className="h-9 shrink-0 rounded-full" style={{ width: w }} />
        ))}
      </div>
      <KpiSkeleton count={3} summary />
      {Array.from({ length: 2 }, (_, i) => (
        <div key={i} className={`${card} overflow-hidden`}>
          <div className="flex items-center gap-4 border-b border-[var(--gd-divider)] px-5 py-4 max-lg:px-3.5">
            <Sk className="size-10 rounded-[10px]" />
            <div className="flex-1">
              <Sk className="h-4 w-44" />
              <Sk className="mt-1.5 h-3 w-64 max-w-full" />
            </div>
            <Sk className="h-9 w-28 max-lg:hidden" />
          </div>
          {Array.from({ length: 3 }, (_, j) => (
            <div key={j} className="flex h-14 items-center gap-6 border-b border-[var(--gd-divider)] px-5 last:border-0 max-lg:px-3.5">
              <Sk className="h-4 w-56" />
              <Sk className="ml-auto h-7 w-28 rounded-lg" />
              <Sk className="h-4 w-20 max-lg:hidden" />
            </div>
          ))}
        </div>
      ))}
    </GoodsFrame>
  );
}

/** Экран не открылся (error.tsx): заголовок и сообщение с «Повторить» — страница запрашивается заново. */
export function GoodsScreenError({ title, message, digest, retry }: { title: string; message: string; digest?: string; retry: () => void }) {
  const t = useT();
  return (
    <GoodsFrame>
      <h1 className="text-[24px] font-semibold leading-tight tracking-[-0.5px] text-ink lg:text-[28px]">{t(title)}</h1>
      <EmptyCard
        role="alert"
        icon={TriangleAlert}
        tone="bad"
        title={t(message)}
        text={
          <>
            {t("Сервер OneBase не ответил или вернул ошибку. Попробуйте ещё раз через несколько секунд.")}
            {digest && <span className="mt-2 block text-xs text-ink-3">{t("Код ошибки: {code}", { code: digest })}</span>}
          </>
        }
        action={
          <button type="button" onClick={() => retry()} className={primaryButton}>
            <RotateCw className="size-4" aria-hidden />
            {t("Повторить")}
          </button>
        }
      />
    </GoodsFrame>
  );
}

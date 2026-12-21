"use client";

import { Loader2 } from "lucide-react";
import { useT } from "@/i18n/client";
import palette from "../CrmPalette.module.css";
import s from "./quote.module.css";

const bone = "animate-pulse rounded-md bg-[var(--kp-plate)]";

function CardBone({ rows = 3, step }: { rows?: number; step?: number }) {
  return (
    <div className="rounded-xl border border-[var(--kp-border)] bg-[var(--kp-card)] max-md:rounded-2xl">
      <div className="flex h-[60px] items-center gap-3 border-b border-[var(--kp-divider)] px-4 md:px-5">
        <span className={`${bone} size-7 rounded-lg ${step ? "max-md:rounded-full" : ""}`} />
        <span className={`${bone} h-4 w-36`} />
      </div>
      <div className="space-y-3 p-4 md:p-5">
        {Array.from({ length: rows }, (_, i) => (
          <span key={i} className={`${bone} block h-10 ${i % 2 ? "w-4/5" : "w-full"}`} />
        ))}
      </div>
    </div>
  );
}

/** Заготовка экрана КП на время загрузки: шапка, покупатель, спецификация, справа — параметры и тёмный итог; крутилка — для чтения экранами. */
export function QuoteSkeleton() {
  const t = useT();
  return (
    <div className={`${palette.palette} ${s.kp} min-h-full`} aria-busy="true">
      <div className="mx-auto w-full max-w-[1600px] px-4 pt-3 md:px-8 md:pt-6">
        <p role="status" className="sr-only">
          {t("Загрузка КП…")}
        </p>
        <div className="mb-5 max-md:hidden">
          <span className={`${bone} block h-4 w-16`} />
          <span className={`${bone} mt-4 block h-3 w-56`} />
          <div className="mt-3 flex items-end justify-between">
            <div>
              <span className={`${bone} block h-8 w-56`} />
              <span className={`${bone} mt-2 block h-4 w-80`} />
            </div>
            <span className="inline-flex items-center gap-2 text-[13px] text-[var(--kp-ink3)]">
              <Loader2 className="size-4 animate-spin" aria-hidden /> {t("Загрузка…")}
            </span>
          </div>
        </div>
        <div className="mb-3 flex h-[60px] items-center gap-3 md:hidden">
          <span className={`${bone} size-10 rounded-full`} />
          <div className="flex-1">
            <span className={`${bone} block h-4 w-32`} />
            <span className={`${bone} mt-1.5 block h-3 w-44`} />
          </div>
          <Loader2 className="size-5 animate-spin text-[var(--kp-ink3)]" aria-hidden />
        </div>
        <div className={s.layout}>
          <div className={s.main}>
            <CardBone rows={3} step={1} />
            <CardBone rows={4} step={2} />
            <CardBone rows={2} step={3} />
          </div>
          <div className={`${s.aside} max-md:hidden`}>
            <CardBone rows={2} />
            <CardBone rows={2} />
            <div className={s.asideTotal}>
              <div className={`${s.total} h-[260px] animate-pulse rounded-xl`} />
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

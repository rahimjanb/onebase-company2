"use client";

import { RotateCw, TriangleAlert } from "lucide-react";
import palette from "@/components/crm/CrmPalette.module.css";
import { useT } from "@/i18n/client";

/** «Сделки» не загрузились (итоги этапов, колонки или таблица): сообщение и «Повторить» — данные запрашиваются заново (retry). */
export default function DealsError({ error, retry }: { error: Error & { digest?: string }; retry: () => void }) {
  const t = useT();
  return (
    <div className={`${palette.palette} min-h-full`}>
      <div className="mx-auto flex w-full max-w-[1800px] flex-col gap-4 px-4 pb-10 pt-4 lg:gap-5 lg:px-8 lg:pt-7">
        <h1 className="text-[24px] font-semibold leading-tight tracking-[-0.5px] text-ink lg:text-[28px]">{t("Сделки")}</h1>
        <div role="alert" className="flex flex-col items-center rounded-xl border border-line bg-surface px-6 py-14 text-center">
          <span className="grid size-11 place-items-center rounded-xl bg-bad-soft text-[var(--ov-bad-ink)]">
            <TriangleAlert className="size-5" aria-hidden />
          </span>
          <p className="mt-4 text-[15px] font-semibold text-ink">{t("Не удалось загрузить сделки")}</p>
          <p className="mt-1.5 max-w-[420px] text-sm leading-relaxed text-ink-2">
            {t("Сервер OneBase не ответил или вернул ошибку. Попробуйте ещё раз через несколько секунд.")}
          </p>
          {error.digest && <p className="mt-2 text-xs text-ink-3">{t("Код ошибки: {code}", { code: error.digest })}</p>}
          <button
            type="button"
            onClick={() => retry()}
            className="mt-5 inline-flex h-9 items-center gap-2 rounded-[10px] bg-accent px-4 text-sm font-semibold text-white hover:bg-[var(--ov-accent-hover)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent focus-visible:ring-offset-2"
          >
            <RotateCw className="size-4" aria-hidden />
            {t("Повторить")}
          </button>
        </div>
      </div>
    </div>
  );
}

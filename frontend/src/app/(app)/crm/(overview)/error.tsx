"use client";

import { RotateCw, TriangleAlert } from "lucide-react";
import { useT } from "@/i18n/client";
import { overviewBody, overviewCard, overviewFrame } from "@/components/crm/CrmOverviewSkeleton";

/**
 * «Обзор CRM» не загрузился: все блоки страницы — из одного ответа сервера, поэтому ошибка одна на страницу, а не по карточке; «Повторить»
 * запрашивает данные заново (retry).
 */
export default function CrmOverviewError({ error, retry }: { error: Error & { digest?: string }; retry: () => void }) {
  const t = useT();
  return (
    <div className={overviewFrame}>
      <div className={overviewBody}>
        <h1 className="text-[24px] font-semibold leading-tight tracking-[-0.5px] text-ink md:text-[28px]">{t("Обзор CRM")}</h1>
        <div role="alert" className={`${overviewCard} flex flex-col items-center px-6 py-14 text-center`}>
          <span className="grid size-11 place-items-center rounded-xl bg-bad-soft text-[var(--ov-bad-ink)]">
            <TriangleAlert className="size-5" aria-hidden />
          </span>
          <p className="mt-4 text-[15px] font-semibold text-ink">{t("Не удалось загрузить обзор CRM")}</p>
          <p className="mt-1.5 max-w-[420px] text-sm leading-relaxed text-ink-2">
            {t("Сервер OneBase не ответил или вернул ошибку. Попробуйте ещё раз через несколько секунд.")}
          </p>
          {error.digest && <p className="mt-2 text-xs text-ink-3">{t("Код ошибки: {code}", { code: error.digest })}</p>}
          <button
            type="button"
            onClick={() => retry()}
            className="mt-5 inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-4 text-sm font-semibold text-white hover:bg-[var(--ov-accent-hover)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent focus-visible:ring-offset-2"
          >
            <RotateCw className="size-4" aria-hidden />
            {t("Повторить")}
          </button>
        </div>
      </div>
    </div>
  );
}

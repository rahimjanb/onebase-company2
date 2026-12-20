"use client";

import { useEffect, useRef } from "react";
import { ArrowDownWideNarrow, ChevronDown, Loader2 } from "lucide-react";
import { useT } from "@/i18n/client";
import { stageLabels, type DealRow, type DealStage, type StageInfo } from "@/lib/crm";
import { amountIn, nonZero, probabilityLabel, secondCurrency, type Column, type StageTotal } from "@/lib/crm-deals";
import { compactAmount } from "@/lib/crm-overview";
import { plural } from "@/lib/quotes";
import { DealTile, useUnits } from "./DealsBoard";
import styles from "./deals.module.css";
import { focusRing, shortMoney, stageColor } from "./ui";

/** Порядок списка (параметры sort и desc адреса — те же, что у таблицы): по умолчанию — сначала новые. */
export const SORTS = [
  { value: "", label: "Сначала новые" },
  { value: "amount:desc", label: "По сумме" },
  { value: "close", label: "По сроку закрытия" },
  { value: "updated", label: "Недавно изменённые" },
] as const;

/**
 * Телефон: один этап за раз. Плашки этапов (прокрутка вбок, выбранная — залита акцентом и сама прокручивается в зону видимости), итог
 * этапа, «N сделок» и порядок, список карточек и «Показать ещё N». Смена этапа — меню карточки «⋮ → Сменить этап», без перетаскивания.
 */
export function DealsMobile({
  stages,
  totals,
  columns,
  stage,
  onStage,
  sort,
  onSort,
  onMenu,
  onMore,
  loading,
}: {
  stages: StageInfo[];
  totals: StageTotal[];
  columns: Column[];
  stage: DealStage;
  onStage: (stage: DealStage) => void;
  sort: string;
  onSort: (value: string) => void;
  onMenu: (deal: DealRow) => void;
  onMore: (stage: DealStage) => void;
  loading: boolean;
}) {
  const t = useT();
  const column = columns.find((c) => c.stage === stage);
  const total = totals.find((x) => x.stage === stage);
  const info = stages.find((s) => s.stage === stage);
  const count = column?.total ?? total?.deals ?? 0;
  const rest = column ? Math.max(0, column.total - column.items.length) : 0;
  return (
    <div className="flex flex-col gap-3.5">
      <StagePills stages={stages} totals={totals} stage={stage} onStage={onStage} />
      <StageSummary stage={stage} total={total} probability={probabilityLabel(total, info?.probability)} />
      <div className="flex items-center justify-between gap-3 pt-1" id="deals-mobile-list-head">
        <h2 className="text-[15px] font-semibold text-ink">
          {count} {t(plural(count, "сделка", "сделки", "сделок"))}
        </h2>
        <label className={`relative inline-flex h-9 items-center gap-1.5 rounded-lg px-1 text-sm text-ink-2 focus-within:ring-2 focus-within:ring-accent`}>
          <ArrowDownWideNarrow className="size-4" aria-hidden />
          <span>{t(SORTS.find((s) => s.value === sort)?.label ?? SORTS[0].label)}</span>
          <ChevronDown className="size-3.5" aria-hidden />
          <select value={sort} onChange={(e) => onSort(e.target.value)} aria-label={t("Порядок")} className="absolute inset-0 cursor-pointer opacity-0">
            {SORTS.map((s) => (
              <option key={s.value} value={s.value}>
                {t(s.label)}
              </option>
            ))}
          </select>
        </label>
      </div>
      {column && column.items.length > 0 ? (
        <ul className="flex flex-col gap-2.5" aria-labelledby="deals-mobile-list-head">
          {column.items.map((d) => (
            <DealTile key={d.id} deal={d} variant="list" onMenu={onMenu} />
          ))}
        </ul>
      ) : (
        <p className="rounded-[14px] border border-dashed border-line-strong px-4 py-10 text-center text-sm text-ink-3">{t("На этом этапе сделок нет.")}</p>
      )}
      {rest > 0 && (
        <button type="button" onClick={() => onMore(stage)} disabled={loading}
          className={`inline-flex h-11 w-full items-center justify-center gap-1.5 rounded-xl border border-line bg-surface text-sm font-semibold text-[var(--ov-link)] disabled:opacity-60 ${focusRing}`}>
          {loading ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <ChevronDown className="size-4" aria-hidden />}
          {t("Показать ещё {n}", { n: rest })}
        </button>
      )}
    </div>
  );
}

/** Плашки этапов: высота 64 px, выбранная — акцентная; при открытии и смене выбранная прокручивается в зону видимости. */
function StagePills({ stages, totals, stage, onStage }: { stages: StageInfo[]; totals: StageTotal[]; stage: DealStage; onStage: (stage: DealStage) => void }) {
  const t = useT();
  const rail = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const box = rail.current;
    const el = box?.querySelector<HTMLElement>(`[data-stage="${stage}"]`);
    if (!box || !el) return;
    // Прокрутка только ряда (не страницы): выбранная плашка — по центру, насколько возможно.
    box.scrollTo({ left: Math.max(0, el.offsetLeft - box.offsetLeft - (box.clientWidth - el.offsetWidth) / 2), behavior: "auto" });
  }, [stage]);
  return (
    <div ref={rail} role="tablist" aria-label={t("Этапы воронки")} className={`${styles.rail} -mx-4 flex gap-2 px-4 py-0.5`}>
      {stages.map((s) => {
        const deals = totals.find((x) => x.stage === s.stage)?.deals ?? 0;
        const active = s.stage === stage;
        return (
          <button
            key={s.stage}
            type="button"
            role="tab"
            data-stage={s.stage}
            aria-selected={active}
            onClick={() => onStage(s.stage)}
            className={`flex h-16 shrink-0 flex-col justify-center rounded-xl border px-3.5 text-left ${focusRing} ${
              active ? "border-accent bg-accent text-white" : "border-line bg-surface text-ink"
            }`}
          >
            <span className="flex items-center gap-2 whitespace-nowrap text-[13px] font-semibold">
              <span className="size-2 shrink-0 rounded-full" style={{ background: active ? "#fff" : stageColor(s.stage, deals === 0) }} aria-hidden />
              {t(stageLabels[s.stage])}
            </span>
            <span className={`mt-1 whitespace-nowrap text-xs tabular-nums ${active ? "text-white/85" : "text-ink-3"}`}>
              {deals} {t(plural(deals, "сделка", "сделки", "сделок"))}
            </span>
          </button>
        );
      })}
    </div>
  );
}

/** Итог этапа: сумма крупно (основная валюта), снизу — вторая валюта и сумма с учётом вероятности. Нулевые суммы — «Сумма не указана». */
function StageSummary({ stage, total, probability }: { stage: DealStage; total: StageTotal | undefined; probability: string }) {
  const t = useT();
  const units = useUnits();
  const amounts = nonZero(total?.amount ?? []);
  const main = amounts[0];
  const other = secondCurrency(amounts);
  const otherAmount = amountIn(amounts, other);
  const weighted = main ? amountIn(total?.weighted ?? [], main.currency) : 0;
  return (
    <section className="rounded-xl border border-line bg-surface p-4" aria-label={t("Сумма этапа «{stage}»", { stage: t(stageLabels[stage]) })}>
      <div className="flex items-start justify-between gap-3">
        <h2 className="text-sm text-ink-2">{t("Сумма этапа «{stage}»", { stage: t(stageLabels[stage]) })}</h2>
        {probability && (
          <span className="shrink-0 rounded-md bg-accent-soft px-2 py-0.5 text-xs font-semibold tabular-nums text-[var(--ov-link)]">{t("вер. {p}", { p: probability })}</span>
        )}
      </div>
      <div className="mt-3 flex min-w-0 items-baseline gap-1.5">
        {main ? (
          <>
            <span className="truncate text-[28px] font-semibold leading-none tracking-[-0.5px] tabular-nums text-ink">{compactAmount(main.amount, units)}</span>
            <span className="text-sm text-ink-3">{main.currency}</span>
          </>
        ) : (
          <span className="text-lg text-ink-3">{(total?.deals ?? 0) > 0 ? t("Сумма не указана") : "—"}</span>
        )}
      </div>
      <dl className="mt-4 grid grid-cols-2 gap-3 border-t border-[var(--ov-divider)] pt-3 text-sm">
        <div className="min-w-0">
          <dt className="text-xs text-ink-3">{t("В {currency}", { currency: other })}</dt>
          <dd className="mt-0.5 truncate font-semibold tabular-nums text-ink">{otherAmount ? shortMoney({ currency: other, amount: otherAmount }, units) : "—"}</dd>
        </div>
        <div className="min-w-0 text-right">
          <dt className="text-xs text-ink-3">{t("С учётом вероятности")}</dt>
          <dd className="mt-0.5 truncate font-semibold tabular-nums text-ink">{main && weighted ? shortMoney({ currency: main.currency, amount: weighted }, units) : "—"}</dd>
        </div>
      </dl>
    </section>
  );
}

"use client";

import { Gauge } from "lucide-react";
import { useT } from "@/i18n/client";
import { belowPlan, parseNum } from "@/lib/quote-form";
import { marginTone, planGap, shortMoney } from "@/lib/quotes";
import s from "./quote.module.css";
import { Card, focusRing, ghostButton, money, pct, useQuote } from "./ui";

const SCALE = 60;

const toneInk = { ok: "text-[var(--kp-ok-ink)]", warn: "text-[var(--kp-warn-ink)]", bad: "text-[var(--kp-bad-ink)]" } as const;
const toneFill = { ok: "bg-[var(--kp-ok)]", warn: "bg-[var(--kp-warn)]", bad: "bg-[var(--kp-bad)]" } as const;
const toneChip = {
  ok: "bg-[var(--kp-ok-soft)] text-[var(--kp-ok-ink)]",
  warn: "bg-[var(--kp-warn-soft)] text-[var(--kp-warn-ink)]",
  bad: "bg-[var(--kp-bad-soft)] text-[var(--kp-bad-ink)]",
} as const;

/**
 * Шаг 3 «Маржа по КП» (только с правом видеть себестоимость): маржа КП крупно (цвет — к плану), наценка, шкала 0–60 % с отметкой плана,
 * отклонение в п. п. и в сумах; выручка, себестоимость, прибыль; маржа и прибыль по позициям (нажатие подсвечивает строку). Внизу — позиции
 * ниже плана и «Применить план ко всем».
 */
export function QuoteMargin({ onHighlight, onApplyPlan }: { onHighlight: (key: string) => void; onApplyPlan: () => void }) {
  const t = useT();
  const { form, calc, plan, editable } = useQuote();
  const tone = marginTone(calc.margin, plan);
  const gap = planGap(calc, plan);
  const below = belowPlan(form, calc, plan);
  const rows = form.lines.map((l, i) => ({ key: l.key, n: i + 1, name: l.name.trim() || t("Позиция {n}", { n: i + 1 }), r: calc.lines[i] }));
  const maxProfit = Math.max(1, ...rows.map((x) => Math.abs(x.r?.profit ?? 0)));
  const position = (v: number) => `${(Math.min(Math.max(v, 0), SCALE) / SCALE) * 100}%`;

  return (
    <Card icon={<Gauge className="size-4" />} title={t("Маржа по КП")} step={3} bodyClass="" id="kp-margin">
      <div className="@container">
        <div className="grid divide-[var(--kp-divider)] @max-[720px]:divide-y @min-[720px]:grid-cols-[minmax(0,1.05fr)_minmax(0,0.9fr)_minmax(0,1.3fr)] @min-[720px]:divide-x">
          {/* Маржа и шкала */}
          <div className="p-4 md:p-5" aria-live="polite">
            <p className="text-[12.5px] font-medium text-[var(--kp-ink2)]">{t("Маржа КП")}</p>
            <p className={`mt-1 text-[34px] font-bold leading-none tracking-[-0.5px] tabular-nums ${tone ? toneInk[tone] : "text-[var(--kp-ink3)]"}`}>
              {calc.margin === null ? "—" : `${pct(calc.margin)} %`}
            </p>
            <p className="mt-1.5 text-[12.5px] text-[var(--kp-ink3)]">
              {calc.markup === null ? t("наценка —") : t("наценка {m} %", { m: pct(calc.markup) })}
            </p>
            <div className="mt-4">
              <div className={s.scale} role="img"
                aria-label={t("Шкала маржи 0–60 %: маржа {m} %, план {p} %", { m: calc.margin === null ? "—" : pct(calc.margin), p: pct(plan) })}>
                {calc.margin !== null && tone && <span className={`absolute inset-y-0 left-0 rounded-full ${toneFill[tone]}`} style={{ width: position(calc.margin) }} />}
                <span className="absolute -top-1 h-4 w-0.5 -translate-x-1/2 rounded-full bg-[var(--kp-ink)]" style={{ left: position(plan) }} aria-hidden />
              </div>
              <div className="relative mt-1.5 h-4 text-[11px] text-[var(--kp-ink3)]" aria-hidden>
                <span className="absolute left-0">0</span>
                <span className="absolute -translate-x-1/2 font-medium text-[var(--kp-ink2)]" style={{ left: position(plan) }}>
                  {t("план {p} %", { p: pct(plan) })}
                </span>
                <span className="absolute right-0">{SCALE} %</span>
              </div>
            </div>
            {gap && (
              <p className={`mt-3 text-[12.5px] leading-snug ${gap.pp < 0 ? toneInk.warn : toneInk.ok}`}>
                {gap.pp < 0
                  ? t("{pp} п. п. к плану · не хватает {sum} сум прибыли", { pp: pct(gap.pp), sum: money(gap.sum) })
                  : gap.pp === 0
                    ? t("Ровно по плану")
                    : t("+{pp} п. п. к плану · {sum} сум сверх плана", { pp: pct(gap.pp), sum: money(-gap.sum) })}
              </p>
            )}
          </div>

          {/* Деньги */}
          <dl className="space-y-3 p-4 md:p-5">
            <div>
              <dt className="text-[12.5px] text-[var(--kp-ink3)]">{t("Выручка без НДС")}</dt>
              <dd className="mt-0.5 text-[17px] font-semibold tabular-nums">{money(calc.subtotal)}</dd>
            </div>
            <div>
              <dt className="text-[12.5px] text-[var(--kp-ink3)]">{t("Себестоимость")}</dt>
              <dd className="mt-0.5 text-[17px] font-semibold tabular-nums">{money(calc.costTotal)}</dd>
            </div>
            <div>
              <dt className="text-[12.5px] text-[var(--kp-ink3)]">{t("Прибыль")}</dt>
              <dd className={`mt-0.5 text-[17px] font-semibold tabular-nums ${(calc.profit ?? 0) < 0 ? toneInk.bad : toneInk.ok}`}>{money(calc.profit)}</dd>
            </div>
          </dl>

          {/* По позициям */}
          <div className="min-w-0 p-4 md:p-5">
            <p className="mb-2 text-[12.5px] font-medium text-[var(--kp-ink2)]">{t("По позициям")}</p>
            <ul className="max-h-[188px] space-y-1 overflow-y-auto pr-1">
              {rows.map(({ key, n, name, r }) => {
                const lineTone = marginTone(r?.margin ?? null, plan);
                const profit = r?.profit ?? null;
                return (
                  <li key={key}>
                    <button type="button" onClick={() => onHighlight(key)}
                      className={`grid w-full grid-cols-[18px_minmax(0,1fr)_auto] items-center gap-x-2 gap-y-1 rounded-md px-1.5 py-1 text-left hover:bg-[var(--kp-head)] ${focusRing}`}
                      aria-label={t("Позиция {n}: {name}, маржа {m}, прибыль {p} — показать в таблице", {
                        n,
                        name,
                        m: r?.margin == null ? "—" : `${pct(r.margin)} %`,
                        p: profit === null ? "—" : money(profit),
                      })}>
                      <span className="text-[11.5px] tabular-nums text-[var(--kp-ink3)]">{n}</span>
                      <span className="truncate text-[12.5px] text-[var(--kp-ink)]">{name}</span>
                      <span className={`rounded px-1.5 py-0.5 text-[11.5px] font-semibold tabular-nums ${lineTone ? toneChip[lineTone] : "text-[var(--kp-ink3)]"}`}>
                        {r?.margin == null ? "—" : `${pct(r.margin)} %`}
                      </span>
                      <span />
                      <span className="h-1.5 overflow-hidden rounded-full bg-[var(--kp-plate)]" aria-hidden>
                        {profit !== null && (
                          <span className={`block h-full rounded-full ${profit < 0 ? toneFill.bad : toneFill.ok}`}
                            style={{ width: `${Math.max(2, (Math.abs(profit) / maxProfit) * 100)}%` }} />
                        )}
                      </span>
                      <span className={`text-right text-[11px] tabular-nums ${profit !== null && profit < 0 ? toneInk.bad : "text-[var(--kp-ink3)]"}`}>
                        {profit === null ? "" : shortMoney(profit)}
                      </span>
                    </button>
                  </li>
                );
              })}
            </ul>
          </div>
        </div>
      </div>

      {below.length > 0 && (
        <div className="flex flex-wrap items-center gap-x-4 gap-y-2 border-t border-[var(--kp-divider)] bg-[var(--kp-warn-field)] px-4 py-3 md:px-5">
          <p className="min-w-0 flex-1 text-[12.5px] leading-snug text-[var(--kp-warn-ink)]">
            {t("{n} поз. ниже плановой маржи {p} %:", { n: below.length, p: pct(plan) })}{" "}
            {below.map((b) => `${b.name} (${pct(b.margin)} %)`).join(", ")}
          </p>
          {editable && parseNum(form.margin) !== null && (
            <button type="button" onClick={onApplyPlan} className={`${ghostButton} shrink-0 text-[13px]`}>
              {t("Применить {p} % ко всем", { p: pct(plan) })}
            </button>
          )}
        </div>
      )}
    </Card>
  );
}

"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { ChevronLeft, ChevronRight, Target } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { card, Field, FormFooter, input, json, notNumber, numOrNull, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { useT } from "@/i18n/client";
import { monthLabel, moneyList, sum, type Ref } from "@/lib/crm";
import { percentTone, shiftMonth, type ManagerKpi, type ManagerKpiRow } from "@/lib/manage";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

/** Факт и выполнение плана под ним: «120 000 000 · 80 %». */
function Fact({ value, percent }: { value: string; percent: number | null }) {
  return (
    <>
      {value}
      {percent != null && <div className={`text-xs ${percentTone(percent)}`}>{percent.toLocaleString("ru-RU")} %</div>}
    </>
  );
}

const monthHref = (month: string) => `/crm/kpi?month=${month.slice(0, 7)}`;

/** «CRM → KPI»: менеджеры за месяц — сделки, воронка, продажи, поступления, долги, контакты; план и выполнение. */
export function KpiView({ data, managers }: { data: ManagerKpi; managers: Ref[] }) {
  const t = useT();
  const [target, setTarget] = useState<{ manager: Ref | null; row: ManagerKpiRow | null } | null>(null);
  const k = data.total;
  const wonUzs = (r: ManagerKpiRow) => (r.wonUzs == null ? moneyList(r.won) : r.wonUzs ? sum(r.wonUzs) : "—");
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <Link href={monthHref(shiftMonth(data.month, -1))} className={secondary} aria-label={t("Предыдущий месяц")}>
          <ChevronLeft aria-hidden className="size-4" />
        </Link>
        <span className="min-w-24 text-center text-sm font-semibold tabular-nums">{monthLabel(data.month)}</span>
        <Link href={monthHref(shiftMonth(data.month, 1))} className={secondary} aria-label={t("Следующий месяц")}>
          <ChevronRight aria-hidden className="size-4" />
        </Link>
        {data.canEditTargets && (
          <button type="button" className={`${secondary} ml-auto`} onClick={() => setTarget({ manager: null, row: null })}>
            <Target aria-hidden className="size-4" />
            {t("План менеджеру")}
          </button>
        )}
      </div>
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Kpi label="Выиграно сделок" value={String(k.wonDeals)} note={k.wonDeals ? wonUzs(k) : undefined} />
        <Kpi label="Новых сделок" value={String(k.newDeals)} note={k.winRate == null ? undefined : t("доля выигранных: {n} %", { n: k.winRate })} />
        <Kpi label="Продажи, сум" value={sum(k.sales)} note={k.target?.salesUzs ? t("план {sum}", { sum: sum(k.target.salesUzs) }) : undefined} />
        <Kpi label="Поступления, сум" value={sum(k.receipts)} note={k.target?.receiptsUzs ? t("план {sum}", { sum: sum(k.target.receiptsUzs) }) : undefined} />
        <Kpi label="Долг клиентов, сум" value={sum(k.debt)} tone={k.overdue > 0 ? "bad" : undefined}
          note={k.overdue > 0 ? t("просрочено {sum}", { sum: sum(k.overdue) }) : undefined} />
      </div>
      {data.missingRates.length > 0 && (
        <p className="text-sm text-warn">{t("Нет курса плана для {list}: такие сделки в сумах не посчитаны — курс задаётся в «Финансы → Платёжный календарь → Курсы плана».", { list: data.missingRates.join(", ") })}</p>
      )}
      {data.rows.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("За этот месяц у менеджеров нет сделок, продаж и контактов.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[1100px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Менеджер")}</th>
                <th className={numTh}>{t("Новые сделки")}</th>
                <th className={numTh}>{t("Выиграно, сум")}</th>
                <th className={numTh}>{t("Проиграно")}</th>
                <th className={numTh}>{t("Открыто, воронка")}</th>
                <th className={numTh}>{t("Продажи, сум")}</th>
                <th className={numTh}>{t("Поступления, сум")}</th>
                <th className={numTh}>{t("Долг / просрочено")}</th>
                <th className={numTh}>{t("Контакты")}</th>
                {data.canEditTargets && <th className={th} />}
              </tr>
            </thead>
            <tbody>
              {data.rows.map((r) => (
                <tr key={r.manager?.id ?? "none"}>
                  <td className={td}>
                    <span className="font-medium">{r.manager?.name ?? t("Без менеджера")}</span>
                    {r.target && <div className="text-xs text-ink-3">{t("план задан")}</div>}
                  </td>
                  <td className={num}>{r.newDeals}</td>
                  <td className={num}>
                    <Fact value={r.wonDeals ? `${r.wonDeals} · ${wonUzs(r)}` : "—"} percent={r.wonPercent} />
                  </td>
                  <td className={num}>
                    {r.lostDeals || "—"}
                    {r.winRate != null && <div className="text-xs text-ink-3">{t("выиграно {n} %", { n: r.winRate })}</div>}
                  </td>
                  <td className={num}>
                    {r.openDeals}
                    <div className="text-xs text-ink-3">{r.pipelineUzs == null ? t("нет курса") : sum(r.pipelineUzs)}</div>
                  </td>
                  <td className={num}><Fact value={r.sales ? sum(r.sales) : "—"} percent={r.salesPercent} /></td>
                  <td className={num}><Fact value={r.receipts ? sum(r.receipts) : "—"} percent={r.receiptsPercent} /></td>
                  <td className={num}>
                    {r.debt ? sum(r.debt) : "—"}
                    {r.overdue > 0 && <div className="text-xs text-bad">{sum(r.overdue)}</div>}
                  </td>
                  <td className={num}>
                    <Fact value={String(r.activities)} percent={r.activitiesPercent} />
                    {r.overdueSteps > 0 && <div className="text-xs text-bad">{t("просрочено шагов: {n}", { n: r.overdueSteps })}</div>}
                  </td>
                  {data.canEditTargets && (
                    <td className={`${td} text-right`}>
                      {r.manager && (
                        <button type="button" className="text-sm text-accent hover:underline" onClick={() => setTarget({ manager: r.manager, row: r })}>
                          {t("План")}
                        </button>
                      )}
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="text-xs text-ink-3">
        {t("Выигранная сделка — в месяце выручки, иначе в месяце договора; суммы в сумах — по курсу сделки или плана. Продажа — тому, кто продал, иначе менеджеру клиента. Долг, открытые сделки и просроченные шаги — на сегодня.")}
      </p>
      {data.canEditTargets && <TargetSheet target={target} month={data.month} managers={managers} onClose={() => setTarget(null)} />}
    </div>
  );
}

function TargetSheet({ target, month, managers, onClose }: { target: { manager: Ref | null; row: ManagerKpiRow | null } | null; month: string; managers: Ref[]; onClose: () => void }) {
  const t = useT();
  const [state, setState] = useState({ userId: "", won: "", sales: "", receipts: "", activities: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (!target) return;
    const p = target.row?.target;
    const text = (v: number | null | undefined) => (v == null ? "" : String(v));
    setState({ userId: target.manager?.id ?? "", won: text(p?.wonUzs), sales: text(p?.salesUzs), receipts: text(p?.receiptsUzs), activities: text(p?.activities) });
  }, [target]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([[t("Выигранные сделки"), state.won], [t("Продажи"), state.sales], [t("Поступления"), state.receipts], [t("Контакты"), state.activities]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const activities = numOrNull(state.activities);
    await run("crm/kpi/targets", json("PUT", {
      userId: state.userId || null, month, wonUzs: numOrNull(state.won), salesUzs: numOrNull(state.sales), receiptsUzs: numOrNull(state.receipts),
      activities: activities == null ? null : Math.round(activities),
    }), onClose);
  };
  return (
    <Sheet open={target !== null} onClose={onClose} title={t("План на {month}", { month: monthLabel(month) })} subtitle={target?.manager?.name}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        {!target?.manager && (
          <Field label="Менеджер" wide>
            <select className={input} value={state.userId} onChange={(e) => set({ userId: e.target.value })} required>
              <option value="">{t("Выберите менеджера")}</option>
              {managers.map((m) => <option key={m.id} value={m.id}>{m.name}</option>)}
            </select>
          </Field>
        )}
        <Field label="Выигранные сделки, сум">
          <input className={input} inputMode="decimal" value={state.won} onChange={(e) => set({ won: e.target.value })} />
        </Field>
        <Field label="Продажи, сум" hint="Журнал продаж: расходники, запчасти, сырьё">
          <input className={input} inputMode="decimal" value={state.sales} onChange={(e) => set({ sales: e.target.value })} />
        </Field>
        <Field label="Поступления, сум">
          <input className={input} inputMode="decimal" value={state.receipts} onChange={(e) => set({ receipts: e.target.value })} />
        </Field>
        <Field label="Контакты" hint="Звонки, встречи, письма за месяц">
          <input className={input} inputMode="numeric" value={state.activities} onChange={(e) => set({ activities: e.target.value })} />
        </Field>
        <p className="text-xs text-ink-3 sm:col-span-2">{t("Пустое поле — без плана по показателю; все поля пустые — план снимается.")}</p>
      </form>
    </Sheet>
  );
}

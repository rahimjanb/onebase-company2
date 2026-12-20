"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Check, Plus } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { card, Field, FormFooter, input, json, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { FilterSelect, SearchBox, useFilters } from "@/components/crm/CrmLists";
import { useT } from "@/i18n/client";
import { dateLabel, sum, todayIso } from "@/lib/crm";
import {
  daysLeftLabel,
  hoursNumber,
  planStateLabels,
  planStateTone,
  serviceKindLabels,
  serviceTicketHref,
  ticketNumber,
  type PlanState,
  type ServiceOptions,
  type ServicePlan,
  type ServicePlanRow,
  type ServiceReport,
} from "@/lib/service";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;
const states: PlanState[] = ["overdue", "soon", "planned", "ok", "nointerval"];

/** «Сервис → Плановое ТО»: оборудование клиентов в работе, когда следующее ТО, заявки на ТО; интервалы задаёт руководитель сервиса. */
export function ServicePlanView({ data, options }: { data: ServicePlan; options: ServiceOptions }) {
  const t = useT();
  const [creating, setCreating] = useState<ServicePlanRow | null>(null);
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Kpi label="ТО просрочено" value={String(data.overdue)} tone={data.overdue > 0 ? "bad" : undefined} />
        <Kpi label="ТО в ближайшие 30 дней" value={String(data.soon)} />
        <Kpi label="Заявка уже открыта" value={String(data.planned)} />
        <Kpi label="Интервал не задан" value={String(data.noInterval)} note={options.manages ? t("задайте его в таблице") : t("задаёт руководитель сервиса")} />
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Клиент, модель, серийный №" />
        <FilterSelect name="state" label="Состояние" all="Всё оборудование"
          items={[{ value: "due", label: t("Пора обслуживать") }, ...states.map((s) => ({ value: s, label: t(planStateLabels[s]) }))]} />
      </div>
      {data.rows.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Оборудования нет. Оборудование клиентов ведётся в CRM.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[980px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Клиент")}</th>
                <th className={th}>{t("Оборудование")}</th>
                <th className={numTh}>{t("Интервал, мес.")}</th>
                <th className={th}>{t("Последний сервис")}</th>
                <th className={th}>{t("Следующее ТО")}</th>
                <th className={th}>{t("Состояние")}</th>
                <th className={th} />
              </tr>
            </thead>
            <tbody>
              {data.rows.map((r) => {
                const left = daysLeftLabel(r.daysLeft);
                return (
                  <tr key={r.equipmentId} className="hover:bg-muted/40">
                    <td className={td}>{r.client.name}</td>
                    <td className={td}>
                      <div className="text-ink">{[r.manufacturer, r.model].filter(Boolean).join(" ")}</div>
                      <div className="text-xs text-ink-3">{[r.serialNumber, r.warrantyUntil && t("гарантия до {date}", { date: dateLabel(r.warrantyUntil) })].filter(Boolean).join(" · ")}</div>
                    </td>
                    <td className={num}>{options.manages ? <IntervalInput row={r} /> : (r.intervalMonths ?? "—")}</td>
                    <td className={`${td} whitespace-nowrap text-ink-2`}>
                      {r.lastServiceOn ? dateLabel(r.lastServiceOn) : r.installedOn ? t("установлено {date}", { date: dateLabel(r.installedOn) }) : "—"}
                    </td>
                    <td className={`${td} whitespace-nowrap`}>
                      {r.nextService ? dateLabel(r.nextService) : "—"}
                      {r.nextService && <div className={`text-xs ${r.daysLeft !== null && r.daysLeft < 0 ? "text-bad" : "text-ink-3"}`}>{t(left.text, left.vars)}</div>}
                    </td>
                    <td className={td}>
                      <span className={`whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${planStateTone[r.state]}`}>{t(planStateLabels[r.state])}</span>
                    </td>
                    <td className={`${td} whitespace-nowrap text-right`}>
                      {r.openTicketId ? (
                        <Link href={serviceTicketHref(r.openTicketId)} className="text-sm text-accent hover:underline">
                          {t("Заявка {n}", { n: ticketNumber(r.openTicketNumber ?? 0) })}
                        </Link>
                      ) : (
                        <button type="button" onClick={() => setCreating(r)} className={secondary}>
                          <Plus className="size-4" aria-hidden /> {t("Заявка на ТО")}
                        </button>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
      <p className="text-xs text-ink-3">
        {t("Следующее ТО — последний сервис (или установка) плюс интервал. Выполненная заявка по оборудованию сдвигает дату последнего сервиса.")}
      </p>
      <PlanTicketSheet row={creating} options={options} onClose={() => setCreating(null)} />
    </div>
  );
}

/** Интервал ТО в строке: число месяцев и кнопка сохранения (руководитель сервиса). */
function IntervalInput({ row }: { row: ServicePlanRow }) {
  const t = useT();
  const [value, setValue] = useState(row.intervalMonths?.toString() ?? "");
  const [run, busy, error] = useCrmAction();
  useEffect(() => setValue(row.intervalMonths?.toString() ?? ""), [row.intervalMonths]);
  const changed = value.trim() !== (row.intervalMonths?.toString() ?? "");
  const save = () => {
    const months = value.trim() === "" ? null : Number(value);
    void run(`service/plan/${row.equipmentId}/interval`, json("PUT", { months }));
  };
  return (
    <div className="flex items-center justify-end gap-1">
      <input inputMode="numeric" aria-label={t("Интервал, мес.")} className={`${input} h-8 w-16 text-right`} value={value} onChange={(e) => setValue(e.target.value.replace(/\D/g, ""))}
        onKeyDown={(e) => e.key === "Enter" && changed && save()} />
      {changed && (
        <button type="button" onClick={save} disabled={busy} className="text-accent hover:text-accent-strong" aria-label={t("Сохранить")}>
          <Check className="size-4" aria-hidden />
        </button>
      )}
      {error && <span className="max-w-48 text-left text-xs text-bad">{error}</span>}
    </div>
  );
}

/** Заявка на ТО из плана: инженер и дата выезда; срок — дата следующего ТО. */
function PlanTicketSheet({ row, options, onClose }: { row: ServicePlanRow | null; options: ServiceOptions; onClose: () => void }) {
  const t = useT();
  const router = useRouter();
  const [state, setState] = useState({ engineerId: "", plannedOn: "" });
  const [run, busy, error] = useCrmAction();
  useEffect(() => {
    if (row) setState({ engineerId: options.engineer ? options.userId : "", plannedOn: "" });
  }, [row, options]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!row) return;
    await run<{ id: string }>(`service/plan/${row.equipmentId}/ticket`, json("POST", { engineerId: state.engineerId || null, plannedOn: state.plannedOn || null }), (r) =>
      router.push(serviceTicketHref(r.id)),
    );
  };
  return (
    <Sheet open={row !== null} onClose={onClose} title={t("Заявка на плановое ТО")} subtitle={row ? `${row.client.name} · ${row.model}` : undefined}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Создать" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3">
        <Field label="Инженер">
          <select className={input} value={state.engineerId} onChange={(e) => setState({ ...state, engineerId: e.target.value })}>
            <option value="">{t("Не назначен")}</option>
            {options.engineers.map((x) => (
              <option key={x.id} value={x.id}>
                {x.name}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Дата выезда" hint="можно назначить позже">
          <input type="date" className={input} value={state.plannedOn} min={todayIso()} onChange={(e) => setState({ ...state, plannedOn: e.target.value })} />
        </Field>
      </form>
    </Sheet>
  );
}

/** «Сервис → Инженеры»: выезды, часы и деньги по инженерам и видам работ за период. */
export function ServiceReportView({ data }: { data: ServiceReport }) {
  const t = useT();
  const { apply } = useFilters();
  const hours = hoursNumber(data.hours);
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end gap-2">
        <label className="text-xs font-medium text-ink-2">
          {t("С")}
          <input type="date" className={`${input} mt-1 w-auto`} value={data.from} onChange={(e) => e.target.value && apply({ from: e.target.value })} />
        </label>
        <label className="text-xs font-medium text-ink-2">
          {t("По")}
          <input type="date" className={`${input} mt-1 w-auto`} value={data.to} onChange={(e) => e.target.value && apply({ to: e.target.value })} />
        </label>
      </div>
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Kpi label="Часы выездов" value={hours ?? "0"} />
        <Kpi label="Работы, сум" value={sum(data.labor)} note={t("по выездам периода")} />
        <Kpi label="Запчасти, сум" value={sum(data.parts)} note={t("по выполненным заявкам")} />
        <Kpi label="Расходы на выезды, сум" value={sum(data.expenses)} />
        <Kpi label="Среднее время выполнения" value={data.avgCloseDays === null ? "—" : t("{n} дн.", { n: data.avgCloseDays })} note={t("от обращения до закрытия")} />
      </div>
      {data.money && (
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
          <Kpi label="Выручка: запчасти" value={sum(data.money.partsRevenue)} note={t("продажи по заявкам, при выдаче")} />
          <Kpi label="Выручка: услуги" value={sum(data.money.servicesRevenue)} note={t("выезды, диагностика, работы — при выполнении")} />
          <Kpi label="Гарантия за счёт компании" value={sum(data.money.warrantyParts + data.money.warrantyVisits)} note={t("запчасти {parts} · выезды {visits}", { parts: sum(data.money.warrantyParts), visits: sum(data.money.warrantyVisits) })} />
          <Kpi label="Поступило по заявкам" value={sum(data.money.received)} note={t("проведённые оплаты за вычетом возвратов")} />
          <Kpi label="Наличные у инженеров" value={sum(data.money.atEngineers)} note={t("сейчас, не сданы в кассу")} href={data.money.atEngineers > 0 ? "/service/cash" : undefined} />
        </div>
      )}
      <div className={`${card} overflow-x-auto`}>
        <table className="w-full min-w-[820px] border-collapse">
          <thead>
            <tr>
              <th className={th}>{t("Инженер")}</th>
              <th className={numTh}>{t("Выездов")}</th>
              <th className={numTh}>{t("Часы")}</th>
              <th className={numTh}>{t("Работы, сум")}</th>
              <th className={numTh}>{t("Расходы, сум")}</th>
              <th className={numTh}>{t("Выполнено заявок")}</th>
              <th className={numTh}>{t("Открыто сейчас")}</th>
              <th className={numTh}>{t("Просрочено")}</th>
            </tr>
          </thead>
          <tbody>
            {data.engineers.length === 0 ? (
              <tr>
                <td colSpan={8} className={`${td} py-8 text-center text-ink-3`}>
                  {t("За период выездов не было.")}
                </td>
              </tr>
            ) : (
              data.engineers.map((e) => (
                <tr key={e.engineer.id}>
                  <td className={td}>{e.engineer.name}</td>
                  <td className={num}>{e.visits}</td>
                  <td className={num}>{hoursNumber(e.hours) ?? "—"}</td>
                  <td className={num}>{e.labor ? sum(e.labor) : "—"}</td>
                  <td className={num}>{e.expenses ? sum(e.expenses) : "—"}</td>
                  <td className={num}>{e.done}</td>
                  <td className={num}>{e.open}</td>
                  <td className={`${num} ${e.overdue > 0 ? "font-medium text-bad" : ""}`}>{e.overdue}</td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
      {data.kinds.length > 0 && (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[640px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Вид работ")}</th>
                <th className={numTh}>{t("Обращений")}</th>
                <th className={numTh}>{t("Выполнено")}</th>
                <th className={numTh}>{t("Часы")}</th>
                <th className={numTh}>{t("Работы, сум")}</th>
                <th className={numTh}>{t("Запчасти, сум")}</th>
              </tr>
            </thead>
            <tbody>
              {data.kinds.map((k) => (
                <tr key={k.kind}>
                  <td className={td}>{t(serviceKindLabels[k.kind])}</td>
                  <td className={num}>{k.opened}</td>
                  <td className={num}>{k.done}</td>
                  <td className={num}>{hoursNumber(k.hours) ?? "—"}</td>
                  <td className={num}>{k.labor ? sum(k.labor) : "—"}</td>
                  <td className={num}>{k.parts ? sum(k.parts) : "—"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

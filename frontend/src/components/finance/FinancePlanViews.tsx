"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { Check, Plus, Trash2, TriangleAlert } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { card, Field, FormFooter, input, json, notNumber, numOrNull, orNull, Panel, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { FilterSelect, Pager } from "@/components/crm/CrmLists";
import { MonthBars } from "@/components/finance/FinanceBits";
import { useT } from "@/i18n/client";
import { dateLabel, money, moneyList, sum, todayIso } from "@/lib/crm";
import {
  calendarCategoryLabels,
  calendarItemHref,
  calendarSourceLabels,
  paymentCategories,
  paymentCategoryLabels,
  PLAN_HREF,
  weekLabel,
  type DirectionPnl,
  type PaymentCalendar,
  type PlanGroup,
  type PlannedPage,
  type PlannedRow,
  type PlanOptions,
} from "@/lib/financePlan";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;
const signed = (v: number) => (v < 0 ? "text-bad" : "");

// ---------- Направления ----------

/** «Финансы → Направления»: выручка, себестоимость и валовая прибыль по направлениям бизнеса (группы номенклатуры 1С → направления). */
export function DirectionsView({ data, options }: { data: DirectionPnl; options: PlanOptions }) {
  const t = useT();
  const top = data.rows.filter((r) => r.direction).slice(0, 4);
  const diff = data.bookRevenue - data.total.revenue;
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Kpi label="Выручка по товарам 1С" value={sum(data.total.revenue)} note={t("по 1С всего: {sum}", { sum: sum(data.bookRevenue) })} />
        <Kpi label="Валовая прибыль" value={sum(data.total.gross)} note={data.total.marginPercent == null ? undefined : t("маржа {n} %", { n: data.total.marginPercent })} />
        <Kpi label="Расходы периода (94xx)" value={sum(data.periodExpenses)} note={t("наличные вне 1С: {sum}", { sum: sum(data.cashExpenses) })} />
        <Kpi label="Чистая прибыль по 1С" value={sum(data.netProfit)} tone={data.netProfit < 0 ? "bad" : undefined} note={t("минус наличные: {sum}", { sum: sum(data.netProfit - data.cashExpenses) })} />
      </div>
      {data.unmappedGroups > 0 && (
        <p className="flex items-start gap-2 rounded-xl border border-warn/40 bg-warn-soft px-4 py-3 text-sm text-ink-2">
          <TriangleAlert aria-hidden className="mt-0.5 size-4 shrink-0 text-warn" />
          <span>
            {t("Групп 1С без направления, по которым была выручка: {n}.", { n: data.unmappedGroups })}{" "}
            <Link href={`${PLAN_HREF.directions}/groups`} className="font-medium text-accent hover:underline">
              {options.canEdit ? t("Разнести группы по направлениям") : t("Посмотреть группы")}
            </Link>
          </span>
        </p>
      )}
      {data.rows.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("За период нет реализаций в 1С.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[860px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Направление")}</th>
                <th className={numTh}>{t("Выручка")}</th>
                <th className={numTh}>{t("Доля")}</th>
                <th className={numTh}>{t("Себестоимость")}</th>
                <th className={numTh}>{t("Валовая прибыль")}</th>
                <th className={numTh}>{t("Маржа")}</th>
                <th className={numTh}>{t("Наличные расходы")}</th>
              </tr>
            </thead>
            <tbody>
              {[...data.rows, data.total].map((r, i) => {
                const total = i === data.rows.length;
                return (
                  <tr key={total ? "total" : (r.direction?.id ?? "none")} className={total ? "bg-muted/50 font-semibold" : undefined}>
                    <td className={td}>{total ? t("Итого") : (r.direction?.name ?? t("Без направления"))}</td>
                    <td className={num}>{sum(r.revenue)}</td>
                    <td className={num}>{r.share == null ? "—" : `${r.share} %`}</td>
                    <td className={num}>{sum(r.cost)}</td>
                    <td className={`${num} ${signed(r.gross)}`}>{sum(r.gross)}</td>
                    <td className={num}>{r.marginPercent == null ? "—" : `${r.marginPercent} %`}</td>
                    <td className={num}>{r.cashExpenses ? sum(r.cashExpenses) : "—"}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
      {data.months.length > 1 && top.length > 0 && (
        <Panel title="Выручка направлений по месяцам">
          <MonthBars months={data.months} series={top.map((r, i) => ({ label: r.direction!.name, values: r.monthRevenue, className: barColors[i % barColors.length] }))} />
          <ul className="mt-2 flex flex-wrap gap-3 text-xs text-ink-2">
            {top.map((r, i) => (
              <li key={r.direction!.id} className="inline-flex items-center gap-1.5">
                <span className={`inline-block size-2.5 rounded-sm ${barColors[i % barColors.length].replace("fill-", "bg-")}`} />
                {r.direction!.name}
              </li>
            ))}
          </ul>
        </Panel>
      )}
      <p className="text-xs text-ink-3">
        {t("Выручка — реализации 1С минус возвраты по строкам номенклатуры; себестоимость — списание товаров в 91xx. Разница с 1С ({sum}) — услуги и проводки без номенклатуры.", { sum: sum(diff) })}{" "}
        <Link href={`${PLAN_HREF.directions}/groups`} className="text-accent hover:underline">{t("Группы 1С и направления")}</Link>
      </p>
    </div>
  );
}

const barColors = ["fill-accent", "fill-ok", "fill-warn", "fill-ink-3"];

/** «Направления → Группы 1С»: какой группе номенклатуры какое направление; подгруппа без своего — от родителя. */
export function PlanGroupsView({ groups, options }: { groups: PlanGroup[]; options: PlanOptions }) {
  const t = useT();
  const [q, setQ] = useState("");
  const [run, busy, error] = useCrmAction();
  const shown = groups.filter((g) => !q.trim() || `${g.path ?? ""} ${g.name}`.toLowerCase().includes(q.trim().toLowerCase()));
  const set = (groupId: string, directionId: string) => void run("finance/plan/groups", json("PUT", { groupId, directionId: directionId || null }));
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-2">
        <input className={`${input} max-w-xs`} placeholder={t("Группа номенклатуры")} value={q} onChange={(e) => setQ(e.target.value)} aria-label={t("Поиск")} />
        <span className="text-xs text-ink-3">{t("Направление товара в «Товарах» важнее направления группы.")}</span>
      </div>
      {error && <p className="text-sm text-bad">{error}</p>}
      {groups.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Групп номенклатуры 1С пока нет — они придут с загрузкой справочников 1С.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[720px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Группа 1С")}</th>
                <th className={numTh}>{t("Товаров")}</th>
                <th className={th}>{t("Направление")}</th>
              </tr>
            </thead>
            <tbody>
              {shown.map((g) => (
                <tr key={g.groupId}>
                  <td className={td}>
                    {g.path && <span className="text-ink-3">{g.path} / </span>}
                    <span className="font-medium">{g.name}</span>
                  </td>
                  <td className={num}>{g.items}</td>
                  <td className={td}>
                    {options.canEdit ? (
                      <select className={`${input} w-auto min-w-[200px]`} value={g.direction?.id ?? ""} disabled={busy} onChange={(e) => set(g.groupId, e.target.value)}
                        aria-label={t("Направление группы {name}", { name: g.name })}>
                        <option value="">{g.inherited ? t("как у родителя: {name}", { name: g.inherited.name }) : t("— не задано —")}</option>
                        {options.directions.map((d) => (
                          <option key={d.id} value={d.id}>{d.name}</option>
                        ))}
                      </select>
                    ) : (
                      (g.direction?.name ?? (g.inherited ? t("как у родителя: {name}", { name: g.inherited.name }) : "—"))
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

// ---------- Платёжный календарь ----------

/** «Финансы → Платёжный календарь»: остаток денег по 1С, поступления и выплаты по неделям, остаток на конец недели, разрывы. */
export function CalendarView({ data, options }: { data: PaymentCalendar; options: PlanOptions }) {
  const t = useT();
  const [rates, setRates] = useState(false);
  const gap = data.closing.findIndex((v) => v < 0);
  const inRows = data.rows.filter((r) => r.flow === "In");
  const outRows = data.rows.filter((r) => r.flow === "Out");
  const total = (values: number[]) => values.reduce((a, b) => a + b, 0);
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Kpi label="Деньги сейчас (1С)" value={sum(data.opening)} note={data.openingAsOf ? t("счета 50–57 на {date}", { date: dateLabel(data.openingAsOf) }) : t("нет данных 1С")} />
        <Kpi label="Поступления" value={sum(total(data.in))} note={data.overdueIn ? t("из них просрочено: {sum}", { sum: sum(data.overdueIn) }) : undefined} />
        <Kpi label="Выплаты" value={sum(total(data.out))} note={data.overdueOut ? t("из них просрочено: {sum}", { sum: sum(data.overdueOut) }) : undefined} />
        <Kpi label="Остаток в конце" value={sum(data.closing[data.closing.length - 1] ?? data.opening)} tone={gap >= 0 ? "bad" : undefined}
          note={gap >= 0 ? t("разрыв на неделе {week}", { week: weekLabel(data.weekStarts[gap]) }) : undefined} />
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <FilterSelect name="weeks" label="Недель" all="8 недель" items={[4, 12, 26].map((w) => ({ value: String(w), label: t("{n} недель", { n: w }) }))} />
        <Link href={PLAN_HREF.payments} className={secondary}>{t("Плановые платежи")}</Link>
        <button type="button" className={secondary} onClick={() => setRates(true)}>{t("Курсы плана")}</button>
        {data.missingRates.length > 0 && (
          <span className="inline-flex items-center gap-1.5 text-xs text-warn">
            <TriangleAlert aria-hidden className="size-3.5" />
            {t("Нет курса: {list} — эти суммы не в итогах.", { list: data.missingRates.join(", ") })}
          </span>
        )}
      </div>
      <div className={`${card} overflow-x-auto`}>
        <table className="w-full border-collapse" style={{ minWidth: 240 + data.weekStarts.length * 110 }}>
          <thead>
            <tr>
              <th className={th}>{t("Статья")}</th>
              {data.weekStarts.map((w, i) => (
                <th key={w} className={numTh}>{i === 0 && data.overdueIn + data.overdueOut > 0 ? `${weekLabel(w)} *` : weekLabel(w)}</th>
              ))}
              <th className={numTh}>{t("Итого")}</th>
            </tr>
          </thead>
          <tbody>
            <tr className="bg-muted/40">
              <td className={`${td} font-medium`}>{t("Остаток на начало")}</td>
              {data.weekStarts.map((w, i) => (
                <td key={w} className={`${num} ${signed(i === 0 ? data.opening : data.closing[i - 1])}`}>{sum(i === 0 ? data.opening : data.closing[i - 1])}</td>
              ))}
              <td className={num} />
            </tr>
            {[{ title: "Поступления", rows: inRows, totals: data.in }, { title: "Выплаты", rows: outRows, totals: data.out }].map((block) => (
              <CalendarBlock key={block.title} title={block.title} rows={block.rows} totals={block.totals} />
            ))}
            <tr className="bg-muted/60 font-semibold">
              <td className={td}>{t("Остаток на конец")}</td>
              {data.closing.map((v, i) => (
                <td key={data.weekStarts[i]} className={`${num} ${signed(v)}`}>{sum(v)}</td>
              ))}
              <td className={num} />
            </tr>
          </tbody>
        </table>
      </div>
      {data.overdueIn + data.overdueOut > 0 && <p className="text-xs text-ink-3">{t("* В первой неделе — и просроченное: не оплаченное до сегодняшнего дня.")}</p>}
      <Panel title="Что входит в календарь">
        {data.items.length === 0 ? (
          <p className="py-6 text-center text-sm text-ink-3">{t("Платежей нет: графики оплат сделок, долги клиентов, плановые платежи и кредиты пусты.")}</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[860px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Дата")}</th>
                  <th className={th}>{t("Статья")}</th>
                  <th className={th}>{t("Что и с кем")}</th>
                  <th className={numTh}>{t("Сумма")}</th>
                  <th className={numTh}>{t("В сумах")}</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((item, i) => {
                  const href = calendarItemHref(item);
                  const what = [item.title, item.counterparty].filter(Boolean).join(" · ") || t(calendarSourceLabels[item.source]);
                  return (
                    <tr key={`${item.source}-${item.id ?? item.refId}-${item.date}-${i}`}>
                      <td className={`${td} whitespace-nowrap ${item.overdue ? "text-bad" : ""}`}>{dateLabel(item.date)}</td>
                      <td className={`${td} text-ink-2`}>{t(calendarCategoryLabels[item.category] ?? item.category)}</td>
                      <td className={td}>{href ? <Link href={href} className="text-accent hover:underline">{what}</Link> : what}</td>
                      <td className={`${num} ${item.flow === "Out" ? "text-ink-2" : "text-ok"}`}>{item.flow === "Out" ? "−" : "+"}{money(item.amount, item.currency)}</td>
                      <td className={num}>{item.amountUzs == null ? <span className="text-warn">{t("нет курса")}</span> : sum(item.amountUzs)}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </Panel>
      <RatesSheet open={rates} onClose={() => setRates(false)} options={options} />
    </div>
  );
}

function CalendarBlock({ title, rows, totals }: { title: string; rows: PaymentCalendar["rows"]; totals: number[] }) {
  const t = useT();
  return (
    <>
      <tr>
        <td className={`${td} font-semibold`}>{t(title)}</td>
        {totals.map((v, i) => (
          <td key={i} className={`${num} font-semibold`}>{v ? sum(v) : "—"}</td>
        ))}
        <td className={`${num} font-semibold`}>{sum(totals.reduce((a, b) => a + b, 0))}</td>
      </tr>
      {rows.map((r) => (
        <tr key={`${r.flow}-${r.category}`}>
          <td className={`${td} pl-6 text-ink-2`}>{t(calendarCategoryLabels[r.category] ?? r.category)}</td>
          {r.weeks.map((v, i) => (
            <td key={i} className={`${num} text-ink-2`}>{v ? sum(v) : ""}</td>
          ))}
          <td className={`${num} text-ink-2`}>{sum(r.total)}</td>
        </tr>
      ))}
    </>
  );
}

/** Курсы плана: сумов за доллар и евро — для пересчёта календаря; меняет сотрудник с правом «Финансы: план». */
function RatesSheet({ open, onClose, options }: { open: boolean; onClose: () => void; options: PlanOptions }) {
  const t = useT();
  const [values, setValues] = useState<Record<string, string>>({});
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open) setValues(Object.fromEntries(options.rates.map((r) => [r.currency, r.rate == null ? "" : String(r.rate)])));
  }, [open, options.rates]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    for (const r of options.rates) {
      const value = values[r.currency] ?? "";
      if (value.trim() === "" || numOrNull(value) === r.rate) continue;
      if (numOrNull(value) === null) {
        setError(t("{field} — не число.", { field: r.currency }));
        return;
      }
      if (!(await run("finance/plan/rates", json("PUT", { currency: r.currency, rate: numOrNull(value) })))) return;
    }
    onClose();
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Курсы плана")} subtitle={t("Сумов за единицу валюты: по ним сделки и платежи в валюте попадают в календарь.")}
      footer={options.canEdit ? <FormFooter busy={busy} error={error} onCancel={onClose} /> : undefined}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3">
        {options.rates.map((r) => (
          <Field key={r.currency} label={r.currency} hint={r.updatedAt ? t("изменён {date}", { date: dateLabel(r.updatedAt.slice(0, 10)) }) : undefined}>
            <input className={input} inputMode="decimal" value={values[r.currency] ?? ""} disabled={!options.canEdit} onChange={(e) => setValues((v) => ({ ...v, [r.currency]: e.target.value }))} />
          </Field>
        ))}
        {!options.canEdit && <p className="text-xs text-ink-3">{t("Менять курсы может сотрудник с правом «Финансы: план».")}</p>}
      </form>
    </Sheet>
  );
}

// ---------- Плановые платежи ----------

/** «Платёжный календарь → Плановые платежи»: проформы поставщиков, налоги, зарплата, аренда — то, чего нет в CRM и графиках кредитов. */
export function PaymentsView({ data, options }: { data: PlannedPage; options: PlanOptions }) {
  const t = useT();
  const [editing, setEditing] = useState<PlannedRow | "new" | null>(null);
  const [run, busy, error] = useCrmAction();
  const pay = (row: PlannedRow) => void run(`finance/plan/payments/${row.id}/paid`, json("POST", { paid: !row.paidOn }));
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
        <Kpi label="Ждём поступлений" value={moneyList(data.openIn)} />
        <Kpi label="Предстоит заплатить" value={moneyList(data.openOut)} />
        <Kpi label="Платежей в отборе" value={String(data.total)} />
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <FilterSelect name="status" label="Оплата" all="Все" items={[{ value: "open", label: t("Не оплачены") }, { value: "paid", label: t("Оплачены") }]} />
        <FilterSelect name="flow" label="Направление" all="Поступления и выплаты" items={[{ value: "In", label: t("Поступления") }, { value: "Out", label: t("Выплаты") }]} />
        {options.canEdit && (
          <button type="button" className={secondary} onClick={() => setEditing("new")}>
            <Plus aria-hidden className="size-4" />
            {t("Плановый платёж")}
          </button>
        )}
      </div>
      {error && <p className="text-sm text-bad">{error}</p>}
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Плановых платежей нет. Добавьте проформы поставщиков, налоги, зарплату, аренду.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[900px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Дата")}</th>
                <th className={th}>{t("Статья")}</th>
                <th className={th}>{t("Контрагент")}</th>
                <th className={th}>{t("Документ")}</th>
                <th className={numTh}>{t("Сумма")}</th>
                <th className={th}>{t("Оплачен")}</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((r) => (
                <tr key={r.id} className={r.paidOn ? "text-ink-3" : undefined}>
                  <td className={`${td} whitespace-nowrap ${r.overdue ? "text-bad" : ""}`}>
                    {options.canEdit ? (
                      <button type="button" className="text-left text-accent hover:underline" onClick={() => setEditing(r)}>{dateLabel(r.date)}</button>
                    ) : (
                      dateLabel(r.date)
                    )}
                  </td>
                  <td className={td}>{t(paymentCategoryLabels[r.category])}{r.seriesId && <span className="ml-1 text-xs text-ink-3">{t("· ежемесячно")}</span>}</td>
                  <td className={td}>
                    {r.counterparty ?? "—"}
                    {r.note && <div className="text-xs text-ink-3">{r.note}</div>}
                    {r.shipment && (
                      <Link href={`/crm/shipments/${r.shipment.id}`} className="block text-xs text-accent hover:underline">{t("Поставка «{name}»", { name: r.shipment.name })}</Link>
                    )}
                  </td>
                  <td className={td}>{r.documentNumber ?? "—"}</td>
                  <td className={`${num} ${r.flow === "In" ? "text-ok" : ""}`}>{r.flow === "Out" ? "−" : "+"}{money(r.amount, r.currency)}</td>
                  <td className={td}>
                    {options.canEdit ? (
                      <button type="button" disabled={busy} onClick={() => pay(r)} className="inline-flex items-center gap-1 text-sm text-accent hover:underline disabled:opacity-50">
                        {r.paidOn ? <><Check aria-hidden className="size-4 text-ok" />{dateLabel(r.paidOn)}</> : t("Отметить оплату")}
                      </button>
                    ) : r.paidOn ? (
                      dateLabel(r.paidOn)
                    ) : (
                      "—"
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
      <PlannedSheet payment={editing} options={options} onClose={() => setEditing(null)} />
    </div>
  );
}

function PlannedSheet({ payment, options, onClose }: { payment: PlannedRow | "new" | null; options: PlanOptions; onClose: () => void }) {
  const t = useT();
  const empty = { date: todayIso(), flow: "Out", category: "Supplier", amount: "", currency: "UZS", counterparty: "", documentNumber: "", note: "", paidOn: "", repeatUntil: "" };
  const [state, setState] = useState(empty);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (payment === "new") setState({ ...empty, date: todayIso() });
    else if (payment)
      setState({ date: payment.date, flow: payment.flow, category: payment.category, amount: String(payment.amount), currency: payment.currency, counterparty: payment.counterparty ?? "",
        documentNumber: payment.documentNumber ?? "", note: payment.note ?? "", paidOn: payment.paidOn ?? "", repeatUntil: "" });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [payment]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([[t("Сумма"), state.amount]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const body = { date: state.date || null, flow: state.flow, category: state.category, amount: numOrNull(state.amount), currency: state.currency, counterparty: orNull(state.counterparty),
      documentNumber: orNull(state.documentNumber), note: orNull(state.note), paidOn: state.paidOn || null, repeatUntil: state.repeatUntil || null };
    if (payment === "new") await run("finance/plan/payments", json("POST", body), onClose);
    else if (payment) await run(`finance/plan/payments/${payment.id}`, json("PUT", body), onClose);
  };
  const remove = async (series: boolean) => {
    if (payment && payment !== "new" && window.confirm(t(series ? "Удалить этот и следующие неоплаченные платежи серии?" : "Удалить платёж?")))
      await run(`finance/plan/payments/${payment.id}${series ? "?series=true" : ""}`, json("DELETE"), onClose);
  };
  return (
    <Sheet open={payment !== null} onClose={onClose} title={t(payment === "new" ? "Новый плановый платёж" : "Плановый платёж")}
      footer={
        <FormFooter busy={busy} error={error} onCancel={onClose}
          extra={payment && payment !== "new" ? (
            <div className="flex flex-wrap gap-2">
              <button type="button" className="inline-flex items-center gap-1 text-sm text-bad hover:underline" onClick={() => void remove(false)}>
                <Trash2 aria-hidden className="size-4" />{t("Удалить")}
              </button>
              {payment.seriesId && <button type="button" className="text-sm text-bad hover:underline" onClick={() => void remove(true)}>{t("Удалить серию дальше")}</button>}
            </div>
          ) : undefined} />
      }>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Поступление или выплата">
          <select className={input} value={state.flow} onChange={(e) => set({ flow: e.target.value })}>
            <option value="Out">{t("Выплата")}</option>
            <option value="In">{t("Поступление")}</option>
          </select>
        </Field>
        <Field label="Статья">
          <select className={input} value={state.category} onChange={(e) => set({ category: e.target.value })}>
            {paymentCategories.map((c) => (
              <option key={c} value={c}>{t(paymentCategoryLabels[c])}</option>
            ))}
          </select>
        </Field>
        <Field label="Дата платежа">
          <input type="date" className={input} value={state.date} onChange={(e) => set({ date: e.target.value })} required />
        </Field>
        <Field label="Сумма">
          <div className="flex gap-2">
            <input className={input} inputMode="decimal" value={state.amount} onChange={(e) => set({ amount: e.target.value })} required />
            <select className={`${input} w-24`} value={state.currency} onChange={(e) => set({ currency: e.target.value })} aria-label={t("Валюта")}>
              {options.currencies.map((c) => (
                <option key={c} value={c}>{c}</option>
              ))}
            </select>
          </div>
        </Field>
        <Field label="Контрагент">
          <input className={input} value={state.counterparty} onChange={(e) => set({ counterparty: e.target.value })} />
        </Field>
        <Field label="Номер проформы, счёта, договора">
          <input className={input} value={state.documentNumber} onChange={(e) => set({ documentNumber: e.target.value })} />
        </Field>
        <Field label="Примечание" wide>
          <input className={input} value={state.note} onChange={(e) => set({ note: e.target.value })} />
        </Field>
        <Field label="Оплачен" hint="пусто — ещё не оплачен">
          <input type="date" className={input} value={state.paidOn} max={todayIso()} onChange={(e) => set({ paidOn: e.target.value })} />
        </Field>
        {payment === "new" && (
          <Field label="Повторять ежемесячно до" hint="например, аренда или зарплата; до 36 платежей">
            <input type="date" className={input} value={state.repeatUntil} min={state.date} onChange={(e) => set({ repeatUntil: e.target.value })} />
          </Field>
        )}
      </form>
    </Sheet>
  );
}


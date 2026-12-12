"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Check, Pencil, Plus, Trash2 } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { area, card, danger, Field, FormFooter, input, json, notNumber, numOrNull, orNull, Panel, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { FilterSelect, Pager, SearchBox, useFilters } from "@/components/crm/CrmLists";
import { useT } from "@/i18n/client";
import { dateLabel, money, moneyList, sum, todayIso } from "@/lib/crm";
import {
  budgetGood,
  budgetProgress,
  loanKindLabels,
  loanKinds,
  PLAN_HREF,
  scheduleLabels,
  type BudgetLine,
  type BudgetView,
  type CashExpense,
  type CashExpensePage,
  type LoanCard,
  type LoanList,
  type LoanPayment,
  type LoanRow,
  type PlanOptions,
} from "@/lib/financePlan";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;
const MONTHS = ["Янв", "Фев", "Мар", "Апр", "Май", "Июн", "Июл", "Авг", "Сен", "Окт", "Ноя", "Дек"];

// ---------- Кредиты и займы ----------

/** «Финансы → Кредиты»: кредиты, займы и лизинг — остаток долга, ближайшие платежи, просрочка. */
export function LoansView({ data, options }: { data: LoanList; options: PlanOptions }) {
  const t = useT();
  const [creating, setCreating] = useState(false);
  const overdue = data.items.reduce((n, l) => n + l.overdue, 0);
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
        <Kpi label="Остаток долга" value={moneyList(data.remaining)} note={t("кроме выданных займов")} />
        <Kpi label="Платежи в ближайшие 30 дней" value={moneyList(data.next30Days)} note={t("с просроченными")} />
        <Kpi label="Просрочено платежей" value={String(overdue)} tone={overdue > 0 ? "bad" : undefined} />
      </div>
      {options.canEdit && (
        <button type="button" className={secondary} onClick={() => setCreating(true)}>
          <Plus aria-hidden className="size-4" />
          {t("Кредит или заём")}
        </button>
      )}
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Кредитов и займов нет.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[980px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Кредитор")}</th>
                <th className={th}>{t("Вид")}</th>
                <th className={numTh}>{t("Сумма")}</th>
                <th className={numTh}>{t("Ставка")}</th>
                <th className={th}>{t("Срок")}</th>
                <th className={numTh}>{t("Остаток долга")}</th>
                <th className={th}>{t("Ближайший платёж")}</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((l) => (
                <tr key={l.id}>
                  <td className={td}>
                    <Link href={`${PLAN_HREF.loans}/${l.id}`} className="font-medium text-accent hover:underline">{l.lender}</Link>
                    {l.contractNumber && <div className="text-xs text-ink-3">{l.contractNumber}</div>}
                  </td>
                  <td className={td}>{t(loanKindLabels[l.kind])}</td>
                  <td className={num}>{money(l.principal, l.currency)}</td>
                  <td className={num}>{l.ratePercent} %</td>
                  <td className={`${td} whitespace-nowrap`}>{dateLabel(l.startDate)} — {dateLabel(l.endDate)}</td>
                  <td className={num}>{money(l.remaining, l.currency)}</td>
                  <td className={`${td} whitespace-nowrap ${l.overdue > 0 ? "text-bad" : ""}`}>
                    {l.nextDate ? `${dateLabel(l.nextDate)} · ${money(l.nextAmount ?? 0, l.currency)}` : t("погашен")}
                    {l.overdue > 0 && <div className="text-xs">{t("просрочено платежей: {n}", { n: l.overdue })}</div>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <LoanSheet open={creating} loan={null} options={options} onClose={() => setCreating(false)} />
    </div>
  );
}

/** Карточка кредита: условия, график платежей, оплаты. */
export function LoanCardView({ data, options }: { data: LoanCard; options: PlanOptions }) {
  const t = useT();
  const router = useRouter();
  const l = data.loan;
  const [editing, setEditing] = useState(false);
  const [payment, setPayment] = useState<LoanPayment | "new" | null>(null);
  const [run, busy, error] = useCrmAction();
  const pay = (p: LoanPayment) => void run(`finance/plan/loan-payments/${p.id}/paid`, json("POST", { paid: !p.paidOn, paidOn: p.paidOn ? null : p.dueDate <= todayIso() ? p.dueDate : todayIso() }));
  const remove = () => {
    if (window.confirm(t("Удалить «{name}» вместе с графиком?", { name: l.lender }))) void run(`finance/plan/loans/${l.id}`, json("DELETE"), () => router.push(PLAN_HREF.loans));
  };
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Kpi label="Сумма" value={money(l.principal, l.currency)} note={`${t(loanKindLabels[l.kind])} · ${l.ratePercent} %`} />
        <Kpi label="Погашено основного долга" value={money(l.paidPrincipal, l.currency)} note={t("проценты уплачены: {sum}", { sum: money(l.interestPaid, l.currency) })} />
        <Kpi label="Остаток долга" value={money(l.remaining, l.currency)} note={t("проценты по графику: {sum}", { sum: money(l.interestLeft, l.currency) })} />
        <Kpi label="Ближайший платёж" value={l.nextDate ? dateLabel(l.nextDate) : t("погашен")} tone={l.overdue > 0 ? "bad" : undefined}
          note={l.overdue > 0 ? t("просрочено платежей: {n}", { n: l.overdue }) : l.nextAmount != null ? money(l.nextAmount, l.currency) : undefined} />
      </div>
      {data.canEdit && (
        <div className="flex flex-wrap gap-2">
          <button type="button" className={secondary} onClick={() => setEditing(true)}><Pencil aria-hidden className="size-4" />{t("Изменить")}</button>
          <button type="button" className={secondary} onClick={() => setPayment("new")}><Plus aria-hidden className="size-4" />{t("Строка графика")}</button>
          <button type="button" className={danger} onClick={remove} disabled={busy}><Trash2 aria-hidden className="size-4" />{t("Удалить")}</button>
        </div>
      )}
      {error && <p className="text-sm text-bad">{error}</p>}
      {l.notes && <p className={`${card} whitespace-pre-line px-4 py-3 text-sm text-ink-2`}>{l.notes}</p>}
      <Panel title="График платежей">
        {data.payments.length === 0 ? (
          <p className="py-6 text-center text-sm text-ink-3">{t("Графика нет — добавьте строки вручную.")}</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[720px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Дата")}</th>
                  <th className={numTh}>{t("Основной долг")}</th>
                  <th className={numTh}>{t("Проценты")}</th>
                  <th className={numTh}>{t("Платёж")}</th>
                  <th className={th}>{t("Оплачен")}</th>
                </tr>
              </thead>
              <tbody>
                {data.payments.map((p) => (
                  <tr key={p.id} className={p.paidOn ? "text-ink-3" : undefined}>
                    <td className={`${td} whitespace-nowrap ${p.overdue ? "text-bad" : ""}`}>
                      {data.canEdit ? <button type="button" className="text-accent hover:underline" onClick={() => setPayment(p)}>{dateLabel(p.dueDate)}</button> : dateLabel(p.dueDate)}
                    </td>
                    <td className={num}>{sum(p.principal)}</td>
                    <td className={num}>{sum(p.interest)}</td>
                    <td className={`${num} font-medium`}>{sum(p.total)}</td>
                    <td className={td}>
                      {data.canEdit ? (
                        <button type="button" disabled={busy} onClick={() => pay(p)} className="inline-flex items-center gap-1 text-accent hover:underline disabled:opacity-50">
                          {p.paidOn ? <><Check aria-hidden className="size-4 text-ok" />{dateLabel(p.paidOn)}</> : t("Отметить оплату")}
                        </button>
                      ) : p.paidOn ? dateLabel(p.paidOn) : "—"}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Panel>
      <LoanSheet open={editing} loan={l} options={options} onClose={() => setEditing(false)} />
      <LoanPaymentSheet loanId={l.id} payment={payment} onClose={() => setPayment(null)} />
    </div>
  );
}

function LoanSheet({ open, loan, options, onClose }: { open: boolean; loan: LoanRow | null; options: PlanOptions; onClose: () => void }) {
  const t = useT();
  const router = useRouter();
  const [state, setState] = useState({ kind: "BankCredit", lender: "", contractNumber: "", currency: "UZS", principal: "", ratePercent: "", startDate: todayIso(), endDate: "", notes: "", schedule: "annuity" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (!open) return;
    setState(loan
      ? { kind: loan.kind, lender: loan.lender, contractNumber: loan.contractNumber ?? "", currency: loan.currency, principal: String(loan.principal), ratePercent: String(loan.ratePercent),
          startDate: loan.startDate, endDate: loan.endDate, notes: loan.notes ?? "", schedule: "" }
      : { kind: "BankCredit", lender: "", contractNumber: "", currency: "UZS", principal: "", ratePercent: "", startDate: todayIso(), endDate: "", notes: "", schedule: "annuity" });
  }, [open, loan]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([[t("Сумма"), state.principal], [t("Ставка, % годовых"), state.ratePercent]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const body = { kind: state.kind, lender: state.lender, contractNumber: orNull(state.contractNumber), currency: state.currency, principal: numOrNull(state.principal),
      ratePercent: numOrNull(state.ratePercent) ?? 0, startDate: state.startDate || null, endDate: state.endDate || null, notes: orNull(state.notes), schedule: state.schedule || null };
    if (loan) await run(`finance/plan/loans/${loan.id}`, json("PUT", body), onClose);
    else await run<{ id: string }>("finance/plan/loans", json("POST", body), (r) => router.push(`${PLAN_HREF.loans}/${r.id}`));
  };
  return (
    <Sheet open={open} onClose={onClose} title={t(loan ? "Кредит" : "Новый кредит или заём")} footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Вид">
          <select className={input} value={state.kind} onChange={(e) => set({ kind: e.target.value })}>
            {loanKinds.map((k) => (
              <option key={k} value={k}>{t(loanKindLabels[k])}</option>
            ))}
          </select>
        </Field>
        <Field label={state.kind === "LoanGiven" ? "Кому выдан" : "Банк или кредитор"}>
          <input className={input} value={state.lender} onChange={(e) => set({ lender: e.target.value })} required />
        </Field>
        <Field label="Номер договора">
          <input className={input} value={state.contractNumber} onChange={(e) => set({ contractNumber: e.target.value })} />
        </Field>
        <Field label="Сумма">
          <div className="flex gap-2">
            <input className={input} inputMode="decimal" value={state.principal} onChange={(e) => set({ principal: e.target.value })} required />
            <select className={`${input} w-24`} value={state.currency} onChange={(e) => set({ currency: e.target.value })} aria-label={t("Валюта")}>
              {options.currencies.map((c) => (
                <option key={c} value={c}>{c}</option>
              ))}
            </select>
          </div>
        </Field>
        <Field label="Ставка, % годовых">
          <input className={input} inputMode="decimal" value={state.ratePercent} onChange={(e) => set({ ratePercent: e.target.value })} />
        </Field>
        <Field label="График">
          <select className={input} value={state.schedule} onChange={(e) => set({ schedule: e.target.value })}>
            {loan && <option value="">{t("Не менять график")}</option>}
            {Object.entries(scheduleLabels).filter(([k]) => !loan || k !== "none").map(([k, v]) => (
              <option key={k} value={k}>{loan ? t("Построить заново: {name}", { name: t(v) }) : t(v)}</option>
            ))}
          </select>
        </Field>
        <Field label="Дата выдачи">
          <input type="date" className={input} value={state.startDate} onChange={(e) => set({ startDate: e.target.value })} required />
        </Field>
        <Field label="Дата погашения">
          <input type="date" className={input} value={state.endDate} min={state.startDate} onChange={(e) => set({ endDate: e.target.value })} required />
        </Field>
        <Field label="Примечание" wide>
          <textarea className={area} rows={3} value={state.notes} onChange={(e) => set({ notes: e.target.value })} />
        </Field>
      </form>
    </Sheet>
  );
}

function LoanPaymentSheet({ loanId, payment, onClose }: { loanId: string; payment: LoanPayment | "new" | null; onClose: () => void }) {
  const t = useT();
  const [state, setState] = useState({ dueDate: todayIso(), principal: "", interest: "", paidOn: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (payment === "new") setState({ dueDate: todayIso(), principal: "", interest: "", paidOn: "" });
    else if (payment) setState({ dueDate: payment.dueDate, principal: String(payment.principal), interest: String(payment.interest), paidOn: payment.paidOn ?? "" });
  }, [payment]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([[t("Основной долг"), state.principal], [t("Проценты"), state.interest]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const body = { dueDate: state.dueDate || null, principal: numOrNull(state.principal) ?? 0, interest: numOrNull(state.interest) ?? 0, paidOn: state.paidOn || null };
    if (payment === "new") await run(`finance/plan/loans/${loanId}/payments`, json("POST", body), onClose);
    else if (payment) await run(`finance/plan/loan-payments/${payment.id}`, json("PUT", body), onClose);
  };
  const remove = async () => {
    if (payment && payment !== "new" && window.confirm(t("Удалить строку графика?"))) await run(`finance/plan/loan-payments/${payment.id}`, json("DELETE"), onClose);
  };
  return (
    <Sheet open={payment !== null} onClose={onClose} title={t(payment === "new" ? "Новая строка графика" : "Строка графика")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose}
        extra={payment && payment !== "new" ? <button type="button" className="text-sm text-bad hover:underline" onClick={() => void remove()}>{t("Удалить")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Дата платежа">
          <input type="date" className={input} value={state.dueDate} onChange={(e) => set({ dueDate: e.target.value })} required />
        </Field>
        <Field label="Оплачен" hint="пусто — ещё не оплачен">
          <input type="date" className={input} value={state.paidOn} max={todayIso()} onChange={(e) => set({ paidOn: e.target.value })} />
        </Field>
        <Field label="Основной долг">
          <input className={input} inputMode="decimal" value={state.principal} onChange={(e) => set({ principal: e.target.value })} />
        </Field>
        <Field label="Проценты">
          <input className={input} inputMode="decimal" value={state.interest} onChange={(e) => set({ interest: e.target.value })} />
        </Field>
      </form>
    </Sheet>
  );
}

// ---------- Бюджет ----------

/** «Финансы → Бюджет»: план по статьям отчёта о финансовых результатах на год по месяцам и факт из 1С (и наличных) рядом. */
export function BudgetPlanView({ data }: { data: BudgetView }) {
  const t = useT();
  const { apply } = useFilters();
  const [editing, setEditing] = useState<BudgetLine | null>(null);
  const [mode, setMode] = useState<"both" | "plan" | "fact">("both");
  const years = [data.year - 1, data.year, data.year + 1];
  const cell = (v: number | null) => (v == null ? "" : sum(v));
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <select className={`${input} w-auto`} value={data.year} onChange={(e) => apply({ year: e.target.value })} aria-label={t("Год")}>
          {years.map((y) => (
            <option key={y} value={y}>{y}</option>
          ))}
        </select>
        <div className="inline-flex rounded-lg border border-line p-0.5">
          {(["both", "plan", "fact"] as const).map((m) => (
            <button key={m} type="button" onClick={() => setMode(m)}
              className={`rounded-md px-3 py-1 text-sm ${mode === m ? "bg-accent text-white" : "text-ink-2 hover:bg-muted"}`}>
              {t(m === "both" ? "План и факт" : m === "plan" ? "План" : "Факт")}
            </button>
          ))}
        </div>
        {!data.hasPlan && <span className="text-xs text-ink-3">{t(data.canEdit ? "Плана на год нет — нажмите на статью, чтобы задать его по месяцам." : "Плана на год нет.")}</span>}
      </div>
      <div className={`${card} overflow-x-auto`}>
        <table className="w-full min-w-[1400px] border-collapse">
          <thead>
            <tr>
              <th className={th}>{t("Статья")}</th>
              {MONTHS.map((m, i) => (
                <th key={m} className={`${numTh} ${i < data.monthsWithFact ? "" : "text-ink-3/60"}`}>{t(m)}</th>
              ))}
              <th className={numTh}>{t("Год")}</th>
              <th className={numTh}>{t("Выполнение")}</th>
            </tr>
          </thead>
          <tbody>
            {data.lines.map((l) => {
              const progress = budgetProgress(l.planToDate, l.factToDate);
              const good = budgetGood(l.kind, l.planToDate, l.factToDate);
              const total = l.kind === "total";
              return (
                <tr key={l.code} className={total ? "bg-muted/40 font-semibold" : undefined}>
                  <td className={`${td} whitespace-nowrap`}>
                    {l.editable && data.canEdit ? (
                      <button type="button" className="text-left text-accent hover:underline" onClick={() => setEditing(l)}>{t(l.title)}</button>
                    ) : (
                      t(l.title)
                    )}
                  </td>
                  {MONTHS.map((m, i) => (
                    <td key={m} className={num}>
                      {mode !== "fact" && <div className={mode === "both" ? "text-ink-3" : ""}>{cell(l.plan[i])}</div>}
                      {mode !== "plan" && <div>{cell(l.fact[i])}</div>}
                    </td>
                  ))}
                  <td className={num}>
                    {mode !== "fact" && <div className={mode === "both" ? "text-ink-3" : ""}>{sum(l.planTotal)}</div>}
                    {mode !== "plan" && <div>{sum(l.factTotal)}</div>}
                  </td>
                  <td className={`${num} ${good == null ? "" : good ? "text-ok" : "text-bad"}`}>{progress == null ? "—" : `${progress} %`}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      <p className="text-xs text-ink-3">
        {t("Серым — план, чёрным — факт. Факт — по проводкам 1С и журналу наличных за месяцы по текущий; выполнение — за эти же месяцы. Итоговые строки считаются сами.")}
      </p>
      <BudgetSheet year={data.year} line={editing} onClose={() => setEditing(null)} />
    </div>
  );
}

function BudgetSheet({ year, line, onClose }: { year: number; line: BudgetLine | null; onClose: () => void }) {
  const t = useT();
  const [values, setValues] = useState<string[]>(Array(12).fill(""));
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (line) setValues(line.plan.map((v) => (v == null ? "" : String(v))));
  }, [line]);
  const fill = () => {
    const first = values.find((v) => v.trim() !== "") ?? "";
    setValues(values.map(() => first));
  };
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber(values.map((v, i) => [t(MONTHS[i]), v] as [string, string]));
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    if (line) await run("finance/plan/budget", json("PUT", { year, article: line.code, months: values.map(numOrNull) }), onClose);
  };
  return (
    <Sheet open={line !== null} onClose={onClose} title={line ? t(line.title) : ""} subtitle={t("План на {year} год по месяцам, сум", { year })}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} extra={<button type="button" className="text-sm text-accent hover:underline" onClick={fill}>{t("Как первый месяц — во все")}</button>} />}>
      <form id="crm-form" onSubmit={submit} className="grid grid-cols-2 gap-3 sm:grid-cols-3">
        {MONTHS.map((m, i) => (
          <Field key={m} label={m} hint={line?.fact[i] != null ? t("факт: {sum}", { sum: sum(line.fact[i]!) }) : undefined}>
            <input className={input} inputMode="decimal" value={values[i]} onChange={(e) => setValues(values.map((v, j) => (j === i ? e.target.value : v)))} />
          </Field>
        ))}
      </form>
    </Sheet>
  );
}

// ---------- Наличные расходы ----------

/** «Финансы → Наличные»: расходы наличными вне 1С — статьи, направления, кто потратил; учитываются в P&L направлений и бюджете. */
export function CashbookView({ data, options }: { data: CashExpensePage; options: PlanOptions }) {
  const t = useT();
  const [editing, setEditing] = useState<CashExpense | "new" | null>(null);
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Kpi label="Расходы в отборе" value={sum(data.amount)} note={t("записей: {n}", { n: data.total })} />
        {data.byCategory.slice(0, 3).map((c) => (
          <Kpi key={c.category} label={c.category} value={sum(c.amount)} note={t("записей: {n}", { n: c.count })} />
        ))}
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Статья, примечание, кто потратил" />
        <FilterSelect name="category" label="Статья" all="Все статьи" items={options.cashCategories.map((c) => ({ value: c, label: c }))} />
        <FilterSelect name="direction" label="Направление" all="Все направления" items={options.directions.map((d) => ({ value: d.id, label: d.name }))} />
        {options.canEdit && (
          <button type="button" className={secondary} onClick={() => setEditing("new")}>
            <Plus aria-hidden className="size-4" />
            {t("Расход")}
          </button>
        )}
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Наличных расходов нет.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[820px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Дата")}</th>
                <th className={th}>{t("Статья")}</th>
                <th className={th}>{t("Направление")}</th>
                <th className={th}>{t("Кто потратил")}</th>
                <th className={th}>{t("Примечание")}</th>
                <th className={numTh}>{t("Сумма")}</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((x) => (
                <tr key={x.id}>
                  <td className={`${td} whitespace-nowrap`}>
                    {options.canEdit ? <button type="button" className="text-accent hover:underline" onClick={() => setEditing(x)}>{dateLabel(x.date)}</button> : dateLabel(x.date)}
                  </td>
                  <td className={td}>{x.category}</td>
                  <td className={td}>{x.direction?.name ?? "—"}</td>
                  <td className={td}>{x.paidBy ?? "—"}</td>
                  <td className={`${td} text-ink-2`}>{x.note ?? ""}</td>
                  <td className={num}>{sum(x.amount)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
      <CashSheet expense={editing} options={options} onClose={() => setEditing(null)} />
    </div>
  );
}

function CashSheet({ expense, options, onClose }: { expense: CashExpense | "new" | null; options: PlanOptions; onClose: () => void }) {
  const t = useT();
  const [state, setState] = useState({ date: todayIso(), amount: "", category: options.cashCategories[0] ?? "", directionId: "", paidBy: "", note: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (expense === "new") setState({ date: todayIso(), amount: "", category: options.cashCategories[0] ?? "", directionId: "", paidBy: "", note: "" });
    else if (expense)
      setState({ date: expense.date, amount: String(expense.amount), category: expense.category, directionId: expense.direction?.id ?? "", paidBy: expense.paidBy ?? "", note: expense.note ?? "" });
  }, [expense, options.cashCategories]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([[t("Сумма"), state.amount]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const body = { date: state.date || null, amount: numOrNull(state.amount), category: state.category, directionId: state.directionId || null, paidBy: orNull(state.paidBy), note: orNull(state.note) };
    if (expense === "new") await run("finance/plan/cash", json("POST", body), onClose);
    else if (expense) await run(`finance/plan/cash/${expense.id}`, json("PUT", body), onClose);
  };
  const remove = async () => {
    if (expense && expense !== "new" && window.confirm(t("Удалить расход?"))) await run(`finance/plan/cash/${expense.id}`, json("DELETE"), onClose);
  };
  return (
    <Sheet open={expense !== null} onClose={onClose} title={t(expense === "new" ? "Новый наличный расход" : "Наличный расход")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose}
        extra={expense && expense !== "new" ? <button type="button" className="text-sm text-bad hover:underline" onClick={() => void remove()}>{t("Удалить")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Дата">
          <input type="date" className={input} value={state.date} max={todayIso()} onChange={(e) => set({ date: e.target.value })} required />
        </Field>
        <Field label="Сумма, сум">
          <input className={input} inputMode="decimal" value={state.amount} onChange={(e) => set({ amount: e.target.value })} required />
        </Field>
        <Field label="Статья">
          <input className={input} list="cash-categories" value={state.category} onChange={(e) => set({ category: e.target.value })} required />
          <datalist id="cash-categories">
            {options.cashCategories.map((c) => (
              <option key={c} value={c} />
            ))}
          </datalist>
        </Field>
        <Field label="Направление">
          <select className={input} value={state.directionId} onChange={(e) => set({ directionId: e.target.value })}>
            <option value="">{t("— общее —")}</option>
            {options.directions.map((d) => (
              <option key={d.id} value={d.id}>{d.name}</option>
            ))}
          </select>
        </Field>
        <Field label="Кто потратил">
          <input className={input} value={state.paidBy} onChange={(e) => set({ paidBy: e.target.value })} />
        </Field>
        <Field label="Примечание">
          <input className={input} value={state.note} onChange={(e) => set({ note: e.target.value })} />
        </Field>
      </form>
    </Sheet>
  );
}

"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { CheckCircle2, Pencil, Plus, RotateCcw, Stethoscope, Trash2, Wrench } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { area, danger, Empty, Field, FormFooter, Info, input, json, notNumber, numOrNull, orNull, Panel, primary, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, dealHref, momentLabel, sum, todayIso } from "@/lib/crm";
import type { GoodsItemOption } from "@/lib/goods";
import {
  cancelMoneyLabels,
  hoursNumber,
  isClosed,
  moneyLeft,
  serviceKindLabels,
  ticketNumber,
  type ServiceCancelMoney,
  type ServiceCard,
  type ServiceOptions,
  type ServicePart,
  type ServiceStatus,
  type ServiceVisit,
} from "@/lib/service";
import { HistoryPanel, PurchasesPanel } from "./ServiceHistory";
import { PartsPanel } from "./ServiceParts";
import { PaymentsPanel } from "./ServicePayments";
import { QuotePanel } from "./ServiceQuote";
import { PriorityBadge, TicketSheet, TicketStatusBadge } from "./ServiceTickets";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

/** Статусы до диагноза, из которых можно вручную отметить «ждём запчасти». */
const manualWait: ServiceStatus[] = ["New", "Assigned", "Planned", "InProgress", "AwaitingRevisit"];

/**
 * Карточка заявки — восемь блоков: заявка (тип, гарантия, неисправность, диагноз, статус, ответственный), клиент и оборудование, выезды,
 * запчасти, закупки и инвойсы, КП, оплаты, история. Статус меняется сам по событиям; выполнить — с проверками, отменить — с решением по
 * деньгам клиента, вернуть в работу.
 */
export function ServiceTicketView({ data, options }: { data: ServiceCard; options: ServiceOptions }) {
  const t = useT();
  const router = useRouter();
  const r = data.ticket;
  const d = data.details;
  const closed = isClosed(r.status);
  const editable = data.canEdit && !closed;
  const cash = Boolean(options.cash);
  const [editing, setEditing] = useState(false);
  const [diagnosing, setDiagnosing] = useState(false);
  const [repairing, setRepairing] = useState(false);
  const [closing, setClosing] = useState<"Done" | "Cancelled" | null>(null);
  const [visit, setVisit] = useState<ServiceVisit | "new" | null>(null);
  const [legacyPart, setLegacyPart] = useState<ServicePart | null>(null);
  const [run, busy, error] = useCrmAction();
  const status = (next: string) => run(`service/tickets/${r.id}/status`, json("POST", { status: next }));
  const reopen = () => {
    if (window.confirm(t(closed ? "Вернуть заявку в работу? Проданные при закрытии услуги будут отменены (продадутся при выполнении заново)." : "Снять отметку «ремонт завершён»?")))
      void run(`service/tickets/${r.id}/reopen`, json("POST"));
  };
  const remove = async () => {
    if (!window.confirm(t("Удалить заявку {n}?", { n: ticketNumber(r.number) }))) return;
    await run(`service/tickets/${r.id}`, json("DELETE"), () => router.push("/service"));
  };
  const canDelete = options.manages || (data.createdBy?.id === options.userId && r.visits === 0 && data.partLines.length === 0);
  const warrantyUntil = r.equipment?.warrantyUntil;
  const diagnosed = Boolean(d?.diagnosedAt);
  const fees = r.fees ?? 0;
  const companyCosts = (data.costs?.warrantyParts ?? 0) + (data.costs?.expenses ?? r.expenses);
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <PriorityBadge priority={r.priority} />
        <TicketStatusBadge status={r.status} />
        {d?.warranty === true && <span className="rounded-full bg-accent-soft px-2 py-0.5 text-xs font-medium text-accent">{t("Гарантия")}</span>}
        {d?.warranty === false && <span className="rounded-full bg-muted px-2 py-0.5 text-xs font-medium text-ink-2">{t("Платный ремонт")}</span>}
        {r.overdue && <span className="rounded-full bg-bad-soft px-2 py-0.5 text-xs font-medium text-bad">{t("Просрочена")}</span>}
        <div className="ml-auto flex flex-wrap gap-2">
          {data.canEdit && (
            <button type="button" onClick={() => setEditing(true)} className={secondary}>
              <Pencil className="size-4" aria-hidden /> {t("Изменить")}
            </button>
          )}
          {editable && (
            <button type="button" onClick={() => setDiagnosing(true)} className={secondary}>
              <Stethoscope className="size-4" aria-hidden /> {t(diagnosed ? "Диагноз" : "Записать диагноз")}
            </button>
          )}
          {/* Статус меняется сам по событиям заявки; «ждём запчасти» вручную — только до диагноза и без запчастей со склада (как раньше). */}
          {editable && r.status === "WaitingParts" && !diagnosed && (
            <button type="button" onClick={() => void status("InProgress")} disabled={busy} className={secondary}>
              {t("Снять «ждём запчасти»")}
            </button>
          )}
          {editable && manualWait.includes(r.status) && !diagnosed && !data.partLines.some((p) => p.stockItemId) && (
            <button type="button" onClick={() => void status("WaitingParts")} disabled={busy} className={secondary}>
              {t("Ждём запчасти")}
            </button>
          )}
          {editable && diagnosed && !d?.repairedAt && (
            <button type="button" onClick={() => setRepairing(true)} disabled={busy} className={secondary}>
              <Wrench className="size-4" aria-hidden /> {t("Ремонт завершён")}
            </button>
          )}
          {editable && (
            <>
              <button type="button" onClick={() => setClosing("Done")} disabled={busy} className={primary}>
                <CheckCircle2 className="size-4" aria-hidden /> {t("Выполнена")}
              </button>
              <button type="button" onClick={() => setClosing("Cancelled")} disabled={busy} className={secondary}>
                {t("Отменить")}
              </button>
            </>
          )}
          {data.canEdit && (closed || d?.repairedAt) && (
            <button type="button" onClick={reopen} disabled={busy} className={secondary}>
              <RotateCcw className="size-4" aria-hidden /> {t("Вернуть в работу")}
            </button>
          )}
          {canDelete && (
            <button type="button" onClick={() => void remove()} disabled={busy} className={danger}>
              <Trash2 className="size-4" aria-hidden /> {t("Удалить")}
            </button>
          )}
        </div>
      </div>
      <ErrorNote text={error} />
      {editable && (data.closeProblems?.length ?? 0) > 0 && (
        <div className="rounded-lg bg-muted px-3 py-2 text-sm text-ink-2">
          <span className="font-medium text-ink">{t("Чтобы выполнить заявку")}:</span> {data.closeProblems!.map((p) => t(p)).join("; ")}.
        </div>
      )}
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Kpi label="Выездов" value={String(r.visits)} note={hoursNumber(r.hours) ? t("{n} ч", { n: hoursNumber(r.hours)! }) : undefined} />
        <Kpi label="Выезд и диагностика, сум" value={sum(fees)} note={d?.warranty ? t("бесплатно для клиента") : undefined} />
        <Kpi label="Работы, сум" value={sum(r.labor)} />
        <Kpi label="Запчасти, сум" value={sum(r.parts)} />
        <Kpi label="Расходы компании, сум" value={sum(companyCosts)}
          note={data.costs?.warrantyParts ? t("гарантия {p} + выезды {e}", { p: sum(data.costs.warrantyParts), e: sum(data.costs.expenses) }) : t("на выезды")} />
      </div>
      <div className="grid gap-4 lg:grid-cols-2">
        <Panel title="Заявка">
          <dl>
            <Info label="Номер">{ticketNumber(r.number)}</Info>
            <Info label="Тип обращения">{t(serviceKindLabels[r.kind])}</Info>
            <Info label="Гарантия">
              {d?.warranty === true ? (
                <span className="text-accent">{t("гарантийный случай")}</span>
              ) : d?.warranty === false ? (
                t("платный ремонт")
              ) : (
                <span className="text-ink-3">{t(d?.warrantyHint ? "решается при диагнозе (по оборудованию — на гарантии)" : "решается при диагнозе")}</span>
              )}
            </Info>
            <Info label="Неисправность">{data.description ? <span className="whitespace-pre-line">{data.description}</span> : r.title}</Info>
            <Info label="Диагноз">
              {d?.diagnosis ? (
                <>
                  <span className="whitespace-pre-line">{d.diagnosis}</span>
                  {d.requiredWork && <div className="text-ink-2">{t("Нужно")}: {d.requiredWork}</div>}
                  {d.repairPrice ? <div className="text-ink-2">{t("Стоимость работ по ремонту: {s} сум без НДС", { s: sum(d.repairPrice) })}</div> : null}
                  <div className="text-xs text-ink-3">{[d.diagnosedBy, d.diagnosedAt && momentLabel(d.diagnosedAt)].filter(Boolean).join(", ")}</div>
                </>
              ) : null}
            </Info>
            <Info label="Статус">{d?.statusLabel ? t(d.statusLabel) : <TicketStatusBadge status={r.status} />}</Info>
            <Info label="Ответственный">{r.engineer?.name ?? <span className="text-warn">{t("не назначен")}</span>}</Info>
            <Info label="Обращение">{dateLabel(r.openedOn)}</Info>
            <Info label="Срок">{r.dueDate ? <span className={r.overdue ? "font-medium text-bad" : ""}>{dateLabel(r.dueDate)}</span> : null}</Info>
            <Info label="Дата выезда">{r.plannedOn ? dateLabel(r.plannedOn) : null}</Info>
            {d?.repairedAt && <Info label="Ремонт завершён">{[d.repairedBy, momentLabel(d.repairedAt)].filter(Boolean).join(", ")}</Info>}
            <Info label="Закрыта">{r.closedOn ? dateLabel(r.closedOn) : null}</Info>
            <Info label={r.status === "Cancelled" ? "Причина отмены" : "Что сделано"}>
              {data.resolution ? <span className="whitespace-pre-line">{data.resolution}</span> : null}
            </Info>
            <Info label="Принял">{data.createdBy ? `${data.createdBy.name}, ${momentLabel(data.createdAt)}` : momentLabel(data.createdAt)}</Info>
          </dl>
        </Panel>
        <Panel title="Клиент и оборудование">
          <dl>
            <Info label="Клиент">{data.client.name}</Info>
            <Info label="Кто обратился">{[data.contact, d?.contactPhone].filter(Boolean).join(", ") || null}</Info>
            <Info label="Телефон">{data.client.phone}</Info>
            <Info label="Контакт">{[data.client.contactName, data.client.contactPhone].filter(Boolean).join(", ") || null}</Info>
            <Info label="Адрес">{d?.address ?? data.client.address}</Info>
            <Info label="Оборудование">{r.equipment ? [r.equipment.manufacturer, r.equipment.model].filter(Boolean).join(" ") : null}</Info>
            <Info label="Модель">{r.equipment?.model}</Info>
            <Info label="Серийный №">{r.equipment?.serialNumber}</Info>
            <Info label="Гарантия до">
              {warrantyUntil ? (
                <span className={warrantyUntil < r.openedOn ? "text-ink-3" : "text-ok"}>
                  {dateLabel(warrantyUntil)} {warrantyUntil < r.openedOn ? t("(кончилась)") : ""}
                </span>
              ) : null}
            </Info>
            {data.deal && (
              <Info label="Сделка">
                <Link href={dealHref(data.deal.id)} className="text-accent hover:underline">
                  {data.deal.name}
                </Link>
              </Info>
            )}
          </dl>
        </Panel>
      </div>
      <Panel title="Выезды" action={editable ? <button type="button" onClick={() => setVisit("new")} className={secondary}><Plus className="size-4" aria-hidden /> {t("Выезд")}</button> : undefined}>
        {data.visits.length === 0 ? (
          <Empty text="Выездов ещё не было." />
        ) : (
          <div className="-mx-4 overflow-x-auto">
            <table className="w-full min-w-[880px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Дата")}</th>
                  <th className={th}>{t("Инженер")}</th>
                  <th className={numTh}>{t("Часы")}</th>
                  <th className={numTh}>{t("Работы, сум")}</th>
                  <th className={numTh}>{t("Выезд, сум")}</th>
                  <th className={numTh}>{t("Диагностика, сум")}</th>
                  <th className={numTh}>{t("Расходы, сум")}</th>
                  <th className={th}>{t("Выполненные работы")}</th>
                  {editable && <th className={th} />}
                </tr>
              </thead>
              <tbody>
                {data.visits.map((v) => (
                  <tr key={v.id}>
                    <td className={`${td} whitespace-nowrap`}>
                      {dateLabel(v.date)}
                      {v.status === "Planned" && <div className="text-xs text-accent">{t("запланирован")}</div>}
                    </td>
                    <td className={`${td} text-ink-2`}>{v.engineer?.name ?? "—"}</td>
                    <td className={num}>{hoursNumber(v.hours) ?? "—"}</td>
                    <td className={num}>{v.laborAmount ? sum(v.laborAmount) : "—"}</td>
                    <td className={num}>{v.visitFee ? sum(v.visitFee) : "—"}</td>
                    <td className={num}>{v.diagnosticsFee ? sum(v.diagnosticsFee) : "—"}</td>
                    <td className={num}>{v.expenses ? sum(v.expenses) : "—"}</td>
                    <td className={`${td} whitespace-pre-line text-ink-2`}>{v.summary ?? ""}</td>
                    {editable && (
                      <td className={`${td} text-right`}>
                        <button type="button" onClick={() => setVisit(v)} className="text-ink-3 hover:text-accent" aria-label={t("Изменить")}>
                          <Pencil className="size-4" aria-hidden />
                        </button>
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Panel>
      <PartsPanel data={data} editable={editable} onEditLegacy={(p) => p !== "new" && setLegacyPart(p)} />
      <PurchasesPanel purchases={data.purchases ?? []} supply={data.supply ?? []} />
      <QuotePanel data={data} editable={editable} cash={cash} />
      <PaymentsPanel data={data} cash={cash} />
      <HistoryPanel events={data.events ?? []} />
      <TicketSheet open={editing} onClose={() => setEditing(false)} options={options} card={data} />
      <DiagnosisSheet data={data} open={diagnosing} onClose={() => setDiagnosing(false)} />
      <RepairedSheet ticketId={r.id} open={repairing} onClose={() => setRepairing(false)} />
      <CompleteSheet data={data} open={closing === "Done"} onClose={() => setClosing(null)} />
      <CancelSheet data={data} open={closing === "Cancelled"} onClose={() => setClosing(null)} />
      <VisitSheet ticketId={r.id} visit={visit} options={options} defaultEngineer={r.engineer?.id ?? (options.engineer ? options.userId : "")} onClose={() => setVisit(null)}
        openedOn={r.openedOn} paid={d?.warranty !== true} />
      <PartSheet ticketId={r.id} part={legacyPart} onClose={() => setLegacyPart(null)} />
    </div>
  );
}

/**
 * Диагноз: причина неисправности, какие работы нужны, гарантийный случай или платный (обязательно; подсказка — гарантия оборудования), для
 * платного — стоимость работ по ремонту для клиента (сум без НДС, отдельной строкой в КП).
 */
function DiagnosisSheet({ data, open, onClose }: { data: ServiceCard; open: boolean; onClose: () => void }) {
  const t = useT();
  const d = data.details;
  const [state, setState] = useState({ diagnosis: "", work: "", warranty: "", price: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (open)
      setState({
        diagnosis: d?.diagnosis ?? "",
        work: d?.requiredWork ?? "",
        warranty: d?.warranty === true ? "yes" : d?.warranty === false ? "no" : "",
        price: d?.repairPrice ? String(d.repairPrice) : "",
      });
  }, [open, d]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!state.warranty) {
      setError(t("Решите, гарантийный ли случай."));
      return;
    }
    if (notNumber([[t("Стоимость работ по ремонту, сум"), state.price]])) {
      setError(t("{field} — не число.", { field: t("Стоимость работ по ремонту, сум") }));
      return;
    }
    const warranty = state.warranty === "yes";
    await run(`service/tickets/${data.ticket.id}/diagnosis`, json("PUT", {
      diagnosis: orNull(state.diagnosis), requiredWork: orNull(state.work), warranty, repairPrice: warranty ? null : numOrNull(state.price),
    }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Диагноз")} size="xl" footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Причина неисправности" wide>
          <textarea className={area} rows={3} value={state.diagnosis} onChange={(e) => set({ diagnosis: e.target.value })} required maxLength={4000} />
        </Field>
        <Field label="Какие работы нужны" wide>
          <textarea className={area} rows={2} value={state.work} onChange={(e) => set({ work: e.target.value })} maxLength={4000} />
        </Field>
        <Field label="Гарантийный случай?" hint={d?.warrantyHint ? "по оборудованию гарантия не кончилась на дату обращения" : "по оборудованию гарантии нет или она кончилась"}>
          <select className={input} value={state.warranty} onChange={(e) => set({ warranty: e.target.value })} required>
            <option value="">{t("Не выбрано")}</option>
            <option value="yes">{t("Да — гарантия, бесплатно для клиента")}</option>
            <option value="no">{t("Нет — платный ремонт")}</option>
          </select>
        </Field>
        {state.warranty === "no" && (
          <Field label="Стоимость работ по ремонту, сум" hint="для клиента, без НДС — отдельной строкой в КП; выезд и диагностика — в выезде">
            <input inputMode="decimal" className={input} value={state.price} onChange={(e) => set({ price: e.target.value })} />
          </Field>
        )}
      </form>
    </Sheet>
  );
}

/** Инженер отмечает «ремонт завершён» с результатом; заявку закрывает «выполнена». */
function RepairedSheet({ ticketId, open, onClose }: { ticketId: string; open: boolean; onClose: () => void }) {
  const t = useT();
  const [text, setText] = useState("");
  const [run, busy, error] = useCrmAction();
  useEffect(() => {
    if (open) setText("");
  }, [open]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    await run(`service/tickets/${ticketId}/repaired`, json("POST", { result: orNull(text) }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Ремонт завершён")} footer={<FormFooter busy={busy} error={error} onCancel={onClose} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3">
        <Field label="Результат ремонта">
          <textarea className={area} rows={4} value={text} onChange={(e) => setText(e.target.value)} required maxLength={4000} />
        </Field>
      </form>
    </Sheet>
  );
}

/**
 * Выполнить: что сделано и дата закрытия. Что мешает — списком (сервер всё равно проверит); платная — выезд, диагностика и работы будут
 * проданы клиенту (долг, если не оплачено, остаётся в дебиторке).
 */
function CompleteSheet({ data, open, onClose }: { data: ServiceCard; open: boolean; onClose: () => void }) {
  const t = useT();
  const [text, setText] = useState("");
  const [date, setDate] = useState(todayIso());
  const [run, busy, error] = useCrmAction();
  useEffect(() => {
    if (open) {
      setText(data.resolution ?? "");
      setDate(todayIso());
    }
  }, [open, data.resolution]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    await run(`service/tickets/${data.ticket.id}/complete`, json("POST", { resolution: orNull(text), closedOn: date || null }), onClose);
  };
  const problems = data.closeProblems ?? [];
  const m = data.money;
  return (
    <Sheet open={open} onClose={onClose} title={t("Заявка выполнена")} footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Закрыть заявку" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3">
        {problems.length > 0 && (
          <div className="rounded-lg bg-warn-soft px-3 py-2 text-sm text-warn">
            <div className="font-medium">{t("Пока нельзя выполнить")}:</div>
            <ul className="mt-1 list-disc pl-5">
              {problems.map((p) => (
                <li key={p}>{t(p)}</li>
              ))}
            </ul>
          </div>
        )}
        <Field label="Что сделано" hint="по оборудованию дата закрытия станет датой последнего сервиса">
          <textarea className={area} rows={4} value={text} onChange={(e) => setText(e.target.value)} required maxLength={4000} />
        </Field>
        <Field label="Дата закрытия">
          <input type="date" className={input} value={date} min={data.ticket.openedOn} max={todayIso()} onChange={(e) => setDate(e.target.value)} required />
        </Field>
        {m && m.charges.length > 0 && (
          <div className="rounded-lg bg-muted px-3 py-2 text-sm text-ink-2">
            {t("Клиенту будут проданы услуги на {s} сум с НДС: {list}.", { s: sum(m.chargesTotal), list: m.charges.map((c) => c.name).join(", ") })}
            {m.sold + m.chargesTotal - m.paid > 0 && <div>{t("Не оплачено {s} сум — останется долгом клиента.", { s: sum(m.sold + m.chargesTotal - m.paid) })}</div>}
          </div>
        )}
      </form>
    </Sheet>
  );
}

/**
 * Отменить с причиной: выданное сначала вернуть; резерв снимется. Платная — можно выставить клиенту проведённые выезды и диагностику; деньги
 * клиента сверх проданного — оставить авансом или вернуть (возврат оформит касса).
 */
function CancelSheet({ data, open, onClose }: { data: ServiceCard; open: boolean; onClose: () => void }) {
  const t = useT();
  const m = data.money;
  const left = m ? moneyLeft(m) : 0;
  const canBill = data.details?.warranty === false && data.visits.some((v) => v.status !== "Planned" && ((v.visitFee ?? 0) > 0 || (v.diagnosticsFee ?? 0) > 0 || v.laborAmount > 0));
  const [state, setState] = useState({ reason: "", bill: false, money: "" as ServiceCancelMoney | "" });
  const [run, busy, error] = useCrmAction();
  useEffect(() => {
    if (open) setState({ reason: "", bill: false, money: "" });
  }, [open]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    await run(`service/tickets/${data.ticket.id}/cancel`, json("POST", { reason: orNull(state.reason), money: state.money || null, billServices: state.bill }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Отменить заявку")} footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Отменить заявку" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3">
        <Field label="Причина отмены">
          <textarea className={area} rows={3} value={state.reason} onChange={(e) => setState((s) => ({ ...s, reason: e.target.value }))} required maxLength={4000} />
        </Field>
        {canBill && (
          <label className="flex items-start gap-2 text-sm text-ink-2">
            <input type="checkbox" className="mt-0.5" checked={state.bill} onChange={(e) => setState((s) => ({ ...s, bill: e.target.checked }))} />
            {t("Выставить клиенту проведённые выезды и диагностику (продажа услуг)")}
          </label>
        )}
        {left > 0 && (
          <Field label="Деньги клиента" hint={state.bill ? "выставленные выезды и диагностика будут оплачены из этих денег — к возврату останется меньше" : undefined}>
            <select className={input} value={state.money} onChange={(e) => setState((s) => ({ ...s, money: e.target.value as ServiceCancelMoney | "" }))} required>
              <option value="">{t("По заявке оплачено {s} сум сверх проданного — выберите", { s: sum(left) })}</option>
              {(["Advance", "Refund"] as const).map((x) => (
                <option key={x} value={x}>
                  {t(cancelMoneyLabels[x])}
                </option>
              ))}
            </select>
          </Field>
        )}
        <p className="text-xs text-ink-3">{t("Выданные запчасти сначала оформите возвратом. Резерв снимется, невыданное в закупке отменится.")}</p>
      </form>
    </Sheet>
  );
}

/**
 * Выезд: проведённый (дата — не позже сегодня) или запланированный (в том числе повторный); инженер, часы, стоимость работ, выезда и
 * диагностики для клиента (платная), расходы компании, что сделано.
 */
function VisitSheet({ ticketId, visit, options, defaultEngineer, openedOn, paid, onClose }: {
  ticketId: string;
  visit: ServiceVisit | "new" | null;
  options: ServiceOptions;
  defaultEngineer: string;
  openedOn: string;
  paid: boolean;
  onClose: () => void;
}) {
  const t = useT();
  const empty = { status: "Done" as "Done" | "Planned", date: todayIso(), engineerId: "", hours: "", labor: "", visitFee: "", diagnosticsFee: "", expenses: "", summary: "" };
  const [state, setState] = useState(empty);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (visit === "new") setState({ ...empty, engineerId: defaultEngineer });
    else if (visit)
      setState({
        status: visit.status ?? "Done",
        date: visit.date,
        engineerId: visit.engineer?.id ?? "",
        hours: String(visit.hours || ""),
        labor: String(visit.laborAmount || ""),
        visitFee: String(visit.visitFee || ""),
        diagnosticsFee: String(visit.diagnosticsFee || ""),
        expenses: String(visit.expenses || ""),
        summary: visit.summary ?? "",
      });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [visit, defaultEngineer]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([
      [t("Часы"), state.hours],
      [t("Работы, сум"), state.labor],
      [t("Выезд, сум"), state.visitFee],
      [t("Диагностика, сум"), state.diagnosticsFee],
      [t("Расходы, сум"), state.expenses],
    ]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const body = {
      date: state.date || null,
      engineerId: state.engineerId || null,
      hours: numOrNull(state.hours),
      laborAmount: numOrNull(state.labor),
      expenses: numOrNull(state.expenses),
      summary: orNull(state.summary),
      status: state.status,
      visitFee: paid ? numOrNull(state.visitFee) : null,
      diagnosticsFee: paid ? numOrNull(state.diagnosticsFee) : null,
    };
    if (visit === "new") await run(`service/tickets/${ticketId}/visits`, json("POST", body), onClose);
    else if (visit) await run(`service/visits/${visit.id}`, json("PUT", body), onClose);
  };
  const remove = async () => {
    if (visit && visit !== "new" && window.confirm(t("Удалить выезд?"))) await run(`service/visits/${visit.id}`, json("DELETE"), onClose);
  };
  const planned = state.status === "Planned";
  return (
    <Sheet open={visit !== null} onClose={onClose} title={t(visit === "new" ? "Новый выезд" : "Выезд")} size="xl"
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} extra={visit && visit !== "new" ? <button type="button" onClick={() => void remove()} className={danger}>{t("Удалить")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Выезд">
          <select className={input} value={state.status} onChange={(e) => set({ status: e.target.value as "Done" | "Planned" })}>
            <option value="Done">{t("Проведён")}</option>
            <option value="Planned">{t("Запланирован (в том числе повторный)")}</option>
          </select>
        </Field>
        <Field label="Дата">
          <input type="date" className={input} value={state.date} min={openedOn} max={planned ? undefined : todayIso()} onChange={(e) => set({ date: e.target.value })} required />
        </Field>
        <Field label="Инженер">
          <select className={input} value={state.engineerId} onChange={(e) => set({ engineerId: e.target.value })}>
            <option value="">{t("Не указан")}</option>
            {options.engineers.map((x) => (
              <option key={x.id} value={x.id}>
                {x.name}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Часы">
          <input inputMode="decimal" className={input} value={state.hours} onChange={(e) => set({ hours: e.target.value })} />
        </Field>
        {paid && (
          <>
            <Field label="Выезд, сум" hint="стоимость выезда для клиента, без НДС">
              <input inputMode="decimal" className={input} value={state.visitFee} onChange={(e) => set({ visitFee: e.target.value })} />
            </Field>
            <Field label="Диагностика, сум" hint="стоимость диагностики для клиента, без НДС">
              <input inputMode="decimal" className={input} value={state.diagnosticsFee} onChange={(e) => set({ diagnosticsFee: e.target.value })} />
            </Field>
            <Field label="Работы, сум" hint="стоимость работ на выезде для клиента">
              <input inputMode="decimal" className={input} value={state.labor} onChange={(e) => set({ labor: e.target.value })} />
            </Field>
          </>
        )}
        <Field label="Расходы, сум" hint="расходы компании: дорога, проживание, командировочные">
          <input inputMode="decimal" className={input} value={state.expenses} onChange={(e) => set({ expenses: e.target.value })} />
        </Field>
        <Field label="Выполненные работы" wide>
          <textarea className={area} rows={3} value={state.summary} onChange={(e) => set({ summary: e.target.value })} />
        </Field>
      </form>
    </Sheet>
  );
}

/** Прежняя строка запчасти (до полного цикла): позиция 1С (поиск) или название, количество, цена или сумма. Новые — карточкой склада. */
function PartSheet({ ticketId, part, onClose }: { ticketId: string; part: ServicePart | "new" | null; onClose: () => void }) {
  const t = useT();
  const [state, setState] = useState({ itemId: "", name: "", quantity: "1", price: "", amount: "" });
  const [query, setQuery] = useState("");
  const [items, setItems] = useState<GoodsItemOption[]>([]);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (part === "new") setState({ itemId: "", name: "", quantity: "1", price: "", amount: "" });
    else if (part)
      setState({ itemId: part.itemId ?? "", name: part.name, quantity: String(part.quantity), price: part.price === null ? "" : String(part.price), amount: String(part.amount) });
    setQuery("");
  }, [part]);
  useEffect(() => {
    if (part === null || query.trim().length < 2) {
      setItems([]);
      return;
    }
    let live = true;
    const timer = window.setTimeout(() => {
      bff<GoodsItemOption[]>(`service/items?q=${encodeURIComponent(query.trim())}&take=10`)
        .then((list) => live && setItems(list))
        .catch(() => live && setItems([]));
    }, 250);
    return () => {
      live = false;
      window.clearTimeout(timer);
    };
  }, [part, query]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([[t("Количество"), state.quantity], [t("Цена, сум"), state.price], [t("Сумма, сум"), state.amount]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const body = { itemId: state.itemId || null, name: orNull(state.name), quantity: numOrNull(state.quantity), price: numOrNull(state.price), amount: numOrNull(state.amount) };
    if (part === "new") await run(`service/tickets/${ticketId}/parts`, json("POST", body), onClose);
    else if (part) await run(`service/parts/${part.id}`, json("PUT", body), onClose);
  };
  const remove = async () => {
    if (part && part !== "new" && window.confirm(t("Удалить запчасть?"))) await run(`service/parts/${part.id}`, json("DELETE"), onClose);
  };
  return (
    <Sheet open={part !== null} onClose={onClose} title={t(part === "new" ? "Новая запчасть" : "Запчасть")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} extra={part && part !== "new" ? <button type="button" onClick={() => void remove()} className={danger}>{t("Удалить")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Позиция 1С" wide hint="найдите по названию, коду или артикулу — или впишите название ниже">
          {state.itemId ? (
            <div className="flex items-center gap-2">
              <div className={`${input} flex items-center truncate`}>{state.name}</div>
              <button type="button" onClick={() => set({ itemId: "" })} className={secondary}>
                {t("Без 1С")}
              </button>
            </div>
          ) : (
            <>
              <input value={query} onChange={(e) => setQuery(e.target.value)} className={input} placeholder={t("Название, код, артикул")} />
              {items.length > 0 && (
                <ul className="mt-1.5 max-h-48 overflow-y-auto rounded-lg border border-line">
                  {items.map((i) => (
                    <li key={i.id}>
                      <button type="button" onClick={() => {
                        set({ itemId: i.id, name: i.name });
                        setItems([]);
                      }} className="block w-full px-3 py-2 text-left text-sm hover:bg-muted">
                        <div className="text-ink">{i.name}</div>
                        <div className="text-xs text-ink-3">{[i.code, i.article, i.unit].filter(Boolean).join(" · ")}</div>
                      </button>
                    </li>
                  ))}
                </ul>
              )}
            </>
          )}
        </Field>
        <Field label="Название" wide>
          <input className={input} value={state.name} onChange={(e) => set({ name: e.target.value })} maxLength={300} required={!state.itemId} />
        </Field>
        <Field label="Количество">
          <input inputMode="decimal" className={input} value={state.quantity} onChange={(e) => set({ quantity: e.target.value, amount: "" })} required />
        </Field>
        <Field label="Цена, сум">
          <input inputMode="decimal" className={input} value={state.price} onChange={(e) => set({ price: e.target.value, amount: "" })} />
        </Field>
        <Field label="Сумма, сум" hint="пусто — количество × цена">
          <input inputMode="decimal" className={input} value={state.amount} onChange={(e) => set({ amount: e.target.value })} />
        </Field>
      </form>
    </Sheet>
  );
}

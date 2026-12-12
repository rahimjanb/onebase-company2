"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Pencil, Plus, Trash2 } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { area, danger, Empty, Field, FormFooter, Info, input, json, notNumber, numOrNull, orNull, Panel, primary, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, dealHref, momentLabel, qty, sum, todayIso } from "@/lib/crm";
import type { GoodsItemOption } from "@/lib/goods";
import { hoursNumber, isClosed, serviceKindLabels, ticketNumber, type ServiceCard, type ServiceOptions, type ServicePart, type ServiceVisit } from "@/lib/service";
import { PriorityBadge, TicketSheet, TicketStatusBadge } from "./ServiceTickets";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

/** Карточка заявки: клиент и оборудование, статус, выезды инженеров, запчасти, суммы. */
export function ServiceTicketView({ data, options }: { data: ServiceCard; options: ServiceOptions }) {
  const t = useT();
  const router = useRouter();
  const r = data.ticket;
  const closed = isClosed(r.status);
  const editable = data.canEdit && !closed;
  const [editing, setEditing] = useState(false);
  const [closing, setClosing] = useState<"Done" | "Cancelled" | null>(null);
  const [visit, setVisit] = useState<ServiceVisit | "new" | null>(null);
  const [part, setPart] = useState<ServicePart | "new" | null>(null);
  const [run, busy, error] = useCrmAction();
  const status = (next: string) => run(`service/tickets/${r.id}/status`, json("POST", { status: next }));
  const remove = async () => {
    if (!window.confirm(t("Удалить заявку {n}?", { n: ticketNumber(r.number) }))) return;
    await run(`service/tickets/${r.id}`, json("DELETE"), () => router.push("/service"));
  };
  const canDelete = options.manages || (data.createdBy?.id === options.userId && r.visits === 0 && data.partLines.length === 0);
  const warranty = r.equipment?.warrantyUntil;
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <PriorityBadge priority={r.priority} />
        <TicketStatusBadge status={r.status} />
        {r.overdue && <span className="rounded-full bg-bad-soft px-2 py-0.5 text-xs font-medium text-bad">{t("Просрочена")}</span>}
        <div className="ml-auto flex flex-wrap gap-2">
          {data.canEdit && (
            <button type="button" onClick={() => setEditing(true)} className={secondary}>
              <Pencil className="size-4" aria-hidden /> {t("Изменить")}
            </button>
          )}
          {editable && (r.status === "New" || r.status === "Planned" || r.status === "WaitingParts") && (
            <button type="button" onClick={() => void status("InProgress")} disabled={busy} className={secondary}>
              {t("В работу")}
            </button>
          )}
          {editable && r.status !== "WaitingParts" && (
            <button type="button" onClick={() => void status("WaitingParts")} disabled={busy} className={secondary}>
              {t("Ждём запчасти")}
            </button>
          )}
          {editable && (
            <>
              <button type="button" onClick={() => setClosing("Done")} disabled={busy} className={primary}>
                {t("Выполнена")}
              </button>
              <button type="button" onClick={() => setClosing("Cancelled")} disabled={busy} className={secondary}>
                {t("Отменить")}
              </button>
            </>
          )}
          {data.canEdit && closed && (
            <button type="button" onClick={() => void status("InProgress")} disabled={busy} className={secondary}>
              {t("Вернуть в работу")}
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
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Kpi label="Выездов" value={String(r.visits)} note={hoursNumber(r.hours) ? t("{n} ч", { n: hoursNumber(r.hours)! }) : undefined} />
        <Kpi label="Работы, сум" value={sum(r.labor)} />
        <Kpi label="Запчасти, сум" value={sum(r.parts)} />
        <Kpi label="Всего для клиента, сум" value={sum(r.total)} note={r.billable ? t("платная") : t("бесплатно для клиента")} />
        <Kpi label="Расходы на выезды, сум" value={sum(r.expenses)} />
      </div>
      <div className="grid gap-4 lg:grid-cols-2">
        <Panel title="Заявка">
          <dl>
            <Info label="Вид работ">{t(serviceKindLabels[r.kind])}</Info>
            <Info label="Обращение">{dateLabel(r.openedOn)}</Info>
            <Info label="Срок">{r.dueDate ? <span className={r.overdue ? "font-medium text-bad" : ""}>{dateLabel(r.dueDate)}</span> : null}</Info>
            <Info label="Дата выезда">{r.plannedOn ? dateLabel(r.plannedOn) : null}</Info>
            <Info label="Закрыта">{r.closedOn ? dateLabel(r.closedOn) : null}</Info>
            <Info label="Инженер">{r.engineer?.name ?? <span className="text-warn">{t("не назначен")}</span>}</Info>
            <Info label="Кто обратился">{data.contact}</Info>
            <Info label="Описание">{data.description ? <span className="whitespace-pre-line">{data.description}</span> : null}</Info>
            <Info label={r.status === "Cancelled" ? "Причина отмены" : "Что сделано"}>
              {data.resolution ? <span className="whitespace-pre-line">{data.resolution}</span> : null}
            </Info>
            <Info label="Принял">{data.createdBy ? `${data.createdBy.name}, ${momentLabel(data.createdAt)}` : momentLabel(data.createdAt)}</Info>
          </dl>
        </Panel>
        <Panel title="Клиент и оборудование">
          <dl>
            <Info label="Клиент">{data.client.name}</Info>
            <Info label="Телефон">{data.client.phone}</Info>
            <Info label="Контакт">{[data.client.contactName, data.client.contactPhone].filter(Boolean).join(", ") || null}</Info>
            <Info label="Адрес">{data.client.address}</Info>
            <Info label="Оборудование">{r.equipment ? [r.equipment.manufacturer, r.equipment.model].filter(Boolean).join(" ") : null}</Info>
            <Info label="Серийный №">{r.equipment?.serialNumber}</Info>
            <Info label="Гарантия до">
              {warranty ? (
                <span className={warranty < r.openedOn ? "text-ink-3" : "text-ok"}>
                  {dateLabel(warranty)} {warranty < r.openedOn ? t("(кончилась)") : ""}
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
          <div className="-m-4 overflow-x-auto">
            <table className="w-full min-w-[720px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Дата")}</th>
                  <th className={th}>{t("Инженер")}</th>
                  <th className={numTh}>{t("Часы")}</th>
                  <th className={numTh}>{t("Работы, сум")}</th>
                  <th className={numTh}>{t("Расходы, сум")}</th>
                  <th className={th}>{t("Что сделано")}</th>
                  {editable && <th className={th} />}
                </tr>
              </thead>
              <tbody>
                {data.visits.map((v) => (
                  <tr key={v.id}>
                    <td className={`${td} whitespace-nowrap`}>{dateLabel(v.date)}</td>
                    <td className={`${td} text-ink-2`}>{v.engineer?.name ?? "—"}</td>
                    <td className={num}>{hoursNumber(v.hours) ?? "—"}</td>
                    <td className={num}>{v.laborAmount ? sum(v.laborAmount) : "—"}</td>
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
      <Panel title="Запчасти" action={editable ? <button type="button" onClick={() => setPart("new")} className={secondary}><Plus className="size-4" aria-hidden /> {t("Запчасть")}</button> : undefined}>
        {data.partLines.length === 0 ? (
          <Empty text="Запчастей нет." />
        ) : (
          <div className="-m-4 overflow-x-auto">
            <table className="w-full min-w-[640px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Позиция")}</th>
                  <th className={numTh}>{t("Количество")}</th>
                  <th className={numTh}>{t("Цена, сум")}</th>
                  <th className={numTh}>{t("Сумма, сум")}</th>
                  {editable && <th className={th} />}
                </tr>
              </thead>
              <tbody>
                {data.partLines.map((p) => (
                  <tr key={p.id}>
                    <td className={td}>
                      <div className="text-ink">{p.name}</div>
                      {(p.code || p.itemId) && <div className="text-xs text-ink-3">{[p.code, t("из 1С")].filter(Boolean).join(" · ")}</div>}
                    </td>
                    <td className={num}>
                      {qty(p.quantity)} {p.unit ?? ""}
                    </td>
                    <td className={num}>{p.price !== null ? sum(p.price) : "—"}</td>
                    <td className={num}>{sum(p.amount)}</td>
                    {editable && (
                      <td className={`${td} text-right`}>
                        <button type="button" onClick={() => setPart(p)} className="text-ink-3 hover:text-accent" aria-label={t("Изменить")}>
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
      <TicketSheet open={editing} onClose={() => setEditing(false)} options={options} card={data} />
      <CloseSheet ticketId={r.id} openedOn={r.openedOn} mode={closing} resolution={data.resolution} onClose={() => setClosing(null)} />
      <VisitSheet ticketId={r.id} visit={visit} options={options} defaultEngineer={r.engineer?.id ?? (options.engineer ? options.userId : "")} onClose={() => setVisit(null)}
        openedOn={r.openedOn} />
      <PartSheet ticketId={r.id} part={part} onClose={() => setPart(null)} />
    </div>
  );
}

/** Закрыть заявку: «выполнена» — что сделано, «отменена» — причина; дата закрытия. */
function CloseSheet({ ticketId, openedOn, mode, resolution, onClose }: { ticketId: string; openedOn: string; mode: "Done" | "Cancelled" | null; resolution: string | null; onClose: () => void }) {
  const t = useT();
  const [text, setText] = useState("");
  const [date, setDate] = useState(todayIso());
  const [run, busy, error] = useCrmAction();
  useEffect(() => {
    if (mode) {
      setText(resolution ?? "");
      setDate(todayIso());
    }
  }, [mode, resolution]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    await run(`service/tickets/${ticketId}/status`, json("POST", { status: mode, resolution: orNull(text), closedOn: date || null }), onClose);
  };
  return (
    <Sheet open={mode !== null} onClose={onClose} title={t(mode === "Cancelled" ? "Отменить заявку" : "Заявка выполнена")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label={mode === "Cancelled" ? "Отменить заявку" : "Закрыть заявку"} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3">
        <Field label={mode === "Cancelled" ? "Причина отмены" : "Что сделано"} hint={mode === "Done" ? "по оборудованию дата закрытия станет датой последнего сервиса" : undefined}>
          <textarea className={area} rows={4} value={text} onChange={(e) => setText(e.target.value)} required={mode === "Done"} />
        </Field>
        <Field label="Дата закрытия">
          <input type="date" className={input} value={date} min={openedOn} max={todayIso()} onChange={(e) => setDate(e.target.value)} required />
        </Field>
      </form>
    </Sheet>
  );
}

/** Выезд инженера: дата, инженер, часы, стоимость работ, расходы, что сделано. */
function VisitSheet({ ticketId, visit, options, defaultEngineer, openedOn, onClose }: {
  ticketId: string;
  visit: ServiceVisit | "new" | null;
  options: ServiceOptions;
  defaultEngineer: string;
  openedOn: string;
  onClose: () => void;
}) {
  const t = useT();
  const [state, setState] = useState({ date: todayIso(), engineerId: "", hours: "", labor: "", expenses: "", summary: "" });
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (visit === "new") setState({ date: todayIso(), engineerId: defaultEngineer, hours: "", labor: "", expenses: "", summary: "" });
    else if (visit)
      setState({ date: visit.date, engineerId: visit.engineer?.id ?? "", hours: String(visit.hours || ""), labor: String(visit.laborAmount || ""),
        expenses: String(visit.expenses || ""), summary: visit.summary ?? "" });
  }, [visit, defaultEngineer]);
  const set = (patch: Partial<typeof state>) => setState((s) => ({ ...s, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([[t("Часы"), state.hours], [t("Работы, сум"), state.labor], [t("Расходы, сум"), state.expenses]]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    const body = { date: state.date || null, engineerId: state.engineerId || null, hours: numOrNull(state.hours), laborAmount: numOrNull(state.labor), expenses: numOrNull(state.expenses),
      summary: orNull(state.summary) };
    if (visit === "new") await run(`service/tickets/${ticketId}/visits`, json("POST", body), onClose);
    else if (visit) await run(`service/visits/${visit.id}`, json("PUT", body), onClose);
  };
  const remove = async () => {
    if (visit && visit !== "new" && window.confirm(t("Удалить выезд?"))) await run(`service/visits/${visit.id}`, json("DELETE"), onClose);
  };
  return (
    <Sheet open={visit !== null} onClose={onClose} title={t(visit === "new" ? "Новый выезд" : "Выезд")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} extra={visit && visit !== "new" ? <button type="button" onClick={() => void remove()} className={danger}>{t("Удалить")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Дата">
          <input type="date" className={input} value={state.date} min={openedOn} max={todayIso()} onChange={(e) => set({ date: e.target.value })} required />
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
        <Field label="Работы, сум" hint="стоимость для клиента">
          <input inputMode="decimal" className={input} value={state.labor} onChange={(e) => set({ labor: e.target.value })} />
        </Field>
        <Field label="Расходы, сум" hint="дорога, проживание, командировочные">
          <input inputMode="decimal" className={input} value={state.expenses} onChange={(e) => set({ expenses: e.target.value })} />
        </Field>
        <Field label="Что сделано" wide>
          <textarea className={area} rows={3} value={state.summary} onChange={(e) => set({ summary: e.target.value })} />
        </Field>
      </form>
    </Sheet>
  );
}

/** Запчасть: позиция 1С (поиск) или название, количество, цена или сумма. */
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

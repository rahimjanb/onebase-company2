"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Loader2, Plus } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { area, card, Field, FormFooter, input, json, orNull, primary, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { FilterSelect, Pager, SearchBox, Toggle } from "@/components/crm/CrmLists";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, sum, todayIso, type Ref } from "@/lib/crm";
import {
  hoursNumber,
  serviceKindLabels,
  serviceKindOrder,
  servicePriorityLabels,
  servicePriorityOrder,
  servicePriorityTone,
  serviceStatusLabels,
  serviceStatusOrder,
  serviceStatusTone,
  serviceTicketHref,
  ticketNumber,
  type ServiceCard,
  type ServiceEquipment,
  type ServiceKind,
  type ServiceOptions,
  type ServicePage,
  type ServicePriority,
  type ServiceStatus,
} from "@/lib/service";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

export function PriorityBadge({ priority }: { priority: ServicePriority }) {
  const t = useT();
  return <span className={`whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${servicePriorityTone[priority]}`}>{t(servicePriorityLabels[priority])}</span>;
}

export function TicketStatusBadge({ status }: { status: ServiceStatus }) {
  const t = useT();
  return <span className={`whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${serviceStatusTone[status]}`}>{t(serviceStatusLabels[status])}</span>;
}

/** «Сервис → Заявки»: счётчики, отбор, таблица заявок; новая заявка — в боковой панели. */
export function ServiceListView({ data, options }: { data: ServicePage; options: ServiceOptions }) {
  const t = useT();
  const [creating, setCreating] = useState(false);
  const s = data.totals;
  const engineers = [
    ...(options.engineer ? [{ value: "mine", label: t("Мои заявки") }] : []),
    { value: "none", label: t("Без инженера") },
    ...options.engineers.map((e) => ({ value: e.id, label: e.name })),
  ];
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Kpi label="Открыто" value={String(s.open)} note={s.unassigned ? t("без инженера: {n}", { n: s.unassigned }) : t("все с инженером")} />
        <Kpi label="Авария" value={String(s.urgent)} note={t("линия стоит")} tone={s.urgent > 0 ? "bad" : undefined} />
        <Kpi label="Просрочено" value={String(s.overdue)} note={t("срок прошёл")} tone={s.overdue > 0 ? "bad" : undefined} />
        <Kpi label="Ждём запчасти" value={String(s.waitingParts)} />
        <Kpi label="Выполнено в этом месяце" value={String(s.doneThisMonth)}
          note={hoursNumber(s.hoursThisMonth) ? t("{n} ч выездов", { n: hoursNumber(s.hoursThisMonth)! }) : undefined} />
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="№, клиент, суть, модель, серийный №" />
        <FilterSelect name="status" label="Статус" all="Открытые"
          items={[{ value: "all", label: t("Все заявки") }, ...serviceStatusOrder.map((x) => ({ value: x, label: t(serviceStatusLabels[x]) })), { value: "closed", label: t("Закрытые") }]} />
        <FilterSelect name="kind" label="Вид работ" all="Все виды" items={serviceKindOrder.map((x) => ({ value: x, label: t(serviceKindLabels[x]) }))} />
        <FilterSelect name="priority" label="Срочность" all="Любая срочность" items={servicePriorityOrder.map((x) => ({ value: x, label: t(servicePriorityLabels[x]) }))} />
        <FilterSelect name="engineer" label="Инженер" all="Все инженеры" items={engineers} />
        <Toggle name="overdue" label="Просроченные" />
        <button type="button" onClick={() => setCreating(true)} className={`${primary} ml-auto`}>
          <Plus className="size-4" aria-hidden /> {t("Новая заявка")}
        </button>
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Заявок нет.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[1000px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Заявка")}</th>
                <th className={th}>{t("Клиент и оборудование")}</th>
                <th className={th}>{t("Срочность")}</th>
                <th className={th}>{t("Статус")}</th>
                <th className={th}>{t("Срок")}</th>
                <th className={th}>{t("Инженер")}</th>
                <th className={numTh}>{t("Часы")}</th>
                <th className={numTh}>{t("Сумма, сум")}</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((r) => (
                <tr key={r.id} className="hover:bg-muted/40">
                  <td className={td}>
                    <Link href={serviceTicketHref(r.id)} className="font-medium text-ink hover:text-accent">
                      {ticketNumber(r.number)} · {r.title}
                    </Link>
                    <div className="text-xs text-ink-3">
                      {t(serviceKindLabels[r.kind])} · {dateLabel(r.openedOn)}
                      {!r.billable && ` · ${t("бесплатно")}`}
                    </div>
                  </td>
                  <td className={td}>
                    <div className="text-ink">{r.client.name}</div>
                    {r.equipment && <div className="text-xs text-ink-3">{[r.equipment.manufacturer, r.equipment.model, r.equipment.serialNumber].filter(Boolean).join(" · ")}</div>}
                  </td>
                  <td className={td}>
                    <PriorityBadge priority={r.priority} />
                  </td>
                  <td className={td}>
                    <TicketStatusBadge status={r.status} />
                    {r.plannedOn && !r.closedOn && <div className="mt-1 text-xs text-ink-3">{t("выезд {date}", { date: dateLabel(r.plannedOn) })}</div>}
                    {r.closedOn && <div className="mt-1 text-xs text-ink-3">{dateLabel(r.closedOn)}</div>}
                  </td>
                  <td className={`${td} whitespace-nowrap ${r.overdue ? "font-medium text-bad" : "text-ink-2"}`}>{r.dueDate ? dateLabel(r.dueDate) : "—"}</td>
                  <td className={`${td} text-ink-2`}>{r.engineer?.name ?? <span className="text-warn">{t("не назначен")}</span>}</td>
                  <td className={num}>{hoursNumber(r.hours) ?? "—"}</td>
                  <td className={num}>{r.total ? sum(r.total) : "—"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
      <TicketSheet open={creating} onClose={() => setCreating(false)} options={options} />
    </div>
  );
}

/** Клиент для заявки: поиск на сервере раздела «Сервис» (инженеру CRM не нужна). */
function ServiceClientPicker({ value, onChange }: { value: Ref | null; onChange: (client: Ref | null) => void }) {
  const t = useT();
  const [query, setQuery] = useState("");
  const [found, setFound] = useState<Ref[] | null>(null);
  useEffect(() => {
    if (value) return;
    let stale = false;
    const timer = window.setTimeout(() => {
      bff<Ref[]>(`service/clients?${new URLSearchParams({ q: query.trim(), take: "20" })}`)
        .then((list) => !stale && setFound(list))
        .catch(() => !stale && setFound([]));
    }, 250);
    return () => {
      stale = true;
      window.clearTimeout(timer);
    };
  }, [query, value]);
  if (value) {
    return (
      <div className="flex items-center gap-2">
        <div className={`${input} flex items-center truncate`}>{value.name}</div>
        <button type="button" onClick={() => onChange(null)} className={secondary}>
          {t("Другой")}
        </button>
      </div>
    );
  }
  return (
    <div className="space-y-1.5">
      <input value={query} onChange={(e) => setQuery(e.target.value)} className={input} placeholder={t("Название, ИНН или телефон")} />
      <ul className="max-h-56 overflow-y-auto rounded-lg border border-line">
        {found === null ? (
          <li className="flex items-center gap-2 px-3 py-2 text-sm text-ink-3">
            <Loader2 className="size-3.5 animate-spin" aria-hidden /> {t("Поиск…")}
          </li>
        ) : found.length === 0 ? (
          <li className="px-3 py-2 text-sm text-ink-3">{t("Клиент не найден")}</li>
        ) : (
          found.map((c) => (
            <li key={c.id}>
              <button type="button" onClick={() => onChange(c)} className="block w-full px-3 py-2 text-left text-sm text-ink hover:bg-muted">
                {c.name}
              </button>
            </li>
          ))
        )}
      </ul>
    </div>
  );
}

type TicketState = {
  client: Ref | null;
  equipmentId: string;
  kind: ServiceKind;
  priority: ServicePriority;
  status: ServiceStatus;
  title: string;
  description: string;
  contact: string;
  openedOn: string;
  dueDate: string;
  plannedOn: string;
  engineerId: string;
  billable: boolean;
  resolution: string;
};

function initialState(card?: ServiceCard): TicketState {
  if (!card) {
    return { client: null, equipmentId: "", kind: "Repair", priority: "Normal", status: "New", title: "", description: "", contact: "", openedOn: todayIso(), dueDate: "",
      plannedOn: "", engineerId: "", billable: true, resolution: "" };
  }
  const r = card.ticket;
  return {
    client: r.client, equipmentId: r.equipment?.id ?? "", kind: r.kind, priority: r.priority, status: r.status, title: r.title, description: card.description ?? "",
    contact: card.contact ?? "", openedOn: r.openedOn, dueDate: r.dueDate ?? "", plannedOn: r.plannedOn ?? "", engineerId: r.engineer?.id ?? "", billable: r.billable,
    resolution: card.resolution ?? "",
  };
}

/** Новая заявка или её изменение: клиент и оборудование, вид, срочность, суть, сроки, инженер. */
export function TicketSheet({ open, onClose, options, card }: { open: boolean; onClose: () => void; options: ServiceOptions; card?: ServiceCard }) {
  const t = useT();
  const router = useRouter();
  const [state, setState] = useState<TicketState>(() => initialState(card));
  const [equipment, setEquipment] = useState<ServiceEquipment[]>([]);
  const [billableTouched, setBillableTouched] = useState(Boolean(card));
  const [run, busy, error] = useCrmAction();
  useEffect(() => {
    if (open) {
      setState(initialState(card));
      setBillableTouched(Boolean(card));
    }
  }, [open, card]);
  const clientId = state.client?.id;
  useEffect(() => {
    if (!clientId) {
      setEquipment([]);
      return;
    }
    let live = true;
    bff<ServiceEquipment[]>(`service/clients/${clientId}/equipment`)
      .then((list) => live && setEquipment(list))
      .catch(() => live && setEquipment([]));
    return () => {
      live = false;
    };
  }, [clientId]);
  const set = (patch: Partial<TicketState>) => setState((s) => ({ ...s, ...patch }));
  // Взять на себя может инженер; назначить другого — руководитель сервиса (и любой при создании заявки).
  const canAssign = !card || options.manages;
  const engineers = canAssign ? options.engineers : options.engineers.filter((e) => e.id === options.userId || e.id === state.engineerId);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const body = {
      clientId: state.client?.id ?? null, equipmentId: state.equipmentId || null, dealId: card?.deal?.id ?? null, kind: state.kind, priority: state.priority,
      status: card ? state.status : null, title: state.title, description: orNull(state.description), contact: orNull(state.contact), openedOn: state.openedOn || null,
      dueDate: state.dueDate || null, plannedOn: state.plannedOn || null, engineerId: state.engineerId || null, billable: state.billable, resolution: orNull(state.resolution),
    };
    if (card) {
      await run(`service/tickets/${card.ticket.id}`, json("PUT", body), onClose);
    } else {
      await run<{ id: string }>("service/tickets", json("POST", body), (r) => router.push(serviceTicketHref(r.id)));
    }
  };
  return (
    <Sheet open={open} onClose={onClose} title={card ? t("Заявка {n}", { n: ticketNumber(card.ticket.number) }) : t("Новая заявка")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label={card ? "Сохранить" : "Создать"} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Клиент" wide>
          <ServiceClientPicker value={state.client} onChange={(client) => set({ client, equipmentId: "" })} />
        </Field>
        <Field label="Оборудование" wide>
          <select className={input} value={state.equipmentId} onChange={(e) => set({ equipmentId: e.target.value })} disabled={!state.client}>
            <option value="">{t(state.client ? "Без оборудования" : "Сначала выберите клиента")}</option>
            {equipment.map((x) => (
              <option key={x.id} value={x.id}>
                {[x.manufacturer, x.model, x.serialNumber].filter(Boolean).join(" · ")}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Вид работ">
          <select className={input} value={state.kind} onChange={(e) => {
            const kind = e.target.value as ServiceKind;
            set({ kind, ...(billableTouched ? {} : { billable: kind !== "Warranty" && kind !== "Commissioning" }) });
          }}>
            {serviceKindOrder.map((x) => (
              <option key={x} value={x}>
                {t(serviceKindLabels[x])}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Срочность">
          <select className={input} value={state.priority} onChange={(e) => set({ priority: e.target.value as ServicePriority })}>
            {servicePriorityOrder.map((x) => (
              <option key={x} value={x}>
                {t(servicePriorityLabels[x])}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Суть обращения" wide>
          <input className={input} value={state.title} onChange={(e) => set({ title: e.target.value })} placeholder={t("Не режет клипсатор")} required maxLength={300} />
        </Field>
        <Field label="Описание" wide>
          <textarea className={area} rows={3} value={state.description} onChange={(e) => set({ description: e.target.value })} />
        </Field>
        <Field label="Кто обратился" wide hint="имя и телефон у клиента">
          <input className={input} value={state.contact} onChange={(e) => set({ contact: e.target.value })} maxLength={300} />
        </Field>
        <Field label="Дата обращения">
          <input type="date" className={input} value={state.openedOn} max={todayIso()} onChange={(e) => set({ openedOn: e.target.value })} required />
        </Field>
        <Field label="Срок">
          <input type="date" className={input} value={state.dueDate} min={state.openedOn} onChange={(e) => set({ dueDate: e.target.value })} />
        </Field>
        <Field label="Дата выезда">
          <input type="date" className={input} value={state.plannedOn} min={state.openedOn} onChange={(e) => set({ plannedOn: e.target.value })} />
        </Field>
        <Field label="Инженер">
          <select className={input} value={state.engineerId} onChange={(e) => set({ engineerId: e.target.value })}>
            <option value="">{t("Не назначен")}</option>
            {engineers.map((x) => (
              <option key={x.id} value={x.id}>
                {x.name}
              </option>
            ))}
          </select>
        </Field>
        {card && (
          <Field label="Статус">
            <select className={input} value={state.status} onChange={(e) => set({ status: e.target.value as ServiceStatus })}>
              {serviceStatusOrder.map((x) => (
                <option key={x} value={x}>
                  {t(serviceStatusLabels[x])}
                </option>
              ))}
            </select>
          </Field>
        )}
        <label className="flex items-center gap-2 self-end pb-2 text-sm text-ink-2">
          <input type="checkbox" checked={state.billable} onChange={(e) => {
            setBillableTouched(true);
            set({ billable: e.target.checked });
          }} className="size-4 accent-[var(--color-accent)]" />
          {t("Платная для клиента")}
        </label>
        {card && (state.status === "Done" || state.status === "Cancelled" || state.resolution) && (
          <Field label={state.status === "Cancelled" ? "Причина отмены" : "Что сделано"} wide>
            <textarea className={area} rows={3} value={state.resolution} onChange={(e) => set({ resolution: e.target.value })} />
          </Field>
        )}
      </form>
    </Sheet>
  );
}

"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { Archive, ArchiveRestore, Pencil, Plus, Ship, Star, Trash2 } from "lucide-react";
import { useT } from "@/i18n/client";
import {
  clientHref,
  dateLabel,
  dealHref,
  momentLabel,
  money,
  monthLabel,
  schemeLabels,
  stageLabels,
  stageOrder,
  type ActivityRow,
  type ClientCard,
  type Contact,
  type DealCard,
  type DealStage,
  type EquipmentRow,
  type FormData,
  type Payment,
} from "@/lib/crm";
import { danger, Empty, Info, json, Panel, secondary, StageBadge, StatusBadge, td, th, useCrmAction } from "./CrmKit";
import { ActivityFormSheet, ClientFormSheet, ContactFormSheet, DealFormSheet, EquipmentFormSheet, LossSheet, PaymentFormSheet } from "./CrmForms";
import { ActivityItem, EquipmentTable } from "./CrmLists";
import { ClientQuotesPanel } from "./CrmQuotes";
import { ClientSalesPanel } from "./CrmSales";
import { DealHistory, DealQuotesPanel } from "./DealQuotes";
import { DealFilesPanel } from "./DealFiles";
import { DealSupplierTile } from "./DealSupplier";
import type { DealQuotes } from "@/lib/quotes";

const small = "inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-accent hover:bg-accent-soft";

// ---------- Карточка клиента ----------

/** Карточка клиента: реквизиты, контакты, сделки, оборудование, история и следующий шаг. */
export function ClientCardView({ client, form }: { client: ClientCard; form: FormData }) {
  const t = useT();
  const router = useRouter();
  const [editing, setEditing] = useState(false);
  const [contact, setContact] = useState<Contact | "new" | null>(null);
  const [deal, setDeal] = useState(false);
  const [activity, setActivity] = useState<ActivityRow | "new" | null>(null);
  const [equipment, setEquipment] = useState<EquipmentRow | "new" | null>(null);
  const [run, busy, error] = useCrmAction();
  const ref = { id: client.id, name: client.name };
  const deals = client.deals.map((d) => ({ id: d.id, name: d.title }));
  const pending = client.activities.filter((a) => a.nextStep && !a.nextStepDoneAt);
  return (
    <div className="space-y-4">
      {error && <p role="alert" className="rounded-lg bg-bad-soft px-3 py-2 text-sm text-bad">{error}</p>}
      <div className="flex flex-wrap items-center gap-2">
        <StatusBadge status={client.status} />
        {client.archived && <span className="rounded-full bg-muted px-2 py-0.5 text-xs text-ink-3">{t("В архиве")}</span>}
        {client.directions.map((d) => (
          <span key={d.id} className="rounded-full border border-line px-2 py-0.5 text-xs text-ink-2">
            {d.name}
          </span>
        ))}
        <div className="ml-auto flex flex-wrap gap-2">
          <button type="button" onClick={() => setActivity("new")} className={secondary}>
            <Plus className="size-4" aria-hidden /> {t("Записать контакт")}
          </button>
          {client.canEdit && (
            <>
              <button type="button" onClick={() => setEditing(true)} className={secondary}>
                <Pencil className="size-4" aria-hidden /> {t("Изменить")}
              </button>
              <button type="button" disabled={busy} onClick={() => void run(`crm/clients/${client.id}/archive`, json("POST", { archived: !client.archived }))} className={secondary}>
                {client.archived ? <ArchiveRestore className="size-4" aria-hidden /> : <Archive className="size-4" aria-hidden />}
                {t(client.archived ? "Вернуть из архива" : "В архив")}
              </button>
            </>
          )}
          {form.manages && client.deals.length === 0 && client.sales.sales.length === 0 && client.sales.receipts.length === 0 && (
            <button type="button" disabled={busy}
              onClick={() => {
                if (window.confirm(t("Удалить клиента вместе с контактами, историей и оборудованием?"))) void run(`crm/clients/${client.id}`, json("DELETE"), () => router.push("/crm/clients"));
              }}
              className={danger}>
              <Trash2 className="size-4" aria-hidden /> {t("Удалить")}
            </button>
          )}
        </div>
      </div>

      <div className="grid gap-4 lg:grid-cols-3">
        <Panel title="Реквизиты" className="lg:col-span-1">
          <dl>
            <Info label="Юридическое название">{client.legalName}</Info>
            <Info label="ИНН">{client.inn}</Info>
            <Info label="Менеджер">{client.manager?.name}</Info>
            <Info label="Сегмент">{client.segment?.name}</Info>
            <Info label="Регион">{client.region?.name}</Info>
            <Info label="Источник">{client.source?.name}</Info>
            <Info label="Телефон">{client.phone}</Info>
            <Info label="Email">{client.email}</Info>
            <Info label="Сайт">{client.website}</Info>
            <Info label="Адрес">{client.address}</Info>
            <Info label="Чьи клипсы">{client.clipSupplier}</Info>
            <Info label="Размеры клипс">{client.clipSizes}</Info>
            <Info label="Отсрочка оплаты">{t("{n} дн.", { n: client.sales.termDays })}</Info>
            <Info label="Добавлен">{momentLabel(client.createdAt)}</Info>
          </dl>
          {client.notes && <p className="mt-3 whitespace-pre-line rounded-lg bg-surface-2 p-3 text-sm text-ink-2">{client.notes}</p>}
        </Panel>

        <div className="space-y-4 lg:col-span-2">
          <Panel title="Следующие шаги">
            {pending.length === 0 ? (
              <Empty text="Невыполненных шагов нет — запишите контакт и следующий шаг." />
            ) : (
              <ul className="divide-y divide-line">
                {pending.map((a) => (
                  <ActivityItem key={a.id} a={a} onEdit={(x) => setActivity(x)} />
                ))}
              </ul>
            )}
          </Panel>

          <ClientSalesPanel client={client} form={form} />

          <ClientQuotesPanel client={ref} />

          <Panel title="Сделки"
            action={<button type="button" onClick={() => setDeal(true)} className={small}><Plus className="size-3.5" aria-hidden /> {t("Сделка")}</button>}>
            {client.deals.length === 0 ? (
              <Empty text="Сделок пока нет." />
            ) : (
              <ul className="divide-y divide-line">
                {client.deals.map((d) => (
                  <li key={d.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                    <div className="min-w-0">
                      <Link href={dealHref(d.id)} className="font-medium text-ink hover:text-accent">
                        {d.title}
                      </Link>
                      <div className="text-xs text-ink-3">
                        {[d.direction?.name, d.manufacturer?.name, d.manager?.name, d.contractDate && t("договор {d}", { d: dateLabel(d.contractDate) })].filter(Boolean).join(" · ")}
                      </div>
                    </div>
                    <div className="flex items-center gap-3">
                      <span className="tabular-nums text-sm font-semibold text-ink">{money(d.amount, d.currency)}</span>
                      <StageBadge stage={d.stage} />
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </Panel>

          <Panel title="Контакты"
            action={client.canEdit ? <button type="button" onClick={() => setContact("new")} className={small}><Plus className="size-3.5" aria-hidden /> {t("Контакт")}</button> : undefined}>
            {client.contacts.length === 0 ? (
              <Empty text="Контактов нет." />
            ) : (
              <ul className="divide-y divide-line">
                {client.contacts.map((c) => (
                  <li key={c.id} className="flex items-start justify-between gap-2 py-2 text-sm">
                    <div className="min-w-0">
                      <div className="font-medium text-ink">
                        {c.isPrimary && <Star className="mr-1 inline size-3.5 text-warn" aria-label={t("Основной контакт")} />}
                        {c.name}
                        {c.position && <span className="font-normal text-ink-3"> · {c.position}</span>}
                      </div>
                      <div className="text-ink-2">
                        {c.phone && <a href={`tel:${c.phone.replace(/[^\d+]/g, "")}`} className="hover:text-accent">{c.phone}</a>}
                        {c.phone && c.email && " · "}
                        {c.email && <a href={`mailto:${c.email}`} className="hover:text-accent">{c.email}</a>}
                      </div>
                      {c.notes && <div className="text-xs text-ink-3">{c.notes}</div>}
                    </div>
                    {client.canEdit && (
                      <div className="flex shrink-0 gap-1">
                        <button type="button" onClick={() => setContact(c)} className="text-xs text-ink-3 hover:text-accent">
                          {t("Изменить")}
                        </button>
                        <button type="button" disabled={busy}
                          onClick={() => {
                            if (window.confirm(t("Удалить контакт «{name}»?", { name: c.name }))) void run(`crm/contacts/${c.id}`, json("DELETE"));
                          }}
                          className="text-xs text-ink-3 hover:text-bad">
                          {t("Удалить")}
                        </button>
                      </div>
                    )}
                  </li>
                ))}
              </ul>
            )}
          </Panel>

          <Panel title="Оборудование у клиента"
            action={client.canEdit ? <button type="button" onClick={() => setEquipment("new")} className={small}><Plus className="size-3.5" aria-hidden /> {t("Оборудование")}</button> : undefined}>
            {client.equipment.length === 0 ? <Empty text="Оборудование не добавлено." /> : <EquipmentTable items={client.equipment} showClient={false} onEdit={client.canEdit ? setEquipment : undefined} />}
          </Panel>

          <Panel title="История">
            {client.activities.length === 0 ? (
              <Empty text="История пуста." />
            ) : (
              <ul className="divide-y divide-line">
                {client.activities.map((a) => (
                  <ActivityItem key={a.id} a={a} onEdit={(x) => setActivity(x)} />
                ))}
              </ul>
            )}
          </Panel>
        </div>
      </div>

      <ClientFormSheet open={editing} onClose={() => setEditing(false)} form={form} client={client} />
      <ContactFormSheet open={contact !== null} onClose={() => setContact(null)} clientId={client.id} contact={contact === "new" ? null : contact} />
      <DealFormSheet open={deal} onClose={() => setDeal(false)} form={form} deal={null} client={ref} />
      <ActivityFormSheet open={activity !== null} onClose={() => setActivity(null)} client={ref} deals={deals} activity={activity === "new" ? null : activity} />
      <EquipmentFormSheet open={equipment !== null} onClose={() => setEquipment(null)} form={form} client={ref} deals={deals} equipment={equipment === "new" ? null : equipment} />
    </div>
  );
}

// ---------- Карточка сделки ----------

/**
 * Карточка сделки: этап (смена в одно нажатие), суммы, даты договора и исполнения, график платежей, КП по сделке, история (записи о
 * контактах и события КП), оборудование. quotes — КП по сделке (null — не загрузились).
 */
export function DealCardView({ deal, form, quotes = null }: { deal: DealCard; form: FormData; quotes?: DealQuotes | null }) {
  const t = useT();
  const router = useRouter();
  const [editing, setEditing] = useState(false);
  const [losing, setLosing] = useState(false);
  const [payment, setPayment] = useState<Payment | "new" | null>(null);
  const [activity, setActivity] = useState<ActivityRow | "new" | null>(null);
  const [run, busy, error] = useCrmAction();
  const move = (stage: DealStage) => (stage === "Lost" ? setLosing(true) : void run(`crm/deals/${deal.id}/stage`, json("POST", { stage })));
  const left = deal.amount - deal.paid;
  return (
    <div className="space-y-4">
      {error && <p role="alert" className="rounded-lg bg-bad-soft px-3 py-2 text-sm text-bad">{error}</p>}
      <div className="flex flex-wrap items-center gap-2">
        <Link href={clientHref(deal.client.id)} className="text-sm font-medium text-accent hover:underline">
          {deal.client.name}
        </Link>
        <div className="ml-auto flex flex-wrap gap-2">
          <Link href={`/crm/shipments?deal=${deal.id}&stage=all`} className={secondary}>
            <Ship className="size-4" aria-hidden /> {t("Поставки по сделке")}
          </Link>
          <button type="button" onClick={() => setActivity("new")} className={secondary}>
            <Plus className="size-4" aria-hidden /> {t("Записать контакт")}
          </button>
          {deal.canEdit && (
            <button type="button" onClick={() => setEditing(true)} className={secondary}>
              <Pencil className="size-4" aria-hidden /> {t("Изменить")}
            </button>
          )}
          {form.manages && (
            <button type="button" disabled={busy}
              onClick={() => {
                if (window.confirm(t("Удалить сделку «{name}»?", { name: deal.title }))) void run(`crm/deals/${deal.id}`, json("DELETE"), () => router.push(clientHref(deal.client.id)));
              }}
              className={danger}>
              <Trash2 className="size-4" aria-hidden /> {t("Удалить")}
            </button>
          )}
        </div>
      </div>

      <nav aria-label={t("Этап сделки")} className="-mx-4 overflow-x-auto px-4 sm:mx-0 sm:px-0">
        <ol className="flex min-w-max gap-1">
          {stageOrder.map((s) => {
            const current = s === deal.stage;
            return (
              <li key={s}>
                <button type="button" disabled={!deal.canEdit || busy || current} onClick={() => move(s)} aria-current={current ? "step" : undefined}
                  className={`h-8 rounded-md px-3 text-xs font-medium ${current ? (s === "Lost" ? "bg-bad text-white" : "bg-accent text-white") : "border border-line bg-surface text-ink-2 hover:bg-muted disabled:hover:bg-surface"}`}>
                  {t(stageLabels[s])}
                </button>
              </li>
            );
          })}
        </ol>
      </nav>

      {/* Плитки — один ряд равной ширины. Комиссия продавца — только у прямого договора (клиент покупает у завода, завод платит нам);
          через нас — три плитки или четыре: «Поставщику» видна с правом на суммы поставщика. */}
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-flow-col lg:grid-cols-none lg:auto-cols-fr">
        <Tile label="Сумма" value={money(deal.amount, deal.currency)} note={t("вероятность {p} %", { p: deal.probability })} />
        {deal.scheme === "Direct" && (
          <Tile label="Комиссия продавца" value={deal.commission != null ? money(deal.commission, deal.currency) : "—"}
            note={deal.commissionPercent != null ? `${String(deal.commissionPercent).replace(".", ",")} % · ${t("платит завод")}` : t("платит завод")} />
        )}
        <Tile label="Оплачено" value={money(deal.paid, deal.currency)} note={t("осталось {v}", { v: money(Math.max(left, 0), deal.currency) })} />
        {deal.scheme !== "Direct" && <DealSupplierTile dealId={deal.id} />}
        <Tile label="По графику" value={money(deal.scheduled, deal.currency)}
          note={deal.scheduled !== deal.amount && deal.payments.length > 0 ? t("не совпадает с суммой сделки") : undefined} warn={deal.scheduled !== deal.amount && deal.payments.length > 0} />
      </div>

      <div className="grid gap-4 lg:grid-cols-3">
        <Panel title="Условия">
          <dl>
            <Info label="Этап"><StageBadge stage={deal.stage} /></Info>
            <Info label="Направление">{deal.direction?.name}</Info>
            <Info label="Производитель">{deal.manufacturer?.name}</Info>
            <Info label="Тип договора">{t(schemeLabels[deal.scheme])}</Info>
            <Info label="Менеджер">{deal.manager?.name}</Info>
            <Info label="Ожидаемое закрытие">{dateLabel(deal.expectedCloseDate)}</Info>
            <Info label="Договор">{[deal.contractDate && dateLabel(deal.contractDate), deal.contractNumber && `№ ${deal.contractNumber}`].filter(Boolean).join(" · ") || "—"}</Info>
            <Info label="Предоплата">{dateLabel(deal.prepaymentDate)}</Info>
            <Info label="Отгрузка">{dateLabel(deal.shipmentDate)}</Info>
            <Info label="Монтаж и запуск">{dateLabel(deal.installationDate)}</Info>
            <Info label="Месяц выручки">{deal.revenueMonth ? monthLabel(deal.revenueMonth) : deal.contractDate ? `${monthLabel(deal.contractDate)} ${t("(по договору)")}` : "—"}</Info>
            <Info label="Курс к суму">{deal.exchangeRate?.toLocaleString("ru-RU")}</Info>
            {deal.stage === "Lost" && <Info label="Причина проигрыша">{[deal.lossReason?.name, deal.lossComment].filter(Boolean).join(" — ")}</Info>}
            {deal.closedOn && <Info label="Закрыта">{dateLabel(deal.closedOn)}</Info>}
          </dl>
          {deal.notes && <p className="mt-3 whitespace-pre-line rounded-lg bg-surface-2 p-3 text-sm text-ink-2">{deal.notes}</p>}
        </Panel>

        <div className="space-y-4 lg:col-span-2">
          <DealFilesPanel dealId={deal.id} canEdit={deal.canEdit} />
          <Panel title="График платежей"
            action={deal.canEdit ? <button type="button" onClick={() => setPayment("new")} className={small}><Plus className="size-3.5" aria-hidden /> {t("Платёж")}</button> : undefined}>
            {deal.payments.length === 0 ? (
              <Empty text="Платежей нет — добавьте предоплату и рассрочку." />
            ) : (
              <div className="overflow-x-auto">
                <table className="w-full min-w-[520px] border-collapse">
                  <thead>
                    <tr>
                      <th className={th}>{t("Срок")}</th>
                      <th className={`${th} text-right`}>{t("Сумма")}</th>
                      <th className={th}>{t("Оплачен")}</th>
                      <th className={th}>{t("Примечание")}</th>
                      {deal.canEdit && <th className={th} />}
                    </tr>
                  </thead>
                  <tbody>
                    {deal.payments.map((p) => (
                      <tr key={p.id}>
                        <td className={`${td} whitespace-nowrap ${p.overdue ? "text-bad" : ""}`}>{dateLabel(p.dueDate)}</td>
                        <td className={`${td} whitespace-nowrap text-right tabular-nums`}>{money(p.amount, deal.currency)}</td>
                        <td className={`${td} whitespace-nowrap`}>
                          {p.paidOn ? (
                            <span className="text-ok">
                              {dateLabel(p.paidOn)}
                              {p.paidAmount != null && p.paidAmount !== p.amount && ` · ${money(p.paidAmount, deal.currency)}`}
                            </span>
                          ) : (
                            <span className={p.overdue ? "text-bad" : "text-ink-3"}>{t(p.overdue ? "просрочен" : "не оплачен")}</span>
                          )}
                        </td>
                        <td className={`${td} text-ink-2`}>{p.note ?? ""}</td>
                        {deal.canEdit && (
                          <td className={`${td} whitespace-nowrap text-right`}>
                            <button type="button" onClick={() => setPayment(p)} className="text-xs text-ink-3 hover:text-accent">
                              {t("Изменить")}
                            </button>
                            <button type="button" disabled={busy}
                              onClick={() => {
                                if (window.confirm(t("Удалить платёж?"))) void run(`crm/payments/${p.id}`, json("DELETE"));
                              }}
                              className="ml-2 text-xs text-ink-3 hover:text-bad">
                              {t("Удалить")}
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

          <DealQuotesPanel dealId={deal.id} client={deal.client} data={quotes} />

          {deal.equipment.length > 0 && (
            <Panel title="Оборудование по сделке">
              <EquipmentTable items={deal.equipment} showClient={false} />
            </Panel>
          )}

          <Panel title="История по сделке">
            <DealHistory activities={deal.activities} events={quotes?.events ?? []} onEdit={(x) => setActivity(x)} />
          </Panel>
        </div>
      </div>

      <DealFormSheet open={editing} onClose={() => setEditing(false)} form={form} deal={deal} />
      <LossSheet open={losing} onClose={() => setLosing(false)} form={form} dealId={deal.id} />
      <PaymentFormSheet open={payment !== null} onClose={() => setPayment(null)} dealId={deal.id} payment={payment === "new" ? null : payment} currency={deal.currency} />
      <ActivityFormSheet open={activity !== null} onClose={() => setActivity(null)} client={deal.client} deals={[{ id: deal.id, name: deal.title }]} dealId={deal.id}
        activity={activity === "new" ? null : activity} />
    </div>
  );
}

function Tile({ label, value, note, warn = false }: { label: string; value: string; note?: string; warn?: boolean }) {
  const t = useT();
  return (
    <div className="rounded-xl border border-line bg-surface p-4">
      <div className="text-xs font-medium text-ink-3">{t(label)}</div>
      <div className="mt-1 text-lg font-semibold tabular-nums text-ink">{value}</div>
      {note && <div className={`mt-0.5 text-xs ${warn ? "text-warn" : "text-ink-3"}`}>{note}</div>}
    </div>
  );
}

"use client";

import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useState } from "react";
import { AlertTriangle, Info as InfoIcon, Pencil, Plus } from "lucide-react";
import { useT } from "@/i18n/client";
import {
  clientHref,
  dateLabel,
  monthLabel,
  monthRange,
  openRequestStatuses,
  percent,
  qty,
  receiptMethodLabels,
  reconcileLabels,
  reconcileTone,
  requestStatusLabels,
  requestStatusOrder,
  requestStatusTone,
  sum,
  todayIso,
  type Aging,
  type ClientCard,
  type DebtReport,
  type FormData,
  type Page,
  type ReceiptMethod,
  type ReceiptPage,
  type ReceiptRow,
  type ReconcileReport,
  type Ref,
  type RequestRow,
  type RequestStatus,
  type SalePage,
  type SaleRow,
  type SalesOverview,
} from "@/lib/crm";
import { card, Empty, input, json, Panel, primary, secondary, td, th, useCrmAction } from "./CrmKit";
import { FilterSelect, Pager, SearchBox, Toggle, useFilters } from "./CrmLists";
import { Kpi } from "./CrmDashboard";
import { ReceiptFormSheet, RequestFormSheet, SaleFormSheet } from "./CrmSalesForms";
import { WaybillButton } from "./sale/Waybill";

const small = "inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-accent hover:bg-accent-soft";
const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

// ---------- Общее ----------

/** Вкладки страницы «Продажи»: сводка, отгрузки, оплаты, сверка с 1С (руководителю). */
export function SalesTabs({ view, manages }: { view: string; manages: boolean }) {
  const t = useT();
  const tabs = [
    { key: "overview", label: "Сводка" },
    { key: "journal", label: "Отгрузки" },
    { key: "receipts", label: "Оплаты" },
    ...(manages ? [{ key: "reconcile", label: "Сверка с 1С" }] : []),
  ];
  return (
    <nav className="mb-4 flex flex-wrap gap-1 border-b border-line" aria-label={t("Разделы продаж")}>
      {tabs.map((tab) => (
        <Link key={tab.key} href={tab.key === "overview" ? "/crm/sales" : `/crm/sales?view=${tab.key}`} aria-current={view === tab.key ? "page" : undefined}
          className={`-mb-px border-b-2 px-3 py-2 text-sm font-medium ${view === tab.key ? "border-accent text-accent" : "border-transparent text-ink-2 hover:text-ink"}`}>
          {t(tab.label)}
        </Link>
      ))}
    </nav>
  );
}

/** Период в адресе (from, to): даты и быстрые кнопки — этот месяц, этот год, 12 месяцев. */
function PeriodPicker({ from, to }: { from: string; to: string }) {
  const t = useT();
  const { apply } = useFilters();
  const today = todayIso();
  const yearAgo = `${Number(today.slice(0, 4)) - 1}${today.slice(4, 8)}01`;
  const presets: [string, string, string][] = [
    ["Этот месяц", monthRange(today)[0], today],
    ["Этот год", `${today.slice(0, 4)}-01-01`, today],
    ["12 месяцев", yearAgo, today],
  ];
  return (
    <div className="flex flex-wrap items-center gap-2">
      <input type="date" value={from} onChange={(e) => e.target.value && apply({ from: e.target.value })} aria-label={t("С")} className={`${input} w-auto`} />
      <span className="text-ink-3">—</span>
      <input type="date" value={to} onChange={(e) => e.target.value && apply({ to: e.target.value })} aria-label={t("По")} className={`${input} w-auto`} />
      {presets.map(([label, f, tt]) => (
        <button key={label} type="button" onClick={() => apply({ from: f, to: tt })} className={`${secondary} ${from === f && to === tt ? "border-accent text-accent" : ""}`}>
          {t(label)}
        </button>
      ))}
    </div>
  );
}

/** Отбор дат журнала (необязательный): с, по. */
function DateFilter() {
  const t = useT();
  const { params, apply } = useFilters();
  return (
    <div className="flex items-center gap-1">
      <input type="date" value={params.get("from") ?? ""} onChange={(e) => apply({ from: e.target.value || null })} aria-label={t("С")} className={`${input} w-auto`} />
      <span className="text-ink-3">—</span>
      <input type="date" value={params.get("to") ?? ""} onChange={(e) => apply({ to: e.target.value || null })} aria-label={t("По")} className={`${input} w-auto`} />
    </div>
  );
}

/** Кнопки «Отгрузка» и «Оплата» (новая запись). */
export function NewSaleButtons({ form, client = null }: { form: FormData; client?: Ref | null }) {
  const t = useT();
  const [open, setOpen] = useState<"sale" | "receipt" | null>(null);
  return (
    <div className="flex items-center gap-2">
      <button type="button" onClick={() => setOpen("receipt")} className={secondary}>
        <Plus className="size-4" aria-hidden /> <span className="max-sm:sr-only">{t("Оплата")}</span>
      </button>
      <button type="button" onClick={() => setOpen("sale")} className={primary}>
        <Plus className="size-4" aria-hidden /> <span className="max-sm:sr-only">{t("Отгрузка")}</span>
      </button>
      <SaleFormSheet open={open === "sale"} onClose={() => setOpen(null)} form={form} sale={null} client={client} />
      <ReceiptFormSheet open={open === "receipt"} onClose={() => setOpen(null)} form={form} receipt={null} client={client} />
    </div>
  );
}

// ---------- Сводка ----------

/** Сводка продаж за период: продано, поступило, дебиторка; по направлениям и месяцам; лучшие позиции и клиенты. */
export function SalesOverviewView({ data }: { data: SalesOverview }) {
  const t = useT();
  const directionNames = new Map(data.directions.map((d) => [d.direction?.id ?? "", d.direction?.name ?? t("Без направления")]));
  const columns = [...directionNames.keys()];
  return (
    <div className="space-y-4">
      <PeriodPicker from={data.from} to={data.to} />
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Kpi label="Продажи, сум" value={sum(data.sales)} note={t("с {from} по {to}", { from: dateLabel(data.from), to: dateLabel(data.to) })} href="/crm/sales?view=journal" />
        <Kpi label="Поступило от клиентов" value={sum(data.received)} note={t("деньги за период, без возвратов товара")} href="/crm/sales?view=receipts" />
        <Kpi label="Дебиторка за период" value={sum(data.periodDebt)} note={t("не оплачено из продаж периода")} />
        <Kpi label="Дебиторка всего" value={sum(data.totalDebt)} note={t("просрочено: {v}", { v: sum(data.overdue) })} href="/crm/debts" tone={data.overdue > 0 ? "bad" : undefined} />
        <Kpi label="Оплачено" value={percent(data.paidPercent)} note={t("доля оплаченных продаж периода")} />
      </div>

      <Panel title="По направлениям">
        {data.directions.length === 0 ? (
          <Empty text="Продаж за период нет." />
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[700px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Направление")}</th>
                  <th className={numTh}>{t("Продано, сум")}</th>
                  <th className={numTh}>{t("Доля")}</th>
                  <th className={numTh}>{t("Количество")}</th>
                  <th className={numTh}>{t("Оплачено, сум")}</th>
                  <th className={numTh}>{t("Долг, сум")}</th>
                  <th className={numTh}>{t("Оплачено, %")}</th>
                </tr>
              </thead>
              <tbody>
                {data.directions.map((d) => (
                  <tr key={d.direction?.id ?? "none"}>
                    <td className={td}>{d.direction?.name ?? t("Без направления")}</td>
                    <td className={num}>{sum(d.sales)}</td>
                    <td className={num}>{percent(d.share)}</td>
                    <td className={num}>{qty(d.quantity)}</td>
                    <td className={num}>{sum(d.paid)}</td>
                    <td className={`${num} ${d.debt > 0 ? "text-ink" : "text-ink-3"}`}>{sum(d.debt)}</td>
                    <td className={num}>{percent(d.paidPercent)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Panel>

      <Panel title="По месяцам">
        {data.sales === 0 && data.received === 0 ? (
          <Empty text="Продаж и оплат за период нет." />
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[700px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Месяц")}</th>
                  {columns.map((id) => (
                    <th key={id} className={numTh}>
                      {directionNames.get(id)}
                    </th>
                  ))}
                  <th className={numTh}>{t("Всего")}</th>
                  <th className={numTh}>{t("Поступило")}</th>
                  <th className={numTh}>{t("Долг")}</th>
                </tr>
              </thead>
              <tbody>
                {data.months.map((m) => (
                  <tr key={m.month}>
                    <td className={`${td} whitespace-nowrap`}>{monthLabel(m.month)}</td>
                    {columns.map((id) => {
                      const amount = m.byDirection.find((x) => (x.directionId ?? "") === id)?.amount ?? 0;
                      return (
                        <td key={id} className={`${num} ${amount ? "" : "text-ink-3"}`}>
                          {amount ? sum(amount) : "—"}
                        </td>
                      );
                    })}
                    <td className={`${num} font-medium`}>{sum(m.sales)}</td>
                    <td className={num}>{sum(m.received)}</td>
                    <td className={`${num} ${m.debt > 0 ? "text-ink" : "text-ink-3"}`}>{sum(m.debt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Panel>

      <div className="grid gap-4 lg:grid-cols-2">
        <Panel title="Позиции">
          {data.articles.length === 0 ? <Empty text="Продаж за период нет." /> : <TopTable rows={data.articles} first="Позиция" />}
        </Panel>
        <Panel title="Клиенты">
          {data.clients.length === 0 ? <Empty text="Продаж за период нет." /> : <TopTable rows={data.clients} first="Клиент" link />}
        </Panel>
      </div>
    </div>
  );
}

function TopTable({ rows, first, link = false }: { rows: SalesOverview["articles"]; first: string; link?: boolean }) {
  const t = useT();
  return (
    <div className="overflow-x-auto">
      <table className="w-full border-collapse">
        <thead>
          <tr>
            <th className={th}>{t(first)}</th>
            <th className={numTh}>{t("Количество")}</th>
            <th className={numTh}>{t("Сумма, сум")}</th>
            <th className={numTh}>{t("Долг, сум")}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id ?? r.name}>
              <td className={td}>
                {link && r.id ? (
                  <Link href={clientHref(r.id)} className="text-ink hover:text-accent">
                    {r.name}
                  </Link>
                ) : (
                  r.name
                )}
              </td>
              <td className={num}>{qty(r.quantity)}</td>
              <td className={num}>{sum(r.amount)}</td>
              <td className={`${num} ${r.debt > 0 ? "text-ink" : "text-ink-3"}`}>{r.debt ? sum(r.debt) : "—"}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

// ---------- Журнал отгрузок ----------

export function SalesTable({ items, form, showClient = true }: { items: SaleRow[]; form: FormData; showClient?: boolean }) {
  const t = useT();
  const [edit, setEdit] = useState<SaleRow | null>(null);
  return (
    <>
      <div className="overflow-x-auto">
        <table className="w-full min-w-[860px] border-collapse">
          <thead>
            <tr>
              <th className={th}>{t("Дата")}</th>
              {showClient && <th className={th}>{t("Клиент")}</th>}
              <th className={th}>{t("Позиция")}</th>
              <th className={numTh}>{t("Штук")}</th>
              <th className={numTh}>{t("Цена")}</th>
              <th className={numTh}>{t("Сумма, сум")}</th>
              <th className={numTh}>{t("Долг, сум")}</th>
              <th className={th}>{t("Срок оплаты")}</th>
              <th className={th} />
            </tr>
          </thead>
          <tbody>
            {items.map((s) => (
              <tr key={s.id} className="hover:bg-muted/40">
                <td className={`${td} whitespace-nowrap`}>{dateLabel(s.date)}</td>
                {showClient && (
                  <td className={td}>
                    <Link href={clientHref(s.client.id)} className="text-ink hover:text-accent">
                      {s.client.name}
                    </Link>
                  </td>
                )}
                <td className={td}>
                  {s.article}
                  <div className="text-xs text-ink-3">{[s.direction?.name, s.documentNumber, s.manager?.name].filter(Boolean).join(" · ")}</div>
                </td>
                <td className={num}>
                  {qty(s.quantity)}
                  {s.unit && <span className="text-xs text-ink-3"> {s.unit}</span>}
                </td>
                <td className={num}>{s.price != null ? sum(s.price) : "—"}</td>
                <td className={num}>{sum(s.amount)}</td>
                <td className={`${num} ${s.debt > 0 ? (s.overdue ? "font-medium text-bad" : "text-ink") : "text-ink-3"}`}>{s.debt > 0 ? sum(s.debt) : t("оплачено")}</td>
                <td className={`${td} whitespace-nowrap ${s.overdue ? "text-bad" : "text-ink-2"}`}>
                  {s.overdue && <AlertTriangle className="mr-1 inline size-3.5" aria-label={t("Просрочено")} />}
                  {dateLabel(s.dueDate)}
                </td>
                <td className={`${td} whitespace-nowrap text-right`}>
                  <span className="inline-flex items-center gap-3">
                    {s.saleDocumentId && s.saleNumber && <WaybillButton saleDocumentId={s.saleDocumentId} number={s.saleNumber} icon />}
                    {s.canEdit && (
                      <button type="button" onClick={() => setEdit(s)} className="text-ink-3 hover:text-accent" aria-label={t("Изменить")}>
                        <Pencil className="size-4" aria-hidden />
                      </button>
                    )}
                  </span>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <SaleFormSheet open={edit !== null} onClose={() => setEdit(null)} form={form} sale={edit} />
    </>
  );
}

/** Журнал отгрузок: поиск (позиция, клиент, накладная), направление, менеджер, мои, даты, оплата; итоги по найденным. */
export function SalesJournalView({ data, form }: { data: SalePage; form: FormData }) {
  const t = useT();
  return (
    <>
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Позиция, клиент, накладная" />
        <FilterSelect name="direction" label="Направление" all="Все направления" items={form.dictionary.filter((d) => d.kind === "direction").map((d) => ({ value: d.id, label: d.name }))} />
        <FilterSelect name="manager" label="Менеджер" all="Все менеджеры" items={form.managers.map((m) => ({ value: m.id, label: m.name }))} />
        <FilterSelect name="pay" label="Оплата" all="Любая оплата"
          items={[
            { value: "unpaid", label: t("С долгом") },
            { value: "overdue", label: t("Просроченные") },
            { value: "paid", label: t("Оплаченные") },
          ]} />
        <DateFilter />
        <Toggle name="mine" label="Мои" />
      </div>
      <div className="mb-3 flex flex-wrap gap-x-6 gap-y-1 text-sm text-ink-2">
        <span>{t("Отгрузок: {n}", { n: data.total })}</span>
        <span>{t("Количество: {v}", { v: qty(data.quantity) })}</span>
        <span>{t("Сумма: {v} сум", { v: sum(data.amount) })}</span>
        <span>{t("Долг: {v} сум", { v: sum(data.debt) })}</span>
        {data.overdue > 0 && <span className="text-bad">{t("Просрочено: {v} сум", { v: sum(data.overdue) })}</span>}
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Отгрузок не найдено.")}</p>
      ) : (
        <div className={card}>
          <SalesTable items={data.items} form={form} />
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
    </>
  );
}

// ---------- Оплаты ----------

export function ReceiptsTable({ items, form, showClient = true }: { items: ReceiptRow[]; form: FormData; showClient?: boolean }) {
  const t = useT();
  const [edit, setEdit] = useState<ReceiptRow | null>(null);
  return (
    <>
      <div className="overflow-x-auto">
        <table className="w-full min-w-[640px] border-collapse">
          <thead>
            <tr>
              <th className={th}>{t("Дата")}</th>
              {showClient && <th className={th}>{t("Клиент")}</th>}
              <th className={numTh}>{t("Сумма, сум")}</th>
              <th className={th}>{t("Способ")}</th>
              <th className={th}>{t("За что")}</th>
              <th className={th}>{t("Документ")}</th>
              <th className={th} />
            </tr>
          </thead>
          <tbody>
            {items.map((r) => (
              <tr key={r.id} className="hover:bg-muted/40">
                <td className={`${td} whitespace-nowrap`}>{dateLabel(r.date)}</td>
                {showClient && (
                  <td className={td}>
                    <Link href={clientHref(r.client.id)} className="text-ink hover:text-accent">
                      {r.client.name}
                    </Link>
                  </td>
                )}
                <td className={num}>{sum(r.amount)}</td>
                <td className={`${td} ${r.method === "Return" ? "text-warn" : "text-ink-2"}`}>{t(receiptMethodLabels[r.method])}</td>
                <td className={`${td} text-ink-2`}>{r.direction?.name ?? "—"}</td>
                <td className={`${td} text-ink-2`}>
                  {r.documentNumber ?? "—"}
                  {r.notes && <div className="text-xs text-ink-3">{r.notes}</div>}
                </td>
                <td className={`${td} text-right`}>
                  {r.canEdit && (
                    <button type="button" onClick={() => setEdit(r)} className="text-ink-3 hover:text-accent" aria-label={t("Изменить")}>
                      <Pencil className="size-4" aria-hidden />
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <ReceiptFormSheet open={edit !== null} onClose={() => setEdit(null)} form={form} receipt={edit} />
    </>
  );
}

/** Оплаты клиентов: поиск (клиент, документ), способ, направление, мои клиенты, даты; сумма найденных. */
export function ReceiptsView({ data, form }: { data: ReceiptPage; form: FormData }) {
  const t = useT();
  return (
    <>
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Клиент, документ" />
        <FilterSelect name="method" label="Способ" all="Все способы"
          items={(Object.keys(receiptMethodLabels) as ReceiptMethod[]).map((m) => ({ value: m, label: t(receiptMethodLabels[m]) }))} />
        <FilterSelect name="direction" label="Направление" all="Все направления" items={form.dictionary.filter((d) => d.kind === "direction").map((d) => ({ value: d.id, label: d.name }))} />
        <DateFilter />
        <Toggle name="mine" label="Мои клиенты" />
      </div>
      <p className="mb-3 text-sm text-ink-2">{t("Оплат: {n} на {v} сум", { n: data.total, v: sum(data.amount) })}</p>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Оплат не найдено.")}</p>
      ) : (
        <div className={card}>
          <ReceiptsTable items={data.items} form={form} />
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
    </>
  );
}

// ---------- Сверка с 1С ----------

/** Сверка журнала с реализациями 1С за месяц по клиентам: суммы, разница, статус; отбор по товару 1С и направлению журнала. */
export function ReconcileView({ data, form }: { data: ReconcileReport; form: FormData }) {
  const t = useT();
  const { params, apply } = useFilters();
  const [item, setItem] = useState(params.get("item") ?? "");
  useEffect(() => {
    const timer = window.setTimeout(() => {
      if ((params.get("item") ?? "") !== item.trim()) apply({ item: item.trim() || null });
    }, 400);
    return () => window.clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [item]);
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <input type="month" value={data.month.slice(0, 7)} onChange={(e) => e.target.value && apply({ month: `${e.target.value}-01` })} aria-label={t("Месяц")}
          className={`${input} w-auto`} />
        <input value={item} onChange={(e) => setItem(e.target.value)} placeholder={t("Товар 1С: «клипса», «петля»")} aria-label={t("Товар 1С")} className={`${input} max-w-[260px]`} />
        <FilterSelect name="direction" label="Направление" all="Все направления журнала"
          items={form.dictionary.filter((d) => d.kind === "direction").map((d) => ({ value: d.id, label: d.name }))} />
      </div>
      {!data.hasOneC && (
        <p className="flex items-start gap-2 rounded-lg bg-warn-soft px-3 py-2 text-sm text-warn">
          <InfoIcon className="mt-0.5 size-4 shrink-0" aria-hidden />
          {t("Реализаций 1С в OneBase нет — подключите выгрузку 1С, тогда сверка покажет расхождения. Пока видны только суммы журнала.")}
        </p>
      )}
      <div className="grid gap-3 sm:grid-cols-3">
        <Kpi label="Журнал, сум" value={sum(data.journal)} note={monthLabel(data.month)} />
        <Kpi label="1С, сум" value={sum(data.oneC)} note={t("реализации минус возвраты")} />
        <Kpi label="Разница, сум" value={sum(data.journal - data.oneC)} tone={Math.abs(data.journal - data.oneC) > 1 ? "bad" : undefined} />
      </div>
      {data.rows.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("За месяц нет ни отгрузок журнала, ни реализаций 1С.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[820px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Клиент")}</th>
                <th className={th}>{t("Контрагент 1С")}</th>
                <th className={numTh}>{t("Журнал, сум")}</th>
                <th className={numTh}>{t("1С, сум")}</th>
                <th className={numTh}>{t("Разница")}</th>
                <th className={th}>{t("Статус")}</th>
              </tr>
            </thead>
            <tbody>
              {data.rows.map((r, i) => (
                <tr key={r.client?.id ?? `${r.counterparty}-${i}`}>
                  <td className={td}>
                    {r.client ? (
                      <Link href={clientHref(r.client.id)} className="text-ink hover:text-accent">
                        {r.client.name}
                      </Link>
                    ) : (
                      <span className="text-ink-3">{t("не найден в CRM")}</span>
                    )}
                  </td>
                  <td className={`${td} text-ink-2`}>
                    {r.counterparty ?? "—"}
                    {r.inn && <div className="text-xs text-ink-3">{t("ИНН {inn}", { inn: r.inn })}</div>}
                  </td>
                  <td className={num}>
                    {sum(r.journal)}
                    <div className="text-xs text-ink-3">{t("отгрузок: {n}", { n: r.journalSales })}</div>
                  </td>
                  <td className={num}>
                    {sum(r.oneC)}
                    <div className="text-xs text-ink-3">{t("документов: {n}", { n: r.oneCDocuments })}</div>
                  </td>
                  <td className={`${num} ${Math.abs(r.difference) > 1 ? "font-medium text-bad" : "text-ink-3"}`}>{sum(r.difference)}</td>
                  <td className={`${td} font-medium ${reconcileTone[r.status]}`}>{t(reconcileLabels[r.status])}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

// ---------- Долги ----------

const agingParts: [keyof Aging, string, string][] = [
  ["current", "Срок не наступил", "bg-ok"],
  ["days30", "1–30 дней", "bg-warn"],
  ["days60", "31–60 дней", "bg-warn"],
  ["days90", "61–90 дней", "bg-bad"],
  ["over90", "Больше 90 дней", "bg-bad"],
];

function AgingBar({ aging }: { aging: Aging }) {
  const t = useT();
  const total = agingParts.reduce((s, [k]) => s + aging[k], 0);
  if (total <= 0) return null;
  return (
    <div className={`${card} p-4`}>
      <div className="flex h-2.5 overflow-hidden rounded-full bg-muted" aria-hidden>
        {agingParts.map(([k, , color], i) =>
          aging[k] > 0 ? <div key={k} className={`${color} ${i >= 2 && i <= 3 ? "opacity-70" : ""}`} style={{ width: `${(aging[k] / total) * 100}%` }} /> : null,
        )}
      </div>
      <dl className="mt-3 grid gap-2 text-sm sm:grid-cols-5">
        {agingParts.map(([k, label]) => (
          <div key={k}>
            <dt className="text-xs text-ink-3">{t(label)}</dt>
            <dd className="tabular-nums text-ink">{sum(aging[k])}</dd>
          </div>
        ))}
      </dl>
    </div>
  );
}

/** Долги клиентов на сегодня: долг, просрочено и по срокам просрочки, авансы; отборы и сортировка. */
export function DebtsView({ data, form }: { data: DebtReport; form: FormData }) {
  const t = useT();
  const debtors = data.rows.filter((r) => r.debt > 0).length;
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Клиент, ИНН" />
        <FilterSelect name="direction" label="Направление" all="Все направления" items={form.dictionary.filter((d) => d.kind === "direction").map((d) => ({ value: d.id, label: d.name }))} />
        <FilterSelect name="manager" label="Менеджер" all="Все менеджеры" items={form.managers.map((m) => ({ value: m.id, label: m.name }))} />
        <FilterSelect name="sort" label="Сортировка" all="По долгу"
          items={[
            { value: "overdue", label: t("По просрочке") },
            { value: "days", label: t("По дням просрочки") },
            { value: "sales", label: t("По продажам за 12 мес") },
            { value: "lastSale", label: t("По последней отгрузке") },
            { value: "client", label: t("По клиенту") },
          ]} />
        <Toggle name="overdue" label="Только просроченные" />
        <Toggle name="mine" label="Мои" />
      </div>
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Kpi label="Долг клиентов, сум" value={sum(data.debt)} note={t("должников: {n}", { n: debtors })} />
        <Kpi label="Просрочено, сум" value={sum(data.overdue)} note={t("срок оплаты прошёл")} tone={data.overdue > 0 ? "bad" : undefined} />
        <Kpi label="Авансы клиентов, сум" value={sum(data.advance)} note={t("оплачено сверх отгрузок")} />
        <Kpi label="На дату" value={dateLabel(data.today)} />
      </div>
      <AgingBar aging={data.aging} />
      {data.rows.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Долгов нет.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[980px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Клиент")}</th>
                <th className={numTh}>{t("Долг, сум")}</th>
                <th className={numTh}>{t("Просрочено, сум")}</th>
                <th className={numTh}>{t("Дней просрочки")}</th>
                <th className={th}>{t("Последняя отгрузка")}</th>
                <th className={th}>{t("Последняя оплата")}</th>
                <th className={numTh}>{t("Продажи 12 мес, сум")}</th>
                <th className={numTh}>{t("Аванс, сум")}</th>
              </tr>
            </thead>
            <tbody>
              {data.rows.map((r) => (
                <tr key={r.client.id} className="hover:bg-muted/40">
                  <td className={td}>
                    <Link href={clientHref(r.client.id)} className="font-medium text-ink hover:text-accent">
                      {r.client.name}
                    </Link>
                    <div className="text-xs text-ink-3">{[r.manager?.name, t("отсрочка {n} дн.", { n: r.termDays })].filter(Boolean).join(" · ")}</div>
                  </td>
                  <td className={`${num} font-medium`}>{r.debt ? sum(r.debt) : "—"}</td>
                  <td className={`${num} ${r.overdue > 0 ? "font-medium text-bad" : "text-ink-3"}`}>{r.overdue ? sum(r.overdue) : "—"}</td>
                  <td className={`${num} ${r.daysOverdue > 30 ? "text-bad" : r.daysOverdue > 0 ? "text-warn" : "text-ink-3"}`}>{r.daysOverdue || "—"}</td>
                  <td className={`${td} whitespace-nowrap text-ink-2`}>{dateLabel(r.lastSale)}</td>
                  <td className={`${td} whitespace-nowrap text-ink-2`}>{dateLabel(r.lastReceipt)}</td>
                  <td className={num}>{r.sales12m ? sum(r.sales12m) : "—"}</td>
                  <td className={`${num} ${r.advance > 0 ? "text-ok" : "text-ink-3"}`}>{r.advance ? sum(r.advance) : "—"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

// ---------- Запросы на расходники ----------

function RequestStatusSelect({ r }: { r: RequestRow }) {
  const t = useT();
  const [run, busy, error] = useCrmAction();
  if (!r.canEdit) return <span className={`inline-flex rounded-full px-2 py-0.5 text-xs font-medium ${requestStatusTone[r.status]}`}>{t(requestStatusLabels[r.status])}</span>;
  return (
    <>
      <select value={r.status} disabled={busy} aria-label={t("Статус")}
        onChange={(e) => void run(`crm/requests/${r.id}/status`, json("POST", { status: e.target.value }))}
        className={`rounded-full border-0 px-2 py-0.5 text-xs font-medium ${requestStatusTone[r.status]}`}>
        {requestStatusOrder.map((s) => (
          <option key={s} value={s}>
            {t(requestStatusLabels[s])}
          </option>
        ))}
      </select>
      {error && <div className="mt-1 text-xs text-bad">{error}</div>}
    </>
  );
}

export function RequestsTable({ items, form, showClient = true }: { items: RequestRow[]; form: FormData; showClient?: boolean }) {
  const t = useT();
  const [edit, setEdit] = useState<RequestRow | null>(null);
  return (
    <>
      <div className="overflow-x-auto">
        <table className="w-full min-w-[900px] border-collapse">
          <thead>
            <tr>
              <th className={th}>{t("Дата")}</th>
              {showClient && <th className={th}>{t("Клиент")}</th>}
              <th className={th}>{t("Производитель")}</th>
              <th className={th}>{t("Тип")}</th>
              <th className={th}>{t("Запрос")}</th>
              <th className={numTh}>{t("Цена")}</th>
              <th className={th}>{t("Нужно к")}</th>
              <th className={th}>{t("Статус")}</th>
              <th className={th} />
            </tr>
          </thead>
          <tbody>
            {items.map((r) => (
              <tr key={r.id} className="hover:bg-muted/40">
                <td className={`${td} whitespace-nowrap`}>{dateLabel(r.date)}</td>
                {showClient && (
                  <td className={td}>
                    <Link href={clientHref(r.client.id)} className="text-ink hover:text-accent">
                      {r.client.name}
                    </Link>
                  </td>
                )}
                <td className={`${td} text-ink-2`}>{r.manufacturer?.name ?? "—"}</td>
                <td className={`${td} text-ink-2`}>{r.product ?? "—"}</td>
                <td className={td}>
                  <span className="whitespace-pre-line">{r.text}</span>
                  {r.quantity != null && <span className="text-ink-3"> · {qty(r.quantity)}</span>}
                  <div className="text-xs text-ink-3">{[r.manager?.name, r.comment].filter(Boolean).join(" · ")}</div>
                </td>
                <td className={num}>{r.price != null ? `${sum(r.price)} ${r.currency === "UZS" ? t("сум") : r.currency}` : "—"}</td>
                <td className={`${td} whitespace-nowrap ${r.late ? "text-bad" : "text-ink-2"}`}>
                  {r.late && <AlertTriangle className="mr-1 inline size-3.5" aria-label={t("Срок прошёл")} />}
                  {dateLabel(r.neededBy)}
                </td>
                <td className={td}>
                  <RequestStatusSelect r={r} />
                  {r.closedOn && <div className="mt-0.5 text-xs text-ink-3">{dateLabel(r.closedOn)}</div>}
                </td>
                <td className={`${td} text-right`}>
                  {r.canEdit && (
                    <button type="button" onClick={() => setEdit(r)} className="text-ink-3 hover:text-accent" aria-label={t("Изменить")}>
                      <Pencil className="size-4" aria-hidden />
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <RequestFormSheet open={edit !== null} onClose={() => setEdit(null)} form={form} request={edit} />
    </>
  );
}

export function NewRequestButton({ form, client = null }: { form: FormData; client?: Ref | null }) {
  const t = useT();
  const [open, setOpen] = useState(false);
  return (
    <>
      <button type="button" onClick={() => setOpen(true)} className={primary}>
        <Plus className="size-4" aria-hidden /> <span className="max-sm:sr-only">{t("Новый запрос")}</span>
      </button>
      <RequestFormSheet open={open} onClose={() => setOpen(false)} form={form} request={null} client={client} />
    </>
  );
}

/** Запросы на расходники: открытые / закрытые / все или один статус, поиск, производитель, менеджер, мои. */
export function RequestsView({ data, form }: { data: Page<RequestRow>; form: FormData }) {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const status = params.get("status") ?? "open";
  const chips: [string, string][] = [["open", "Открытые"], ["closed", "Закрытые"], ["all", "Все"]];
  const go = (value: string) => {
    const next = new URLSearchParams(params.toString());
    if (value === "open") next.delete("status");
    else next.set("status", value);
    next.delete("page");
    router.push(`${pathname}${next.size ? `?${next}` : ""}`, { scroll: false });
  };
  return (
    <>
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <div className="flex gap-1">
          {chips.map(([value, label]) => (
            <button key={value} type="button" onClick={() => go(value)} aria-pressed={status === value}
              className={`rounded-full border px-3 py-1 text-xs font-medium ${status === value ? "border-accent bg-accent-soft text-accent" : "border-line text-ink-2 hover:bg-muted"}`}>
              {t(label)}
            </button>
          ))}
        </div>
        <select value={requestStatusOrder.includes(status as RequestStatus) ? status : ""} onChange={(e) => go(e.target.value || "open")} aria-label={t("Статус")} className={`${input} w-auto`}>
          <option value="">{t("Любой статус")}</option>
          {requestStatusOrder.map((s) => (
            <option key={s} value={s}>
              {t(requestStatusLabels[s])}
              {openRequestStatuses.includes(s) ? "" : ` (${t("закрыт")})`}
            </option>
          ))}
        </select>
        <SearchBox placeholder="Запрос, клиент, тип" />
        <FilterSelect name="manufacturer" label="Производитель" all="Все производители"
          items={form.dictionary.filter((d) => d.kind === "manufacturer").map((d) => ({ value: d.id, label: d.name }))} />
        <FilterSelect name="manager" label="Менеджер" all="Все менеджеры" items={form.managers.map((m) => ({ value: m.id, label: m.name }))} />
        <Toggle name="mine" label="Мои" />
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Запросов не найдено.")}</p>
      ) : (
        <div className={card}>
          <RequestsTable items={data.items} form={form} />
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
    </>
  );
}

// ---------- Карточка клиента ----------

function Tile({ label, value, note, tone }: { label: string; value: string; note?: string; tone?: "bad" | "ok" }) {
  const t = useT();
  return (
    <div className="rounded-lg bg-surface-2 px-3 py-2">
      <div className="text-xs text-ink-3">{t(label)}</div>
      <div className={`font-semibold tabular-nums ${tone === "bad" ? "text-bad" : tone === "ok" ? "text-ok" : "text-ink"}`}>{value}</div>
      {note && <div className="text-xs text-ink-3">{note}</div>}
    </div>
  );
}

/** Продажи клиента в карточке: итоги (12 месяцев, долг, просрочка, аванс), последние отгрузки, оплаты и запросы на расходники. */
export function ClientSalesPanel({ client, form }: { client: ClientCard; form: FormData }) {
  const t = useT();
  const s = client.sales;
  const ref = { id: client.id, name: client.name };
  const [open, setOpen] = useState<"sale" | "receipt" | "request" | null>(null);
  const [tab, setTab] = useState<"sales" | "receipts" | "requests">("sales");
  const tabs: [typeof tab, string, number][] = [
    ["sales", "Отгрузки", s.sales.length],
    ["receipts", "Оплаты", s.receipts.length],
    ["requests", "Запросы", s.requests.length],
  ];
  return (
    <Panel title="Продажи и расчёты"
      action={
        <div className="flex gap-1">
          <button type="button" onClick={() => setOpen("request")} className={small}><Plus className="size-3.5" aria-hidden /> {t("Запрос")}</button>
          {client.canEdit && (
            <>
              <button type="button" onClick={() => setOpen("receipt")} className={small}><Plus className="size-3.5" aria-hidden /> {t("Оплата")}</button>
              <button type="button" onClick={() => setOpen("sale")} className={small}><Plus className="size-3.5" aria-hidden /> {t("Отгрузка")}</button>
            </>
          )}
        </div>
      }>
      <div className="grid gap-2 sm:grid-cols-4">
        <Tile label="Продажи за 12 мес, сум" value={sum(s.sales12m)} note={t("последняя отгрузка: {d}", { d: dateLabel(s.lastSale) })} />
        <Tile label="Долг, сум" value={sum(s.debt)} note={t("отсрочка {n} дн.", { n: s.termDays })} />
        <Tile label="Просрочено, сум" value={sum(s.overdue)} tone={s.overdue > 0 ? "bad" : undefined} />
        <Tile label="Аванс, сум" value={sum(s.advance)} tone={s.advance > 0 ? "ok" : undefined} />
      </div>
      <div className="mt-4 flex gap-1 border-b border-line">
        {tabs.map(([key, label, count]) => (
          <button key={key} type="button" onClick={() => setTab(key)} aria-pressed={tab === key}
            className={`-mb-px border-b-2 px-3 py-1.5 text-sm ${tab === key ? "border-accent font-medium text-accent" : "border-transparent text-ink-2 hover:text-ink"}`}>
            {t(label)} <span className="text-xs text-ink-3">{count}</span>
          </button>
        ))}
        <Link href={tab === "requests" ? `/crm/requests?status=all&q=${encodeURIComponent(client.name)}` : `/crm/sales?view=${tab === "receipts" ? "receipts" : "journal"}&q=${encodeURIComponent(client.name)}`}
          className="ml-auto self-center text-xs text-ink-3 hover:text-accent">
          {t("Весь журнал")}
        </Link>
      </div>
      <div className="mt-2">
        {tab === "sales" && (s.sales.length === 0 ? <Empty text="Отгрузок пока нет." /> : <SalesTable items={s.sales} form={form} showClient={false} />)}
        {tab === "receipts" && (s.receipts.length === 0 ? <Empty text="Оплат пока нет." /> : <ReceiptsTable items={s.receipts} form={form} showClient={false} />)}
        {tab === "requests" && (s.requests.length === 0 ? <Empty text="Запросов пока нет." /> : <RequestsTable items={s.requests} form={form} showClient={false} />)}
      </div>
      <SaleFormSheet open={open === "sale"} onClose={() => setOpen(null)} form={form} sale={null} client={ref} />
      <ReceiptFormSheet open={open === "receipt"} onClose={() => setOpen(null)} form={form} receipt={null} client={ref} />
      <RequestFormSheet open={open === "request"} onClose={() => setOpen(null)} form={form} request={null} client={ref} />
    </Panel>
  );
}

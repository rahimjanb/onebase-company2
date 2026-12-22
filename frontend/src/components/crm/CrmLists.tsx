"use client";

import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useState } from "react";
import { AlertTriangle, Check, Plus, Search } from "lucide-react";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import {
  activityKindLabels,
  clientHref,
  clientStatusLabels,
  dateLabel,
  dealHref,
  options,
  sum,
  warrantyLabels,
  warrantyTone,
  type ActivityRow,
  type ClientRow,
  type ClientStatus,
  type EquipmentRow,
  type FormData,
  type Page,
} from "@/lib/crm";
import { card, input, json, primary, secondary, StatusBadge, td, th, useCrmAction } from "./CrmKit";
import { equipmentQuoteHref, EquipmentQuotesSheet } from "./EquipmentQuotes";
import { ClientFormSheet } from "./CrmForms";
import { CrmImportButton } from "./CrmImport";

/** Отборы в адресе страницы: смена — переход с новыми параметрами (страница перезапрашивает данные на сервере). */
export function useFilters() {
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const apply = (patch: Record<string, string | null>) => {
    // Отборы — из адреса в момент применения: поиск применяется через 400 мс, за это время могли поменять другой отбор.
    const next = new URLSearchParams(window.location.search);
    for (const [k, v] of Object.entries(patch)) {
      if (v) next.set(k, v);
      else next.delete(k);
    }
    next.delete("page");
    router.push(`${pathname}${next.size ? `?${next}` : ""}`, { scroll: false });
  };
  return { params, apply };
}

/** Поиск с задержкой: в адрес — через 400 мс после ввода. */
export function SearchBox({ placeholder }: { placeholder: string }) {
  const t = useT();
  const { params, apply } = useFilters();
  const [search, setSearch] = useState(params.get("q") ?? "");
  useEffect(() => {
    const timer = window.setTimeout(() => {
      if ((params.get("q") ?? "") !== search.trim()) apply({ q: search.trim() || null });
    }, 400);
    return () => window.clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [search]);
  return (
    <label className="relative block min-w-0 basis-full sm:max-w-[300px] sm:flex-1 sm:basis-auto">
      <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
      <span className="sr-only">{t("Поиск")}</span>
      <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t(placeholder)} className={`${input} pl-9`} />
    </label>
  );
}

export function FilterSelect({ name, label, items, all }: { name: string; label: string; items: { value: string; label: string }[]; all: string }) {
  const t = useT();
  const { params, apply } = useFilters();
  return (
    <select value={params.get(name) ?? ""} onChange={(e) => apply({ [name]: e.target.value || null })} aria-label={t(label)} className={`${input} w-auto max-w-[220px]`}>
      <option value="">{t(all)}</option>
      {items.map((i) => (
        <option key={i.value} value={i.value}>
          {i.label}
        </option>
      ))}
    </select>
  );
}

export function Toggle({ name, label, value = "true" }: { name: string; label: string; value?: string }) {
  const t = useT();
  const { params, apply } = useFilters();
  return (
    <label className="inline-flex items-center gap-2 text-sm text-ink-2">
      <input type="checkbox" checked={params.get(name) === value} onChange={(e) => apply({ [name]: e.target.checked ? value : null })} className="size-4 accent-[var(--color-accent)]" />
      {t(label)}
    </label>
  );
}

export function Pager({ page, pageSize, total }: { page: number; pageSize: number; total: number }) {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const pages = Math.max(1, Math.ceil(total / pageSize));
  if (pages <= 1) return <p className="mt-3 text-xs text-ink-3">{t("Всего: {n}", { n: total })}</p>;
  const go = (p: number) => {
    const next = new URLSearchParams(params.toString());
    next.set("page", String(p));
    router.push(`${pathname}?${next}`);
  };
  return (
    <div className="mt-3 flex items-center justify-between text-sm text-ink-3">
      <span>{t("Всего: {n}", { n: total })}</span>
      <div className="flex items-center gap-2">
        <button type="button" disabled={page <= 1} onClick={() => go(page - 1)} className={secondary}>
          ←
        </button>
        <span>
          {page} / {pages}
        </span>
        <button type="button" disabled={page >= pages} onClick={() => go(page + 1)} className={secondary}>
          →
        </button>
      </div>
    </div>
  );
}

// ---------- Клиенты ----------

export function NewClientButton({ form }: { form: FormData }) {
  const t = useT();
  const [open, setOpen] = useState(false);
  return (
    <div className="flex items-center gap-2">
      {form.manages && <CrmImportButton compact />}
      <button type="button" onClick={() => setOpen(true)} className={primary}>
        <Plus className="size-4" aria-hidden /> <span className="max-sm:sr-only">{t("Новый клиент")}</span>
      </button>
      <ClientFormSheet open={open} onClose={() => setOpen(false)} form={form} client={null} />
    </div>
  );
}

/** Клиенты: поиск (название, ИНН, телефон, контакт), статус, менеджер, сегмент, регион, направление, мои, архив; следующий шаг и просрочка. */
export function ClientsView({ data, form }: { data: Page<ClientRow>; form: FormData }) {
  const t = useT();
  const dict = (kind: Parameters<typeof options>[1]) => options(form, kind).map((d) => ({ value: d.id, label: d.name }));
  return (
    <>
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Название, ИНН, телефон, контакт" />
        <FilterSelect name="status" label="Статус" all="Все статусы"
          items={(Object.keys(clientStatusLabels) as ClientStatus[]).map((s) => ({ value: s, label: t(clientStatusLabels[s]) }))} />
        <FilterSelect name="manager" label="Менеджер" all="Все менеджеры" items={form.managers.map((m) => ({ value: m.id, label: m.name }))} />
        <FilterSelect name="direction" label="Направление" all="Все направления" items={dict("direction")} />
        <FilterSelect name="segment" label="Сегмент" all="Все сегменты" items={dict("segment")} />
        <FilterSelect name="region" label="Регион" all="Все регионы" items={dict("region")} />
        <FilterSelect name="sort" label="Сортировка" all="По названию"
          items={[
            { value: "sales12m", label: t("По продажам за 12 мес") },
            { value: "debt", label: t("По долгу") },
            { value: "nextStep", label: t("По сроку шага") },
            { value: "lastActivity", label: t("По последнему контакту") },
            { value: "openDeals", label: t("По открытым сделкам") },
            { value: "created", label: t("По дате добавления") },
          ]} />
        <Toggle name="mine" label="Мои" />
        <Toggle name="archived" label="Архив" />
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Клиентов не найдено.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[1100px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Клиент")}</th>
                <th className={th}>{t("Статус")}</th>
                <th className={th}>{t("Направления")}</th>
                <th className={th}>{t("Менеджер")}</th>
                <th className={`${th} text-right`}>{t("Сделки")}</th>
                <th className={`${th} text-right`}>{t("Продажи 12 мес, сум")}</th>
                <th className={`${th} text-right`}>{t("Долг, сум")}</th>
                <th className={th}>{t("Последний контакт")}</th>
                <th className={th}>{t("Следующий шаг")}</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((c) => (
                <tr key={c.id} className="hover:bg-muted/40">
                  <td className={td}>
                    <Link href={clientHref(c.id)} className="font-medium text-ink hover:text-accent">
                      {c.name}
                    </Link>
                    <div className="text-xs text-ink-3">{[c.region?.name, c.segment?.name, c.phone].filter(Boolean).join(" · ")}</div>
                  </td>
                  <td className={td}>
                    <StatusBadge status={c.status} />
                  </td>
                  <td className={`${td} text-xs text-ink-2`}>{c.directions.join(", ") || "—"}</td>
                  <td className={`${td} text-ink-2`}>{c.manager?.name ?? "—"}</td>
                  <td className={`${td} text-right tabular-nums`}>
                    {c.openDeals || "—"}
                    {c.equipment > 0 && <div className="text-xs text-ink-3">{t("оборуд.: {n}", { n: c.equipment })}</div>}
                  </td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums text-ink-2`}>{c.sales12m ? sum(c.sales12m) : "—"}</td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums ${c.debt > 0 ? "font-medium text-ink" : "text-ink-3"}`}>{c.debt ? sum(c.debt) : "—"}</td>
                  <td className={`${td} whitespace-nowrap text-ink-2`}>{dateLabel(c.lastActivity)}</td>
                  <td className={td}>
                    {c.nextStep ? (
                      <span className={c.overdue ? "text-bad" : "text-ink-2"}>
                        {c.overdue && <AlertTriangle className="mr-1 inline size-3.5" aria-label={t("Просрочен")} />}
                        {dateLabel(c.nextStepDue)} · {c.nextStep}
                      </span>
                    ) : (
                      <span className="text-ink-3">—</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
    </>
  );
}

// ---------- Шаги и история ----------

/** Строка истории: вид, дата, итог, следующий шаг (просрочен — красным), отметка «выполнено». */
export function ActivityItem({ a, showClient = false, onEdit }: { a: ActivityRow; showClient?: boolean; onEdit?: (a: ActivityRow) => void }) {
  const t = useT();
  const [run, busy, error] = useCrmAction();
  const done = a.nextStepDoneAt !== null;
  return (
    <li className="py-3">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <div className="text-xs text-ink-3">
          <span className="font-medium text-ink-2">{t(activityKindLabels[a.kind])}</span> · {dateLabel(a.date)}
          {a.author && <> · {a.author.name}</>}
          {a.deal && (
            <>
              {" · "}
              <Link href={dealHref(a.deal.id)} className="hover:text-accent">
                {a.deal.name}
              </Link>
            </>
          )}
        </div>
        {a.canEdit && onEdit && (
          <button type="button" onClick={() => onEdit(a)} className="text-xs text-ink-3 hover:text-accent">
            {t("Изменить")}
          </button>
        )}
      </div>
      {showClient && (
        <Link href={clientHref(a.client.id)} className="text-sm font-medium text-ink hover:text-accent">
          {a.client.name}
        </Link>
      )}
      <p className="mt-0.5 whitespace-pre-line text-sm text-ink">{a.summary}</p>
      {a.nextStep && (
        <div className={`mt-1.5 flex flex-wrap items-center gap-2 text-sm ${done ? "text-ink-3 line-through" : a.overdue ? "text-bad" : "text-ink-2"}`}>
          {a.overdue && !done && <AlertTriangle className="size-3.5" aria-hidden />}
          <span>
            {t("Шаг")}: {a.nextStep} · {t("до {d}", { d: dateLabel(a.nextStepDue) })}
          </span>
          {a.canClose && (
            <button type="button" disabled={busy} onClick={() => void run(`crm/activities/${a.id}/done`, json("POST", { done: !done }))}
              className="inline-flex items-center gap-1 rounded-md border border-line px-2 py-0.5 text-xs text-ink-2 no-underline hover:bg-muted disabled:opacity-50">
              <Check className="size-3" aria-hidden /> {t(done ? "Вернуть" : "Выполнено")}
            </button>
          )}
        </div>
      )}
      {error && <ErrorNote text={error} />}
    </li>
  );
}

const activityViews = [
  { value: "overdue", label: "Просроченные" },
  { value: "today", label: "На сегодня" },
  { value: "week", label: "На неделю" },
  { value: "steps", label: "Все шаги" },
  { value: "all", label: "Вся история" },
];

/** «Шаги»: просроченные, на сегодня, на неделю, все невыполненные или вся история; мои или менеджера (руководителю — всех). */
export function ActivitiesView({ data, form, view }: { data: Page<ActivityRow>; form: FormData; view: string }) {
  const t = useT();
  const { params, apply } = useFilters();
  const mine = params.get("all") !== "true";
  return (
    <>
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <div className="inline-flex flex-wrap rounded-lg border border-line p-0.5">
          {activityViews.map((v) => (
            <button key={v.value} type="button" onClick={() => apply({ view: v.value === "overdue" ? null : v.value })} aria-pressed={view === v.value}
              className={`h-8 rounded-md px-2.5 text-sm ${view === v.value ? "bg-muted font-medium text-ink" : "text-ink-3"}`}>
              {t(v.label)}
            </button>
          ))}
        </div>
        <label className="inline-flex items-center gap-2 text-sm text-ink-2">
          <input type="checkbox" checked={!mine} onChange={(e) => apply({ all: e.target.checked ? "true" : null, manager: null })} className="size-4 accent-[var(--color-accent)]" />
          {t("Все сотрудники")}
        </label>
        {!mine && <FilterSelect name="manager" label="Сотрудник" all="Все сотрудники" items={form.managers.map((m) => ({ value: m.id, label: m.name }))} />}
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t(view === "overdue" ? "Просроченных шагов нет." : "Записей нет.")}</p>
      ) : (
        <ul className={`${card} divide-y divide-line px-4`}>
          {data.items.map((a) => (
            <ActivityItem key={a.id} a={a} showClient />
          ))}
        </ul>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
    </>
  );
}

// ---------- Оборудование ----------

export function EquipmentTable({ items, showClient = true, onEdit }: { items: EquipmentRow[]; showClient?: boolean; onEdit?: (e: EquipmentRow) => void }) {
  const t = useT();
  const [history, setHistory] = useState<EquipmentRow | null>(null);
  return (
    <div className="overflow-x-auto">
      <EquipmentQuotesSheet equipment={history} onClose={() => setHistory(null)} />
      <table className="w-full min-w-[720px] border-collapse">
        <thead>
          <tr>
            {showClient && <th className={th}>{t("Клиент")}</th>}
            <th className={th}>{t("Оборудование")}</th>
            <th className={th}>{t("Серийный номер")}</th>
            <th className={th}>{t("Установлено")}</th>
            <th className={th}>{t("Гарантия")}</th>
            <th className={th}>{t("Обслуживание")}</th>
            {onEdit && <th className={th} />}
          </tr>
        </thead>
        <tbody>
          {items.map((e) => (
            <tr key={e.id} className={e.inUse ? "" : "text-ink-3"}>
              {showClient && (
                <td className={td}>
                  <Link href={clientHref(e.client.id)} className="font-medium text-ink hover:text-accent">
                    {e.client.name}
                  </Link>
                </td>
              )}
              <td className={td}>
                <div className="font-medium">{[e.manufacturer?.name, e.model].filter(Boolean).join(" ")}</div>
                <div className="text-xs text-ink-3">
                  {[e.year, e.deal && t("сделка: {d}", { d: e.deal.name }), !e.inUse && t("не используется")].filter(Boolean).join(" · ")}
                </div>
                {e.quotes ? (
                  <button type="button" onClick={() => setHistory(e)} className="text-xs font-medium text-accent hover:underline">
                    {t("История КП: {n}", { n: e.quotes })}
                  </button>
                ) : (
                  <Link href={equipmentQuoteHref(e)} className="text-xs text-ink-3 hover:text-accent">
                    {t("+ КП для этой единицы")}
                  </Link>
                )}
              </td>
              <td className={`${td} tabular-nums`}>{e.serialNumber ?? "—"}</td>
              <td className={`${td} whitespace-nowrap`}>{dateLabel(e.installedOn)}</td>
              <td className={`${td} whitespace-nowrap`}>
                <span className={warrantyTone[e.warranty]}>{e.warrantyUntil ? dateLabel(e.warrantyUntil) : t(warrantyLabels.none)}</span>
                {e.warranty === "expiring" && <div className="text-xs text-warn">{t(warrantyLabels.expiring)}</div>}
              </td>
              <td className={`${td} whitespace-nowrap`}>{dateLabel(e.lastServiceOn)}</td>
              {onEdit && (
                <td className={`${td} text-right`}>
                  <button type="button" onClick={() => onEdit(e)} className="text-xs text-ink-3 hover:text-accent">
                    {t("Изменить")}
                  </button>
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** Установленная база: всё оборудование у клиентов с гарантией и обслуживанием; отбор по производителю и гарантии. */
export function EquipmentView({ data, form }: { data: Page<EquipmentRow>; form: FormData }) {
  const t = useT();
  return (
    <>
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Модель, серийный номер, клиент" />
        <FilterSelect name="manufacturer" label="Производитель" all="Все производители" items={options(form, "manufacturer").map((d) => ({ value: d.id, label: d.name }))} />
        <FilterSelect name="warranty" label="Гарантия" all="Любая гарантия"
          items={[
            { value: "expiring", label: t("Кончается за 60 дней") },
            { value: "active", label: t("На гарантии") },
            { value: "expired", label: t("Гарантия кончилась") },
            { value: "none", label: t("Без даты гарантии") },
          ]} />
        <Toggle name="inUse" label="С выведенным из работы" value="all" />
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Оборудования не найдено. Его добавляют в карточке клиента.")}</p>
      ) : (
        <div className={card}>
          <EquipmentTable items={data.items} />
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
    </>
  );
}

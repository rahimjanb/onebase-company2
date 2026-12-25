"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useMemo, useState } from "react";
import { BookCheck, Plus, Search } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { card, danger, Field, FormFooter, input, json, numOrNull, primary, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { FilterSelect, Pager } from "@/components/crm/CrmLists";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, momentLabel, qty, sum, todayIso, type Page } from "@/lib/crm";
import {
  countStatusLabels,
  diffLabel,
  goodsCountHref,
  type GoodsCountCard,
  type GoodsCountRow,
  type GoodsItemOption,
  type GoodsOptions,
} from "@/lib/goods";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

const statusTone = { Draft: "bg-warn-soft text-warn", Done: "bg-ok-soft text-ok" } as const;

/** «Товары → Пересчёт»: пересчёты склада, недостача и излишек по себестоимости. */
export function GoodsCountsView({ page, options, manages }: { page: Page<GoodsCountRow>; options: GoodsOptions; manages: boolean }) {
  const t = useT();
  const [creating, setCreating] = useState(false);
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <FilterSelect name="status" label="Статус" all="Все пересчёты" items={[{ value: "Draft", label: t("Черновики") }, { value: "Done", label: t("Проведённые") }]} />
        {manages && (
          <button type="button" onClick={() => setCreating(true)} className={`${primary} ml-auto`}>
            <Plus className="size-4" aria-hidden /> {t("Новый пересчёт")}
          </button>
        )}
      </div>
      {page.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Пересчётов ещё не было.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[900px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Дата")}</th>
                <th className={th}>{t("Склад")}</th>
                <th className={th}>{t("Статус")}</th>
                <th className={numTh}>{t("Посчитано")}</th>
                <th className={numTh}>{t("Расхождений")}</th>
                <th className={numTh}>{t("Недостача, сум")}</th>
                <th className={numTh}>{t("Излишек, сум")}</th>
                <th className={th}>{t("Кто")}</th>
              </tr>
            </thead>
            <tbody>
              {page.items.map((c) => (
                <tr key={c.id} className="hover:bg-muted/40">
                  <td className={`${td} whitespace-nowrap`}>
                    <Link href={goodsCountHref(c.id)} className="font-medium text-ink hover:text-accent">
                      {dateLabel(c.date)}
                    </Link>
                    {c.comment && <div className="text-xs text-ink-3">{c.comment}</div>}
                  </td>
                  <td className={td}>{c.warehouse ?? t("Все склады")}</td>
                  <td className={td}>
                    <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${statusTone[c.status]}`}>{t(countStatusLabels[c.status])}</span>
                    {c.status === "Done" && c.shortage > 0 && (
                      <div className={`mt-1 text-xs ${c.recordedAt ? "text-ink-3" : "text-bad"}`}>{c.recordedAt ? t("учтено в 1С") : t("не учтено в 1С")}</div>
                    )}
                  </td>
                  <td className={num}>
                    {c.counted} / {c.lines}
                  </td>
                  <td className={`${num} ${c.diffs > 0 ? "font-medium text-warn" : "text-ink-3"}`}>{c.diffs || "—"}</td>
                  <td className={`${num} ${c.shortage > 0 ? "text-bad" : "text-ink-3"}`}>{c.shortage ? sum(c.shortage) : "—"}</td>
                  <td className={`${num} ${c.surplus > 0 ? "text-ok" : "text-ink-3"}`}>{c.surplus ? sum(c.surplus) : "—"}</td>
                  <td className={`${td} text-ink-2`}>{c.completedBy?.name ?? c.createdBy?.name ?? "—"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <Pager page={page.page} pageSize={page.pageSize} total={page.total} />
      <NewCountSheet open={creating} onClose={() => setCreating(false)} options={options} />
    </div>
  );
}

function NewCountSheet({ open, onClose, options }: { open: boolean; onClose: () => void; options: GoodsOptions }) {
  const t = useT();
  const router = useRouter();
  const [state, setState] = useState({ date: todayIso(), warehouseId: "", comment: "", fill: true });
  const [run, busy, error] = useCrmAction();
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    await run<{ id: string }>("goods/counts", json("POST", { date: state.date, warehouseId: state.warehouseId || null, comment: state.comment || null, fill: state.fill }), (r) =>
      router.push(goodsCountHref(r.id)),
    );
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Новый пересчёт")} footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Создать" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3">
        <Field label="Дата пересчёта" hint="остаток 1С берётся на эту дату">
          <input type="date" className={input} value={state.date} max={todayIso()} onChange={(e) => setState({ ...state, date: e.target.value })} required />
        </Field>
        <Field label="Склад 1С">
          <select className={input} value={state.warehouseId} onChange={(e) => setState({ ...state, warehouseId: e.target.value })}>
            <option value="">{t("Все склады")}</option>
            {options.warehouses.map((w) => (
              <option key={w.id} value={w.id}>
                {w.name}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Комментарий">
          <input className={input} value={state.comment} onChange={(e) => setState({ ...state, comment: e.target.value })} />
        </Field>
        <label className="flex items-center gap-2 text-sm text-ink-2">
          <input type="checkbox" checked={state.fill} onChange={(e) => setState({ ...state, fill: e.target.checked })} className="size-4 accent-[var(--color-accent)]" />
          {t("Сразу добавить все товары с остатком по 1С")}
        </label>
      </form>
    </Sheet>
  );
}

/**
 * Пересчёт: ввод фактических остатков, расхождения с 1С, проведение. records (goods.manage) — отметка «Учтено в 1С» у проведённого: недостача
 * списана в 1С вручную, «Не списано в 1С» её больше не показывает (списания 1С после даты пересчёта учитываются и без отметки).
 */
export function GoodsCountView({ data, manages, records = false }: { data: GoodsCountCard; manages: boolean; records?: boolean }) {
  const t = useT();
  const router = useRouter();
  const editable = manages && data.canEdit && data.count.status === "Draft";
  const [values, setValues] = useState<Record<string, { counted: string; note: string }>>({});
  const [search, setSearch] = useState("");
  const [onlyDiff, setOnlyDiff] = useState(false);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => setValues({}), [data]);
  const value = (itemId: string, field: "counted" | "note", fallback: string) => values[itemId]?.[field] ?? fallback;
  const changed = Object.keys(values);
  const lines = useMemo(() => {
    const text = search.trim().toLowerCase();
    return data.lines.filter(
      (l) =>
        (!text || [l.name, l.code, l.article].some((x) => x?.toLowerCase().includes(text))) && (!onlyDiff || (l.diff !== null && l.diff !== 0)),
    );
  }, [data.lines, search, onlyDiff]);

  const save = async () => {
    const bad = changed.find((id) => values[id].counted.trim() !== "" && numOrNull(values[id].counted) === null);
    if (bad) {
      setError(t("Посчитано: нужно число."));
      return false;
    }
    if (changed.length === 0) return true;
    return run(`goods/counts/${data.count.id}`, json("PUT", {
      lines: changed.map((id) => {
        const line = data.lines.find((l) => l.itemId === id);
        return { itemId: id, counted: numOrNull(value(id, "counted", line?.counted?.toString() ?? "")), note: value(id, "note", line?.note ?? "") || null };
      }),
    }));
  };
  const complete = async () => {
    if (!(await save())) return;
    if (!window.confirm(t("Провести пересчёт? Остатки 1С на дату пересчёта сохранятся в нём."))) return;
    await run(`goods/counts/${data.count.id}/complete`, json("POST"));
  };
  const remove = async () => {
    if (!window.confirm(t("Удалить пересчёт?"))) return;
    await run(`goods/counts/${data.count.id}`, json("DELETE"), () => router.push("/goods/counts"));
  };
  const add = async (item: GoodsItemOption) => {
    await run(`goods/counts/${data.count.id}`, json("PUT", { lines: [{ itemId: item.id, counted: null }] }));
  };
  const c = data.count;
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Kpi label="Посчитано" value={`${c.counted} / ${c.lines}`} note={c.warehouse ?? t("Все склады")} />
        <Kpi label="Расхождений" value={String(c.diffs)} note={c.status === "Done" ? t("с 1С на {date}", { date: dateLabel(c.date) }) : t("с 1С сейчас")} />
        <Kpi label="Недостача, сум" value={sum(c.shortage)} note={t("по себестоимости 1С")} tone={c.shortage > 0 ? "bad" : undefined} />
        <Kpi label="Излишек, сум" value={sum(c.surplus)} note={t("по себестоимости 1С")} />
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <label className="relative block min-w-0 basis-full sm:max-w-[300px] sm:flex-1 sm:basis-auto">
          <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
          <input value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t("Товар, код, артикул")} className={`${input} pl-9`} />
        </label>
        <label className="inline-flex items-center gap-2 text-sm text-ink-2">
          <input type="checkbox" checked={onlyDiff} onChange={(e) => setOnlyDiff(e.target.checked)} className="size-4 accent-[var(--color-accent)]" />
          {t("Только расхождения")}
        </label>
        <div className="ml-auto flex flex-wrap gap-2">
          {editable && (
            <>
              <ItemPicker onPick={add} />
              <button type="button" onClick={() => void save()} disabled={busy || changed.length === 0} className={secondary}>
                {t("Сохранить")}
              </button>
              <button type="button" onClick={() => void complete()} disabled={busy} className={primary}>
                {t("Провести")}
              </button>
            </>
          )}
          {manages && c.status === "Done" && (
            <button type="button" onClick={() => void run(`goods/counts/${c.id}/reopen`, json("POST"))} disabled={busy} className={secondary}>
              {t("Вернуть в черновик")}
            </button>
          )}
          {manages && (
            <button type="button" onClick={() => void remove()} disabled={busy} className={danger}>
              {t("Удалить")}
            </button>
          )}
        </div>
      </div>
      <ErrorNote text={error} />
      {c.status === "Done" && (c.shortage > 0 || c.recordedAt) && (
        <div className={`flex flex-wrap items-center gap-3 rounded-xl border px-4 py-3 text-sm ${c.recordedAt ? "border-line bg-surface text-ink-2" : "border-[var(--gd-bad-line)] bg-[var(--gd-bad-soft)] text-[var(--gd-bad-ink)]"}`}>
          <BookCheck className="size-4 shrink-0" aria-hidden />
          <p className="min-w-0 flex-1">
            {c.recordedAt
              ? t("Учтено в 1С {at}{by}: недостача этого пересчёта в «Не списано в 1С» не показывается.", { at: momentLabel(c.recordedAt), by: c.recordedBy ? ` · ${c.recordedBy.name}` : "" })
              : t("Недостача не списана в 1С: пока в 1С нет списания или инвентаризации после {date}, она видна в «Товары → Не списано в 1С», а план считает от фактического остатка.", { date: dateLabel(c.date) })}
          </p>
          {records && (
            <button type="button" onClick={() => void run(`goods/counts/${c.id}/recorded?value=${!c.recordedAt}`, json("POST"))} disabled={busy} className={secondary}>
              {c.recordedAt ? t("Снять отметку") : t("Учтено в 1С")}
            </button>
          )}
        </div>
      )}
      {lines.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Строк нет.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[900px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Товар")}</th>
                <th className={numTh}>{t("По 1С")}</th>
                <th className={numTh}>{t("Посчитано")}</th>
                <th className={numTh}>{t("Разница")}</th>
                <th className={numTh}>{t("Разница, сум")}</th>
                <th className={th}>{t("Примечание")}</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((l) => (
                <tr key={l.itemId} className={changed.includes(l.itemId) ? "bg-accent-soft/40" : "hover:bg-muted/40"}>
                  <td className={td}>
                    <div className="font-medium text-ink">{l.name}</div>
                    <div className="text-xs text-ink-3">{[l.code, l.article, l.unit].filter(Boolean).join(" · ")}</div>
                  </td>
                  <td className={num}>{qty(l.book)}</td>
                  <td className={`${num} w-32`}>
                    {editable ? (
                      <input inputMode="decimal" aria-label={t("Посчитано")} className={`${input} h-8 text-right`} value={value(l.itemId, "counted", l.counted?.toString() ?? "")}
                        onChange={(e) => setValues((v) => ({ ...v, [l.itemId]: { counted: e.target.value, note: v[l.itemId]?.note ?? l.note ?? "" } }))} />
                    ) : l.counted === null ? (
                      <span className="text-ink-3">{t("не посчитан")}</span>
                    ) : (
                      qty(l.counted)
                    )}
                  </td>
                  <td className={`${num} ${l.diff && l.diff < 0 ? "font-medium text-bad" : l.diff && l.diff > 0 ? "font-medium text-ok" : "text-ink-3"}`}>{diffLabel(l.diff)}</td>
                  <td className={`${num} ${l.diffValue && l.diffValue < 0 ? "text-bad" : "text-ink-2"}`}>{l.diffValue ? sum(l.diffValue) : "—"}</td>
                  <td className={td}>
                    {editable ? (
                      <input aria-label={t("Примечание")} className={`${input} h-8`} value={value(l.itemId, "note", l.note ?? "")}
                        onChange={(e) => setValues((v) => ({ ...v, [l.itemId]: { counted: v[l.itemId]?.counted ?? l.counted?.toString() ?? "", note: e.target.value } }))} />
                    ) : (
                      <span className="text-ink-2">{l.note ?? ""}</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="text-xs text-ink-3">
        {c.status === "Done"
          ? t("Проведён {at}: остатки 1С на {date} сохранены в пересчёте.", { at: momentLabel(c.completedAt), date: dateLabel(c.date) })
          : t("Черновик: остаток 1С на {date} считается заново при каждом открытии. Разница: плюс — излишек, минус — недостача.", { date: dateLabel(c.date) })}
      </p>
    </div>
  );
}

/** Добавить товар 1С в пересчёт: поиск по названию, коду, артикулу. */
function ItemPicker({ onPick }: { onPick: (item: GoodsItemOption) => void }) {
  const t = useT();
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState("");
  const [items, setItems] = useState<GoodsItemOption[]>([]);
  useEffect(() => {
    if (!open) return;
    let live = true;
    const timer = window.setTimeout(() => {
      bff<GoodsItemOption[]>(`goods/items?q=${encodeURIComponent(query.trim())}&take=20`)
        .then((list) => live && setItems(list))
        .catch(() => live && setItems([]));
    }, 250);
    return () => {
      live = false;
      window.clearTimeout(timer);
    };
  }, [open, query]);
  return (
    <>
      <button type="button" onClick={() => setOpen(true)} className={secondary}>
        <Plus className="size-4" aria-hidden /> {t("Добавить товар")}
      </button>
      <Sheet open={open} onClose={() => setOpen(false)} title={t("Добавить товар")}>
        <input autoFocus value={query} onChange={(e) => setQuery(e.target.value)} placeholder={t("Название, код, артикул")} className={input} />
        <ul className="mt-3 divide-y divide-line">
          {items.map((i) => (
            <li key={i.id}>
              <button type="button" onClick={() => {
                onPick(i);
                setOpen(false);
              }} className="w-full px-1 py-2 text-left hover:bg-muted/40">
                <div className="text-sm font-medium text-ink">{i.name}</div>
                <div className="text-xs text-ink-3">{[i.code, i.article, i.unit].filter(Boolean).join(" · ")}</div>
              </button>
            </li>
          ))}
        </ul>
      </Sheet>
    </>
  );
}

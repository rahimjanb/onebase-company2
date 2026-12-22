"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { CalendarX2, ChevronLeft, ChevronRight, Loader2, Pencil, Plus, RotateCcw, Trash2 } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateRu, stampRu } from "@/lib/procurement";
import {
  journalActionTitle,
  journalEntityTitle,
  type DocumentTypeInput,
  type DocumentTypeRow,
  type HolidayRow,
  type JournalRow,
  type PageResult,
  type SetupCatalog,
} from "@/lib/procurement-setup";
import { Check, input, Labeled, NumberInput, ReadOnlyNote, useBusy } from "./kit";

const button = "inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50";
const primary = "inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-4 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50";

// ---------- Виды документов ----------

/**
 * Виды документов закупки (заявка, КП, счёт, договор, накладная …) и форматы файлов. Обязательность — в настройках этапа процесса.
 * Код системного вида не меняется (на него ссылаются процессы по умолчанию); отключённый вид не предлагается в новых схемах.
 */
export function DocumentTypesSettings({ rows, catalog }: { rows: DocumentTypeRow[]; catalog: SetupCatalog }) {
  const t = useT();
  const router = useRouter();
  const [editing, setEditing] = useState<DocumentTypeRow | "new" | null>(null);
  const can = catalog.canSettings;
  return (
    <div>
      {!can && <ReadOnlyNote right="Настройки снабжения" />}
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <p className="min-w-0 flex-1 text-sm text-ink-2">{t("Виды документов для этапов процесса и форматы файлов. Какие документы обязательны — задаётся в этапе.")}</p>
        {can && (
          <button type="button" className={primary} onClick={() => setEditing("new")}>
            <Plus className="size-4" />
            {t("Новый вид")}
          </button>
        )}
      </div>
      <div className="overflow-x-auto rounded-2xl border border-line bg-surface">
        <table className="w-full min-w-[640px] text-sm">
          <thead>
            <tr className="border-b border-line text-left text-[11px] uppercase tracking-wide text-ink-3">
              <th className="px-4 py-2 font-semibold">{t("Вид документа")}</th>
              <th className="px-4 py-2 font-semibold">{t("Код")}</th>
              <th className="px-4 py-2 font-semibold">{t("Форматы")}</th>
              <th className="px-4 py-2 font-semibold">{t("Состояние")}</th>
              <th className="px-4 py-2" />
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id} className={`border-b border-line last:border-b-0 ${r.isActive ? "" : "opacity-60"}`}>
                <td className="px-4 py-2.5 font-medium text-ink">
                  {t(r.name)}
                  {r.system && <span className="ml-2 rounded-full bg-muted px-2 py-0.5 text-[11px] font-normal text-ink-2">{t("системный")}</span>}
                </td>
                <td className="px-4 py-2.5 text-ink-2">{r.code}</td>
                <td className="px-4 py-2.5 text-ink-2">{r.formats || "—"}</td>
                <td className="px-4 py-2.5">{r.isActive ? <span className="text-ok">{t("действует")}</span> : <span className="text-ink-3">{t("документ::отключён")}</span>}</td>
                <td className="px-4 py-2.5 text-right">
                  {can && (
                    <button type="button" className={button} onClick={() => setEditing(r)}>
                      <Pencil className="size-4" />
                      {t("Изменить")}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <Sheet open={editing !== null} onClose={() => setEditing(null)} title={editing === "new" ? t("Новый вид документа") : t("Вид документа")}>
        {editing !== null && (
          <DocumentForm
            key={editing === "new" ? "new" : editing.id}
            target={editing}
            onSaved={() => {
              setEditing(null);
              router.refresh();
            }}
          />
        )}
      </Sheet>
    </div>
  );
}

function DocumentForm({ target, onSaved }: { target: DocumentTypeRow | "new"; onSaved: () => void }) {
  const t = useT();
  const [form, setForm] = useState<DocumentTypeInput>(() =>
    target === "new" ? { code: "", name: "", formats: "pdf, jpg, png", isActive: true, sortOrder: 100 } : { ...target },
  );
  const { busy, error, run } = useBusy();
  const set = <K extends keyof DocumentTypeInput>(key: K, value: DocumentTypeInput[K]) => setForm((f) => ({ ...f, [key]: value }));
  return (
    <form
      className="space-y-3 p-4"
      onSubmit={(e) => {
        e.preventDefault();
        run(async () => {
          const body = { ...form, code: form.code.trim(), name: form.name.trim(), formats: form.formats?.trim() || null, seen: target === "new" ? null : target.updatedAt };
          if (target === "new") await bff("procurement/setup/document-types", { method: "POST", body: JSON.stringify(body) });
          else await bff(`procurement/setup/document-types/${target.id}`, { method: "PUT", body: JSON.stringify(body) });
          onSaved();
        });
      }}
    >
      <Labeled label="Название">
        <input className={input} value={form.name} maxLength={200} onChange={(e) => set("name", e.target.value)} required autoFocus />
      </Labeled>
      <div className="grid grid-cols-2 gap-3">
        <Labeled label="Код" hint={target !== "new" && target.system ? "У системного вида код не меняется." : "Латиница, цифры, «_» и «-»."}>
          <input className={input} value={form.code} maxLength={40} disabled={target !== "new" && target.system} onChange={(e) => set("code", e.target.value)} required />
        </Labeled>
        <Labeled label="Порядок">
          <NumberInput label="Порядок" value={form.sortOrder} min={0} max={10000} step={1} onChange={(v) => set("sortOrder", v ?? 0)} />
        </Labeled>
      </div>
      <Labeled label="Форматы файлов" hint="Через запятую: pdf, docx, xlsx, jpg …">
        <input className={input} value={form.formats ?? ""} maxLength={200} onChange={(e) => set("formats", e.target.value)} />
      </Labeled>
      <Check checked={form.isActive} onChange={(v) => set("isActive", v)} label="Вид действует" hint="Отключённый вид не предлагается в новых схемах." />
      <ErrorNote text={error} />
      <div className="flex justify-end">
        <button type="submit" className={primary} disabled={busy}>
          {busy && <Loader2 className="size-4 animate-spin" />}
          {t("Сохранить")}
        </button>
      </div>
    </form>
  );
}

// ---------- Календарь ----------

/**
 * Производственный календарь: нерабочие дни сверх суббот и воскресений (праздники, переносы). По нему считаются сроки этапов и платежей
 * в рабочих днях.
 */
export function HolidaysSettings({ year, rows, catalog }: { year: number; rows: HolidayRow[]; catalog: SetupCatalog }) {
  const t = useT();
  const router = useRouter();
  const [date, setDate] = useState(`${year}-01-01`);
  const [name, setName] = useState("");
  const { busy, error, run } = useBusy();
  const can = catalog.canSettings;
  const go = (y: number) => router.push(`/settings/procurement/calendar?year=${y}`);

  return (
    <div>
      {!can && <ReadOnlyNote right="Настройки снабжения" />}
      <p className="mb-4 text-sm text-ink-2">
        {t("Нерабочие дни сверх суббот и воскресений. По календарю считаются сроки этапов и платежей «в рабочих днях».")}
      </p>
      <div className="mb-4 flex items-center gap-2">
        <button type="button" className={button} onClick={() => go(year - 1)} aria-label={t("Прошлый год")}>
          <ChevronLeft className="size-4" />
        </button>
        <span className="min-w-16 text-center text-lg font-semibold text-ink">{year}</span>
        <button type="button" className={button} onClick={() => go(year + 1)} aria-label={t("Следующий год")}>
          <ChevronRight className="size-4" />
        </button>
      </div>
      {can && (
        <form
          className="mb-4 flex flex-wrap items-end gap-2 rounded-2xl border border-line bg-surface p-3"
          onSubmit={(e) => {
            e.preventDefault();
            run(async () => {
              await bff(`procurement/setup/holidays/${date}`, { method: "PUT", body: JSON.stringify({ name: name.trim() }) });
              setName("");
              router.refresh();
            });
          }}
        >
          <Labeled label="Дата" className="w-44">
            <input type="date" className={input} value={date} onChange={(e) => setDate(e.target.value)} required />
          </Labeled>
          <Labeled label="Название" className="min-w-0 flex-1 basis-56">
            <input className={input} value={name} maxLength={200} placeholder={t("Например, Навруз")} onChange={(e) => setName(e.target.value)} required />
          </Labeled>
          <button type="submit" className={primary} disabled={busy}>
            {busy ? <Loader2 className="size-4 animate-spin" /> : <Plus className="size-4" />}
            {t("Добавить день")}
          </button>
        </form>
      )}
      <ErrorNote text={error} />
      <ul className="divide-y divide-line rounded-2xl border border-line bg-surface">
        {rows.map((h) => (
          <li key={h.date} className="flex items-center gap-3 px-4 py-2.5">
            <CalendarX2 className="size-4 shrink-0 text-ink-3" aria-hidden />
            <span className="w-28 shrink-0 tabular-nums text-ink">{dateRu(h.date)}</span>
            <span className="min-w-0 flex-1 text-ink-2">{h.name}</span>
            {can && (
              <button
                type="button"
                className={button}
                disabled={busy}
                aria-label={t("Убрать {date}", { date: dateRu(h.date) })}
                onClick={() =>
                  run(async () => {
                    await bff(`procurement/setup/holidays/${h.date}`, { method: "DELETE" });
                    router.refresh();
                  })
                }
              >
                <Trash2 className="size-4" />
              </button>
            )}
          </li>
        ))}
        {rows.length === 0 && <li className="px-4 py-6 text-center text-sm text-ink-3">{t("В {year} году нерабочих дней не отмечено.", { year })}</li>}
      </ul>
    </div>
  );
}

// ---------- История настроек ----------

const entityFilter = ["", "type", "workflow", "term", "approval_rule", "client_terms", "supplier_terms", "document_type", "holiday"];

/**
 * История настроек закупок: кто, когда и что изменил. Правку, удаление условий, правил и дней календаря, перевод в архив можно вернуть —
 * сервер проверяет те же правила и права, что и при обычной правке. Процессы возвращаются своей кнопкой — версией в конструкторе.
 */
export function JournalSettings({ page, entity, catalog }: { page: PageResult<JournalRow>; entity: string; catalog: SetupCatalog }) {
  const t = useT();
  const router = useRouter();
  const [open, setOpen] = useState<JournalRow | null>(null);
  const { busy, error, run } = useBusy();
  const pages = Math.max(1, Math.ceil(page.total / page.pageSize));
  const href = (e: string, p: number) => `/settings/procurement/journal?${new URLSearchParams({ ...(e ? { entity: e } : {}), ...(p > 1 ? { page: String(p) } : {}) })}`;
  const can = catalog.canWorkflow || catalog.canTerms || catalog.canSettings;

  return (
    <div>
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <p className="min-w-0 flex-1 text-sm text-ink-2">{t("Все изменения настроек закупок: до и после. Изменение можно вернуть — с проверкой прав и правил.")}</p>
        <select aria-label={t("Что показывать")} className={`${input} w-auto`} value={entity} onChange={(e) => router.push(href(e.target.value, 1))}>
          {entityFilter.map((e) => (
            <option key={e} value={e}>
              {e ? t(journalEntityTitle[e] ?? e) : t("Все настройки")}
            </option>
          ))}
        </select>
      </div>
      {!open && <ErrorNote text={error} />}
      <ul className="divide-y divide-line rounded-2xl border border-line bg-surface">
        {page.items.map((r) => (
          <li key={r.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
            <div className="min-w-0 flex-1 basis-72">
              <p className="text-sm text-ink">
                <span className="text-ink-3">{t(journalEntityTitle[r.entity] ?? r.entity)}:</span> <span className="font-medium">{r.title ?? "—"}</span>{" "}
                <span className="text-ink-2">— {t(journalActionTitle[r.action] ?? r.action)}</span>
              </p>
              <p className="text-xs text-ink-3">
                {stampRu(r.at)} · {r.actor ?? t("система")}
                {r.comment && ` · ${r.comment}`}
              </p>
            </div>
            {(r.before != null || r.after != null) && (
              <button type="button" className={button} onClick={() => setOpen(r)}>
                {t("До и после")}
              </button>
            )}
            {can && r.canRestore && (
              <button
                type="button"
                className={button}
                disabled={busy}
                onClick={() =>
                  run(async () => {
                    await bff(`procurement/setup/journal/${r.id}/restore`, { method: "POST" });
                    router.refresh();
                  })
                }
              >
                <RotateCcw className="size-4" />
                {t("Вернуть")}
              </button>
            )}
          </li>
        ))}
        {page.items.length === 0 && <li className="px-4 py-8 text-center text-sm text-ink-3">{t("Изменений пока нет.")}</li>}
      </ul>
      {pages > 1 && (
        <div className="mt-3 flex items-center justify-center gap-2 text-sm">
          {page.page > 1 && (
            <button type="button" className={button} onClick={() => router.push(href(entity, page.page - 1))}>
              <ChevronLeft className="size-4" />
            </button>
          )}
          <span className="text-ink-2">{t("Страница {p} из {n}", { p: page.page, n: pages })}</span>
          {page.page < pages && (
            <button type="button" className={button} onClick={() => router.push(href(entity, page.page + 1))}>
              <ChevronRight className="size-4" />
            </button>
          )}
        </div>
      )}
      <Sheet open={open !== null} onClose={() => setOpen(null)} title={t("До и после")} subtitle={open?.title ?? undefined} size="xl">
        {open && (
          <div className="grid gap-4 p-4 lg:grid-cols-2">
            {(["before", "after"] as const).map((side) => (
              <div key={side}>
                <p className="mb-1 text-xs font-semibold uppercase tracking-wide text-ink-3">{side === "before" ? t("До") : t("После")}</p>
                <pre className="max-h-[60dvh] overflow-auto whitespace-pre-wrap break-words rounded-lg bg-muted p-3 text-xs text-ink-2">
                  {open[side] == null ? "—" : JSON.stringify(open[side], null, 2)}
                </pre>
              </div>
            ))}
          </div>
        )}
      </Sheet>
    </div>
  );
}

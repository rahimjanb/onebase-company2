"use client";

import Link from "next/link";
import { useState } from "react";
import { FileSpreadsheet, Plus, Sparkles } from "lucide-react";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { dictionaryKinds, type DictionaryKind, type DictionaryRow, type FormData } from "@/lib/crm";
import { input, json, Panel, secondary, useCrmAction } from "./CrmKit";
import { CrmImportButton } from "./CrmImport";

/** Строка справочника: название и порядок правятся на месте; использованное значение отключается, неиспользованное — удаляется. */
function Row({ item }: { item: DictionaryRow }) {
  const t = useT();
  const [name, setName] = useState(item.name);
  const [order, setOrder] = useState(String(item.sortOrder));
  const [run, busy, error] = useCrmAction();
  const save = (patch: Partial<{ name: string; sortOrder: number; isActive: boolean }>) =>
    void run(`crm/dictionary/${item.id}`, json("PUT", { name, sortOrder: Number(order) || 0, isActive: item.isActive, ...patch }));
  const changed = name.trim() !== item.name || (Number(order) || 0) !== item.sortOrder;
  return (
    <li className="py-2">
      <div className="flex flex-wrap items-center gap-2">
        <input value={name} onChange={(e) => setName(e.target.value)} className={`${input} h-9 min-w-0 flex-1 ${item.isActive ? "" : "text-ink-3"}`} maxLength={200} aria-label={t("Название")} />
        <input value={order} onChange={(e) => setOrder(e.target.value)} className={`${input} h-9 w-20`} inputMode="numeric" aria-label={t("Порядок")} title={t("Порядок")} />
        {changed && (
          <button type="button" disabled={busy || !name.trim()} onClick={() => save({})} className={secondary}>
            {t("Сохранить")}
          </button>
        )}
        <button type="button" disabled={busy} onClick={() => save({ isActive: !item.isActive })} className="text-xs text-ink-3 hover:text-accent">
          {t(item.isActive ? "Отключить" : "Включить")}
        </button>
        {item.used === 0 ? (
          <button type="button" disabled={busy} onClick={() => void run(`crm/dictionary/${item.id}`, json("DELETE"))} className="text-xs text-ink-3 hover:text-bad">
            {t("Удалить")}
          </button>
        ) : (
          <span className="text-xs text-ink-3">{t("используется: {n}", { n: item.used })}</span>
        )}
      </div>
      <ErrorNote text={error} />
    </li>
  );
}

function AddRow({ kind }: { kind: DictionaryKind }) {
  const t = useT();
  const [name, setName] = useState("");
  const [run, busy, error] = useCrmAction();
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim()) return;
    void run(`crm/dictionary`, json("POST", { kind, name: name.trim(), sortOrder: 1000, isActive: true }), () => setName(""));
  };
  return (
    <form onSubmit={submit} className="mt-2 space-y-2">
      <div className="flex gap-2">
        <input value={name} onChange={(e) => setName(e.target.value)} className={`${input} h-9`} maxLength={200} placeholder={t("Новое значение")} aria-label={t("Новое значение")} />
        <button type="submit" disabled={busy || !name.trim()} className={secondary}>
          <Plus className="size-4" aria-hidden /> {t("Добавить")}
        </button>
      </div>
      <ErrorNote text={error} />
    </form>
  );
}

/**
 * «CRM → Настройки» (руководитель продаж): загрузка из таблицы; справочники — направления, производители, сегменты, регионы, источники,
 * причины проигрыша.
 */
export function CrmSettingsView({ form }: { form: FormData }) {
  const t = useT();
  const [run, busy, error] = useCrmAction();
  const [added, setAdded] = useState<number | null>(null);
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-3 rounded-xl border border-line bg-surface p-4">
        <p className="min-w-0 flex-1 text-sm text-ink-2">
          {t("Перенос из Google-таблиц компании: таблица CRM (клиенты, сделки, история, оборудование, сервис, продажи и оплаты, склад) и каталог запчастей — с предпросмотром, подтверждением и отчётом; повторная загрузка не задваивает.")}
        </p>
        <Link href="/crm/settings/sheets-import" className={secondary}>
          <FileSpreadsheet className="size-4" aria-hidden /> {t("Перенос из Google-таблиц")}
        </Link>
      </div>
      <div className="flex flex-wrap items-center gap-3 rounded-xl border border-line bg-surface p-4">
        <p className="min-w-0 flex-1 text-sm text-ink-2">
          {t("Перенос из таблиц: клиенты, оборудование у клиентов, сделки, история, продажи расходников, оплаты и запросы — одним файлом Excel. Сначала файл проверяется, потом загружается.")}
        </p>
        <CrmImportButton />
      </div>
      <div className="flex flex-wrap items-center gap-3 rounded-xl border border-line bg-surface p-4">
        <p className="min-w-0 flex-1 text-sm text-ink-2">
          {t("Типовые значения: направления, сегменты, источники, причины проигрыша и регионы Узбекистана. Добавляются только отсутствующие; производителей вводите сами.")}
        </p>
        <button type="button" disabled={busy} onClick={() => void run<{ added: number }>("crm/dictionary/defaults", json("POST"), (r) => setAdded(r?.added ?? 0))} className={secondary}>
          <Sparkles className="size-4" aria-hidden /> {t("Заполнить типовыми")}
        </button>
        {added !== null && <span className="text-sm text-ink-3">{t("Добавлено: {n}", { n: added })}</span>}
        <ErrorNote text={error} />
      </div>
      <div className="grid gap-4 lg:grid-cols-2">
        {dictionaryKinds.map((k) => {
          const items = form.dictionary.filter((d) => d.kind === k.kind);
          return (
            <Panel key={k.kind} title={k.label}>
              <p className="mb-2 text-xs text-ink-3">{t(k.hint)}</p>
              {items.length > 0 && (
                <ul className="divide-y divide-line">
                  {items.map((item) => (
                    <Row key={`${item.id}-${item.name}-${item.sortOrder}-${item.isActive}`} item={item} />
                  ))}
                </ul>
              )}
              <AddRow kind={k.kind} />
            </Panel>
          );
        })}
      </div>
    </div>
  );
}

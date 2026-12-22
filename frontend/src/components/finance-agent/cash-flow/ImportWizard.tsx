"use client";

import { useState } from "react";
import { FileSpreadsheet, Loader2, TriangleAlert } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import {
  can,
  day,
  importColumnLabel,
  importStatusLabel,
  importStatusTone,
  money,
  type CashFlowOptions,
  type ImportOptions,
  type ImportPreview,
  type ImportResult,
  type ImportRowStatus,
} from "@/lib/cash-flow";
import { cashFlowApi } from "@/lib/cash-flow-api";
import { Badge, EntitySelect, ErrorText, errorText, Labeled, Pills, Stat } from "./parts";

/**
 * Загрузка выписки или реестра оплат (.xlsx, .csv): юрлицо, файл, проверка без записи (что новое, что уже загружено, что похоже на имеющееся,
 * ошибки), затем загрузка. Оригинал файла сохраняется. Подтвердить сразу может только сотрудник с правом подтверждения — иначе операции ждут проверки.
 */
export function ImportWizard({ options, defaultEntity, onClose, onDone }: { options: CashFlowOptions; defaultEntity?: string; onClose: () => void; onDone: (result: ImportResult) => void }) {
  const t = useT();
  const entities = { ...options, legalEntities: options.legalEntities.filter((e) => e.level !== "view") };
  const [entity, setEntity] = useState(defaultEntity && can(options.legalEntities, defaultEntity, "submit") ? defaultEntity : entities.legalEntities.length === 1 ? entities.legalEntities[0].id : "");
  const [file, setFile] = useState<File | null>(null);
  const [sheet, setSheet] = useState<string | null>(null);
  const [createAccounts, setCreateAccounts] = useState(true);
  const [duplicates, setDuplicates] = useState(false);
  const [confirm, setConfirm] = useState(false);
  const [preview, setPreview] = useState<ImportPreview | null>(null);
  const [result, setResult] = useState<ImportResult | null>(null);
  const [rowFilter, setRowFilter] = useState<"all" | ImportRowStatus>("all");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const canConfirm = entity !== "" && options.canApprove && can(options.legalEntities, entity, "approve");
  const opts = (): ImportOptions => ({ legalEntityId: entity, sheet, createAccounts, includePossibleDuplicates: duplicates, confirm: canConfirm && confirm });

  async function check(nextSheet = sheet) {
    if (!entity) return setError(t("Выберите юрлицо."));
    if (!file) return setError(t("Выберите файл."));
    setBusy(true);
    setError(null);
    try {
      setPreview(await cashFlowApi.previewImport(file, { ...opts(), sheet: nextSheet }));
      setRowFilter("all");
    } catch (err) {
      setPreview(null);
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function load() {
    if (!file || !preview) return;
    setBusy(true);
    setError(null);
    try {
      setResult(await cashFlowApi.import(file, opts()));
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  const toLoad = preview ? preview.new + (duplicates ? preview.possibleDuplicates : 0) : 0;
  const rows = preview ? preview.rows.filter((r) => rowFilter === "all" || r.status === rowFilter) : [];
  const reset = () => { setPreview(null); setResult(null); };

  const footer = result ? (
    <div className="flex justify-end gap-2">
      <button type="button" className={primary} onClick={() => onDone(result)}>{t("Открыть загруженные")}</button>
    </div>
  ) : (
    <div className="flex flex-wrap items-center justify-end gap-2">
      <ErrorText error={error} />
      {busy && <Loader2 className="size-4 animate-spin text-ink-3" />}
      <button type="button" className={button} onClick={onClose}>{t("Отмена")}</button>
      {preview ? (
        <button type="button" className={primary} disabled={busy || toLoad === 0} onClick={load}>{t("Загрузить операций: {n}", { n: toLoad })}</button>
      ) : (
        <button type="button" className={primary} disabled={busy || !file || !entity} onClick={() => check()}>{t("Проверить файл")}</button>
      )}
    </div>
  );

  return (
    <Sheet open onClose={onClose} size="xl" title={t("Загрузка выписки")} subtitle={t("Банк, касса, карты или реестр оплат: .xlsx или .csv")} footer={footer}>
      {result ? (
        <div className="grid gap-3 py-2">
          <p className="text-sm">{t("Файл загружен. Оригинал сохранён — его можно скачать из списка загрузок.")}</p>
          <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
            <Stat label={t("Добавлено операций")} value={String(result.created)} tone="text-ok" />
            <Stat label={t("Пропущено (уже есть)")} value={String(result.skipped)} />
            <Stat label={t("С ошибками")} value={String(result.failed)} tone={result.failed > 0 ? "text-bad" : ""} />
            <Stat label={t("Подтверждено")} value={String(result.confirmed)} hint={result.confirmed === 0 ? t("ждут подтверждения") : undefined} />
            <Stat label={t("Разнесено правилами и историей")} value={String(result.classified)} />
            <Stat label={t("Есть предложение статьи")} value={String(result.suggested)} />
            <Stat label={t("Заведено счетов")} value={String(result.accountsCreated)} />
          </div>
        </div>
      ) : (
        <div className="grid grid-cols-[minmax(0,1fr)] gap-4 pb-2">
          <div className="grid gap-3 sm:grid-cols-2">
            <Labeled label={t("Юрлицо")}>
              <EntitySelect options={entities} value={entity} onChange={(v) => { setEntity(v); reset(); }} />
            </Labeled>
            <Labeled label={t("Файл")} hint={file ? `${file.name} · ${Math.ceil(file.size / 1024)} KB` : t("До 30 МБ, до 20 000 строк")}>
              <input type="file" accept=".xlsx,.xlsm,.csv,.txt" className="text-sm file:mr-3 file:h-9 file:rounded-lg file:border file:border-line file:bg-surface file:px-3 file:text-sm"
                onChange={(e) => { setFile(e.target.files?.[0] ?? null); setSheet(null); reset(); }} />
            </Labeled>
          </div>
          <div className="grid gap-2 text-sm">
            <label className="flex items-start gap-2">
              <input type="checkbox" className="mt-0.5 size-4" checked={createAccounts} onChange={(e) => { setCreateAccounts(e.target.checked); setPreview(null); }} />
              <span>{t("Завести счета из файла, которых ещё нет")}<span className="block text-xs text-ink-3">{t("Иначе строки с незнакомым счётом загрузятся без счёта.")}</span></span>
            </label>
            <label className="flex items-start gap-2">
              <input type="checkbox" className="mt-0.5 size-4" checked={duplicates} onChange={(e) => setDuplicates(e.target.checked)} />
              <span>{t("Загружать и похожие на уже имеющиеся")}<span className="block text-xs text-ink-3">{t("Та же сумма и контрагент в пределах трёх дней из другого файла. По умолчанию такие строки пропускаются, чтобы не учесть оплату дважды.")}</span></span>
            </label>
            {canConfirm && (
              <label className="flex items-start gap-2">
                <input type="checkbox" className="mt-0.5 size-4" checked={confirm} onChange={(e) => setConfirm(e.target.checked)} />
                <span>{t("Подтвердить загруженные операции сразу")}<span className="block text-xs text-ink-3">{t("Только для выписки банка или кассы: подтверждённые операции попадают в факт ДДС.")}</span></span>
              </label>
            )}
          </div>

          {preview && (
            <div className="grid grid-cols-[minmax(0,1fr)] gap-3">
              {preview.fileLoadedBefore && (
                <p className="flex gap-2 rounded-lg bg-warn-soft px-3 py-2 text-sm text-warn"><TriangleAlert className="mt-0.5 size-4 shrink-0" />{t("Этот файл уже загружали. Уже загруженные строки будут пропущены.")}</p>
              )}
              <div className="flex flex-wrap items-center gap-2 text-sm text-ink-2">
                <FileSpreadsheet className="size-4 text-ink-3" />
                <span className="font-medium text-ink">{preview.fileName}</span>
                {preview.sheets.length > 1 ? (
                  <select className={`${field} h-8 w-auto`} value={preview.sheet} onChange={(e) => { setSheet(e.target.value); void check(e.target.value); }}>
                    {preview.sheets.map((s) => (
                      <option key={s} value={s}>{s}</option>
                    ))}
                  </select>
                ) : (
                  <span>· {preview.sheet}</span>
                )}
                <span>· {t("заголовок в строке {n}", { n: preview.headerRow })}</span>
                {preview.from && <span>· {day(preview.from)} — {day(preview.to)}</span>}
              </div>
              <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
                <Stat label={t("Новые строки")} value={String(preview.new)} tone="text-ok" />
                <Stat label={t("Уже загружены")} value={String(preview.loaded)} />
                <Stat label={t("Похожи на имеющиеся")} value={String(preview.possibleDuplicates)} tone={preview.possibleDuplicates > 0 ? "text-warn" : ""} />
                <Stat label={t("Ошибки")} value={String(preview.errors)} tone={preview.errors > 0 ? "text-bad" : ""} />
                <Stat label={t("Поступления, сум")} value={money(preview.inUzs, 0)} />
                <Stat label={t("Списания, сум")} value={money(preview.outUzs, 0)} />
                <Stat label={t("Со статьёй из файла")} value={String(preview.withItem)} hint={t("без статьи: {n}", { n: preview.withoutItem })} />
                <Stat label={t("Нет курса")} value={String(preview.missingRates)} tone={preview.missingRates > 0 ? "text-warn" : ""} />
              </div>
              {preview.newAccounts.length > 0 && (
                <p className="text-sm text-ink-2">{createAccounts ? t("Будут заведены счета:") : t("Незнакомые счета (строки загрузятся без счёта):")} {preview.newAccounts.join(", ")}</p>
              )}
              {preview.unknownProjects.length > 0 && <p className="text-sm text-ink-2">{t("Проекты не найдены (загрузятся без проекта):")} {preview.unknownProjects.join(", ")}</p>}
              <details className="text-sm text-ink-2">
                <summary className="cursor-pointer text-ink-3">{t("Распознанные колонки")}</summary>
                <ul className="mt-1 grid gap-x-4 sm:grid-cols-2">
                  {preview.columns.map((c) => (
                    <li key={c.index} className="truncate"><span className="text-ink-3">{c.header}</span> → {t(importColumnLabel[c.column] ?? c.column)}</li>
                  ))}
                </ul>
              </details>
              <Pills value={rowFilter} onChange={setRowFilter} items={[
                { key: "all" as const, label: t("Все") },
                ...(["new", "duplicate", "loaded", "warning", "error"] as ImportRowStatus[]).map((s) => ({ key: s, label: t(importStatusLabel[s]), count: preview.rows.filter((r) => r.status === s).length })),
              ]} />
              <div className="max-h-[45vh] overflow-auto rounded-lg border border-line">
                <table className="w-full min-w-[820px] text-sm">
                  <thead className="sticky top-0 bg-surface-solid text-left text-xs text-ink-3">
                    <tr>
                      <th className="px-3 py-2 font-medium">{t("Стр.")}</th>
                      <th className="px-2 py-2 font-medium">{t("Дата")}</th>
                      <th className="px-2 py-2 text-right font-medium">{t("Сумма")}</th>
                      <th className="px-2 py-2 font-medium">{t("Контрагент / назначение")}</th>
                      <th className="px-2 py-2 font-medium">{t("Счёт")}</th>
                      <th className="px-2 py-2 font-medium">{t("Статья")}</th>
                      <th className="px-3 py-2 font-medium">{t("Статус")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((r) => (
                      <tr key={r.row} className="border-t border-line align-top">
                        <td className="px-3 py-1.5 text-xs text-ink-3">{r.row}</td>
                        <td className="whitespace-nowrap px-2 py-1.5">{day(r.date)}</td>
                        <td className={`whitespace-nowrap px-2 py-1.5 text-right tabular-nums ${r.direction === "in" ? "text-ok" : ""}`}>
                          {r.amount === null ? "—" : `${r.direction === "in" ? "+" : r.direction === "out" ? "−" : ""}${money(r.amount)} ${r.currency ?? ""}`}
                        </td>
                        <td className="max-w-[260px] px-2 py-1.5">
                          <div className="truncate">{r.counterparty ?? "—"}</div>
                          {r.purpose && <div className="truncate text-xs text-ink-3">{r.purpose}</div>}
                        </td>
                        <td className="max-w-[160px] truncate px-2 py-1.5 text-ink-2">{r.account ?? "—"}</td>
                        <td className="max-w-[200px] truncate px-2 py-1.5 text-ink-2">{r.item ?? "—"}</td>
                        <td className="px-3 py-1.5">
                          <Badge tone={importStatusTone[r.status]}>{t(importStatusLabel[r.status])}</Badge>
                          {r.message?.split("\n").map((m, i) => (
                            <div key={i} className="mt-0.5 text-xs text-ink-3">
                              {t(m)}
                            </div>
                          ))}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                {preview.total > preview.rows.length && <p className="border-t border-line px-3 py-2 text-xs text-ink-3">{t("Показаны первые {n} строк из {total}.", { n: preview.rows.length, total: preview.total })}</p>}
              </div>
            </div>
          )}
        </div>
      )}
    </Sheet>
  );
}

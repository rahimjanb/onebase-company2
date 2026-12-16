"use client";

import { useRouter } from "next/navigation";
import { useRef, useState } from "react";
import { CheckCircle2, Download, FileSpreadsheet, Loader2, Upload } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { card, primary, secondary, td, th } from "@/components/crm/CrmKit";
import { formatDate } from "@/i18n/core";
import { useLocale, useT } from "@/i18n/client";
import { TIME_ZONE } from "@/lib/format";
import {
  canApply,
  changeCount,
  issueLists,
  issuePlace,
  kindLabels,
  num,
  totalsTiles,
  type SheetsImportResult,
  type SheetsImportRun,
} from "@/lib/sheetsImport";

const endpoint = "/bff/api/crm/sheets-import";

/**
 * «CRM → Настройки → Перенос из Google-таблиц»: файл .xlsx (таблица CRM или каталог запчастей) → предпросмотр (в OneBase ничего не меняется) →
 * «Записать в OneBase» тем же файлом → отчёт. Ниже — прошлые загрузки и выгрузка сопоставлений «старый идентификатор → Id OneBase».
 */
export function SheetsImportView({ runs }: { runs: SheetsImportRun[] }) {
  const t = useT();
  const router = useRouter();
  const input = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<File | null>(null);
  const [result, setResult] = useState<SheetsImportResult | null>(null);
  const [busy, setBusy] = useState<"preview" | "apply" | null>(null);
  const [error, setError] = useState<string | null>(null);

  const send = async (picked: File, hash: string | null) => {
    setBusy(hash ? "apply" : "preview");
    setError(null);
    try {
      const form = new FormData();
      form.append("file", picked);
      if (hash) form.append("hash", hash);
      const response = await fetch(`${endpoint}/${hash ? "apply" : "preview"}`, { method: "POST", body: form });
      const json = await response.json().catch(() => ({}));
      if (!response.ok) throw new Error(json.error ? t(json.error) : t("Ошибка {status}", { status: response.status }));
      setResult(json as SheetsImportResult);
      if (hash) router.refresh();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      if (!hash) setResult(null);
    } finally {
      setBusy(null);
    }
  };

  return (
    <div className="space-y-4">
      <section className={`${card} space-y-3 p-4 text-sm text-ink-2`}>
        <p>
          {t(
            "Скачайте таблицу целиком: в Google Таблицах — «Файл → Скачать → Microsoft Excel (.xlsx)». Загружаются два файла: таблица CRM (клиенты, сделки, история, оборудование, сервис, заявки на запчасти, продажи и оплаты клипс, запчастей и курицы, склад) и каталог запчастей завода.",
          )}
        </p>
        <p>
          {t(
            "Сначала — предпросмотр: что будет новым, что исправится, что уже есть в OneBase, ошибки, возможные дубли и строки, которые не удалось сопоставить. В базе при этом ничего не меняется. Записывается только после подтверждения, одной операцией. Повторная загрузка того же или обновлённого файла ничего не задваивает: исправленные строки обновляют записи, изменения видны в истории записи.",
          )}
        </p>
        <div className="flex flex-wrap items-center gap-2">
          <input
            ref={input}
            type="file"
            accept=".xlsx,.xlsm"
            className="sr-only"
            tabIndex={-1}
            onChange={(e) => {
              const picked = e.target.files?.[0];
              if (picked) {
                setFile(picked);
                setResult(null);
                void send(picked, null);
              }
              e.target.value = "";
            }}
          />
          <button type="button" className={primary} disabled={busy !== null} onClick={() => input.current?.click()}>
            {busy === "preview" ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <Upload className="size-4" aria-hidden />}
            {t("Выбрать файл и проверить")}
          </button>
          <a className={secondary} href={`${endpoint}/links.csv`} download>
            <Download className="size-4" aria-hidden /> {t("Сопоставления ID (CSV)")}
          </a>
          {file && <span className="truncate text-ink-3">{file.name}</span>}
        </div>
        {busy === "preview" && (
          <p className="flex items-center gap-2">
            <Loader2 className="size-4 animate-spin" aria-hidden /> {t("Читаем и проверяем файл…")}
          </p>
        )}
        <ErrorNote text={error} />
      </section>

      {result && (
        <SheetsImportReport
          result={result}
          action={
            canApply(result) && file ? (
              <button type="button" className={primary} disabled={busy !== null} onClick={() => void send(file, result.fileHash)}>
                {busy === "apply" ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <CheckCircle2 className="size-4" aria-hidden />}
                {t("Записать в OneBase")}
              </button>
            ) : null
          }
        />
      )}

      <RunsList runs={runs} />
    </div>
  );
}

/** Отчёт: шапка (предпросмотр или записано), итоги, разделы, списки строк, начальные остатки склада. */
export function SheetsImportReport({ result, action }: { result: SheetsImportResult; action?: React.ReactNode }) {
  const t = useT();
  const locale = useLocale();
  const changes = changeCount(result);
  const at = formatDate(new Date(result.at), locale, { day: "numeric", month: "long", year: "numeric", hour: "2-digit", minute: "2-digit", timeZone: TIME_ZONE });
  return (
    <div className="space-y-4">
      <section className={`${card} space-y-3 p-4`}>
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="min-w-0">
            <h2 className="flex items-center gap-2 font-semibold text-ink">
              <FileSpreadsheet className="size-4 text-ink-3" aria-hidden /> {t(kindLabels[result.kind])} · <span className="truncate font-normal">{result.fileName}</span>
            </h2>
            <p className={`mt-1 text-sm ${result.applied ? "text-ok" : "text-ink-2"}`}>
              {result.applied
                ? t("Записано в OneBase {at}{who}", { at, who: result.actor ? ` · ${result.actor}` : "" })
                : t("Предпросмотр: в OneBase ничего не изменено. Проверьте списки ниже и подтвердите запись.")}
            </p>
            <p className="mt-1 text-sm text-ink-2">
              {t(result.applied ? "Новых записей: {created} · исправлено: {changed} · найдено в OneBase и связано: {matched} · без изменений: {same} · пропущено: {skipped}" : "Будет новых записей: {created} · исправлено: {changed} · найдено в OneBase и связано: {matched} · без изменений: {same} · пропущено: {skipped}", changes)}
            </p>
          </div>
          {action}
        </div>
        <div className="grid grid-cols-2 gap-2 sm:grid-cols-4 lg:grid-cols-7">
          {totalsTiles(result.totals, result.kind).map((tile) => (
            <div key={tile.key} className={`rounded-xl border px-3 py-2 ${tile.tone === "bad" ? "border-bad/40 bg-bad-soft" : tile.tone === "warn" ? "border-warn/40 bg-warn-soft" : "border-line bg-muted/40"}`}>
              <div className="text-xs text-ink-3">{t(tile.label)}</div>
              <div className="text-lg font-semibold tabular-nums text-ink">{num(tile.value)}</div>
            </div>
          ))}
        </div>
      </section>

      <section className={`${card} overflow-x-auto`}>
        <table className="w-full min-w-[720px]">
          <thead>
            <tr>
              <th className={th}>{t("Что")}</th>
              <th className={th}>{t("Лист")}</th>
              <th className={`${th} text-right`}>{t("Строк")}</th>
              <th className={`${th} text-right`}>{t("Новых")}</th>
              <th className={`${th} text-right`}>{t("Исправлено")}</th>
              <th className={`${th} text-right`}>{t("Без изменений")}</th>
              <th className={`${th} text-right`}>{t("Найдено в OneBase")}</th>
              <th className={`${th} text-right`}>{t("Пропущено")}</th>
            </tr>
          </thead>
          <tbody>
            {result.sections.map((s) => (
              <tr key={s.code}>
                <td className={td}>{t(s.title)}</td>
                <td className={`${td} text-ink-3`}>{s.sheet}</td>
                {[s.rows, s.new, s.changed, s.same, s.matched, s.skipped].map((v, i) => (
                  <td key={i} className={`${td} text-right tabular-nums ${i === 5 && v > 0 ? "text-bad" : v === 0 ? "text-ink-3" : "text-ink"}`}>
                    {num(v)}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </section>

      {issueLists.map((list) => {
        const items = result[list.key];
        if (items.length === 0) return null;
        return (
          <details key={list.key} open={list.open} className={`${card} p-4`}>
            <summary className="cursor-pointer font-semibold text-ink">
              {t(list.title)} <span className="font-normal text-ink-3">· {num(items.length)}</span>
            </summary>
            <ul className="mt-3 max-h-96 space-y-1.5 overflow-y-auto text-sm">
              {items.map((issue, i) => (
                <li key={i} className="text-ink-2">
                  {issuePlace(issue, t) && <span className="mr-1.5 whitespace-nowrap text-xs text-ink-3">{issuePlace(issue, t)}</span>}
                  {issue.text}
                </li>
              ))}
            </ul>
          </details>
        );
      })}

      {result.stock.length > 0 && (
        <details className={`${card} p-4`}>
          <summary className="cursor-pointer font-semibold text-ink">
            {t("Склад: начальные остатки")} <span className="font-normal text-ink-3">· {num(result.stock.length)}</span>
          </summary>
          <p className="mt-2 text-sm text-ink-2">
            {t("Остаток = по листу «СТОК» (ОСВ 1С) минус продажи из журналов таблицы после даты ОСВ. Вводится один раз приходом на основной склад; дальше склад ведётся в OneBase.")}
          </p>
          <div className="mt-3 max-h-[28rem] overflow-auto">
            <table className="w-full min-w-[760px]">
              <thead>
                <tr>
                  <th className={th}>{t("Позиция")}</th>
                  <th className={th}>{t("Категория")}</th>
                  <th className={`${th} text-right`}>{t("По ОСВ")}</th>
                  <th className={`${th} text-right`}>{t("Продано после")}</th>
                  <th className={`${th} text-right`}>{t("Начальный остаток")}</th>
                  <th className={`${th} text-right`}>{t("Себестоимость за ед.")}</th>
                  <th className={th}>{t("Что сделано")}</th>
                </tr>
              </thead>
              <tbody>
                {result.stock.map((s, i) => (
                  <tr key={i}>
                    <td className={td}>{s.name}</td>
                    <td className={`${td} text-ink-3`}>{s.category}</td>
                    <td className={`${td} text-right tabular-nums`}>{num(s.sheet)} {s.unit}</td>
                    <td className={`${td} text-right tabular-nums ${s.soldAfter > 0 ? "text-ink" : "text-ink-3"}`}>{num(s.soldAfter)}</td>
                    <td className={`${td} text-right tabular-nums font-medium`}>{num(s.opening)}</td>
                    <td className={`${td} text-right tabular-nums text-ink-3`}>{s.unitCost === null ? "—" : num(s.unitCost)}</td>
                    <td className={`${td} text-ink-2`}>{s.action}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </details>
      )}
    </div>
  );
}

/** Прошлые загрузки: когда, кто, файл, итоги; «Отчёт» открывает сохранённый отчёт. */
function RunsList({ runs }: { runs: SheetsImportRun[] }) {
  const t = useT();
  const locale = useLocale();
  const [open, setOpen] = useState<SheetsImportResult | null>(null);
  const [loading, setLoading] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const show = async (id: string) => {
    setLoading(id);
    setError(null);
    try {
      const response = await fetch(`${endpoint}/runs/${id}`);
      const json = await response.json().catch(() => ({}));
      if (!response.ok) throw new Error(json.error ? t(json.error) : t("Ошибка {status}", { status: response.status }));
      setOpen(json as SheetsImportResult);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setLoading(null);
    }
  };
  return (
    <section className={`${card} overflow-x-auto`}>
      <h2 className="px-4 pt-4 font-semibold text-ink">{t("Загрузки")}</h2>
      {runs.length === 0 ? (
        <p className="px-4 pb-4 pt-2 text-sm text-ink-3">{t("Загрузок ещё не было.")}</p>
      ) : (
        <table className="mt-2 w-full min-w-[720px]">
          <thead>
            <tr>
              <th className={th}>{t("Когда")}</th>
              <th className={th}>{t("Что")}</th>
              <th className={th}>{t("Файл")}</th>
              <th className={th}>{t("Кто")}</th>
              <th className={th}>{t("Итоги")}</th>
              <th className={th} />
            </tr>
          </thead>
          <tbody>
            {runs.map((r) => (
              <tr key={r.id}>
                <td className={`${td} whitespace-nowrap`}>
                  {formatDate(new Date(r.at), locale, { day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit", timeZone: TIME_ZONE })}
                </td>
                <td className={td}>{t(kindLabels[r.kind])}</td>
                <td className={`${td} max-w-56 truncate text-ink-2`}>{r.fileName}</td>
                <td className={`${td} text-ink-2`}>{r.actor ?? "—"}</td>
                <td className={`${td} text-ink-2`}>
                  {r.kind === "Parts"
                    ? t("деталей {n}", { n: num(r.totals.products) })
                    : t("клиентов {c}, продаж {s}, сервис {r}, товаров {p}", { c: num(r.totals.clients), s: num(r.totals.sales), r: num(r.totals.repairs), p: num(r.totals.products) })}
                  {r.totals.errors + r.totals.duplicates + r.totals.unmatched > 0 && (
                    <span className="text-ink-3"> · {t("ошибок {e}, дублей {d}, не сопоставлено {u}", { e: r.totals.errors, d: r.totals.duplicates, u: r.totals.unmatched })}</span>
                  )}
                </td>
                <td className={`${td} text-right`}>
                  <button type="button" className={secondary} disabled={loading !== null} onClick={() => void show(r.id)}>
                    {loading === r.id && <Loader2 className="size-4 animate-spin" aria-hidden />} {t("Отчёт")}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <div className="px-4 pb-4">
        <ErrorNote text={error} />
      </div>
      <Sheet open={open !== null} onClose={() => setOpen(null)} title={t("Отчёт загрузки")} size="xl">
        {open && <SheetsImportReport result={open} />}
      </Sheet>
    </section>
  );
}

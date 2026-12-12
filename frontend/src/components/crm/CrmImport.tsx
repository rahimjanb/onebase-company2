"use client";

import { FileImport, ImportColumns, ImportErrors } from "@/components/procurement/FileImport";
import { useT } from "@/i18n/client";
import { importKindLabels, importReady, type ImportResult } from "@/lib/crm";

const hint =
  "Один файл со всеми листами: в Google Таблицах — «Файл → Скачать → Microsoft Excel». Листы узнаются по названию («Клиенты», «Оборудование у клиентов», «Сделки», «История», «Продажи», «Оплаты», «Запросы») или по заголовкам. Клиент ищется по ИНН, без ИНН — по названию: найден — заполняются только пустые поля. В продажах столбец «Оплачено» или «Долг» заводит оплату — долг сразу верный. Повторная загрузка того же файла ничего не задваивает. Незнакомые столбцы попадают в примечание.";

/** «Загрузить из таблицы» — руководитель продаж: проверка файла (что и куда попадёт), затем загрузка. */
export function CrmImportButton({ compact = false }: { compact?: boolean }) {
  return (
    <FileImport<ImportResult>
      endpoint="/bff/api/crm/import"
      label="Загрузить из таблицы"
      compact={compact}
      checkTitle="Проверка файла"
      doneTitle="Загрузка CRM"
      hint={hint}
      ready={importReady}
      report={(r) => <ImportReport result={r} />}
    />
  );
}

function ImportReport({ result }: { result: ImportResult }) {
  const t = useT();
  const verb = result.dryRun ? t("будет добавлено") : t("добавлено");
  return (
    <div className="space-y-4 text-sm">
      {result.parts.map((p) => (
        <section key={`${p.kind}-${p.sheet}`} className="space-y-2 rounded-xl border border-line p-3">
          <h3 className="font-semibold text-ink">
            {t(importKindLabels[p.kind])} <span className="font-normal text-ink-3">· {t("лист «{name}»", { name: p.sheet })}</span>
          </h3>
          <p className="text-ink-2">
            {t("Строк: {n}", { n: p.rows })} · {verb}: <b className="text-ink">{p.created}</b>
            {p.updated > 0 && <> · {result.dryRun ? t("будет дополнено") : t("дополнено")}: <b className="text-ink">{p.updated}</b></>}
            {p.skipped > 0 && <> · {t("уже есть: {n}", { n: p.skipped })}</>}
            {p.errors.length > 0 && <> · <span className="text-bad">{t("пропущено с ошибкой: {n}", { n: p.errors.length })}</span></>}
          </p>
          <ImportColumns columns={p.columns} />
          <ImportErrors errors={[...p.errors, ...p.warnings]} />
        </section>
      ))}
      {result.newClients > 0 && (
        <p className="text-ink-2">{t("Новых клиентов с листов оборудования, сделок и истории: {n}", { n: result.newClients })}</p>
      )}
      {result.newDictionary.length > 0 && (
        <section>
          <h3 className="mb-1.5 text-xs font-semibold text-ink-3">{t("Новые значения справочников")}</h3>
          <p className="text-ink-2">{result.newDictionary.map((d) => t(d)).join(" · ")}</p>
        </section>
      )}
      {result.unknownManagers.length > 0 && (
        <p className="rounded-xl bg-muted px-3 py-2 text-ink-2">
          {t("Менеджеры не найдены среди пользователей — записи останутся без менеджера: {names}", { names: result.unknownManagers.join(", ") })}
        </p>
      )}
      {result.ignoredSheets.length > 0 && (
        <p className="text-xs text-ink-3">{t("Листы не узнаны и пропущены: {names}", { names: result.ignoredSheets.join(", ") })}</p>
      )}
    </div>
  );
}

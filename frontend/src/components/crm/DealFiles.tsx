"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { FileText, Loader2, Paperclip, Trash2 } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { momentLabel } from "@/lib/crm";
import { DEAL_FILE_ACCEPT, MAX_DEAL_FILES, dealFileProblem, dealFilesPath, dealFileUrl, fileSizeLabel, type DealFileRow } from "@/lib/deal-files";
import { Panel } from "./CrmKit";

type T = ReturnType<typeof useT>;

const small = "inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-accent hover:bg-accent-soft disabled:opacity-50";

/** Файл — multipart, мимо JSON-обёртки bff (у неё Content-Type: application/json). Текст ошибки сервера — на языке интерфейса. */
async function sendFile(dealId: string, file: File, t: T): Promise<void> {
  const form = new FormData();
  form.append("file", file);
  let res: Response;
  try {
    res = await fetch(`/bff/api/${dealFilesPath(dealId)}`, { method: "POST", body: form });
  } catch {
    throw new Error(t("Нет связи с сервером OneBase — файл «{name}» не загрузился.", { name: file.name }));
  }
  if (res.ok) return;
  let message = t("Файл «{name}» не загрузился ({status}).", { name: file.name, status: res.status });
  try {
    const error = ((await res.json()) as { error?: string }).error;
    if (error) message = t(error);
  } catch {
    // не JSON
  }
  if (res.status === 413) message = t("Файл больше 5 МБ — сожмите скан или сохраните PDF меньшего размера.");
  if (res.status === 403) message = t("Недостаточно прав.");
  throw new Error(message);
}

/**
 * Файлы договора в карточке сделки: список со скачиванием — всем, кто видит сделку; прикрепить (PDF, Word, JPG, PNG до 5 МБ, до 10 файлов)
 * и удалить — менеджер сделки и руководитель продаж (canEdit). Размер и формат проверяются до отправки, содержимое — на сервере.
 */
export function DealFilesPanel({ dealId, canEdit }: { dealId: string; canEdit: boolean }) {
  const t = useT();
  const input = useRef<HTMLInputElement>(null);
  const [files, setFiles] = useState<DealFileRow[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setFiles(await bff<DealFileRow[]>(dealFilesPath(dealId)));
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setFiles((current) => current ?? []);
    }
  }, [dealId]);

  useEffect(() => {
    void load();
  }, [load]);

  const upload = async (list: FileList | null) => {
    const picked = Array.from(list ?? []);
    if (input.current) input.current.value = "";
    if (picked.length === 0) return;
    setError(null);
    for (const file of picked) {
      const problem = dealFileProblem(file);
      if (problem) {
        setError(`${file.name}: ${t(problem)}`);
        return;
      }
    }
    if ((files?.length ?? 0) + picked.length > MAX_DEAL_FILES) {
      setError(t("У сделки — не больше {n} файлов договора. Удалите лишние или выберите меньше.", { n: MAX_DEAL_FILES }));
      return;
    }
    setBusy(true);
    try {
      for (const file of picked) await sendFile(dealId, file, t);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      await load();
      setBusy(false);
    }
  };

  const remove = async (file: DealFileRow) => {
    if (!window.confirm(t("Удалить файл «{name}»?", { name: file.fileName }))) return;
    setBusy(true);
    setError(null);
    try {
      await bff<void>(`crm/deal-files/${file.id}`, { method: "DELETE" });
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      await load();
      setBusy(false);
    }
  };

  return (
    <Panel title="Файлы договора"
      action={canEdit ? (
        <>
          <input ref={input} type="file" accept={DEAL_FILE_ACCEPT} multiple hidden onChange={(e) => void upload(e.target.files)} />
          <button type="button" disabled={busy || files === null} onClick={() => input.current?.click()} className={small}>
            {busy ? <Loader2 className="size-3.5 animate-spin" aria-hidden /> : <Paperclip className="size-3.5" aria-hidden />} {t("Прикрепить")}
          </button>
        </>
      ) : undefined}>
      {error && <p role="alert" className="mb-2 rounded-lg bg-bad-soft px-3 py-2 text-sm text-bad">{error}</p>}
      {files === null ? (
        <p className="py-6 text-center text-sm text-ink-3">{t("Загрузка…")}</p>
      ) : files.length === 0 ? (
        <p className="py-6 text-center text-sm text-ink-3">
          {t(canEdit ? "Договор не прикреплён. «Прикрепить» — PDF, Word, JPG или PNG, до 5 МБ." : "Договор не прикреплён.")}
        </p>
      ) : (
        <ul className="divide-y divide-line">
          {files.map((f) => (
            <li key={f.id} className="flex items-center gap-3 py-2">
              <FileText className="size-4 shrink-0 text-ink-3" aria-hidden />
              <div className="min-w-0 flex-1">
                <a href={dealFileUrl(f.id)} download={f.fileName} className="block truncate text-sm font-medium text-accent hover:underline">
                  {f.fileName}
                </a>
                <p className="text-xs text-ink-3">{[t(fileSizeLabel(f.sizeBytes)), f.uploadedBy, momentLabel(f.uploadedAt)].filter(Boolean).join(" · ")}</p>
              </div>
              {canEdit && (
                <button type="button" disabled={busy} onClick={() => void remove(f)} aria-label={t("Удалить файл «{name}»", { name: f.fileName })}
                  className="rounded-md p-1.5 text-ink-3 hover:bg-bad-soft hover:text-bad disabled:opacity-50">
                  <Trash2 className="size-4" aria-hidden />
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      {canEdit && files !== null && files.length > 0 && (
        <p className="mt-2 text-xs text-ink-3">{t("PDF, Word, JPG или PNG, до 5 МБ, не больше {n} файлов.", { n: MAX_DEAL_FILES })}</p>
      )}
    </Panel>
  );
}

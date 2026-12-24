/**
 * Файлы договора сделки CRM (/api/crm/deals/{id}/files): тип строки, ограничения (как на сервере — CrmService.DealFiles), проверка файла до
 * загрузки, подписи размера и адреса. Без зависимостей от «@/…»: модуль проверяется node --test (src/lib/deal-files.test.mjs).
 */

export type DealFileRow = { id: string; fileName: string; sizeBytes: number; uploadedBy: string | null; uploadedAt: string };

/** Файл договора — до 5 МБ. */
export const MAX_DEAL_FILE_BYTES = 5 * 1024 * 1024;

/** Файлов договора у сделки — до 10. */
export const MAX_DEAL_FILES = 10;

export const DEAL_FILE_EXTENSIONS = [".pdf", ".doc", ".docx", ".jpg", ".jpeg", ".png"] as const;

/** Для поля выбора файла: те же форматы, что принимает сервер. */
export const DEAL_FILE_ACCEPT = DEAL_FILE_EXTENSIONS.join(",");

/** Ошибка, которую покажет форма до загрузки (ключ словаря), или null — файл можно отправлять. Содержимое проверит сервер. */
export function dealFileProblem(file: { name: string; size: number }): string | null {
  const dot = file.name.lastIndexOf(".");
  const ext = dot >= 0 ? file.name.slice(dot).toLowerCase() : "";
  if (!(DEAL_FILE_EXTENSIONS as readonly string[]).includes(ext)) return "Договор — PDF, Word (DOC, DOCX) или фото (JPG, PNG).";
  if (file.size === 0) return "Файл пустой.";
  if (file.size > MAX_DEAL_FILE_BYTES) return "Файл больше 5 МБ — сожмите скан или сохраните PDF меньшего размера.";
  return null;
}

/** Размер файла: «850 КБ», «1,2 МБ»; меньше килобайта — «1 КБ». */
export function fileSizeLabel(bytes: number): string {
  if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} КБ`;
  const mb = Math.round((bytes / (1024 * 1024)) * 10) / 10;
  return `${mb.toLocaleString("ru-RU")} МБ`;
}

/** Скачать файл договора (через BFF — с cookie входа). */
export const dealFileUrl = (fileId: string) => `/bff/api/crm/deal-files/${fileId}`;

export const dealFilesPath = (dealId: string) => `crm/deals/${dealId}/files`;

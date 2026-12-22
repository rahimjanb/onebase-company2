"use client";

import { useState } from "react";
import { FileSpreadsheet, Loader2 } from "lucide-react";
import { showTaskToast } from "@/components/tasks/TaskToast";
import { tNow, useT } from "@/i18n/client";
import { waybillFileName, waybillPath } from "@/lib/crm-sale";

/**
 * Скачать накладную по продаже (Excel, бланк «Накладной лист»): реквизиты поставщика — из «CRM → Настройки КП», покупателя — из карточки
 * клиента и 1С. Ошибка сервера (продажа отменена, не найдена, нет прав) — исключением с переведённым текстом.
 */
export async function downloadWaybill(saleDocumentId: string, number: string): Promise<void> {
  const response = await fetch(waybillPath(saleDocumentId, number));
  if (!response.ok) {
    const text = await response.text();
    let error = text;
    try {
      const json = JSON.parse(text);
      error = json.error ?? json.detail ?? json.title ?? text;
    } catch {
      // не JSON
    }
    throw new Error(response.status === 403 ? tNow("Недостаточно прав.") : error ? tNow(error) : tNow("Ошибка {status}", { status: response.status }));
  }

  const url = URL.createObjectURL(await response.blob());
  const a = Object.assign(document.createElement("a"), { href: url, download: waybillFileName(number) });
  document.body.append(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
}

/** Скачать накладную, ошибку — сообщением внизу экрана (для кнопок вне формы: журнал, сообщение после сохранения). */
export async function downloadWaybillOrToast(saleDocumentId: string, number: string): Promise<void> {
  try {
    await downloadWaybill(saleDocumentId, number);
  } catch (e) {
    showTaskToast({ tone: "error", text: e instanceof Error ? e.message : String(e) });
  }
}

/**
 * Кнопка «Накладная» по продаже: icon — значок в строке журнала (подпись — для экранного диктора и подсказки), иначе — кнопка с текстом.
 * Пока файл готовится — крутилка, повторное нажатие не срабатывает.
 */
export function WaybillButton({ saleDocumentId, number, icon = false, className = "" }: { saleDocumentId: string; number: string; icon?: boolean; className?: string }) {
  const t = useT();
  const [busy, setBusy] = useState(false);
  const label = t("Скачать накладную {number}", { number });
  const onClick = async () => {
    if (busy) return;
    setBusy(true);
    try {
      await downloadWaybillOrToast(saleDocumentId, number);
    } finally {
      setBusy(false);
    }
  };
  const Icon = busy ? Loader2 : FileSpreadsheet;
  if (icon) {
    return (
      <button type="button" onClick={onClick} aria-busy={busy} aria-label={label} title={label} className={`text-ink-3 hover:text-accent ${className}`}>
        <Icon className={`size-4 ${busy ? "animate-spin" : ""}`} aria-hidden />
      </button>
    );
  }
  return (
    <button type="button" onClick={onClick} aria-busy={busy} title={label}
      className={`inline-flex h-9 items-center gap-1.5 rounded-lg border border-line bg-surface px-3 text-[13px] font-medium text-ink hover:bg-muted ${className}`}>
      <Icon className={`size-4 ${busy ? "animate-spin" : ""}`} aria-hidden />
      {t("Накладная")}
    </button>
  );
}

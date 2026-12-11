"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import { RefreshCw } from "lucide-react";
import { useT } from "@/i18n/client";
import { progressShort, progressText } from "@/lib/integrations";
import { CancelSyncButton } from "./CancelSyncButton";
import { dateTime } from "@/lib/sales/format";
import type { SyncStatus } from "@/lib/sales/types";

const IDLE_POLL_MS = 60_000;
const RUNNING_POLL_MS = 3_000;

/**
 * Свежесть копии Linko — время последней успешной синхронизации. Отчётный день вторички («данные по ДД.ММ») — отдельный чип
 * в шапке страницы (SalesFrame): это день данных (сегодня — на время этой загрузки), а не сам момент загрузки.
 */
function DataChip({ status }: { status: SyncStatus }) {
  const t = useT();
  if (!status.configured) {
    return (
      <Link href="/settings/integrations/sales/linko" className="rounded-full bg-warn-soft px-3 py-1 text-xs font-medium text-warn hover:underline">
        {t("Linko не настроен — подключить")}
      </Link>
    );
  }
  if (status.hasErrors) {
    return (
      <span className="rounded-full bg-warn-soft px-3 py-1 text-xs font-medium text-warn" title={t("Последняя синхронизация с Linko завершилась с ошибкой — подробности в «Настройках»")}>
        {t("Синхронизация с ошибкой · загружено {date}", { date: dateTime(status.dataAsOf) })}
      </span>
    );
  }
  return (
    <span className="text-xs tabular-nums text-ink-3" title={t("Последняя успешная загрузка данных из Linko")}>
      {t("загружено из Linko {date}", { date: dateTime(status.dataAsOf) })}
    </span>
  );
}

/**
 * Коротко для макетов в палитре ТЗ («График отгрузок»): точка статуса и «Linko · 04.12, 22:14» — зелёная, если последняя синхронизация
 * прошла без ошибок, оранжевая — с ошибкой (подробность — в подсказке).
 */
function DataDot({ status }: { status: SyncStatus }) {
  const t = useT();
  const at = status.dataAsOf
    ? new Date(status.dataAsOf).toLocaleString("ru-RU", { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit" })
    : "—";
  return (
    <span
      className="inline-flex items-center gap-2 whitespace-nowrap text-[13px] tabular-nums text-ink-3"
      title={status.hasErrors ? t("Последняя синхронизация с Linko завершилась с ошибкой — подробности в «Настройках»") : t("Последняя успешная загрузка данных из Linko")}
    >
      <span aria-hidden className={`size-2 rounded-full ${status.hasErrors ? "bg-warn" : "bg-ok"}`} />
      {t("Linko · {date}", { date: at })}
    </span>
  );
}

/**
 * Чип свежести данных и кнопка «Обновить». Статус опрашивается раз в минуту (во время загрузки — каждые 3 с):
 * когда фоновая синхронизация принесла новые данные, страница перечитывается сама, без перезагрузки.
 * variant: compact — точка «Linko · время» и «Обновить» (макеты в палитре ТЗ), icon — то же с кнопкой-иконкой (телефон).
 */
export function SyncControls({ initial, variant = "default" }: { initial: SyncStatus; variant?: "default" | "compact" | "icon" }) {
  const t = useT();
  const router = useRouter();
  const [status, setStatus] = useState(initial);
  const [error, setError] = useState<string | null>(null);
  const seen = useRef(initial.dataAsOf);

  useEffect(() => {
    const timer = setInterval(
      async () => {
        const next = await fetch("/bff/api/sales/status").then((r) => (r.ok ? (r.json() as Promise<SyncStatus>) : null)).catch(() => null);
        if (!next) return;
        setStatus(next);
        if (!next.isRunning && next.dataAsOf !== seen.current) {
          seen.current = next.dataAsOf;
          router.refresh(); // пришли новые данные — перечитать страницу
        }
      },
      status.isRunning ? RUNNING_POLL_MS : IDLE_POLL_MS,
    );
    return () => clearInterval(timer);
  }, [status.isRunning, router]);

  const start = async () => {
    setError(null);
    const response = await fetch("/bff/api/sales/sync", { method: "POST" });
    if (response.status === 403) return setError(t("Нет прав на обновление"));
    if (!response.ok && response.status !== 409) return setError(t("Не удалось запустить обновление"));
    setStatus((s) => ({ ...s, isRunning: true }));
  };

  // Шаг синхронизации («Справочники», «История») приходит с сервера по-русски — переводится по словарю.
  const progress = status.progress && { ...status.progress, phase: t(status.progress.phase) };

  if (variant !== "default" && status.configured) {
    return (
      <span className={`inline-flex items-center ${variant === "icon" ? "gap-2" : "gap-3"}`}>
        <DataDot status={status} />
        {error && <span className="text-xs text-bad">{error}</span>}
        <button
          type="button"
          onClick={start}
          disabled={status.isRunning}
          title={status.isRunning ? progressText(progress, t) : t("Загрузить свежие данные из Linko")}
          aria-label={variant === "icon" ? (status.isRunning ? t("Обновляется") : t("Обновить")) : undefined}
          className={`inline-flex h-10 items-center justify-center gap-2 rounded-[10px] border border-line bg-surface text-[13px] font-semibold text-ink hover:bg-muted disabled:opacity-60 ${variant === "icon" ? "w-10" : "px-4"}`}
        >
          <RefreshCw className={`size-4 ${status.isRunning ? "animate-spin" : ""}`} />
          {variant === "compact" && (status.isRunning ? t("Обновляется") : t("Обновить"))}
        </button>
      </span>
    );
  }

  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      <DataChip status={status} />
      {status.configured && (
        <>
          {status.isRunning && (
            <span className="max-w-64 truncate text-xs tabular-nums text-ink-2" title={progressText(progress, t)}>
              {progressShort(status.progress, t)}
            </span>
          )}
          {error && <span className="text-xs text-bad">{error}</span>}
          <button
            type="button"
            onClick={start}
            disabled={status.isRunning}
            title={t("Загрузить свежие данные из Linko")}
            className="inline-flex h-8 items-center gap-1.5 rounded-lg border border-line bg-surface px-3 text-xs font-medium text-ink hover:bg-muted disabled:opacity-60 max-lg:h-10 max-lg:text-sm"
          >
            <RefreshCw className={`size-3.5 ${status.isRunning ? "animate-spin" : ""}`} />
            {status.isRunning ? t("Обновляется") : t("Обновить")}
          </button>
          {status.isRunning && (
            <CancelSyncButton
              size="sm"
              cancelling={status.isCancelling}
              onCancelled={() => setStatus((s) => ({ ...s, isCancelling: true }))}
            />
          )}
        </>
      )}
    </span>
  );
}

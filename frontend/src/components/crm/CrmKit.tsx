"use client";

import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Loader2 } from "lucide-react";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import {
  clientStatusLabels,
  clientStatusTone,
  options,
  stageLabels,
  stageTone,
  type ClientRow,
  type ClientStatus,
  type DealStage,
  type DictionaryKind,
  type FormData,
  type Page,
  type Ref,
} from "@/lib/crm";

export const input =
  "h-10 w-full rounded-lg border border-line bg-surface px-3 text-sm text-ink placeholder:text-ink-3 focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/20 disabled:opacity-60";
export const area =
  "min-h-20 w-full rounded-lg border border-line bg-surface px-3 py-2 text-sm text-ink placeholder:text-ink-3 focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/20";
export const primary = "inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-3.5 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50";
export const secondary = "inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50";
export const danger = "inline-flex h-9 items-center gap-2 rounded-lg border border-bad/40 bg-surface px-3 text-sm font-medium text-bad hover:bg-bad-soft disabled:opacity-50";
export const card = "rounded-xl border border-line bg-surface";
export const th = "whitespace-nowrap border-b border-line px-3 py-2 text-left text-xs font-semibold text-ink-3";
export const td = "border-b border-line/60 px-3 py-2 align-top text-sm";

/** Подпись и поле формы. */
export function Field({ label, children, wide = false, hint }: { label: string; children: React.ReactNode; wide?: boolean; hint?: string }) {
  const t = useT();
  return (
    <label className={`block ${wide ? "sm:col-span-2" : ""}`}>
      <span className="mb-1 block text-xs font-medium text-ink-2">{t(label)}</span>
      {children}
      {hint && <span className="mt-1 block text-xs text-ink-3">{t(hint)}</span>}
    </label>
  );
}

/** Выбор значения справочника CRM (активные и уже выбранное). */
export function DictSelect({
  form,
  kind,
  value,
  onChange,
  empty = "Не выбрано",
}: {
  form: Pick<FormData, "dictionary">;
  kind: DictionaryKind;
  value: string | null;
  onChange: (value: string | null) => void;
  empty?: string;
}) {
  const t = useT();
  return (
    <select value={value ?? ""} onChange={(e) => onChange(e.target.value || null)} className={input}>
      <option value="">{t(empty)}</option>
      {options(form, kind, value).map((d) => (
        <option key={d.id} value={d.id}>
          {d.name}
          {d.isActive ? "" : ` (${t("отключено")})`}
        </option>
      ))}
    </select>
  );
}

/**
 * Выбор клиента с поиском на сервере (название, ИНН, телефон, контакт): клиентов после загрузки из таблицы может быть больше, чем уместится
 * в выпадающий список. Пусто — первые по алфавиту.
 */
export function ClientPicker({ value, onChange }: { value: Ref | null; onChange: (client: Ref | null) => void }) {
  const t = useT();
  const [query, setQuery] = useState("");
  const [found, setFound] = useState<Ref[] | null>(null);
  useEffect(() => {
    if (value) return;
    let stale = false;
    const timer = setTimeout(() => {
      bff<Page<ClientRow>>(`crm/clients?${new URLSearchParams({ q: query.trim(), pageSize: "20" })}`)
        .then((page) => !stale && setFound(page.items.map((c) => ({ id: c.id, name: c.name }))))
        .catch(() => !stale && setFound([]));
    }, 250);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  }, [query, value]);
  if (value) {
    return (
      <div className="flex items-center gap-2">
        <div className={`${input} flex items-center truncate`}>{value.name}</div>
        <button type="button" onClick={() => onChange(null)} className={secondary}>
          {t("Другой")}
        </button>
      </div>
    );
  }
  return (
    <div className="space-y-1.5">
      <input value={query} onChange={(e) => setQuery(e.target.value)} className={input} placeholder={t("Название, ИНН или телефон")} />
      <ul className="max-h-56 overflow-y-auto rounded-lg border border-line">
        {found === null ? (
          <li className="flex items-center gap-2 px-3 py-2 text-sm text-ink-3">
            <Loader2 className="size-3.5 animate-spin" aria-hidden /> {t("Поиск…")}
          </li>
        ) : found.length === 0 ? (
          <li className="px-3 py-2 text-sm text-ink-3">{t("Клиент не найден")}</li>
        ) : (
          found.map((c) => (
            <li key={c.id}>
              <button type="button" onClick={() => onChange(c)} className="block w-full px-3 py-2 text-left text-sm text-ink hover:bg-muted">
                {c.name}
              </button>
            </li>
          ))
        )}
      </ul>
    </div>
  );
}

export function ManagerSelect({ managers, value, onChange, disabled }: { managers: Ref[]; value: string | null; onChange: (v: string | null) => void; disabled?: boolean }) {
  const t = useT();
  return (
    <select value={value ?? ""} onChange={(e) => onChange(e.target.value || null)} className={input} disabled={disabled}>
      <option value="">{t("Без менеджера")}</option>
      {managers.map((m) => (
        <option key={m.id} value={m.id}>
          {m.name}
        </option>
      ))}
    </select>
  );
}

export function StatusBadge({ status }: { status: ClientStatus }) {
  const t = useT();
  return <span className={`inline-flex rounded-full px-2 py-0.5 text-xs font-medium ${clientStatusTone[status]}`}>{t(clientStatusLabels[status])}</span>;
}

export function StageBadge({ stage }: { stage: DealStage }) {
  const t = useT();
  return <span className={`inline-flex whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${stageTone(stage)}`}>{t(stageLabels[stage])}</span>;
}

/**
 * Запрос изменения: ошибка сервера — текстом в форме, успех — обновление данных страницы (router.refresh) и onDone.
 * Возвращает [run, busy, error, setError].
 */
export function useCrmAction() {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const run = async <T,>(path: string, init: RequestInit, onDone?: (result: T) => void) => {
    setBusy(true);
    setError(null);
    try {
      const result = await bff<T>(path, init);
      router.refresh();
      onDone?.(result);
      return true;
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      return false;
    } finally {
      setBusy(false);
    }
  };
  return [run, busy, error, setError] as const;
}

export const json = (method: string, body?: unknown): RequestInit => ({ method, body: body === undefined ? undefined : JSON.stringify(body) });

/** Кнопки формы в подвале Sheet: «Сохранить» и «Отмена», ошибка — над ними. */
export function FormFooter({ busy, error, onCancel, label = "Сохранить", extra }: { busy: boolean; error: string | null; onCancel: () => void; label?: string; extra?: React.ReactNode }) {
  const t = useT();
  return (
    <div className="space-y-3">
      <ErrorNote text={error} />
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div>{extra}</div>
        <div className="flex gap-2">
          <button type="button" onClick={onCancel} className={secondary}>
            {t("Отмена")}
          </button>
          <button type="submit" form="crm-form" disabled={busy} className={primary}>
            {busy && <Loader2 className="size-4 animate-spin" aria-hidden />}
            {t(label)}
          </button>
        </div>
      </div>
    </div>
  );
}

/** Пустое значение формы — null (сервер так понимает «не указано»). */
export const orNull = (value: string) => (value.trim() === "" ? null : value.trim());

/**
 * Число из поля формы: пробелы — разряды («1 200 000»), «1.200.000» — тоже разряды, запятая — дробная часть («1200,50»); пусто и не число —
 * null. Чтобы не число не ушло на сервер как «не указано», форма сначала проверяет поля через notNumber.
 */
export const numOrNull = (value: string) => {
  let text = value.replace(/[\s\u00a0\u202f]/g, "");
  if (text === "") return null;
  if (/^-?\d{1,3}(\.\d{3}){2,}(,\d+)?$/.test(text) || /^-?\d{1,3}(\.\d{3})+,\d+$/.test(text)) text = text.replace(/\./g, "");
  text = text.replace(",", ".");
  const n = Number(text);
  return Number.isFinite(n) ? n : null;
};

/** Первое поле формы, где введено не число: его подпись — для ошибки «… — не число»; всё в порядке — null. */
export const notNumber = (fields: [label: string, value: string][]) => fields.find(([, value]) => value.trim() !== "" && numOrNull(value) === null)?.[0] ?? null;

/** Карточка-блок со заголовком и действием справа. */
export function Panel({ title, action, children, className = "" }: { title: string; action?: React.ReactNode; children: React.ReactNode; className?: string }) {
  const t = useT();
  return (
    <section className={`${card} ${className}`}>
      <header className="flex items-center justify-between gap-2 border-b border-line px-4 py-3">
        <h2 className="text-sm font-semibold text-ink">{t(title)}</h2>
        {action}
      </header>
      <div className="p-4">{children}</div>
    </section>
  );
}

export function Empty({ text }: { text: string }) {
  const t = useT();
  return <p className="py-6 text-center text-sm text-ink-3">{t(text)}</p>;
}

/** Строка «подпись — значение» в карточке. */
export function Info({ label, children }: { label: string; children: React.ReactNode }) {
  const t = useT();
  return (
    <div className="flex gap-3 py-1.5 text-sm">
      <dt className="w-40 shrink-0 text-ink-3">{t(label)}</dt>
      <dd className="min-w-0 flex-1 break-words text-ink">{children ?? "—"}</dd>
    </div>
  );
}

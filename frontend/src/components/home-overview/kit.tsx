"use client";

import Link from "next/link";
import { useCallback, useEffect, useState, type CSSProperties, type ReactNode } from "react";
import { ArrowRight, ArrowUpRight, CloudOff, RotateCw, type LucideIcon } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { initials } from "@/lib/crm-overview";
import { changeChip, shortAmount, type Units } from "@/lib/home-overview";
import styles from "./home.module.css";

// Общие части главной «Обзор»: загрузка блока, карточка, заголовок раздела, заготовка, пусто, ошибка, плашка сравнения, аватар.

export const focusRing = "outline-none focus-visible:ring-2 focus-visible:ring-accent focus-visible:ring-offset-2 focus-visible:ring-offset-[var(--ov-bg)]";
export const insetRing = "outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-accent";
export const secondaryButton = `inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3.5 text-[13px] font-medium text-ink hover:bg-muted ${focusRing}`;
export const linkText = "text-[13px] font-medium text-[var(--ov-link)]";

/** Карточка: радиус 12 (на телефоне 14), рамка, без тени. */
export const card = "min-w-0 rounded-[14px] border border-line bg-surface md:rounded-xl";

// ---------- Данные блока ----------

export type BlockState<T> = { data: T | undefined; error: string | null; loading: boolean; retry: () => void };

/**
 * Данные одного блока: свой запрос (страница не ждёт самый медленный раздел), повтор только этого блока, тихое обновление по tick (раз в пять
 * минут, без перезагрузки). Пока данные есть — обновление их не прячет; не ответил при обновлении — остаются прежние. path = null — блока нет.
 * empty — значение для пустого ответа (204: например, сводки пульса за сегодня ещё нет).
 */
export function useBlock<T>(path: string | null, tick: number, empty?: T): BlockState<T> {
  const [state, setState] = useState<{ data: T | undefined; error: string | null; loading: boolean }>({ data: undefined, error: null, loading: path !== null });
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    if (!path) return;
    let alive = true;
    const controller = new AbortController();
    bff<T | undefined>(path, { signal: controller.signal }).then(
      (response) => {
        if (!alive) return;
        const data = response ?? empty;
        setState(data === undefined ? { data: undefined, error: "empty", loading: false } : { data, error: null, loading: false });
      },
      (e: unknown) => {
        if (!alive) return;
        const message = e instanceof Error ? e.message : String(e);
        setState((s) => (s.data !== undefined ? { ...s, loading: false } : { data: undefined, error: message, loading: false }));
      },
    );
    return () => {
      alive = false;
      controller.abort();
    };
    // empty — постоянное значение модуля: в зависимостях не нужен.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [path, tick, attempt]);

  const retry = useCallback(() => {
    setState({ data: undefined, error: null, loading: true });
    setAttempt((a) => a + 1);
  }, []);
  return { ...state, retry };
}

/** Подписи единиц на языке интерфейса для коротких сумм. */
export function useUnits(): Units {
  const t = useT();
  return { bn: t("млрд"), mn: t("млн"), k: t("тыс.") };
}

/** Короткая сумма с подписями на языке интерфейса. */
export function useShort() {
  const units = useUnits();
  return (value: number, mobile = false) => shortAmount(value, mobile, units);
}

// ---------- Разметка ----------

/** Заголовок раздела (4–9): 18/600, справа — серый ярлык («Финансы · 1С»). */
export function SectionHeading({ title, tag, id }: { title: string; tag?: string; id: string }) {
  return (
    <div className="flex items-center gap-2.5 pt-2">
      <h2 id={id} className="text-[18px] font-semibold tracking-[-0.2px] text-ink">
        {title}
      </h2>
      {tag && <span className="rounded-md bg-muted px-2 py-0.5 text-xs font-medium text-ink-3">{tag}</span>}
    </div>
  );
}

/** Ссылка «Раздел →» в шапке карточки. */
export function MoreLink({ href, children, label }: { href: string; children: ReactNode; label?: string }) {
  return (
    <Link href={href} aria-label={label} className={`inline-flex shrink-0 items-center gap-1 rounded ${linkText} hover:underline ${focusRing}`}>
      {children}
      <ArrowRight className="size-3.5" aria-hidden />
    </Link>
  );
}

/** Карточка блока: название 14,5/600, подпись 12 серым, справа — ссылка на раздел; содержимое тянется на всю высоту ряда. */
export function Card({
  title,
  meta,
  action,
  children,
  className = "",
  bodyClass = "",
  labelledBy,
  style,
}: {
  title: ReactNode;
  meta?: ReactNode;
  action?: ReactNode;
  children: ReactNode;
  className?: string;
  bodyClass?: string;
  labelledBy: string;
  style?: CSSProperties;
}) {
  return (
    <section aria-labelledby={labelledBy} className={`${card} flex flex-col overflow-hidden ${className}`} style={style}>
      <header className="flex items-start gap-3 px-5 pb-3 pt-4">
        <div className="min-w-0 flex-1">
          <h3 id={labelledBy} className="text-[14.5px] font-semibold leading-5 text-ink">
            {title}
          </h3>
          {meta && <p className="mt-0.5 text-xs leading-4 text-ink-3">{meta}</p>}
        </div>
        {action}
      </header>
      <div className={`flex min-h-0 flex-1 flex-col ${bodyClass}`}>{children}</div>
    </section>
  );
}

/** KPI: иконка, название, стрелка в раздел; значение 24/600 с единицей 12; строки «подпись — число»; плашка сравнения. */
export function KpiCard({
  icon: Icon,
  title,
  href,
  value,
  unit,
  rows,
  foot,
  children,
  mobile = false,
}: {
  icon: LucideIcon;
  title: string;
  href: string;
  value: ReactNode;
  unit?: string;
  rows?: { label: ReactNode; value: ReactNode; tone?: string }[];
  foot?: ReactNode;
  children?: ReactNode;
  /** Телефон: подпись строки — над числом (карточка в полэкрана). */
  mobile?: boolean;
}) {
  const t = useT();
  return (
    <Link href={href} className={`${card} @container group flex flex-col p-4 transition-colors hover:border-line-strong md:p-5 ${focusRing}`}>
      <span className="flex items-center gap-2">
        <span className="grid size-7 shrink-0 place-items-center rounded-lg bg-muted text-ink-2">
          <Icon className="size-4" aria-hidden />
        </span>
        <span className="line-clamp-2 min-w-0 flex-1 text-[13px] font-medium leading-4 text-ink-2">{title}</span>
        <ArrowUpRight className="size-4 shrink-0 text-ink-3 group-hover:text-[var(--ov-link)]" aria-label={t("Открыть раздел")} />
      </span>
      <span className="mt-3 flex items-baseline gap-1.5">
        <span className="text-[24px] font-semibold leading-8 tracking-[-0.4px] text-ink max-md:text-[21px]">{value}</span>
        {unit && <span className="text-xs text-ink-3">{unit}</span>}
      </span>
      {children}
      {rows && rows.length > 0 && (
        <span className="mt-3 flex flex-col gap-1.5">
          {rows.map((r, i) =>
            mobile ? (
              <span key={i} className="flex flex-col text-[12.5px] leading-4">
                <span className="text-ink-3">{r.label}</span>
                <span className={`font-medium ${r.tone ?? "text-ink"}`}>{r.value}</span>
              </span>
            ) : (
              // Узкая карточка (пять в ряд) — подпись над числом, шире — «подпись — число» в строку.
              <span key={i} className="flex flex-col text-[12.5px] leading-4 @min-[230px]:flex-row @min-[230px]:items-baseline @min-[230px]:justify-between @min-[230px]:gap-3">
                <span className="min-w-0 text-ink-3 @min-[230px]:truncate">{r.label}</span>
                <span className={`shrink-0 font-medium ${r.tone ?? "text-ink"}`}>{r.value}</span>
              </span>
            ),
          )}
        </span>
      )}
      {foot && <span className="mt-auto flex flex-wrap items-center gap-2 pt-3">{foot}</span>}
    </Link>
  );
}

/** Плашка «▲ 6% к ноябрю»: цвет — хорошо/плохо по смыслу показателя; без данных — ничего. */
export function ChangeChip({ change, upIsGood, month }: { change: number | null | undefined; upIsGood: boolean; month: string }) {
  const t = useT();
  const chip = changeChip(change, upIsGood);
  if (!chip) return null;
  const tone = chip.tone === "good" ? "bg-[var(--home-ok-soft)] text-[var(--ov-ok-ink)]" : chip.tone === "bad" ? "bg-[var(--home-bad-soft)] text-[var(--ov-bad-ink)]" : "bg-muted text-ink-2";
  const arrow = chip.arrow === "up" ? "▲" : chip.arrow === "down" ? "▼" : "•";
  return (
    <span className={`inline-flex items-center gap-1 rounded-md px-1.5 py-0.5 text-[11.5px] font-medium ${tone}`}>
      <span aria-hidden>{arrow}</span>
      <span className="sr-only">{chip.arrow === "up" ? t("рост") : chip.arrow === "down" ? t("снижение") : ""}</span>
      {t("{v} к {month}", { v: chip.value, month })}
    </span>
  );
}

/** Плашка заготовки (цвет #F0EEEA). */
export function Sk({ className = "", style }: { className?: string; style?: CSSProperties }) {
  return <span aria-hidden className={`${styles.sk} ${className}`} style={style} />;
}

/** Заготовка карточки: шапка и строки той же высоты, что у блока. */
export function SkeletonCard({ rows = 4, className = "", tall = false }: { rows?: number; className?: string; tall?: boolean }) {
  const t = useT();
  return (
    <div role="status" aria-label={t("Загрузка")} className={`${card} flex flex-col gap-3 p-5 ${tall ? "min-h-[260px]" : "min-h-[160px]"} ${className}`}>
      <Sk className="h-4 w-40" />
      <Sk className="h-3 w-24" />
      <div className="mt-2 flex flex-1 flex-col justify-between gap-3">
        {Array.from({ length: rows }, (_, i) => (
          <Sk key={i} className="h-3.5" style={{ width: `${88 - ((i * 17) % 40)}%` }} />
        ))}
      </div>
    </div>
  );
}

/** Пусто: иконка в сером квадрате, короткая фраза, вторичная кнопка. */
export function BlockEmpty({ icon: Icon, text, action }: { icon: LucideIcon; text: string; action?: { label: string; href: string } }) {
  return (
    <div className="flex flex-1 flex-col items-center justify-center gap-3 px-5 py-8 text-center">
      <span className="grid size-10 place-items-center rounded-xl bg-muted text-ink-3">
        <Icon className="size-5" aria-hidden />
      </span>
      <p className="max-w-[280px] text-[13px] text-ink-2">{text}</p>
      {action && (
        <Link href={action.href} className={secondaryButton}>
          {action.label}
        </Link>
      )}
    </div>
  );
}

/** Ошибка блока: раздел не ответил — остальные данные актуальны; «Повторить» запрашивает только этот блок. */
export function BlockError({ section, onRetry, className = "" }: { section: string; onRetry: () => void; className?: string }) {
  const t = useT();
  return (
    <div role="alert" className={`${card} flex min-h-[160px] flex-col items-center justify-center gap-2 px-5 py-6 text-center ${className}`}>
      <span className="grid size-10 place-items-center rounded-xl bg-[var(--home-bad-soft)] text-[var(--home-bad)]">
        <CloudOff className="size-5" aria-hidden />
      </span>
      <p className="text-[14px] font-semibold text-ink">{t("Не удалось загрузить")}</p>
      <p className="max-w-[300px] text-[12.5px] text-ink-2">{t("Раздел «{name}» не ответил. Остальные данные актуальны.", { name: t(section) })}</p>
      <button type="button" onClick={onRetry} className={`${secondaryButton} mt-1`}>
        <RotateCw className="size-3.5" aria-hidden />
        {t("Повторить")}
      </button>
    </div>
  );
}

/**
 * Блок по состоянию запроса: заготовка, ошибка с повтором или содержимое. render может вернуть null — блока нет (например, 1С не подключена).
 */
export function Block<T>({
  state,
  section,
  skeleton,
  className,
  children,
}: {
  state: BlockState<T>;
  section: string;
  skeleton: ReactNode;
  className?: string;
  children: (data: T) => ReactNode;
}) {
  if (state.data !== undefined) return <>{children(state.data)}</>;
  if (state.error) return <BlockError section={section} onRetry={state.retry} className={className} />;
  return <>{skeleton}</>;
}

/** Аватар с инициалами. */
export function Avatar({ name, size = 28, tone = "bg-accent-soft text-[var(--ov-link)]" }: { name: string; size?: number; tone?: string }) {
  return (
    <span aria-hidden className={`grid shrink-0 place-items-center rounded-full text-[11px] font-semibold ${tone}`} style={{ width: size, height: size }}>
      {initials(name)}
    </span>
  );
}

/** Полоса: фон дорожки и заполнение; aria-label — с числом. */
export function Bar({ width, color, label, className = "h-2", children }: { width: number; color: string; label?: string; className?: string; children?: ReactNode }) {
  return (
    <span role={label ? "img" : undefined} aria-label={label} aria-hidden={label ? undefined : true} className={`relative block overflow-hidden rounded-full bg-[var(--ov-track)] ${className}`}>
      <span className="block h-full rounded-full" style={{ width: `${width}%`, background: color }} />
      {children}
    </span>
  );
}

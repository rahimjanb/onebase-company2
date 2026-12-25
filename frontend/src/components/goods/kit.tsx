"use client";

import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useRef, useState, useTransition, type ReactNode } from "react";
import { ChevronDown, ChevronLeft, ChevronRight, Info, RotateCw, Search, SearchX, TriangleAlert, type LucideIcon } from "lucide-react";
import { useT } from "@/i18n/client";
import type { T } from "@/i18n/core";
import { ONEC_SETTINGS } from "@/lib/finance";
import { dateLabel, todayIso } from "@/lib/crm";
import { plural } from "@/lib/format";
import { COVER_MAX, coverBar, coverTone, fileStockStale, freshness, grouped, pageList, type GoodsFileStock, type GoodsStatus, type Tone } from "@/lib/goods";
import styles from "./goods.module.css";

/*
 * Общие части экранов «Товары → Остатки» и «Товары → План закупок» (ТЗ редизайна): рамка с палитрой, шапка страницы, плашка свежести 1С,
 * показатели, полоса «Хватит на», отборы в адресе, состояния (нет 1С, ничего не найдено, ошибка), переключатель страниц. Только содержимое
 * под верхней строкой модуля: её разметка и стили не меняются.
 */

export const focusRing = "outline-none focus-visible:ring-2 focus-visible:ring-accent focus-visible:ring-offset-2 focus-visible:ring-offset-[var(--gd-bg)]";
export const card = "rounded-[14px] border border-line bg-surface lg:rounded-xl";
export const secondaryButton = `inline-flex h-9 shrink-0 items-center justify-center gap-2 rounded-[10px] border border-line bg-surface px-3.5 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50 ${focusRing}`;
export const primaryButton = `inline-flex h-9 shrink-0 items-center justify-center gap-2 rounded-[10px] bg-accent px-3.5 text-sm font-semibold text-white hover:bg-[var(--gd-accent-hover)] disabled:opacity-50 ${focusRing}`;
export const linkClass = `rounded text-[var(--gd-link)] hover:underline ${focusRing}`;
export const rail = styles.rail;

/** Плашка-заготовка на время загрузки. */
export const Sk = ({ className = "", style }: { className?: string; style?: React.CSSProperties }) => <span aria-hidden className={`${styles.sk} ${className}`} style={style} />;

/** Рамка экрана: палитра «Товаров» и отступы (десктоп 28/32/40/32, телефон 16), между блоками 18 и 14 px. */
export function GoodsFrame({ children, busy = false }: { children: ReactNode; busy?: boolean }) {
  const t = useT();
  return (
    <div className={`${styles.goods} min-h-full`} role={busy ? "status" : undefined} aria-busy={busy || undefined} aria-label={busy ? t("Загрузка") : undefined}>
      <div className="mx-auto flex w-full max-w-[1800px] min-w-0 flex-col gap-3.5 px-4 pb-10 pt-4 lg:gap-[18px] lg:px-8 lg:pb-10 lg:pt-7">{children}</div>
    </div>
  );
}

// ---------- Шапка ----------

/**
 * Плашка свежести данных 1С: зелёная — загрузка не старше суток, жёлтая — старше; загрузок не было — серая.
 * file — остатки взяты из файла-ведомости 1С (1С ещё не подключена): «Файл 1С · на дату», жёлтая, если файлу больше недели.
 */
export function FreshBadge({ syncedAt, hasData, file = null, className = "" }: { syncedAt: string | null; hasData: boolean; file?: GoodsFileStock | null; className?: string }) {
  const t = useT();
  const [now] = useState(() => new Date());
  const [today] = useState(() => todayIso());
  const fresh = freshness(syncedAt, now);
  const fileStale = file ? fileStockStale(file, today) : false;
  const tone = file ? (fileStale ? "warn" : "ok") : !hasData ? "muted" : !fresh || fresh.stale ? "warn" : "ok";
  const text = file
    ? t("Файл 1С · на {date}", { date: dateLabel(file.date) })
    : !hasData
      ? t("1С не подключена")
      : fresh
        ? t("1С · на {when}", { when: fresh.label })
        : t("1С · время выгрузки неизвестно");
  const title = file
    ? fileStale
      ? t("Остатки из файла старше недели — загрузите свежую ведомость")
      : t("Остатки загружены из файла-ведомости 1С")
    : fresh?.stale
      ? t("Данные 1С обновлялись больше суток назад")
      : undefined;
  const colors = {
    ok: "bg-[var(--gd-ok-soft)] text-[var(--gd-ok-ink)]",
    warn: "bg-[var(--gd-warn-soft)] text-[var(--gd-warn-ink)]",
    muted: "bg-[var(--gd-track)] text-ink-2",
  }[tone];
  const dot = { ok: "bg-[var(--gd-ok)]", warn: "bg-[var(--gd-warn)]", muted: "bg-ink-4" }[tone];
  return (
    <span
      className={`inline-flex h-7 max-w-full shrink-0 items-center gap-2 rounded-full px-2.5 text-[13px] font-medium tabular-nums ${colors} ${className}`}
      title={title}
    >
      <span aria-hidden className={`size-1.5 shrink-0 rounded-full ${dot}`} />
      <span className="truncate">{text}</span>
    </span>
  );
}

/**
 * Шапка страницы: крошки «OneBase / Товары / {экран}» (12 px), заголовок 28/600, подзаголовок 14 px с плашкой свежести 1С, справа — действия.
 * На телефоне заголовок только для экранного диктора: экран назван вкладкой верхней строки, первой строкой идут свежесть 1С и кнопка.
 * section — раздел в крошках (по умолчанию «Товары»; «Склад» — свой).
 */
export function ScreenHeader({ title, subtitle, badge, actions, section = { label: "Товары", href: "/goods" } }: {
  title: string;
  subtitle: string;
  badge: ReactNode;
  actions?: ReactNode;
  section?: { label: string; href: string };
}) {
  const t = useT();
  return (
    <header className="flex items-end justify-between gap-x-6 gap-y-3 max-lg:hidden">
      <div className="min-w-0">
        <nav aria-label={t("Навигация")} className="mb-2 flex items-center gap-1.5 text-xs text-ink-3">
          <Link href="/" className={`rounded hover:text-ink ${focusRing}`}>
            OneBase
          </Link>
          <span aria-hidden>/</span>
          {/* Главная страница раздела («Склад» в «Складе»): без повтора крошки. */}
          {title === section.label ? (
            <span className="text-ink-2" aria-current="page">
              {t(title)}
            </span>
          ) : (
            <>
              <Link href={section.href} className={`rounded hover:text-ink ${focusRing}`}>
                {t(section.label)}
              </Link>
              <span aria-hidden>/</span>
              <span className="text-ink-2" aria-current="page">
                {t(title)}
              </span>
            </>
          )}
        </nav>
        <h1 className="text-[28px] font-semibold leading-tight tracking-[-0.5px] text-ink">{t(title)}</h1>
        <div className="mt-1.5 flex flex-wrap items-center gap-x-3 gap-y-1.5">
          <p className="text-sm text-ink-2">{t(subtitle)}</p>
          {badge}
        </div>
      </div>
      {actions && <div className="flex shrink-0 items-center gap-2.5">{actions}</div>}
    </header>
  );
}

/** Заголовок для экранного диктора на телефоне (видимый — в шапке десктопа). */
export function MobileTitle({ title }: { title: string }) {
  const t = useT();
  return <h1 className="sr-only lg:hidden">{t(title)}</h1>;
}

// ---------- Показатели ----------

export type KpiTone = "bad" | "warn" | "muted";

const iconBox: Record<KpiTone, string> = {
  bad: "bg-[var(--gd-bad-soft)] text-[var(--gd-bad)]",
  warn: "bg-[var(--gd-warn-soft)] text-[var(--gd-warn)]",
  muted: "bg-[var(--gd-track)] text-ink-2",
};

/**
 * Карточка-показатель: иконка 26 px в квадрате, название 13 px, значение 26/600 с единицей 13 px, подсказка 12 px. alarm — тревожная:
 * цветная рамка и значение; onClick — карточка-кнопка (включает вкладку состояния).
 */
export function KpiCard({
  icon: Icon,
  tone,
  label,
  value,
  unit,
  note,
  alarm,
  valueTone,
  onClick,
  pressed,
}: {
  icon: LucideIcon;
  tone: KpiTone;
  label: string;
  value: string;
  unit?: string;
  note: ReactNode;
  alarm?: "bad" | "warn";
  valueTone?: "bad" | "warn";
  onClick?: () => void;
  pressed?: boolean;
}) {
  const border = alarm === "bad" ? "border-[var(--gd-bad-line)]" : alarm === "warn" ? "border-[var(--gd-warn-line)]" : "border-line";
  const color = valueTone === "bad" ? "text-[var(--gd-bad)]" : valueTone === "warn" ? "text-[var(--gd-warn-ink)]" : "text-ink";
  const body = (
    <>
      <span className="flex items-center gap-2.5">
        <span className={`grid size-[26px] shrink-0 place-items-center rounded-md ${iconBox[tone]}`}>
          <Icon className="size-[15px]" aria-hidden />
        </span>
        <span className="truncate text-[13px] font-medium text-ink-2">{label}</span>
      </span>
      <span className="mt-4 flex min-w-0 items-baseline gap-1.5">
        <span className={`text-[26px] font-semibold leading-none tracking-[-0.4px] tabular-nums ${color}`}>{value}</span>
        {unit && <span className="truncate text-[13px] text-ink-3">{unit}</span>}
      </span>
      <span className="mt-3 block truncate text-xs text-ink-3">{note}</span>
    </>
  );
  const box = `flex min-w-0 flex-col rounded-xl border bg-surface p-5 text-left ${border}`;
  return onClick ? (
    <button type="button" onClick={onClick} aria-pressed={pressed} className={`${box} transition-colors hover:border-line-strong ${focusRing}`}>
      {body}
    </button>
  ) : (
    <div className={box}>{body}</div>
  );
}

/** Плитка показателя на телефоне (2×2): название, значение с единицей, подсказка; тревожная — с цветной рамкой. */
export function KpiTile({
  label,
  value,
  unit,
  note,
  alarm,
  valueTone,
  onClick,
  pressed,
}: {
  label: string;
  value: string;
  unit?: string;
  note: ReactNode;
  alarm?: "bad" | "warn";
  valueTone?: "bad" | "warn";
  onClick?: () => void;
  pressed?: boolean;
}) {
  const border = alarm === "bad" ? "border-[var(--gd-bad-line)]" : alarm === "warn" ? "border-[var(--gd-warn-line)]" : "border-line";
  const color = valueTone === "bad" ? "text-[var(--gd-bad)]" : valueTone === "warn" ? "text-[var(--gd-warn-ink)]" : "text-ink";
  const body = (
    <>
      <span className="block truncate text-[13px] text-ink-2">{label}</span>
      <span className="mt-2 flex min-w-0 items-baseline gap-1">
        <span className={`text-[22px] font-semibold leading-tight tracking-[-0.3px] tabular-nums ${color}`}>{value}</span>
        {unit && <span className="truncate text-xs text-ink-3">{unit}</span>}
      </span>
      <span className="mt-1.5 block truncate text-xs text-ink-3">{note}</span>
    </>
  );
  const box = `min-w-0 rounded-[14px] border bg-surface p-3.5 text-left ${border}`;
  return onClick ? (
    <button type="button" onClick={onClick} aria-pressed={pressed} className={`${box} ${focusRing}`}>
      {body}
    </button>
  ) : (
    <div className={box}>{body}</div>
  );
}

// ---------- Плашки и полоса ----------

const badgeTone: Record<Tone, string> = {
  bad: "bg-[var(--gd-bad-soft)] text-[var(--gd-bad-ink)]",
  warn: "bg-[var(--gd-warn-soft)] text-[var(--gd-warn-ink)]",
  ok: "bg-[var(--gd-ok-soft)] text-[var(--gd-ok-ink)]",
  muted: "bg-[var(--gd-track)] text-ink-2",
};

/** Плашка состояния: красная — нужно действие, жёлтая — скоро, зелёная — в норме, серая — остальное. */
export function ToneBadge({ tone, children, className = "" }: { tone: Tone; children: ReactNode; className?: string }) {
  return <span className={`inline-flex h-6 shrink-0 items-center whitespace-nowrap rounded-md px-2 text-[12.5px] font-semibold ${badgeTone[tone]} ${className}`}>{children}</span>;
}

/** Счётчик вкладки или чипа: красный, жёлтый или серый. */
export function CountBadge({ tone, value, inverted = false }: { tone: Tone; value: number; inverted?: boolean }) {
  const colors = inverted ? "bg-[var(--gd-chip-badge)] text-[var(--gd-chip-ink)]" : tone === "ok" ? badgeTone.muted : badgeTone[tone];
  return <span className={`inline-flex h-5 min-w-5 items-center justify-center rounded-full px-1.5 text-xs font-semibold tabular-nums ${colors}`}>{grouped(value)}</span>;
}

const dayWord = (t: T, n: number) => t(plural(n, ["день", "дня", "дней"]));

/** Подпись для экранного диктора: «Хватит на 23 дня, срок поставки 60 дней»; расхода нет — «Расхода нет, срок поставки 60 дней». */
export function coverAria(t: T, days: number | null, lead: number) {
  const leadText = `${lead} ${dayWord(t, lead)}`;
  return days === null
    ? t("Расхода нет, срок поставки {lead}", { lead: leadText })
    : t("Хватит на {days}, срок поставки {lead}", { days: `${days} ${dayWord(t, days)}`, lead: leadText });
}

/** «23 дн.», больше двух лет — «больше 2 лет», расхода нет — «нет расхода». */
export function coverText(t: T, days: number | null) {
  if (days === null) return t("нет расхода");
  return days > COVER_MAX ? t("больше 2 лет") : t("{n} дн.", { n: grouped(days) });
}

const barColor = { bad: "var(--gd-bad)", warn: "var(--gd-warn)", ok: "var(--gd-ok)", muted: "var(--color-ink-4)", none: "transparent" } as const;

/**
 * Полоса «Хватит на»: шкала 0–180 дней, заливка — дни запаса, чёрная риска 2×14 — срок поставки. Красная — запаса меньше срока,
 * жёлтая — заказ в ближайшие 30 дней, зелёная — иначе; без расхода — пустой трек.
 */
export function CoverBar({ days, lead, status, className = "w-[120px]" }: { days: number | null; lead: number; status: GoodsStatus; className?: string }) {
  const t = useT();
  const tone = coverTone(days, lead, status);
  const { fill, mark } = coverBar(days, lead);
  return (
    <span role="img" aria-label={coverAria(t, days, lead)} className={`relative block h-3.5 shrink-0 ${className}`}>
      <span className="absolute inset-x-0 top-[3px] block h-2 overflow-hidden rounded-full bg-[var(--gd-track)]">
        {fill > 0 && <span className="block h-full rounded-full" style={{ width: `max(${fill}%, 6px)`, background: barColor[tone] }} />}
      </span>
      <span aria-hidden className="absolute top-0 block h-3.5 w-0.5 rounded-[1px] bg-[var(--gd-mark)]" style={{ left: `clamp(0px, calc(${mark}% - 1px), calc(100% - 2px))` }} />
    </span>
  );
}

// ---------- Пояснение и состояния ----------

/** Блок «Как считается»: иконка info, текст формулы 12.5 px на сером фоне; справа — ссылка. */
export function HowNote({ children, action }: { children: ReactNode; action?: ReactNode }) {
  return (
    <div className="flex flex-col gap-2 rounded-xl bg-[var(--gd-note)] px-4 py-3.5 lg:flex-row lg:items-end lg:gap-6 lg:px-5">
      <div className="flex min-w-0 flex-1 gap-2.5">
        <Info className="mt-px size-4 shrink-0 text-ink-3" aria-hidden />
        <div className="min-w-0 space-y-1 text-[12.5px] leading-relaxed text-ink-2">{children}</div>
      </div>
      {action && <div className="shrink-0 text-[13px] font-medium max-lg:pl-[26px]">{action}</div>}
    </div>
  );
}

/** 1С не подключена: прежний текст, карточка с иконкой info на мягком акцентном фоне и «Открыть настройки». */
export function NoDataBanner() {
  const t = useT();
  return (
    <div className="flex flex-wrap items-center gap-3 rounded-xl border border-[color-mix(in_srgb,var(--color-accent)_22%,transparent)] bg-accent-soft p-4">
      <span className="grid size-9 shrink-0 place-items-center rounded-lg bg-surface text-[var(--gd-link)]">
        <Info className="size-[18px]" aria-hidden />
      </span>
      <p className="min-w-0 flex-1 basis-64 text-sm leading-relaxed text-ink">
        {t("Данных 1С пока нет: остатки, продажи и закупки товаров берутся из 1С. Подключение — «Настройки → Интеграции → Финансы → 1С».")}
      </p>
      <Link href={ONEC_SETTINGS} className={secondaryButton}>
        {t("Открыть настройки")}
      </Link>
    </div>
  );
}

/**
 * Остатки взяты из файла-ведомости 1С, пока 1С не подключена: дата и число позиций, что ещё не считается (расход, продажи)
 * и что после подключения 1С файл больше не нужен. action — «Загрузить остатки» для того, кто ведёт товары.
 */
/** sales — продажи уже загружены из файла: про «расход появится после 1С» не пишем. */
export function FileStockBanner({ file, action, sales = false }: { file: GoodsFileStock; action?: ReactNode; sales?: boolean }) {
  const t = useT();
  return (
    <div className="flex flex-wrap items-center gap-3 rounded-xl border border-[color-mix(in_srgb,var(--color-accent)_22%,transparent)] bg-accent-soft p-4">
      <span className="grid size-9 shrink-0 place-items-center rounded-lg bg-surface text-[var(--gd-link)]">
        <Info className="size-[18px]" aria-hidden />
      </span>
      <p className="min-w-0 flex-1 basis-64 text-sm leading-relaxed text-ink">
        {t("Остатки — из файла-ведомости 1С на {date}: {n}.", {
          date: dateLabel(file.date),
          n: `${grouped(file.positions)} ${t(plural(file.positions, ["позиция", "позиции", "позиций"]))}`,
        })}{" "}
        {sales
          ? t("Когда подключится 1С, остатки будут приходить сами — файл станет не нужен.")
          : t("Расход, продажи и даты заказа появятся после подключения 1С — тогда остатки будут приходить сами, файл станет не нужен.")}
      </p>
      {action}
    </div>
  );
}

/** Пусто: иконка в квадрате, заголовок, пояснение и действие — по центру карточки. */
export function EmptyCard({ icon: Icon, tone = "muted", title, text, action, role }: { icon: LucideIcon; tone?: Tone | "accent"; title: string; text?: ReactNode; action?: ReactNode; role?: "alert" | "status" }) {
  const box = tone === "accent" ? "bg-accent-soft text-[var(--gd-link)]" : tone === "muted" ? "bg-[var(--gd-track)] text-ink-2" : badgeTone[tone];
  return (
    <div role={role} className={`${card} flex flex-col items-center px-6 py-12 text-center lg:py-14`}>
      <span className={`grid size-11 place-items-center rounded-xl ${box}`}>
        <Icon className="size-5" aria-hidden />
      </span>
      <p className="mt-4 text-[15px] font-semibold text-ink">{title}</p>
      {text && <p className="mt-1.5 max-w-[420px] text-sm leading-relaxed text-ink-2">{text}</p>}
      {action && <div className="mt-5">{action}</div>}
    </div>
  );
}

/** Отборы ничего не нашли: «Товаров не найдено» и «Сбросить фильтры». */
export function NothingFound({ onReset }: { onReset: () => void }) {
  const t = useT();
  return (
    <EmptyCard
      icon={SearchX}
      tone="accent"
      title={t("Товаров не найдено")}
      text={t("По заданным отборам товаров нет. Измените поиск или сбросьте фильтры.")}
      action={
        <button type="button" onClick={onReset} className={secondaryButton}>
          {t("Сбросить фильтры")}
        </button>
      }
    />
  );
}

/** Данные не загрузились: сообщение в области данных и «Повторить» (шапка и отборы работают). */
export function ErrorCard({ title }: { title: string }) {
  const t = useT();
  const router = useRouter();
  const [pending, start] = useTransition();
  return (
    <EmptyCard
      role="alert"
      icon={TriangleAlert}
      tone="bad"
      title={title}
      text={t("Сервер OneBase не ответил или вернул ошибку. Попробуйте ещё раз через несколько секунд.")}
      action={
        <button type="button" onClick={() => start(() => router.refresh())} disabled={pending} className={primaryButton}>
          <RotateCw className={`size-4 ${pending ? "animate-spin" : ""}`} aria-hidden />
          {t("Повторить")}
        </button>
      }
    />
  );
}

// ---------- Отборы в адресе ----------

export type Params = { get(name: string): string | null };
export type Apply = (patch: Record<string, string | null>, options?: { keepPage?: boolean }) => void;

/**
 * Отборы и вкладка — в адресе: смена — переход с новыми параметрами (сервер отдаёт новые данные), номер страницы сбрасывается. pending —
 * пока ответ не пришёл: таблица и показатели бледнеют.
 */
export function useGoodsFilters() {
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const [pending, start] = useTransition();
  const apply: Apply = (patch, options) => {
    // Из адреса в момент применения: поиск уходит через 300 мс, за это время могли сменить другой отбор.
    const next = new URLSearchParams(window.location.search);
    for (const [k, v] of Object.entries(patch)) {
      if (v) next.set(k, v);
      else next.delete(k);
    }
    if (!options?.keepPage) next.delete("page");
    start(() => router.push(`${pathname}${next.size ? `?${next}` : ""}`, { scroll: false }));
  };
  return { params, apply, pending };
}

/** Поиск: в адрес — через 300 мс после ввода; сменился снаружи (сброс отборов, «назад») — поле показывает его. */
export function SearchField({ params, apply, placeholder, className = "", inputClass = "h-9 rounded-[10px] text-sm" }: { params: Params; apply: Apply; placeholder: string; className?: string; inputClass?: string }) {
  const t = useT();
  const q = params.get("q") ?? "";
  const [value, setValue] = useState(q);
  const sent = useRef(q);
  useEffect(() => {
    if (q === sent.current) return;
    sent.current = q;
    setValue(q);
  }, [q]);
  useEffect(() => {
    const v = value.trim();
    if (v === sent.current) return;
    const timer = window.setTimeout(() => {
      sent.current = v;
      apply({ q: v || null });
    }, 300);
    return () => window.clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [value]);
  return (
    <label className={`relative block min-w-0 ${className}`}>
      <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
      <span className="sr-only">{t("Поиск")}</span>
      <input
        type="search"
        value={value}
        onChange={(e) => setValue(e.target.value)}
        placeholder={t(placeholder)}
        className={`w-full border border-line bg-surface pl-9 pr-3 text-ink placeholder:text-ink-3 ${focusRing} ${inputClass}`}
      />
    </label>
  );
}

export type Option = { value: string; label: string };

/**
 * Выбор из списка с иконкой: видна подпись (выбранное значение, с приставкой — «Сортировка: срочность»), поверх — родной список без
 * оформления (на телефоне — системный выбор). empty — значение «по умолчанию» (в адресе — пусто).
 */
export function PickSelect({
  icon: Icon,
  label,
  value,
  items,
  onChange,
  prefix,
  className = "",
}: {
  icon: LucideIcon;
  label: string;
  value: string;
  items: Option[];
  onChange: (value: string | null) => void;
  prefix?: string;
  className?: string;
}) {
  const chosen = items.find((i) => i.value === value) ?? items[0];
  return (
    <label className={`relative inline-flex h-9 min-w-0 shrink-0 items-center gap-2 rounded-[10px] border border-line bg-surface pl-3 pr-8 text-sm font-medium text-ink hover:bg-muted focus-within:ring-2 focus-within:ring-accent ${className}`}>
      <Icon className="size-4 shrink-0 text-ink-3" aria-hidden />
      <span className="truncate">
        {prefix ? `${prefix}: ` : ""}
        {chosen?.label}
      </span>
      <ChevronDown className="pointer-events-none absolute right-2.5 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
      <select value={value} onChange={(e) => onChange(e.target.value || null)} aria-label={label} className="absolute inset-0 w-full cursor-pointer opacity-0">
        {items.map((i) => (
          <option key={i.value} value={i.value}>
            {prefix ? `${prefix}: ${i.label}` : i.label}
          </option>
        ))}
      </select>
    </label>
  );
}

/** Переключатель (role="switch"): выключенный — с рамкой, чтобы был виден на светлом фоне. */
export function Switch({ on, onChange, label, className = "" }: { on: boolean; onChange: (on: boolean) => void; label: string; className?: string }) {
  return (
    <button type="button" role="switch" aria-checked={on} onClick={() => onChange(!on)}
      className={`inline-flex shrink-0 items-center gap-2.5 whitespace-nowrap text-sm font-medium text-ink ${focusRing} ${className}`}>
      <span className={`relative h-5 w-9 shrink-0 rounded-full transition-colors ${on ? "bg-accent" : "bg-[var(--gd-track)] ring-1 ring-inset ring-line-strong"}`} aria-hidden>
        <span className={`absolute top-0.5 size-4 rounded-full bg-white shadow-[0_1px_2px_rgb(23_23_28/0.2)] transition-[left] ${on ? "left-[18px]" : "left-0.5"}`} />
      </span>
      {label}
    </button>
  );
}

/** Чип-выбор на телефоне: «Запас 3 мес ▾»; выбрано не по умолчанию — залит мягким акцентом. */
export function ChipSelect({ label, text, value, items, active, onChange }: { label: string; text: string; value: string; items: Option[]; active: boolean; onChange: (value: string | null) => void }) {
  return (
    <label className={`relative inline-flex h-9 max-w-[240px] shrink-0 items-center gap-1 rounded-full border px-3.5 text-sm focus-within:ring-2 focus-within:ring-accent ${
      active ? "border-transparent bg-accent-soft font-medium text-[var(--gd-link)]" : "border-line bg-surface text-ink"
    }`}>
      <span className="truncate">{text}</span>
      <ChevronDown className="size-3.5 shrink-0" aria-hidden />
      <select value={value} onChange={(e) => onChange(e.target.value || null)} aria-label={label} className="absolute inset-0 w-full cursor-pointer opacity-0">
        {items.map((i) => (
          <option key={i.value} value={i.value}>
            {i.label}
          </option>
        ))}
      </select>
    </label>
  );
}

/** Чип-переключатель на телефоне («Износные»). */
export function ChipToggle({ on, onChange, children }: { on: boolean; onChange: (on: boolean) => void; children: ReactNode }) {
  return (
    <button type="button" aria-pressed={on} onClick={() => onChange(!on)}
      className={`inline-flex h-9 shrink-0 items-center rounded-full border px-3.5 text-sm ${focusRing} ${on ? "border-transparent bg-accent-soft font-medium text-[var(--gd-link)]" : "border-line bg-surface text-ink"}`}>
      {children}
    </button>
  );
}

// ---------- Страницы ----------

/** Переключатель страниц: ‹ 1 2 3 … 129 ›; текущая залита тёмным. */
export function Pagination({ page, pages, onPage }: { page: number; pages: number; onPage: (page: number) => void }) {
  const t = useT();
  if (pages <= 1) return null;
  const square = `grid size-9 place-items-center rounded-[10px] border text-sm font-medium tabular-nums ${focusRing}`;
  const idle = "border-line bg-surface text-ink hover:bg-muted disabled:opacity-40 disabled:hover:bg-surface";
  return (
    <nav aria-label={t("Страницы")} className="flex items-center gap-1.5">
      <button type="button" className={`${square} ${idle}`} disabled={page <= 1} onClick={() => onPage(page - 1)} aria-label={t("Предыдущая страница")}>
        <ChevronLeft className="size-4" aria-hidden />
      </button>
      {pageList(page, pages).map((p, i) =>
        p === null ? (
          <span key={`gap-${i}`} aria-hidden className="grid size-9 place-items-center text-sm text-ink-3">
            …
          </span>
        ) : (
          <button key={p} type="button" onClick={() => onPage(p)} aria-current={p === page ? "page" : undefined}
            aria-label={t("Страница {n}", { n: p })}
            className={`${square} ${p === page ? "border-transparent bg-[var(--gd-chip)] text-[var(--gd-chip-ink)]" : idle} ${p >= 1000 ? "w-auto px-2" : ""}`}>
            {p}
          </button>
        ),
      )}
      <button type="button" className={`${square} ${idle}`} disabled={page >= pages} onClick={() => onPage(page + 1)} aria-label={t("Следующая страница")}>
        <ChevronRight className="size-4" aria-hidden />
      </button>
    </nav>
  );
}


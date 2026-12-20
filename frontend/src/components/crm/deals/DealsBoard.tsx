"use client";

import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { Building2, Loader2, MoreVertical, Package, Plus } from "lucide-react";
import { useT } from "@/i18n/client";
import { dealHref, stageLabels, type DealRow, type DealStage, type StageInfo } from "@/lib/crm";
import { hasAmount, probabilityLabel, stageAmount, type Column, type StageTotal } from "@/lib/crm-deals";
import { plural } from "@/lib/quotes";
import styles from "./deals.module.css";
import { badge, focusRing, fullMoney, shortMoney, stageColor, stripMoney } from "./ui";

/** Подписи коротких сумм на языке интерфейса. */
export function useUnits() {
  const t = useT();
  return { bn: t("млрд"), mn: t("млн") };
}

// ---------- Полоса этапов ----------

/**
 * Полоса этапов над доской: секция на этап — цветная полоса (серая, если сделок нет), название и вероятность, сколько сделок, сумма.
 * Клик — доска прокручивается к колонке этапа, секция подсвечивается. Цифры — итоги API по всем сделкам этапа с отборами.
 */
export function StageStrip({
  stages,
  totals,
  focus,
  onFocus,
}: {
  stages: StageInfo[];
  totals: StageTotal[];
  focus: DealStage | null;
  onFocus: (stage: DealStage) => void;
}) {
  const t = useT();
  const units = useUnits();
  return (
    // Секции узкие, когда рядом боковое меню (10 этапов на ~1130 px): вероятность тогда — только для чтения с экрана (видна в заголовке
    // колонки), суммы — короче; полные название и суммы — в подсказке.
    <div className="@container flex overflow-hidden rounded-xl border border-line bg-surface" role="list" aria-label={t("Этапы воронки")}>
      {stages.map((s, i) => {
        const total = totals.find((x) => x.stage === s.stage);
        const deals = total?.deals ?? 0;
        const amount = stageAmount(total, (m) => stripMoney(m, units));
        const full = stageAmount(total, fullMoney);
        const active = focus === s.stage;
        const name = t(stageLabels[s.stage]);
        return (
          <div key={s.stage} role="listitem" className={`min-w-0 flex-1 ${i > 0 ? "border-l border-line" : ""}`}>
            <button
              type="button"
              onClick={() => onFocus(s.stage)}
              aria-pressed={active}
              className={`flex h-full w-full flex-col px-3 pb-3.5 pt-3 text-left @min-[1240px]:px-4 transition-colors hover:bg-[var(--dl-highlight)] ${active ? "bg-[var(--dl-highlight)]" : ""} outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-accent`}
            >
              <span className="h-1 w-full rounded-full" style={{ background: stageColor(s.stage, deals === 0) }} aria-hidden />
              <span className="mt-3 flex items-baseline justify-between gap-2">
                <span className="truncate text-xs text-ink-2" title={name}>
                  {name}
                </span>
                <span className="shrink-0 text-[11px] tabular-nums text-ink-3 @max-[1239px]:sr-only">{probabilityLabel(total, s.probability)}</span>
              </span>
              <span className="mt-1.5 flex items-baseline gap-1.5">
                <span className={`text-xl font-semibold tabular-nums leading-tight ${deals === 0 ? "text-ink-3" : "text-ink"}`}>{deals}</span>
                <span className="text-xs text-ink-3">{t(plural(deals, "сделка", "сделки", "сделок"))}</span>
              </span>
              <span
                className={`mt-1 text-xs tabular-nums ${amount.kind === "unset" ? "leading-snug" : "truncate"} ${amount.kind === "money" ? "font-medium text-ink" : "text-ink-3"}`}
                title={full.kind === "money" ? full.text : undefined}
              >
                {amount.kind === "unset" ? t("Сумма не указана") : amount.text}
              </span>
            </button>
          </div>
        );
      })}
    </div>
  );
}

// ---------- Карточка сделки ----------

/**
 * Карточка сделки: название (до двух строк), клиент, сумма (0 и пусто — «Сумма не указана») и вероятность; клик — сделка.
 * Меню «⋮» — открыть, сменить этап (с клавиатуры и на телефоне — вместо перетаскивания), назначить менеджера.
 * variant="board" — доска (перетаскивается), "list" — мобильный список (крупнее).
 */
export function DealTile({
  deal,
  variant,
  onMenu,
  dragging,
  onDragStart,
  onDragEnd,
  stage = false,
}: {
  deal: DealRow;
  variant: "board" | "list";
  onMenu: (deal: DealRow) => void;
  /** Показать этап сделки (список таблицы на телефоне: в нём сделки разных этапов). */
  stage?: boolean;
  dragging?: boolean;
  onDragStart?: (deal: DealRow, e: React.DragEvent) => void;
  onDragEnd?: () => void;
}) {
  const t = useT();
  const units = useUnits();
  const board = variant === "board";
  return (
    <li
      draggable={board}
      onDragStart={board ? (e) => onDragStart?.(deal, e) : undefined}
      onDragEnd={board ? onDragEnd : undefined}
      className={`group relative border border-line bg-surface transition-colors hover:border-[var(--dl-card-hover)] focus-within:border-[var(--dl-card-hover)] ${
        board ? "cursor-grab rounded-[10px] p-3 active:cursor-grabbing" : "rounded-[14px] p-3.5"
      } ${dragging ? "opacity-50" : ""}`}
    >
      {/* Ссылка растянута на всю карточку: клик в любом месте открывает сделку; меню «⋮» — поверх неё. */}
      <Link
        href={dealHref(deal.id)}
        draggable={false}
        className={`block pr-6 outline-none after:absolute after:inset-0 after:rounded-[inherit] focus-visible:after:ring-2 focus-visible:after:ring-accent ${
          board ? "text-[13.5px] leading-[1.35]" : "text-[15px] leading-snug"
        } line-clamp-2 font-medium text-ink`}
      >
        {deal.title}
      </Link>
      <div className={`mt-1 flex min-w-0 items-center gap-1.5 text-ink-2 ${board ? "text-xs" : "text-[13px]"}`}>
        <Building2 className={`${board ? "size-3" : "size-3.5"} shrink-0 text-ink-3`} aria-hidden />
        <span className="truncate">{deal.client.name}</span>
      </div>
      {stage && (
        <div className="mt-1 flex items-center gap-1.5 text-[13px] text-ink-2">
          <span className="ml-0.5 size-2 shrink-0 rounded-full" style={{ background: stageColor(deal.stage) }} aria-hidden />
          {t(stageLabels[deal.stage])}
        </div>
      )}
      <div className={`flex items-center justify-between gap-2 border-t border-[var(--ov-divider)] ${board ? "mt-2.5 pt-2.5" : "mt-3 pt-3"}`}>
        {hasAmount(deal) ? (
          <span className={`truncate font-semibold tabular-nums text-ink ${board ? "text-[13px]" : "text-[15px]"}`}>{board ? fullMoney(deal) : shortMoney(deal, units)}</span>
        ) : (
          <span className={`truncate text-ink-3 ${board ? "text-[13px]" : "text-sm"}`}>{t("Сумма не указана")}</span>
        )}
        <span className={board ? badge : `${badge} px-2 text-xs`}>{deal.probability}%</span>
      </div>
      <button
        type="button"
        onClick={() => onMenu(deal)}
        aria-label={t("Действия со сделкой «{name}»", { name: deal.title })}
        className={`absolute z-10 grid place-items-center rounded-md text-ink-3 hover:bg-muted hover:text-ink ${focusRing} ${
          board ? "right-1.5 top-1.5 size-7 opacity-0 group-focus-within:opacity-100 group-hover:opacity-100 focus-visible:opacity-100" : "right-2 top-2.5 size-9"
        }`}
      >
        <MoreVertical className={board ? "size-4" : "size-5"} aria-hidden />
      </button>
    </li>
  );
}

// ---------- Доска ----------

/**
 * Канбан: колонки этапов шириной 248 px, прокрутка вбок, высота — до низа окна, у каждой колонки своя прокрутка; справа — затухание,
 * пока есть что листать. Перетаскивание карточки в другую колонку — смена этапа; колонка под карточкой подсвечивается.
 */
export function DealBoard({
  stages,
  columns,
  totals,
  focus,
  onMove,
  onMenu,
  onCreate,
  onMore,
  loading,
}: {
  stages: StageInfo[];
  columns: Column[];
  totals: StageTotal[];
  focus: DealStage | null;
  onMove: (deal: DealRow, stage: DealStage) => void;
  onMenu: (deal: DealRow) => void;
  onCreate: (stage: DealStage) => void;
  onMore: (stage: DealStage) => void;
  loading: Partial<Record<DealStage, boolean>>;
}) {
  const t = useT();
  const scroller = useRef<HTMLDivElement>(null);
  const [more, setMore] = useState(false);
  const [dragging, setDragging] = useState<DealRow | null>(null);
  const [over, setOver] = useState<DealStage | null>(null);

  // Затухание справа — пока доску можно листать вправо.
  useEffect(() => {
    const el = scroller.current;
    if (!el) return;
    const update = () => setMore(el.scrollLeft + el.clientWidth < el.scrollWidth - 2);
    update();
    el.addEventListener("scroll", update, { passive: true });
    const observer = new ResizeObserver(update);
    observer.observe(el);
    return () => {
      el.removeEventListener("scroll", update);
      observer.disconnect();
    };
  }, [columns.length]);

  // Выбор этапа на полосе — доска прокручивается к его колонке.
  useEffect(() => {
    if (!focus) return;
    const el = scroller.current?.querySelector<HTMLElement>(`[data-stage="${focus}"]`);
    const box = scroller.current;
    if (!el || !box) return;
    const left = el.offsetLeft - box.offsetLeft - 12;
    box.scrollTo({ left: Math.max(0, left), behavior: window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "auto" : "smooth" });
  }, [focus]);

  const drop = (stage: DealStage) => {
    const deal = dragging;
    setDragging(null);
    setOver(null);
    if (deal && deal.stage !== stage) onMove(deal, stage);
  };

  return (
    <div ref={scroller} className={`min-h-0 flex-1 overflow-x-auto overflow-y-hidden ${more ? styles.fade : ""}`}>
      <div className="flex h-full w-max gap-3 pr-10">
        {columns.map((column) => {
          const info = stages.find((s) => s.stage === column.stage);
          const total = totals.find((x) => x.stage === column.stage);
          return (
            <BoardColumn
              key={column.stage}
              column={column}
              probability={probabilityLabel(total, info?.probability)}
              total={total}
              highlighted={over === column.stage && dragging !== null && dragging.stage !== column.stage}
              dragging={dragging}
              loading={!!loading[column.stage]}
              onDragOver={() => over !== column.stage && setOver(column.stage)}
              onDrop={() => drop(column.stage)}
              onDragStart={(deal, e) => {
                // Firefox начинает перенос, только если в нём есть данные.
                e.dataTransfer.setData("text/plain", deal.id);
                e.dataTransfer.effectAllowed = "move";
                setDragging(deal);
              }}
              onDragEnd={() => {
                setDragging(null);
                setOver(null);
              }}
              onMenu={onMenu}
              onCreate={() => onCreate(column.stage)}
              onMore={() => onMore(column.stage)}
            />
          );
        })}
      </div>
      <p className="sr-only">{t("Перетащите карточку в другую колонку, чтобы сменить этап, или выберите «Сменить этап» в меню карточки.")}</p>
    </div>
  );
}

function BoardColumn({
  column,
  probability,
  total,
  highlighted,
  dragging,
  loading,
  onDragOver,
  onDrop,
  onDragStart,
  onDragEnd,
  onMenu,
  onCreate,
  onMore,
}: {
  column: Column;
  probability: string;
  total: StageTotal | undefined;
  highlighted: boolean;
  dragging: DealRow | null;
  loading: boolean;
  onDragOver: () => void;
  onDrop: () => void;
  onDragStart: (deal: DealRow, e: React.DragEvent) => void;
  onDragEnd: () => void;
  onMenu: (deal: DealRow) => void;
  onCreate: () => void;
  onMore: () => void;
}) {
  const t = useT();
  const units = useUnits();
  const label = t(stageLabels[column.stage]);
  const amount = stageAmount(total ?? { deals: column.total, amount: [] }, (m) => shortMoney(m, units));
  const rest = Math.max(0, column.total - column.items.length);
  const sentinel = useRef<HTMLLIElement>(null);
  const more = useRef(onMore);
  useEffect(() => {
    more.current = onMore;
  });

  // «+ ещё N» — и сама при прокрутке колонки до конца: один раз на каждую загруженную порцию (если загрузка не удалась, повтор — кнопкой,
  // а не бесконечными запросами).
  const loaded = column.items.length;
  useEffect(() => {
    const el = sentinel.current;
    if (!el || rest === 0) return;
    const observer = new IntersectionObserver(
      (entries) => {
        if (!entries.some((e) => e.isIntersecting)) return;
        observer.disconnect();
        more.current();
      },
      { rootMargin: "0px 0px 160px 0px" },
    );
    observer.observe(el);
    return () => observer.disconnect();
  }, [rest, loaded]);

  const subtitle = [amount.kind === "money" ? amount.text : amount.kind === "unset" ? t("Сумма не указана") : null, probability ? t("вер. {p}", { p: probability }) : null]
    .filter(Boolean)
    .join(" · ");

  return (
    <section
      data-stage={column.stage}
      aria-label={`${label}: ${column.total} ${t(plural(column.total, "сделка", "сделки", "сделок"))}`}
      onDragOver={(e) => {
        if (!dragging) return;
        e.preventDefault();
        e.dataTransfer.dropEffect = "move";
        onDragOver();
      }}
      onDrop={(e) => {
        // Без preventDefault Firefox открыл бы ссылку карточки, которую перетащили.
        e.preventDefault();
        onDrop();
      }}
      className={`flex h-full max-h-full w-[248px] shrink-0 flex-col gap-2 rounded-xl p-2 transition-colors ${highlighted ? "bg-[var(--dl-drop)] ring-1 ring-accent/30" : "bg-[var(--dl-column)]"}`}
    >
      <header className="px-1.5 pt-1">
        <div className="flex items-center gap-2">
          <span className="size-2 shrink-0 rounded-full" style={{ background: stageColor(column.stage) }} aria-hidden />
          <h2 className="truncate text-[13px] font-semibold text-ink">{label}</h2>
          <span className="rounded-full bg-surface px-1.5 py-px text-[11px] font-semibold tabular-nums text-ink-2">{column.total}</span>
          <button
            type="button"
            onClick={onCreate}
            aria-label={t("Новая сделка на этапе «{stage}»", { stage: label })}
            className={`ml-auto grid size-6 place-items-center rounded-md text-ink-3 hover:bg-surface hover:text-ink ${focusRing}`}
          >
            <Plus className="size-4" aria-hidden />
          </button>
        </div>
        <p className="mt-1 truncate text-xs tabular-nums text-ink-3" title={subtitle}>
          {subtitle}
        </p>
      </header>
      <ul className={`${styles.column} flex min-h-0 flex-1 flex-col gap-2 overflow-y-auto`}>
        {column.items.map((d) => (
          <DealTile key={d.id} deal={d} variant="board" onMenu={onMenu} dragging={dragging?.id === d.id} onDragStart={onDragStart} onDragEnd={onDragEnd} />
        ))}
        {column.items.length === 0 && (
          <li className="flex h-[120px] shrink-0 flex-col items-center justify-center gap-2 rounded-[10px] border border-dashed border-line-strong text-center text-xs text-ink-3">
            <Package className="size-5" aria-hidden />
            {t("Перетащите сделку сюда")}
          </li>
        )}
        {rest > 0 && (
          <li ref={sentinel} className="shrink-0">
            <button type="button" onClick={onMore} disabled={loading}
              className={`inline-flex h-8 w-full items-center gap-1.5 rounded-lg px-1.5 text-left text-xs font-medium text-ink-2 hover:bg-surface hover:text-ink disabled:opacity-60 ${focusRing}`}>
              {loading ? <Loader2 className="size-3.5 animate-spin" aria-hidden /> : <Plus className="size-3.5" aria-hidden />}
              {t("ещё {n}", { n: rest })}
            </button>
          </li>
        )}
      </ul>
    </section>
  );
}

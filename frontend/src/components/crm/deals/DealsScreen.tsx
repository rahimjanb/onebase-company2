"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { Download, Plus, SearchX, X } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { stageOrder, type DealRow, type DealStage, type FormData, type Page, type StageInfo } from "@/lib/crm";
import {
  appendPage,
  applyMove,
  buildColumns,
  COLUMN_PAGE,
  filterQuery,
  hasFilters,
  pickStage,
  STAGE_PARAM,
  stageProbability,
  type Column,
  type StageTotal,
} from "@/lib/crm-deals";
import palette from "../CrmPalette.module.css";
import { json } from "../CrmKit";
import { DealFormSheet, LossSheet } from "../CrmForms";
import { DealActionsSheet } from "./DealActions";
import { DealBoard, StageStrip } from "./DealsBoard";
import { DealFiltersBar, DealFiltersMobile, useDealFilters, type Params } from "./DealsFilters";
import { DealsMobile } from "./DealsMobile";
import { DealsTable } from "./DealsTable";
import styles from "./deals.module.css";
import { focusRing, primaryButton, secondaryButton } from "./ui";

/** Доска с сервера: итоги этапов (все сделки этапа с отборами) и первые страницы колонок. */
export type BoardData = { totals: StageTotal[]; pages: Partial<Record<DealStage, DealRow[]>> };

type BoardState = { totals: StageTotal[]; columns: Column[] };

const RESET = { q: null, manager: null, direction: null, client: null, mine: null, year: null, stage: null };

/** Этапы воронки по порядку (порядок и вероятности — из настроек CRM; этап, которого нет в настройках, — с вероятностью 0). */
const stagesOf = (form: FormData): StageInfo[] =>
  stageOrder.map((s) => form.stages.find((x) => x.stage === s) ?? { stage: s, probability: 0, open: s !== "Completed" && s !== "Lost", won: false });

/** Порядок мобильного списка в адресе (sort и desc) ↔ значение выбора «По сумме ▾». */
function sortValue(params: Params) {
  const sort = params.get("sort");
  if (!sort) return "";
  return params.get("desc") === "true" ? `${sort}:desc` : sort;
}

/**
 * «CRM → Сделки». Десктоп: шапка, отборы, полоса этапов и канбан до низа окна (или таблица). Телефон (меньше 1024 px): заголовок с «+»,
 * поиск и фильтры, плашки этапов, итог этапа и список одного этапа. Верхняя строка приложения — общая, здесь не меняется; палитра и токены —
 * только на корне содержимого страницы.
 */
export function DealsScreen({ form, board, table }: { form: FormData; board: BoardData | null; table: Page<DealRow> | null }) {
  const t = useT();
  const router = useRouter();
  const { params, apply, pending } = useDealFilters();
  const stages = stagesOf(form);
  const ids = stages.map((s) => s.stage);
  const isBoard = board !== null;

  // Доска — своя копия данных сервера: перенос карточки и «ещё N» меняют её сразу; новый ответ сервера (отборы, обновление) — заменяет.
  const init = (data: BoardData | null): BoardState => ({ totals: data?.totals ?? [], columns: data ? buildColumns(ids, data.totals, data.pages) : [] });
  const [source, setSource] = useState(board);
  const [state, setState] = useState<BoardState>(() => init(board));
  if (source !== board) {
    setSource(board);
    setState(init(board));
  }

  const [loading, setLoading] = useState<Partial<Record<DealStage, boolean>>>({});
  const [error, setError] = useState<string | null>(null);
  const [menu, setMenu] = useState<DealRow | null>(null);
  const [lossFor, setLossFor] = useState<string | null>(null);
  const [create, setCreate] = useState<{ stage?: DealStage } | null>(null);

  const requested = params.get(STAGE_PARAM);
  const focus = ids.find((s) => s === requested) ?? null;
  const mobileStage = pickStage(ids, state.totals, requested);
  // Выбранный этап — в адресе без перехода (страница не перезапрашивается): ссылку можно отправить, «обновить» вернёт тот же этап.
  const chooseStage = (stage: DealStage) => {
    const next = new URLSearchParams(window.location.search);
    next.set(STAGE_PARAM, stage);
    window.history.replaceState(null, "", `?${next}`);
  };

  /** Смена этапа (перетаскивание или меню «Сменить этап»): «Проиграна» — через причину; иначе — сразу на странице, затем на сервере. */
  const move = async (deal: DealRow, to: DealStage) => {
    setMenu(null);
    if (deal.stage === to) return;
    if (to === "Lost") return setLossFor(deal.id);
    setError(null);
    const before = state;
    const next = applyMove(state.columns, state.totals, deal.id, to, (s) => stageProbability(stages, s));
    if (next) setState(next);
    try {
      await bff(`crm/deals/${deal.id}/stage`, json("POST", { stage: to }));
    } catch (e) {
      if (next) setState(before);
      setError(t("Не удалось перенести «{name}»: {error}", { name: deal.title, error: e instanceof Error ? e.message : String(e) }));
      return;
    }
    // Итоги и колонки — заново с сервера (вероятности и суммы — как он их посчитал).
    router.refresh();
  };

  /** «ещё N»: следующая страница колонки с теми же отборами и порядком. */
  const more = async (stage: DealStage) => {
    const column = state.columns.find((c) => c.stage === stage);
    if (!column || loading[stage] || column.items.length >= column.total) return;
    setLoading((l) => ({ ...l, [stage]: true }));
    try {
      const page = await bff<Page<DealRow>>(`crm/deals?${filterQuery(params, { stage: `board:${stage}`, page: column.page + 1, pageSize: COLUMN_PAGE })}`);
      setState((s) => ({ ...s, columns: s.columns.map((c) => (c.stage === stage ? appendPage(c, page.items, page.total) : c)) }));
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setLoading((l) => ({ ...l, [stage]: false }));
    }
  };

  const filtered = hasFilters(params) || (!isBoard && !!params.get("stage"));
  const found = isBoard ? state.totals.reduce((s, x) => s + x.deals, 0) : (table?.total ?? 0);
  const nothing = filtered && found === 0;
  const exportHref = `/bff/api/crm/deals/xlsx?${filterQuery(params, { stage: isBoard ? "board" : params.get("stage") })}`;
  const sort = sortValue(params);
  const onSort = (value: string) => {
    const [key, desc] = value.split(":");
    apply({ sort: key || null, desc: desc ? "true" : null });
  };

  return (
    <div className={`${palette.palette} ${styles.deals} min-h-full ${isBoard ? "lg:flex lg:h-full lg:min-h-fit lg:flex-col" : ""}`}>
      <div className={`mx-auto flex w-full max-w-[1800px] flex-col gap-3.5 px-4 pb-10 pt-4 lg:gap-5 lg:px-8 lg:pt-7 ${isBoard ? "lg:flex-[1_1_0px]" : ""}`}>
        <Header exportHref={exportHref} onCreate={() => setCreate({})} />

        {error && (
          <div role="alert" className="flex items-start gap-3 rounded-xl border border-bad/30 bg-bad-soft px-4 py-3 text-sm text-[var(--ov-bad-ink)]">
            <span className="min-w-0 flex-1">{error}</span>
            <button type="button" onClick={() => setError(null)} className={`-m-1 grid size-7 shrink-0 place-items-center rounded-md hover:bg-bad/10 ${focusRing}`}>
              <X className="size-4" aria-hidden />
              <span className="sr-only">{t("Закрыть")}</span>
            </button>
          </div>
        )}

        {/* Десктоп: отборы, полоса этапов, доска (или таблица). */}
        <div className={`flex flex-col gap-5 max-lg:hidden ${isBoard ? "lg:flex-[1_1_0px]" : ""}`}>
          <DealFiltersBar form={form} board={isBoard} params={params} apply={apply} />
          <div aria-busy={pending || undefined} className={`flex flex-col gap-5 transition-opacity ${pending ? "opacity-60" : ""} ${isBoard ? "flex-[1_1_0px]" : ""}`}>
            {nothing ? (
              <NothingFound onReset={() => apply(RESET)} />
            ) : isBoard ? (
              <>
                <StageStrip stages={stages} totals={state.totals} focus={focus} onFocus={chooseStage} />
                <div className="flex min-h-[440px] flex-[1_1_0px] flex-col">
                  <DealBoard
                    stages={stages}
                    columns={state.columns}
                    totals={state.totals}
                    focus={focus}
                    onMove={move}
                    onMenu={setMenu}
                    onCreate={(stage) => setCreate({ stage })}
                    onMore={more}
                    loading={loading}
                  />
                </div>
              </>
            ) : (
              table && <DealsTable data={table} onMenu={setMenu} />
            )}
          </div>
        </div>

        {/* Телефон: поиск и фильтры, один этап за раз (или список таблицы). */}
        <div className="flex min-w-0 flex-col gap-3.5 lg:hidden">
          <DealFiltersMobile form={form} board={isBoard} params={params} apply={apply} exportHref={exportHref} />
          <div aria-busy={pending || undefined} className={`flex min-w-0 flex-col gap-3.5 transition-opacity ${pending ? "opacity-60" : ""}`}>
            {nothing ? (
              <NothingFound onReset={() => apply(RESET)} />
            ) : isBoard ? (
              <DealsMobile
                stages={stages}
                totals={state.totals}
                columns={state.columns}
                stage={mobileStage}
                onStage={chooseStage}
                sort={sort}
                onSort={onSort}
                onMenu={setMenu}
                onMore={more}
                loading={!!loading[mobileStage]}
              />
            ) : (
              table && <DealsTable data={table} onMenu={setMenu} />
            )}
          </div>
        </div>
      </div>

      <DealActionsSheet deal={menu} form={form} onClose={() => setMenu(null)} onMove={move} />
      <LossSheet open={lossFor !== null} onClose={() => setLossFor(null)} form={form} dealId={lossFor} />
      <DealFormSheet open={create !== null} onClose={() => setCreate(null)} form={form} deal={null} stage={create?.stage} />
    </div>
  );
}

/** Шапка: путь «OneBase / CRM / Сделки», заголовок и подзаголовок, «Экспорт» и «Новая сделка»; на телефоне — заголовок и круглая «+». */
function Header({ exportHref, onCreate }: { exportHref: string; onCreate: () => void }) {
  const t = useT();
  return (
    <header className="flex items-center justify-between gap-x-6 gap-y-4 lg:items-end">
      <div className="min-w-0">
        <nav aria-label={t("Навигация")} className="mb-2 flex items-center gap-1.5 text-xs text-ink-3 max-lg:hidden">
          <Link href="/" className={`rounded hover:text-ink ${focusRing}`}>
            OneBase
          </Link>
          <span aria-hidden>/</span>
          <Link href="/crm" className={`rounded hover:text-ink ${focusRing}`}>
            {t("CRM")}
          </Link>
          <span aria-hidden>/</span>
          <span className="text-ink-2" aria-current="page">
            {t("Сделки")}
          </span>
        </nav>
        <h1 className="text-[24px] font-semibold leading-tight tracking-[-0.5px] text-ink lg:text-[28px]">{t("Сделки")}</h1>
        <p className="mt-1.5 text-sm text-ink-2 max-lg:hidden">{t("Воронка продаж: от лида до монтажа и запуска")}</p>
      </div>
      <div className="flex shrink-0 items-center gap-3">
        <a href={exportHref} download className={`${secondaryButton} max-lg:hidden`}>
          <Download className="size-4" aria-hidden />
          {t("Экспорт")}
        </a>
        <button type="button" onClick={onCreate} className={`${primaryButton} max-lg:hidden`}>
          <Plus className="size-4" aria-hidden />
          {t("Новая сделка")}
        </button>
        <button type="button" onClick={onCreate} aria-label={t("Новая сделка")}
          className={`grid size-10 place-items-center rounded-full bg-accent text-white hover:bg-[var(--ov-accent-hover)] lg:hidden ${focusRing}`}>
          <Plus className="size-5" aria-hidden />
        </button>
      </div>
    </header>
  );
}

/** Отборы ничего не нашли: «Ничего не найдено» и сброс всех отборов (вид и выбранный этап остаются). */
function NothingFound({ onReset }: { onReset: () => void }) {
  const t = useT();
  return (
    <div className="flex flex-col items-center rounded-xl border border-line bg-surface px-6 py-14 text-center">
      <span className="grid size-11 place-items-center rounded-xl bg-accent-soft text-[var(--ov-link)]">
        <SearchX className="size-5" aria-hidden />
      </span>
      <p className="mt-4 text-[15px] font-semibold text-ink">{t("Ничего не найдено")}</p>
      <p className="mt-1.5 max-w-[380px] text-sm leading-relaxed text-ink-2">{t("По заданным отборам сделок нет. Измените поиск или сбросьте фильтры.")}</p>
      <button type="button" onClick={onReset} className={`${secondaryButton} mt-5`}>
        {t("Сбросить фильтры")}
      </button>
    </div>
  );
}

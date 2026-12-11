"use client";

import { ChevronDown, ChevronUp, List, Minus, Network, Plus, Search, X } from "lucide-react";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import {
  deepChild,
  defaultDirector,
  defaultOpenPm,
  fillPct,
  findNode,
  pathTo,
  regionsLabel,
  replacementsByNode,
  searchOrg,
  visibleIds,
  zoomStep,
  type OrgFilter,
  type OrgNode,
  type OrgTree,
  type RegionAgent,
  type RegionPeople,
  type ReplacementCandidate,
  type Replacements,
} from "@/lib/hr-org";
import { FillBar } from "./OrgBits";
import { OrgDesktop } from "./OrgDesktop";
import { OrgEditor, type EditorState } from "./OrgEditor";
import { OrgExport } from "./OrgExport";
import { OrgList } from "./OrgList";
import { OrgMobile } from "./OrgMobile";
import { visibleOrgElement } from "./OrgDrawer";
import { OrgPanel } from "./OrgPanel";
import { AgentPanel } from "./OrgPeople";
import { OrgReplacements, ReplacementPanel } from "./OrgReplacements";
import type { OrgViewProps } from "./orgView";

const FILTERS: { key: OrgFilter; label: string }[] = [
  { key: "all", label: "Все" },
  { key: "vacancies", label: "С вакансиями" },
  { key: "nosvr", label: "Без СВР" },
  { key: "ops", label: "Сети и операции" },
];

/**
 * HR → «Оргструктура»: дерево подчинения со ставками, занятыми и вакансиями. Ноутбук — всё дерево с линиями связей, телефон — вертикальная ветка
 * с аккордеонами PM. Поиск подсвечивает найденное и раскрывает путь, фильтры оставляют руководителей видимыми, «Список» — та же структура таблицей.
 */
export function OrgStructure({ initial }: { initial: OrgTree }) {
  const t = useT();
  const [tree, setTree] = useState(initial);
  const [directorId, setDirectorId] = useState<string | null>(() => defaultDirector(initial.root)?.id ?? null);
  const [deepId, setDeepId] = useState<string | null>(() => deepChild(defaultDirector(initial.root))?.id ?? null);
  const [openPms, setOpenPms] = useState<Set<string>>(() => {
    const pm = defaultOpenPm(deepChild(defaultDirector(initial.root)));
    return new Set(pm ? [pm] : []);
  });
  const [filter, setFilter] = useState<OrgFilter>("all");
  const [view, setView] = useState<"tree" | "list">("tree");
  const [query, setQuery] = useState("");
  const [hitIndex, setHitIndex] = useState(0);
  // Открытые по цепочке карточки: директор → РОП → PM → регион → …; последняя — на экране, «← Назад» — к предыдущей.
  const [trail, setTrail] = useState<string[]>([]);
  const selected = trail.at(-1) ?? null;
  const [toast, setToast] = useState<string | null>(null);
  useEffect(() => {
    if (!toast) return;
    const timer = window.setTimeout(() => setToast(null), 2600);
    return () => window.clearTimeout(timer);
  }, [toast]);
  const [regionAgent, setRegionAgent] = useState<{ agent: RegionAgent; people: RegionPeople } | null>(null);
  const [editor, setEditor] = useState<EditorState | null>(null);
  const [mobileSearch, setMobileSearch] = useState(false);
  const [replacements, setReplacements] = useState<Replacements | null>(null);
  const [replError, setReplError] = useState<string | null>(null);
  const [agent, setAgent] = useState<number | null>(null);
  const [zoom, setZoom] = useState(1);

  // Агенты на замену считаются по трём месяцам продаж — грузятся после дерева, чтобы не задерживать страницу.
  useEffect(() => {
    let alive = true;
    bff<Replacements>("hr/org/replacements")
      .then((r) => alive && setReplacements(r))
      .catch((e: Error) => alive && setReplError(e.message));
    return () => {
      alive = false;
    };
  }, []);

  // Масштаб — удобство этого браузера: запоминается, но без хранилища страница работает так же.
  useEffect(() => {
    try {
      const saved = Number(localStorage.getItem(ZOOM_KEY));
      if (saved >= 0.5 && saved <= 1.6) setZoom(saved);
    } catch {
      // хранилище недоступно — масштаб 100%
    }
  }, []);
  const changeZoom = (next: number) => {
    setZoom(next);
    try {
      localStorage.setItem(ZOOM_KEY, String(next));
    } catch {
      // не запомнится — не страшно
    }
  };
  const byNode = useMemo(() => replacementsByNode(replacements?.candidates ?? []), [replacements]);
  const zoomBox = useRef<HTMLDivElement>(null);
  const [boxWidth, setBoxWidth] = useState<number | null>(null);
  useEffect(() => {
    const el = zoomBox.current;
    if (!el) return;
    const measure = () => setBoxWidth(el.clientWidth || null);
    measure();
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const director = findNode(tree.root, directorId) ?? defaultDirector(tree.root);
  const deep = (deepId ? director?.children.find((c) => c.id === deepId) : null) ?? deepChild(director);
  const visible = useMemo(() => visibleIds(tree.root, filter), [tree, filter]);
  const hits = useMemo(() => searchOrg(tree.root, query).filter((n) => !visible || visible.has(n.id)), [tree, query, visible]);
  const current = hits.length > 0 ? hits[Math.min(hitIndex, hits.length - 1)].id : null;
  const matches = useMemo(() => new Set(hits.map((n) => n.id)), [hits]);

  // Найденное: раскрыть путь (директор, ветка уровнем ниже, PM на телефоне) и прокрутить к карточке.
  useEffect(() => {
    if (!current) return;
    const path = pathTo(tree.root, current) ?? [];
    if (path.length >= 2) setDirectorId(path[0]);
    if (path.length >= 3) setDeepId(path[1]);
    if (path.length >= 4) setOpenPms((s) => (s.has(path[2]) ? s : new Set([...s, path[2]])));
    const timer = window.setTimeout(() => visibleOrgElement(current)?.scrollIntoView({ behavior: "smooth", block: "center" }), 60);
    return () => window.clearTimeout(timer);
  }, [current, tree]);

  // Постоянная ссылка: окно правки (Modal) перефокусирует себя при каждой новой onClose — иначе любая перерисовка страницы уводит фокус из поля.
  const closeEditor = useCallback(() => setEditor(null), []);
  const reload = useCallback(async () => {
    const next = await bff<OrgTree>("hr/org");
    setTree(next);
    return next;
  }, []);

  // Открыть узел — раскрыть путь к его карточке (директор, ветка уровнем ниже, PM на телефоне), чтобы панель подсветила её на дереве.
  const reveal = useCallback(
    (id: string) => {
      const path = pathTo(tree.root, id) ?? [];
      if (path.length >= 2) setDirectorId(path[0]);
      if (path.length >= 3) setDeepId(path[1]);
      if (path.length >= 4) setOpenPms((s) => (s.has(path[2]) ? s : new Set([...s, path[2]])));
    },
    [tree],
  );
  const setSelected = (id: string | null) => {
    if (id) reveal(id);
    setTrail(id ? [id] : []);
  };
  const pushSelected = (id: string) => {
    reveal(id);
    setTrail((tr) => (tr.at(-1) === id ? tr : [...tr, id]));
  };

  // Ссылка «Скопировать ссылку» (/hr/org?node=…) — сразу открыть панель узла; ?filter=vacancies|nosvr|ops — включить фильтр (ссылки с «Обзора»).
  const linked = useRef(false);
  useEffect(() => {
    if (linked.current) return;
    linked.current = true;
    const params = new URLSearchParams(window.location.search);
    const f = params.get("filter");
    if (f && FILTERS.some((x) => x.key === f)) setFilter(f as OrgFilter);
    const id = params.get("node");
    if (id && findNode(tree.root, id)) {
      reveal(id);
      setTrail([id]);
    }
  }, [tree, reveal]);

  const onDirector = (id: string) => {
    setDirectorId(id);
    const d = findNode(tree.root, id);
    const nextDeep = deepChild(d);
    setDeepId(nextDeep?.id ?? null);
    const pm = defaultOpenPm(nextDeep);
    setOpenPms(new Set(pm ? [pm] : []));
  };

  const props: OrgViewProps = {
    tree,
    director,
    deep,
    visible,
    matches,
    current,
    openPms,
    onDirector,
    onDeep: (id) => setDeepId(id),
    onTogglePm: (id) =>
      setOpenPms((s) => {
        const next = new Set(s);
        if (next.has(id)) next.delete(id);
        else next.add(id);
        return next;
      }),
    onOpen: (id) => setSelected(id),
    replacements: byNode,
    zoom,
  };

  const step = (d: 1 | -1) => setHitIndex((i) => (hits.length === 0 ? 0 : (Math.min(i, hits.length - 1) + d + hits.length) % hits.length));
  const searchBox = (autoFocus: boolean) => (
    <div className="relative flex h-10 min-w-0 flex-1 items-center rounded-[10px] border border-line bg-surface focus-within:border-accent focus-within:ring-2 focus-within:ring-accent/25 @min-[700px]:w-[260px] @min-[700px]:flex-none">
      <Search aria-hidden className="ml-3 size-4 shrink-0 text-ink-3" strokeWidth={1.8} />
      <input
        type="search"
        value={query}
        autoFocus={autoFocus}
        onChange={(e) => {
          setQuery(e.target.value);
          setHitIndex(0);
        }}
        onKeyDown={(e) => {
          if (e.key === "Enter") {
            e.preventDefault();
            step(e.shiftKey ? -1 : 1);
          }
          if (e.key === "Escape") setQuery("");
        }}
        placeholder={t("Найти сотрудника или регион")}
        aria-label={t("Найти сотрудника или регион")}
        className="h-full min-w-0 flex-1 bg-transparent px-2.5 text-[14px] text-ink outline-none placeholder:text-ink-3 [&::-webkit-search-cancel-button]:hidden"
      />
      {query.trim().length >= 2 && (
        <span className="mr-1 flex shrink-0 items-center gap-0.5 text-[12px] tabular-nums text-ink-3">
          {hits.length === 0 ? t("не найдено") : t("{i} из {n}", { i: Math.min(hitIndex, hits.length - 1) + 1, n: hits.length })}
          {hits.length > 1 && (
            <>
              <button type="button" onClick={() => step(-1)} aria-label={t("Предыдущий")} className="grid size-6 place-items-center rounded-md hover:bg-muted">
                <ChevronUp aria-hidden className="size-3.5" />
              </button>
              <button type="button" onClick={() => step(1)} aria-label={t("Следующий")} className="grid size-6 place-items-center rounded-md hover:bg-muted">
                <ChevronDown aria-hidden className="size-3.5" />
              </button>
            </>
          )}
        </span>
      )}
      {query && (
        <button type="button" onClick={() => setQuery("")} aria-label={t("Очистить")} className="mr-1.5 grid size-6 shrink-0 place-items-center rounded-md text-ink-3 hover:bg-muted">
          <X aria-hidden className="size-3.5" />
        </button>
      )}
    </div>
  );

  const selectedNode = findNode(tree.root, selected);
  const agentCandidate = replacements?.candidates.find((c) => c.agentId === agent) ?? null;

  return (
    <div className="@container pb-24 lg:pb-6">
      {/* Панель инструментов: фильтры слева, поиск, «Дерево / Список», экспорт и «Добавить ставку» справа. */}
      <div className="mb-5 hidden flex-wrap items-center justify-between gap-3 @min-[700px]:flex">
        <div className="hidden flex-wrap gap-2 @min-[1100px]:flex">
          {FILTERS.map((f) => (
            <button
              key={f.key}
              type="button"
              aria-pressed={filter === f.key}
              onClick={() => setFilter(f.key)}
              className={`h-9 rounded-full border px-3.5 text-[13px] font-medium transition-colors ${
                filter === f.key ? "border-ink bg-ink text-surface-solid" : "border-line bg-surface text-ink-2 hover:text-ink"
              }`}
            >
              {t(f.label)}
            </button>
          ))}
        </div>
        <div className="flex flex-wrap items-center gap-2.5">
          {searchBox(false)}
          <div className="flex h-10 items-center rounded-[10px] border border-line bg-surface p-1" role="group" aria-label={t("Вид")}>
            {(
              [
                ["tree", t("Дерево"), Network],
                ["list", t("Список"), List],
              ] as const
            ).map(([key, label, Icon]) => (
              <button
                key={key}
                type="button"
                aria-pressed={view === key}
                onClick={() => setView(key)}
                className={`flex h-full items-center gap-1.5 rounded-[7px] px-3 text-[13.5px] ${view === key ? "bg-muted font-semibold text-ink" : "text-ink-2 hover:text-ink"}`}
              >
                <Icon aria-hidden className="size-4" strokeWidth={1.8} />
                {label}
              </button>
            ))}
          </div>
          <ZoomControls zoom={zoom} onZoom={changeZoom} />
          <OrgExport tree={tree} />
          {tree.canEdit && (
            <button
              type="button"
              onClick={() => setEditor({ mode: "create", parentId: deep?.id ?? director?.id ?? null })}
              className="flex h-10 items-center gap-1.5 rounded-[10px] bg-accent px-4 text-[13.5px] font-semibold text-white hover:bg-accent-strong"
            >
              <Plus aria-hidden className="size-4" strokeWidth={2.2} />
              {t("Добавить ставку")}
            </button>
          )}
        </div>
      </div>

      {/* Телефон: поиск по кнопке, «Добавить ставку» — рядом. */}
      <div className="mb-3 flex items-center gap-2 @min-[700px]:hidden">
        {mobileSearch || query ? (
          searchBox(true)
        ) : (
          <span className="min-w-0 flex-1 truncate text-[13px] text-ink-3">{t("Штатное расписание")}</span>
        )}
        <ZoomControls zoom={zoom} onZoom={changeZoom} compact />
        <button
          type="button"
          onClick={() => {
            setMobileSearch((v) => !v);
            if (mobileSearch) setQuery("");
          }}
          aria-label={t("Поиск")}
          aria-pressed={mobileSearch}
          className="grid size-10 shrink-0 place-items-center rounded-full border border-line bg-surface text-ink-2"
        >
          {mobileSearch ? <X aria-hidden className="size-4" /> : <Search aria-hidden className="size-4" strokeWidth={1.8} />}
        </button>
        {tree.canEdit && (
          <button
            type="button"
            onClick={() => setEditor({ mode: "create", parentId: deep?.id ?? director?.id ?? null })}
            aria-label={t("Добавить ставку")}
            className="grid size-10 shrink-0 place-items-center rounded-full bg-accent text-white"
          >
            <Plus aria-hidden className="size-4" strokeWidth={2.2} />
          </button>
        )}
      </div>

      <div data-org-print>
      {director && <Kpi node={director} />}

      <OrgReplacements data={replacements} error={replError} onOpen={setAgent} />
      {/* Масштаб: уменьшение даёт дереву больше места (раскладка шире экрана в 1/zoom раз), увеличение растягивает ту же раскладку
          с прокруткой вбок — дерево не переключается на вертикальную ветку. */}
      <div ref={zoomBox} className="overflow-x-auto overscroll-x-contain">
      <div style={{ zoom, width: boxWidth ? (zoom >= 1 ? boxWidth : boxWidth / zoom) : undefined }} className="@container/tree">
        {view === "list" ? (
          <OrgList tree={tree} visible={visible} matches={matches} current={current} onOpen={setSelected} />
        ) : (
          <>
            <div className="hidden @min-[1100px]/tree:block">
              <OrgDesktop {...props} />
            </div>
            <div className="mx-auto max-w-[720px] @min-[1100px]/tree:hidden">
              <OrgMobile {...props} filter={filter} onFilter={setFilter} />
            </div>
          </>
        )}
      </div>
      </div>
      </div>

      {selectedNode && !regionAgent && (
        <OrgPanel
          node={selectedNode}
          tree={tree}
          onClose={() => setSelected(null)}
          onOpen={pushSelected}
          onBack={trail.length > 1 ? () => setTrail((t) => t.slice(0, -1)) : undefined}
          backTitle={trail.length > 1 ? (findNode(tree.root, trail[trail.length - 2])?.title.split(" · ")[0] ?? "") : undefined}
          onRegionAgent={(agent, people) => setRegionAgent({ agent, people })}
          onEdit={(focus) => setEditor({ mode: "edit", id: selectedNode.id, focus })}
          onAdd={() => setEditor({ mode: "create", parentId: selectedNode.id })}
          onAssign={(id) => setEditor({ mode: "edit", id, focus: "person" })}
          onDeleted={async () => {
            await reload();
            setTrail((tr) => tr.slice(0, -1));
            setToast(t("Ставка удалена"));
          }}
          onToast={setToast}
          suspended={editor !== null}
          replacements={byNode.get(selectedNode.id) ?? []}
          onAgent={(id) => {
            setSelected(null);
            setAgent(id);
          }}
        />
      )}
      {regionAgent && selectedNode && (
        <AgentPanel
          agent={regionAgent.agent}
          region={selectedNode.title}
          canConfirm={replacements?.canConfirm ?? false}
          canRequest={regionAgent.people.canRequest}
          onBack={() => setRegionAgent(null)}
          onClose={() => {
            setRegionAgent(null);
            setSelected(null);
          }}
        />
      )}
      {agentCandidate && replacements && (
        <ReplacementPanel
          candidate={agentCandidate}
          data={replacements}
          onClose={() => setAgent(null)}
          onChanged={(next: ReplacementCandidate) =>
            setReplacements((r) => (r ? { ...r, candidates: r.candidates.map((c) => (c.agentId === next.agentId ? next : c)) } : r))
          }
        />
      )}
      {editor && (
        <OrgEditor
          state={editor}
          tree={tree}
          onClose={closeEditor}
          onSaved={async (id) => {
            await reload();
            setEditor(null);
            // Правка открытого узла — панель остаётся на нём; новая ставка или назначение в регион — их панель с «‹ Назад».
            pushSelected(id);
            setToast(t("Сохранено"));
          }}
          onDeleted={async () => {
            await reload();
            setEditor(null);
            setTrail((tr) => tr.filter((x) => x !== (editor?.mode === "edit" ? editor.id : null)));
            setToast(t("Ставка удалена"));
          }}
        />
      )}
      {toast && (
        <div
          role="status"
          className={`fixed bottom-[calc(88px+env(safe-area-inset-bottom))] left-1/2 z-[60] max-w-[calc(100vw-32px)] -translate-x-1/2 truncate rounded-full border border-line-strong bg-surface-solid px-4 py-2.5 text-[13.5px] font-medium text-ink shadow-xl lg:bottom-8 ${
            // Открыта панель узла — по центру панели над её кнопками, а не поперёк её края.
            selectedNode ? "md:bottom-[140px] md:left-auto md:right-[calc(min(480px,50vw)/2)] md:max-w-[min(440px,calc(50vw-40px))] md:translate-x-1/2" : ""
          }`}
        >
          {toast}
        </div>
      )}
    </div>
  );
}

const ZOOM_KEY = "onebase-org-zoom";

/** Масштаб структуры: «−», процент (нажатие — 100%), «+». */
function ZoomControls({ zoom, onZoom, compact = false }: { zoom: number; onZoom: (z: number) => void; compact?: boolean }) {
  const t = useT();
  const btn = "grid h-full w-9 place-items-center text-ink-2 hover:text-ink disabled:opacity-40";
  return (
    <div className={`flex h-10 shrink-0 items-center overflow-hidden border border-line bg-surface ${compact ? "rounded-full" : "rounded-[10px]"}`} role="group" aria-label={t("Масштаб структуры")}>
      <button type="button" onClick={() => onZoom(zoomStep(zoom, -1))} disabled={zoom <= 0.5} aria-label={t("Уменьшить")} title={t("Уменьшить")} className={btn}>
        <Minus aria-hidden className="size-4" strokeWidth={2} />
      </button>
      <button
        type="button"
        onClick={() => onZoom(1)}
        title={t("Вернуть 100%")}
        className={`h-full min-w-[46px] border-x border-line px-1.5 text-[12.5px] tabular-nums text-ink-2 hover:text-ink ${compact ? "max-[379px]:hidden" : ""}`}
      >
        {Math.round(zoom * 100)}%
      </button>
      <button type="button" onClick={() => onZoom(zoomStep(zoom, 1))} disabled={zoom >= 1.6} aria-label={t("Увеличить")} title={t("Увеличить")} className={btn}>
        <Plus aria-hidden className="size-4" strokeWidth={2} />
      </button>
    </div>
  );
}

/** Итоги раскрытой ветки: ставки, занято, вакансии, регионы без СВР, регионы и PM. */
function Kpi({ node }: { node: OrgNode }) {
  const t = useT();
  const pct = fillPct(node.total);
  const block = node.departmentName ?? node.title;
  const cell = "flex min-w-0 flex-col justify-center gap-1.5 px-6 py-5 first:pl-6 [&:not(:first-child)]:border-l [&:not(:first-child)]:border-line";
  const big = "text-[30px] font-bold leading-none tabular-nums";
  return (
    <>
      <div className="mb-8 hidden grid-cols-5 rounded-2xl border border-line bg-surface @min-[1100px]:grid">
        <div className={cell}>
          <span className="line-clamp-2 text-[13px] text-ink-2">{t("Ставок в блоке «{name}»", { name: block })}</span>
          <span className={`${big} text-ink`}>{node.total.positions}</span>
        </div>
        <div className={cell}>
          <span className="text-[13px] text-ink-2">{t("Занято")}</span>
          <span className="flex items-baseline gap-2.5">
            <span className={`${big} text-ink`}>{node.total.filled}</span>
            {pct !== null && <span className="text-[13px] text-ink-2">{t("{pct}% укомплектовано", { pct })}</span>}
          </span>
          <FillBar s={node.total} className="mt-1 max-w-[280px]" />
        </div>
        <div className={cell}>
          <span className="text-[13px] text-ink-2">{t("Открытых вакансий")}</span>
          <span className="flex items-baseline gap-2.5">
            <span className={`${big} ${node.total.vacancies > 0 ? "text-bad" : "text-ink"}`}>{node.total.vacancies}</span>
            <span className="text-[13px] text-ink-2">{t("по всему блоку")}</span>
          </span>
        </div>
        <div className={cell}>
          <span className="text-[13px] text-ink-2">{t("Регионов без СВР")}</span>
          <span className="flex items-baseline gap-2.5">
            <span className={`${big} ${node.regionsWithoutSvr > 0 ? "text-warn" : "text-ink"}`}>{node.regionsWithoutSvr}</span>
            <span className="text-[13px] text-ink-2">{t("вакансия / общий")}</span>
          </span>
        </div>
        <div className={cell}>
          <span className="text-[13px] text-ink-2">{t("Регионов и филиалов")}</span>
          <span className="flex items-baseline gap-2.5">
            <span className={`${big} text-ink`}>{node.regions}</span>
            {node.pms > 0 && <span className="text-[13px] text-ink-2">{t("у {n} PM", { n: node.pms })}</span>}
          </span>
        </div>
      </div>

      <div className="mx-auto mb-1 max-w-[720px] rounded-2xl border border-line bg-surface p-4 @min-[1100px]:hidden">
        <div className="grid grid-cols-3 gap-2">
          <span>
            <span className={`${big} block text-ink`}>{node.total.positions}</span>
            <span className="text-[12.5px] text-ink-2">{t("ставок")}</span>
          </span>
          <span>
            <span className={`${big} block text-ink`}>{node.total.filled}</span>
            <span className="text-[12.5px] text-ink-2">{t("занято")}</span>
          </span>
          <span>
            <span className={`${big} block ${node.total.vacancies > 0 ? "text-bad" : "text-ink"}`}>{node.total.vacancies}</span>
            <span className="text-[12.5px] text-ink-2">{t("вакансий")}</span>
          </span>
        </div>
        <FillBar s={node.total} className="mt-3" />
        <div className="mt-3 flex flex-wrap gap-x-4 gap-y-1 text-[12.5px] text-ink-2">
          {node.regionsWithoutSvr > 0 && <span className="text-warn">{t("{regions} без СВР", { regions: regionsLabel(node.regionsWithoutSvr, t) })}</span>}
          {node.regions > 0 && <span>{[regionsLabel(node.regions, t), node.pms > 0 ? t("{n} PM", { n: node.pms }) : null].filter(Boolean).join(" · ")}</span>}
        </div>
      </div>
    </>
  );
}

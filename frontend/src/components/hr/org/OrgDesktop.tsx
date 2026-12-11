"use client";

import { CornerDownRight, ListTree, UserRoundX } from "lucide-react";
import { useLayoutEffect, useRef, useState } from "react";
import { useT } from "@/i18n/client";
import { hasStructure, metaLine, positionsLabel, regionsLabel, type OrgNode } from "@/lib/hr-org";
import { Avatar, FillBar, FilledOf, OrgLegend, PersonName, RoleLabel, SubordinationPill, SvrLine, toneSoft, VacBadge } from "./OrgBits";
import { roleIcon } from "./orgIcons";
import { useSubordinationLabel, type OrgViewProps } from "./orgView";

type Link = { d: string; dots: [number, number][] };

/**
 * Линии подчинения поверх дерева: от низа карточки руководителя (data-link-parent="k") к верху карточек подчинённых (data-link-child="k").
 * Координаты — от реальных прямоугольников карточек, пересчёт при любом изменении размеров (ResizeObserver), а не хардкод.
 */
function useLinks(deps: unknown[]) {
  const ref = useRef<HTMLDivElement>(null);
  const [links, setLinks] = useState<Link[]>([]);
  useLayoutEffect(() => {
    const el = ref.current;
    if (!el) return;
    const compute = () => {
      const box = el.getBoundingClientRect();
      // Под CSS zoom прямоугольники карточек — в экранных пикселях, а линии рисуются внутри масштабированного блока: делим на масштаб.
      const k = el.offsetWidth > 0 ? box.width / el.offsetWidth : 1;
      const groups = new Map<string, { parent?: DOMRect; children: DOMRect[] }>();
      const group = (k: string) => groups.get(k) ?? (groups.set(k, { children: [] }), groups.get(k)!);
      el.querySelectorAll<HTMLElement>("[data-link-parent]").forEach((p) => (group(p.dataset.linkParent!).parent = p.getBoundingClientRect()));
      el.querySelectorAll<HTMLElement>("[data-link-child]").forEach((c) => group(c.dataset.linkChild!).children.push(c.getBoundingClientRect()));
      const out: Link[] = [];
      for (const g of groups.values()) {
        if (!g.parent || g.children.length === 0 || g.parent.width === 0) continue;
        const px = Math.round((g.parent.left + g.parent.width / 2 - box.left) / k);
        const py = Math.round((g.parent.bottom - box.top) / k);
        const tops = g.children.filter((r) => r.width > 0).map((r) => ({ x: Math.round((r.left + r.width / 2 - box.left) / k), y: Math.round((r.top - box.top) / k) }));
        if (tops.length === 0) continue;
        const bus = Math.round(py + (Math.min(...tops.map((x) => x.y)) - py) / 2);
        const xs = [px, ...tops.map((x) => x.x)];
        let d = `M${px} ${py}V${bus}M${Math.min(...xs)} ${bus}H${Math.max(...xs)}`;
        for (const x of tops) d += `M${x.x} ${bus}V${x.y}`;
        out.push({ d, dots: [[px, py], ...tops.map((x) => [x.x, x.y] as [number, number])] });
      }
      setLinks(out);
    };
    compute();
    const ro = new ResizeObserver(compute);
    ro.observe(el);
    el.querySelectorAll("[data-link-parent],[data-link-child]").forEach((n) => ro.observe(n));
    return () => ro.disconnect();
  }, deps);
  return { ref, links };
}

const card = "rounded-2xl border bg-surface text-left transition-[border-color,box-shadow] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent/60";

/** Подсветка найденного: рамка accent; текущий результат поиска — ещё и тень. */
function mark(props: OrgViewProps, id: string) {
  if (props.current === id) return "border-accent ring-2 ring-accent/50 shadow-lg";
  if (props.matches.has(id)) return "border-accent";
  return "border-line hover:border-line-strong";
}

export function OrgDesktop(props: OrgViewProps) {
  const t = useT();
  const pill = useSubordinationLabel();
  const { tree, director, deep, visible } = props;
  const shown = (n: OrgNode) => !visible || visible.has(n.id);
  const level2 = (director?.children ?? []).filter(shown);
  const level3 = (deep?.children ?? []).filter(shown);
  const { ref, links } = useLinks([director?.id, deep?.id, visible, props.current, level2.length, level3.length, props.zoom, props.replacements]);
  const directors = tree.root.filter(shown);
  const hasGroup = level3.some((n) => n.kind === "group");

  return (
    <div ref={ref} className="relative">
      <div className="mb-3.5 flex items-center gap-4">
        <h2 className="shrink-0 text-[12px] font-semibold uppercase tracking-[0.06em] text-ink-2">{t("Управляющая команда")}</h2>
        <span aria-hidden className="h-px flex-1 bg-line" />
        <span className="shrink-0 text-[12.5px] text-ink-3">{t("директора на одном уровне")}</span>
      </div>

      <div className="grid gap-5" style={{ gridTemplateColumns: `repeat(${Math.min(Math.max(directors.length, 1), 6)}, minmax(0, 1fr))` }}>
        {directors.map((d) => (
          <DirectorCard key={d.id} node={d} active={d.id === director?.id} {...props} />
        ))}
      </div>

      {director && level2.length > 0 && (
        <>
          <Gap label={pill(director)} />
          <div className="grid items-stretch gap-5" style={{ gridTemplateColumns: level2.map((n) => (n.id === deep?.id ? "minmax(0, 2.5fr)" : "minmax(0, 1fr)")).join(" ") }}>
            {level2.map((n) =>
              n.children.some((c) => c.children.length > 0) ? (
                <BigHeadCard key={n.id} node={n} parentLink {...props} />
              ) : n.children.length > 0 ? (
                <HeadWithMembers key={n.id} node={n} {...props} />
              ) : (
                <RoleCard key={n.id} node={n} link="l1" {...props} />
              ),
            )}
          </div>
        </>
      )}

      {deep && level3.length > 0 && (
        <>
          <Gap label={pill(deep)} />
          <div className="grid items-start gap-5" style={{ gridTemplateColumns: `repeat(${level3.length}, minmax(0, 1fr))` }}>
            {level3.map((n) =>
              n.kind === "group" ? (
                <GroupColumn key={n.id} node={n} {...props} />
              ) : n.kind === "pm" || n.children.some((c) => c.kind === "region") ? (
                <PmColumn key={n.id} node={n} {...props} />
              ) : (
                <div key={n.id} className="grid min-w-0 grid-cols-[minmax(0,1fr)] gap-3">
                  <RoleCard node={n} link="l2" {...props} />
                </div>
              ),
            )}
          </div>
          {!hasGroup && <OrgLegend className="mt-5 max-w-[320px]" />}
        </>
      )}

      <svg aria-hidden className="pointer-events-none absolute inset-0 z-10 h-full w-full overflow-visible">
        {links.map((l, i) => (
          <g key={i}>
            <path d={l.d} fill="none" stroke="var(--color-accent)" strokeWidth={2} strokeLinejoin="round" />
            {l.dots.map(([x, y], j) => (
              <circle key={j} cx={x} cy={y} r={5} fill="var(--color-accent)" stroke="var(--color-page)" strokeWidth={2} />
            ))}
          </g>
        ))}
      </svg>
    </div>
  );
}

/** Промежуток между уровнями: по нему идут линии, слева — пилюля «Подчиняются …». */
function Gap({ label }: { label: string }) {
  return (
    <div className="relative h-[72px]">
      <div className="absolute left-0 top-1">
        <SubordinationPill label={label} />
      </div>
    </div>
  );
}

function DirectorCard({ node, active, ...props }: { node: OrgNode; active: boolean } & OrgViewProps) {
  const t = useT();
  const filled = hasStructure(node);
  return (
    <button
      type="button"
      data-org-id={node.id}
      data-link-parent={active && node.children.length > 0 ? "l1" : undefined}
      onClick={() => (filled && !active ? props.onDirector(node.id) : props.onOpen(node.id))}
      className={`${card} flex min-h-[170px] flex-col p-5 ${
        active ? "border-accent bg-[linear-gradient(180deg,var(--color-accent-soft),var(--color-surface)_70%)] ring-1 ring-accent/40" : mark(props, node.id)
      } ${props.current === node.id ? "ring-2 ring-accent/50" : ""}`}
    >
      <RoleLabel node={node} />
      <div className="mt-4 flex min-w-0 items-center gap-3">
        <Avatar name={node.personName} tone={node.tone} />
        <div className="min-w-0">
          <PersonName node={node} className="block truncate text-[15px] font-bold text-ink" />
          {active && node.meta && <span className="mt-0.5 line-clamp-2 text-[13px] leading-snug text-ink-2">{node.meta}</span>}
        </div>
      </div>
      <div className="mt-auto pt-4">
        {filled ? (
          <>
            <div className="mb-2 flex items-center justify-between gap-2">
              <FilledOf s={node.total} />
              <VacBadge n={node.total.vacancies} />
            </div>
            <FillBar s={node.total} />
          </>
        ) : (
          <span className="flex items-center gap-1.5 text-[13px] text-ink-3">
            <ListTree aria-hidden className="size-3.5" strokeWidth={1.8} />
            {t("Структура не заполнена")}
          </span>
        )}
      </div>
    </button>
  );
}

/** Широкая карточка руководителя с ветками (РОП): итоги ветки справа, полоска внизу. */
function BigHeadCard({ node, parentLink, ...props }: { node: OrgNode; parentLink: boolean } & OrgViewProps) {
  const t = useT();
  const isDeep = props.deep?.id === node.id;
  return (
    <button
      type="button"
      data-org-id={node.id}
      data-link-child="l1"
      data-link-parent={parentLink && isDeep ? "l2" : undefined}
      onClick={() => (isDeep ? props.onOpen(node.id) : props.onDeep(node.id))}
      className={`${card} flex h-full flex-col p-[22px] ${mark(props, node.id)}`}
    >
      <RoleLabel node={node} />
      <div className="mt-5 flex flex-wrap items-center gap-x-6 gap-y-3">
        <div className="flex min-w-0 flex-1 items-center gap-3.5">
          <Avatar name={node.personName} tone={node.tone} size={42} />
          <div className="min-w-0">
            <PersonName node={node} className="block truncate text-[17px] font-bold text-ink" />
            <span className="mt-0.5 block truncate text-[13px] text-ink-2">{metaLine(node, t)}</span>
          </div>
        </div>
        <div className="flex shrink-0 items-end gap-7 tabular-nums">
          <Figure value={node.total.positions} label={t("ставок")} />
          <Figure value={node.total.filled} label={t("занято")} />
          <Figure value={node.total.vacancies} label={t("вакансий")} tone={node.total.vacancies > 0 ? "text-bad" : undefined} />
        </div>
      </div>
      <div className="mt-auto pt-6">
        <FillBar s={node.total} size={6} />
      </div>
    </button>
  );
}

function Figure({ value, label, tone }: { value: number; label: string; tone?: string }) {
  return (
    <span className="flex flex-col items-center">
      <span className={`text-[26px] font-bold leading-none ${tone ?? "text-ink"}`}>{value}</span>
      <span className="mt-1.5 text-[12px] text-ink-3">{label}</span>
    </span>
  );
}

/** Руководитель с подчинёнными без своих веток (РОП экспорта → менеджеры): подчинённые — списком в карточке. */
function HeadWithMembers({ node, ...props }: { node: OrgNode } & OrgViewProps) {
  const t = useT();
  return (
    <div data-link-child="l1" className={`${card} flex h-full flex-col p-5 ${mark(props, node.id)}`} data-org-id={node.id}>
      <button type="button" onClick={() => props.onOpen(node.id)} className="text-left focus-visible:outline-none">
        <RoleLabel node={node} />
        <div className="mt-3.5 flex min-w-0 items-center gap-3">
          <Avatar name={node.personName} tone={node.tone} />
          <div className="min-w-0">
            <PersonName node={node} className="block truncate text-[15px] font-bold text-ink" />
            {node.meta && <span className="block truncate text-[13px] text-ink-2">{node.meta}</span>}
          </div>
        </div>
      </button>
      <div className="mt-3.5 grid gap-2 border-t border-line pt-3">
        {node.children.filter((c) => !props.visible || props.visible.has(c.id)).map((c) => (
          <button
            key={c.id}
            type="button"
            data-org-id={c.id}
            onClick={() => props.onOpen(c.id)}
            className={`flex min-w-0 items-center gap-2.5 rounded-lg px-1 py-0.5 text-left hover:bg-muted ${props.matches.has(c.id) ? "ring-2 ring-accent" : ""}`}
          >
            <Avatar name={c.personName} tone={c.tone} size={30} />
            <PersonName node={c} className="max-w-[60%] shrink-0 truncate text-[14px] font-semibold text-ink" />
            <span className="min-w-0 flex-1 truncate text-right text-[12px] text-ink-3">{c.title}</span>
          </button>
        ))}
        {node.children.length === 0 && <span className="text-[13px] text-ink-3">{t("Подчинённых нет")}</span>}
      </div>
    </div>
  );
}

/** Одиночная роль (аналитик-сверщик) или узел без подчинённых. */
function RoleCard({ node, link, ...props }: { node: OrgNode; link: string } & OrgViewProps) {
  return (
    <button type="button" data-org-id={node.id} data-link-child={link} onClick={() => props.onOpen(node.id)} className={`${card} flex h-full flex-col p-5 ${mark(props, node.id)}`}>
      <RoleLabel node={node} />
      <div className="mt-3.5 flex min-w-0 items-center gap-3">
        <Avatar name={node.personName} tone={node.tone} />
        <div className="min-w-0">
          <PersonName node={node} className="block truncate text-[15px] font-bold text-ink" />
          {node.meta && <span className="block truncate text-[13px] text-ink-2">{node.meta}</span>}
        </div>
      </div>
      <div className="mt-auto pt-4">
        <FilledOf s={node.total} className="mb-2 block" />
        <FillBar s={node.total} />
      </div>
    </button>
  );
}

/** Колонка PM: карточка PM, короткая линия и регионы одним списком. */
function PmColumn({ node, ...props }: { node: OrgNode } & OrgViewProps) {
  const t = useT();
  const regions = node.children.filter((c) => !props.visible || props.visible.has(c.id));
  return (
    <div className="flex min-w-0 flex-col">
      <button type="button" data-org-id={node.id} data-link-child="l2" onClick={() => props.onOpen(node.id)} className={`${card} p-4 ${mark(props, node.id)}`}>
        <div className="flex min-w-0 items-start gap-3">
          <span className="grid size-[34px] shrink-0 place-items-center rounded-lg bg-accent-soft text-[11px] font-bold text-accent-strong">{node.tag ?? "PM"}</span>
          <div className="min-w-0">
            <PersonName node={node} className="block truncate text-[15px] font-bold text-ink" />
            <span className="block text-[12.5px] leading-snug text-ink-2">{node.meta ?? regionsLabel(node.regions, t)}</span>
          </div>
        </div>
        <div className="mb-2 mt-3 flex items-center justify-between gap-2">
          <FilledOf s={node.total} />
          <VacBadge n={node.total.vacancies} />
        </div>
        <FillBar s={node.total} />
      </button>
      {regions.length > 0 && (
        <>
          <span aria-hidden className="mx-auto h-4 w-0.5 bg-accent" />
          <div className="overflow-hidden rounded-2xl border border-accent/35 bg-surface">
            {regions.map((r) => (
              <RegionRow key={r.id} node={r} {...props} />
            ))}
          </div>
        </>
      )}
    </div>
  );
}

function RegionRow({ node, ...props }: { node: OrgNode } & OrgViewProps) {
  const t = useT();
  const hit = props.current === node.id ? "bg-accent-soft ring-2 ring-inset ring-accent" : props.matches.has(node.id) ? "ring-2 ring-inset ring-accent/70" : "";
  return (
    <button
      type="button"
      data-org-id={node.id}
      onClick={() => props.onOpen(node.id)}
      className={`block w-full border-b border-line px-4 py-3 text-left last:border-b-0 hover:bg-muted focus-visible:bg-muted focus-visible:outline-none ${hit}`}
    >
      <div className="flex items-start justify-between gap-2">
        <span className="min-w-0 text-[14px] font-semibold leading-snug text-ink">{node.title}</span>
        <span className="shrink-0 pt-px text-[12.5px] tabular-nums text-ink-2">{t("{filled} из {positions}", { filled: node.total.filled, positions: node.total.positions })}</span>
      </div>
      <div className="mt-1">
        <SvrLine node={node} />
      </div>
      <ReplacementMark count={props.replacements.get(node.id)?.length ?? 0} />
      <div className="mt-2 flex items-center gap-2">
        <FillBar s={node.total} size={3} className="flex-1" />
        <VacBadge n={node.total.vacancies} />
      </div>
    </button>
  );
}

/** «Сети и операции»: шапка группы, роли с иконками, вложенные (мерчендайзеры под КАМ), легенда. */
function GroupColumn({ node, ...props }: { node: OrgNode } & OrgViewProps) {
  const t = useT();
  const roles = node.children.filter((c) => !props.visible || props.visible.has(c.id));
  return (
    <div className="grid min-w-0 grid-cols-[minmax(0,1fr)] gap-3">
      <button type="button" data-org-id={node.id} data-link-child="l2" onClick={() => props.onOpen(node.id)} className={`${card} bg-muted/60 p-4 ${mark(props, node.id)}`}>
        <span className="block text-[15px] font-bold text-ink">{node.title}</span>
        <span className="mt-0.5 block text-[12.5px] leading-snug text-ink-2">{[node.meta, positionsLabel(node.total.positions, t)].filter(Boolean).join(" · ")}</span>
      </button>
      {roles.map((r) => (
        <OpsRoleCard key={r.id} node={r} {...props} />
      ))}
      <OrgLegend />
    </div>
  );
}

function OpsRoleCard({ node, ...props }: { node: OrgNode } & OrgViewProps) {
  const t = useT();
  const Icon = roleIcon(node);
  const nested = node.children.filter((c) => !props.visible || props.visible.has(c.id));
  return (
    <div className={`${card} p-4 ${mark(props, node.id)}`} data-org-id={node.id}>
      <button type="button" onClick={() => props.onOpen(node.id)} className="block w-full text-left focus-visible:outline-none">
        <div className="flex min-w-0 items-start gap-3">
          <span className={`grid size-[34px] shrink-0 place-items-center rounded-lg ${toneSoft[node.tone]}`}>
            <Icon aria-hidden className="size-4" strokeWidth={1.8} />
          </span>
          <div className="min-w-0 flex-1">
            <span className="block truncate text-[12px] font-medium text-ink-3">{node.title}</span>
            {node.personName ? (
              <span className="block text-[15px] font-bold leading-snug text-ink">{node.personName}</span>
            ) : node.meta ? (
              <span className="block text-[15px] font-bold leading-snug text-ink">{node.meta}</span>
            ) : (
              <PersonName node={node} className="block text-[15px] font-bold" />
            )}
          </div>
          <span className="shrink-0 pt-0.5 text-[12.5px] tabular-nums text-ink-2">{t("{filled} из {positions}", { filled: node.own.filled, positions: node.own.positions })}</span>
        </div>
        {node.personName && node.meta && <span className="mt-2 block text-[13px] text-ink-2">{node.meta}</span>}
      </button>
      {nested.map((c) => (
        <button
          key={c.id}
          type="button"
          data-org-id={c.id}
          onClick={() => props.onOpen(c.id)}
          className={`mt-3 flex w-full items-center gap-2.5 border-t border-line pt-3 text-left ${props.matches.has(c.id) ? "rounded-lg ring-2 ring-accent" : ""}`}
        >
          <CornerDownRight aria-hidden className="size-4 shrink-0 text-ink-3" strokeWidth={1.8} />
          <span className="min-w-0 flex-1">
            <span className="block truncate text-[14px] font-semibold text-ink">{c.title}</span>
            <span className={`block text-[12px] ${c.total.filled / Math.max(1, c.total.positions) < 0.5 ? "text-bad" : "text-ink-2"}`}>
              {t("{filled} из {positions} занято", { filled: c.total.filled, positions: c.total.positions })}
            </span>
          </span>
          <VacBadge n={c.total.vacancies} />
        </button>
      ))}
    </div>
  );
}

/** «2 на замену» — ТП региона, которые три месяца подряд выполнили план меньше чем на 30% (список и действия — в «Агентах на замену»). */
export function ReplacementMark({ count }: { count: number }) {
  const t = useT();
  if (count <= 0) return null;
  return (
    <span className="mt-1.5 inline-flex h-5 items-center gap-1 rounded-md bg-bad-soft px-1.5 text-[11.5px] font-semibold text-bad">
      <UserRoundX aria-hidden className="size-3" strokeWidth={2} />
      {t("{n} на замену", { n: count })}
    </span>
  );
}

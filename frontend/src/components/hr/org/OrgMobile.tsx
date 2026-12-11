"use client";

import { ChevronDown, ChevronRight, CornerDownRight, Info } from "lucide-react";
import { useLang, useT } from "@/i18n/client";
import { dativeRole, directionsLabel, directorsLabel, hasStructure, regionsLabel, type OrgFilter, type OrgNode } from "@/lib/hr-org";
import { Avatar, FillBar, FillRing, FilledOf, PersonName, SubordinationPill, SvrLine, toneSoft, toneText, VacBadge } from "./OrgBits";
import { ReplacementMark } from "./OrgDesktop";
import { roleIcon } from "./orgIcons";
import { useSubordinationLabel, type OrgViewProps } from "./orgView";

const FILTERS: { key: OrgFilter; label: string }[] = [
  { key: "all", label: "Все" },
  { key: "vacancies", label: "С вакансиями" },
  { key: "nosvr", label: "Без СВР" },
  { key: "ops", label: "Сети и операции" },
];

/** Найденное поиском — рамка accent; текущий результат — ещё и кольцо. */
const hit = (props: OrgViewProps, id: string) =>
  props.current === id ? "border-accent ring-2 ring-accent/50" : props.matches.has(id) ? "border-accent" : "border-line";

/** Ветка: синяя линия слева и отвод с точкой к каждой карточке. */
function Branch({ children }: { children: React.ReactNode }) {
  return <div className="relative ml-1.5 grid gap-3 border-l-2 border-accent pl-4">{children}</div>;
}

function Stub() {
  return (
    <>
      <span aria-hidden className="absolute -left-4 top-[35px] h-0.5 w-4 bg-accent" />
      <span aria-hidden className="absolute -left-[22px] top-[31px] size-2.5 rounded-full bg-accent ring-2 ring-page" />
    </>
  );
}

function SectionHead({ title, right }: { title: string; right?: string }) {
  return (
    <div className="mb-2.5 mt-6 flex items-baseline justify-between gap-3 px-1">
      <h2 className="min-w-0 truncate text-[12px] font-semibold uppercase tracking-[0.06em] text-ink-2">{title}</h2>
      {right && <span className="shrink-0 text-[12.5px] text-ink-3">{right}</span>}
    </div>
  );
}

export function OrgMobile(props: OrgViewProps & { filter: OrgFilter; onFilter: (f: OrgFilter) => void }) {
  const t = useT();
  const pill = useSubordinationLabel();
  const { tree, director, deep, visible } = props;
  const shown = (n: OrgNode) => !visible || visible.has(n.id);
  const directors = tree.root.filter(shown);
  const level2 = (director?.children ?? []).filter(shown);
  const level3 = (deep?.children ?? []).filter(shown);

  return (
    <div>
      <SectionHead title={t("Управляющая команда")} right={directorsLabel(tree.root.length, t)} />
      <div className="overflow-hidden rounded-2xl border border-line bg-surface">
        {directors.map((d) => {
          const active = d.id === director?.id;
          const filled = hasStructure(d);
          return (
            <button
              key={d.id}
              type="button"
              data-org-id={d.id}
              onClick={() => (filled && !active ? props.onDirector(d.id) : props.onOpen(d.id))}
              className={`block w-full border-b border-line px-4 py-3 text-left last:border-b-0 ${active ? "bg-accent-soft" : "hover:bg-muted"} ${
                props.current === d.id ? "ring-2 ring-inset ring-accent" : ""
              }`}
            >
              <div className="flex items-center gap-3">
                <Avatar name={d.personName} tone={d.tone} size={36} active={active} />
                <div className="min-w-0 flex-1">
                  <PersonName node={d} className="block truncate text-[15px] font-bold text-ink" />
                  <span className={`block truncate text-[12.5px] ${active ? "text-accent-strong" : "text-ink-2"}`}>{d.title}</span>
                </div>
                {filled ? <VacBadge n={d.total.vacancies} /> : <span className="shrink-0 text-[12px] text-ink-3">{t("нет данных")}</span>}
                <ChevronRight aria-hidden className="size-4 shrink-0 text-ink-3" strokeWidth={1.8} />
              </div>
              {active && filled && (
                <div className="mt-2.5 flex items-center gap-3 pl-12">
                  <FillBar s={d.total} className="flex-1" />
                  <span className="shrink-0 text-[12.5px] tabular-nums text-ink-2">{t("{filled} из {positions}", { filled: d.total.filled, positions: d.total.positions })}</span>
                </div>
              )}
            </button>
          );
        })}
      </div>

      {director && level2.length > 0 && (
        <>
          <SectionHead title={t("Подчинение: {name}", { name: director.personName ?? director.title })} right={directionsLabel(level2.length, t)} />
          <div className="mb-3">
            <SubordinationPill label={pill(director)} />
          </div>
          <Branch>
            {level2.map((n) => (
              <Level2 key={n.id} node={n} {...props} />
            ))}
          </Branch>
        </>
      )}

      {deep && (
        <>
          <SectionHead title={deep.title} right={[deep.pms > 0 ? t("{n} PM", { n: deep.pms }) : null, regionsLabel(deep.regions, t)].filter(Boolean).join(" · ")} />
          <div className="-mx-4 mb-3 flex gap-2 overflow-x-auto px-4 pb-1 [scrollbar-width:none]">
            {FILTERS.map((f) => (
              <button
                key={f.key}
                type="button"
                aria-pressed={props.filter === f.key}
                onClick={() => props.onFilter(f.key)}
                className={`h-9 shrink-0 rounded-full border px-4 text-[13.5px] font-medium ${
                  props.filter === f.key ? "border-ink bg-ink text-surface-solid" : "border-line bg-surface text-ink-2 hover:text-ink"
                }`}
              >
                {t(f.label)}
              </button>
            ))}
          </div>
          <p className="mb-3 flex items-start gap-2 px-1 text-[12.5px] leading-snug text-ink-3">
            <Info aria-hidden className="mt-px size-3.5 shrink-0" strokeWidth={1.8} />
            {t("«14 из 27» — занято из ставок, кольцо показывает укомплектованность")}
          </p>
          {level3.length > 0 ? (
            <>
              <div className="mb-3">
                <SubordinationPill label={pill(deep)} />
              </div>
              <Branch>
                {level3.map((n) =>
                  n.kind === "group" ? (
                    <GroupCard key={n.id} node={n} {...props} />
                  ) : n.children.some((c) => c.kind === "region") || n.kind === "pm" ? (
                    <PmAccordion key={n.id} node={n} {...props} />
                  ) : (
                    <Level2 key={n.id} node={n} {...props} />
                  ),
                )}
              </Branch>
            </>
          ) : (
            <p className="rounded-2xl border border-dashed border-line px-4 py-6 text-center text-[13.5px] text-ink-3">{t("Ничего не найдено с этим фильтром")}</p>
          )}
        </>
      )}
    </div>
  );
}

/** Подчинённый директора (РОП, аналитик, РОП экспорта) — карточка с отводом от линии ветки. */
function Level2({ node, ...props }: { node: OrgNode } & OrgViewProps) {
  const t = useT();
  const members = node.children.filter((c) => c.kind === "role" && c.personName && c.children.length === 0);
  const big = node.children.some((c) => c.children.length > 0);
  return (
    <button type="button" data-org-id={node.id} onClick={() => props.onOpen(node.id)} className={`relative block w-full rounded-2xl border bg-surface p-4 text-left ${hit(props, node.id)}`}>
      <Stub />
      <div className="flex items-start gap-3">
        <Avatar name={node.personName} tone={node.tone} size={36} />
        <div className="min-w-0 flex-1">
          <span className={`block truncate text-[11.5px] font-semibold ${toneText[node.tone]}`}>{node.title}</span>
          <PersonName node={node} className="block truncate text-[15.5px] font-bold text-ink" />
          {!big && (members.length > 0 ? (
            <span className="block text-[12.5px] text-ink-2">{t("Менеджеры: {names}", { names: members.map((m) => m.personName).join(", ") })}</span>
          ) : (
            node.meta && <span className="block truncate text-[12.5px] text-ink-2">{node.meta}</span>
          ))}
        </div>
        {big ? <VacBadge n={node.total.vacancies} /> : <span className="shrink-0 pt-4 text-[13px] font-semibold tabular-nums text-ink">{t("{filled} из {positions}", { filled: node.total.filled, positions: node.total.positions })}</span>}
      </div>
      {big && (
        <div className="mt-3 flex items-center gap-3">
          <FillBar s={node.total} className="flex-1" />
          <FilledOf s={node.total} className="shrink-0" />
        </div>
      )}
    </button>
  );
}

/** PM — аккордеон: свёрнутый — итог и полоска, раскрытый — регионы с кольцами укомплектованности. */
function PmAccordion({ node, ...props }: { node: OrgNode } & OrgViewProps) {
  const t = useT();
  const open = props.openPms.has(node.id);
  const regions = node.children.filter((c) => !props.visible || props.visible.has(c.id));
  const sub = node.meta && node.meta.includes("·") ? node.meta : [node.meta, regionsLabel(node.regions, t)].filter(Boolean).join(" · ");
  return (
    <div data-org-id={node.id} className={`relative rounded-2xl border bg-surface ${open ? "border-accent" : hit(props, node.id)} ${props.current === node.id ? "ring-2 ring-accent/50" : ""}`}>
      <Stub />
      <button type="button" aria-expanded={open} onClick={() => props.onTogglePm(node.id)} className="block w-full p-4 text-left">
        <div className="flex items-center gap-3">
          <span className="grid size-9 shrink-0 place-items-center rounded-lg bg-accent-soft text-[11px] font-bold text-accent-strong">{node.tag ?? "PM"}</span>
          <div className="min-w-0 flex-1">
            <PersonName node={node} className="block truncate text-[15.5px] font-bold text-ink" />
            <span className="block truncate text-[12.5px] text-ink-2">{sub}</span>
          </div>
          <ChevronDown aria-hidden className={`size-4 shrink-0 text-ink-3 transition-transform ${open ? "rotate-180" : ""}`} strokeWidth={1.8} />
        </div>
        <div className="mt-3 flex items-center gap-3">
          <span className="shrink-0 text-[13.5px] font-semibold tabular-nums text-ink">{t("{filled} из {positions}", { filled: node.total.filled, positions: node.total.positions })}</span>
          <FillBar s={node.total} className="flex-1" />
          <VacBadge n={node.total.vacancies} />
        </div>
      </button>
      {open && regions.length > 0 && (
        <div className="border-t border-line">
          {regions.map((r) => (
            <button
              key={r.id}
              type="button"
              data-org-id={r.id}
              onClick={() => props.onOpen(r.id)}
              className={`flex w-full items-center gap-3 border-b border-line px-4 py-3 text-left last:border-b-0 hover:bg-muted ${
                props.current === r.id ? "bg-accent-soft ring-2 ring-inset ring-accent" : props.matches.has(r.id) ? "ring-2 ring-inset ring-accent/70" : ""
              }`}
            >
              <FillRing s={r.total} />
              <span className="min-w-0 flex-1">
                <span className="block text-[14.5px] font-semibold leading-snug text-ink">{r.title}</span>
                <SvrLine node={r} compact />
                <ReplacementMark count={props.replacements.get(r.id)?.length ?? 0} />
              </span>
              <span className="flex shrink-0 flex-col items-end gap-1">
                <span className="text-[13.5px] font-semibold tabular-nums text-ink">{t("{filled} из {positions}", { filled: r.total.filled, positions: r.total.positions })}</span>
                <VacBadge n={r.total.vacancies} />
              </span>
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

/** «Сети и операции»: строки ролей с иконками, вложенные (мерчендайзеры) — с отступом. */
function GroupCard({ node, ...props }: { node: OrgNode } & OrgViewProps) {
  const t = useT();
  const lang = useLang();
  const rows: { n: OrgNode; parent: OrgNode | null }[] = [];
  for (const c of node.children.filter((c) => !props.visible || props.visible.has(c.id))) {
    rows.push({ n: c, parent: null });
    for (const g of c.children.filter((g) => !props.visible || props.visible.has(g.id))) rows.push({ n: g, parent: c });
  }
  return (
    <div data-org-id={node.id} className={`relative rounded-2xl border bg-surface ${hit(props, node.id)}`}>
      <Stub />
      <button type="button" onClick={() => props.onOpen(node.id)} className="block w-full px-4 pb-2 pt-4 text-left">
        <span className="block text-[15.5px] font-bold text-ink">{node.title}</span>
        {node.meta && <span className="block text-[12.5px] text-ink-2">{node.meta}</span>}
      </button>
      {rows.map(({ n, parent }) => {
        const Icon = parent ? CornerDownRight : roleIcon(n);
        return (
          <button
            key={n.id}
            type="button"
            data-org-id={n.id}
            onClick={() => props.onOpen(n.id)}
            className={`flex w-full items-center gap-3 border-t border-line py-3 pr-4 text-left hover:bg-muted ${parent ? "pl-11" : "pl-4"} ${
              props.current === n.id ? "bg-accent-soft" : props.matches.has(n.id) ? "ring-2 ring-inset ring-accent/70" : ""
            }`}
          >
            <span className={`grid size-9 shrink-0 place-items-center rounded-lg ${parent ? "bg-bad-soft text-bad" : toneSoft[n.tone]}`}>
              <Icon aria-hidden className="size-4" strokeWidth={1.8} />
            </span>
            <span className="min-w-0 flex-1">
              <span className="block truncate text-[14.5px] font-semibold text-ink">{n.personName ? `${n.title} · ${n.personName}` : n.title}</span>
              <span className="block truncate text-[12.5px] text-ink-2">
                {parent ? (lang === "ru" ? `Подчинены ${dativeRole(parent.title)}` : t("Подчиняются: {role}", { role: parent.title })) : n.meta}
              </span>
            </span>
            <span className="flex shrink-0 flex-col items-end gap-1">
              <span className="text-[13.5px] font-semibold tabular-nums text-ink">{t("{filled} из {positions}", { filled: n.own.filled, positions: n.own.positions })}</span>
              <VacBadge n={n.own.vacancies} />
            </span>
          </button>
        );
      })}
    </div>
  );
}

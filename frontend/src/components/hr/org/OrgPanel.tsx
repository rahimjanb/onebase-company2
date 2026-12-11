"use client";

import {
  ChevronLeft,
  ChevronRight,
  Ellipsis,
  ExternalLink,
  FolderTree,
  GitFork,
  History,
  Info,
  Link2,
  Map as MapIcon,
  MapPin,
  Pencil,
  Plus,
  Store,
  Trash2,
  TriangleAlert,
  UserPlus,
  UserRound,
  UserRoundCheck,
  UserRoundX,
  Users,
  X,
  BriefcaseBusiness,
} from "lucide-react";
import Link from "next/link";
import { useEffect, useId, useRef, useState } from "react";
import { useLang, useLocale, useT } from "@/i18n/client";
import { formatDate } from "@/i18n/core";
import { bff } from "@/lib/bff";
import {
  ancestors,
  dativeRole,
  fillPct,
  fillRatio,
  fillTone,
  findNode,
  hasStructure,
  initials,
  needsPerson,
  nodeLabel,
  nodeLink,
  openVacancyLabel,
  pmSubtitle,
  positionsLabel,
  regionsLabel,
  regionsWithoutSvr,
  subordinatesLabel,
  unopened,
  vacanciesLabel,
  vacancyBreakdown,
  withoutVacancies,
  type FillTone,
  type OrgNode,
  type OrgTone,
  type OrgTree,
  type RegionAgent,
  type RegionPeople,
  type ReplacementCandidate,
} from "@/lib/hr-org";
import { OrgDrawer } from "./OrgDrawer";
import { RegionPeopleSection, ReplaceNodeForm } from "./OrgPeople";
import { toneDot, toneSoft, VacBadge } from "./OrgBits";

type Change = { field: string; from: string | null; to: string | null };
type Entry = { at: string; action: "created" | "updated" | "deleted"; actor: string | null; changes: Change[] };

const TONE_VAR: Record<OrgTone, string> = { accent: "var(--color-accent)", success: "var(--color-ok)", warning: "var(--color-warn)", violet: "var(--color-violet)" };
const TONE_SOLID: Record<OrgTone, string> = { accent: "bg-accent", success: "bg-ok", warning: "bg-warn", violet: "bg-violet" };
const FILL_TEXT: Record<FillTone, string> = { ok: "text-ok", warn: "text-warn", bad: "text-bad", none: "text-ink-3" };
const FILL_BAR: Record<FillTone, string> = { ok: "bg-ok", warn: "bg-warn", bad: "bg-bad", none: "bg-line-strong" };
/** Строк в «Где нужны люди» до «Ещё N»; записей истории до «Вся история». */
const VACANCY_ROWS = 6;
const HISTORY_ROWS = 5;

/** Ссылка на сотрудника в HR: карточка, если человек выбран из списка сотрудников, иначе поиск по ФИО. */
const hrHref = (n: OrgNode) =>
  n.employeeId ? `/hr/employees/${n.employeeId}` : `/hr/employees?search=${encodeURIComponent((n.personName ?? "").split(",")[0].replace(/\(.*?\)/g, "").trim())}`;

/**
 * Панель узла «Оргструктуры» (ТЗ OrgDetailsDrawer, макеты «Панель руководителя / PM / региона / директора (не заполнено)»).
 * Шапка: роль, кто это и где в структуре (чипы), «Открыть в HR», «Закрыть», «‹ Назад» по цепочке. Тело по типу узла:
 * руководитель — штат, «Где нужны люди», подчинённые; PM — штат, «Где нужны люди», «Без вакансий»; регион — «В регионе никого нет», штат,
 * руководство, ТП региона и агенты на замену; директор без структуры — пустое состояние. У всех — история. Подвал: назначить, открыть
 * вакансию (страница «Вакансии оргструктуры» с этим узлом), «Изменить» (HR) и «⋯»: на замену, в HR, ссылка, история, удалить ставку.
 */
export function OrgPanel({
  node,
  tree,
  onClose,
  onOpen,
  onBack,
  backTitle,
  onEdit,
  onAdd,
  onAssign,
  onDeleted,
  onToast,
  suspended = false,
  replacements = [],
  onAgent,
  onRegionAgent,
}: {
  node: OrgNode;
  tree: OrgTree;
  onClose: () => void;
  /** Открыть панель другого узла (по цепочке, с «‹ Назад»). */
  onOpen: (id: string) => void;
  onBack?: () => void;
  backTitle?: string;
  /** Правка узла (HR); focus: "person" — сразу к «Кто на ставке». */
  onEdit: (focus?: "person") => void;
  /** Добавить ставку в подчинение узлу (HR). */
  onAdd: () => void;
  /** Назначить человека на другой узел (PM → регион без СВР). */
  onAssign: (id: string) => void;
  onDeleted: () => Promise<void>;
  onToast: (text: string) => void;
  /** Поверх открыто окно правки — клавиши панели не перехватывают. */
  suspended?: boolean;
  /** Агенты на замену в этом регионе оргструктуры. */
  replacements?: ReplacementCandidate[];
  onAgent?: (agentId: number) => void;
  /** ТП региона: открыть карточку агента. */
  onRegionAgent?: (agent: RegionAgent, people: RegionPeople) => void;
}) {
  const t = useT();
  const lang = useLang();
  const titleId = useId();
  const body = useRef<HTMLDivElement>(null);
  const historyRef = useRef<HTMLElement>(null);
  const [replacing, setReplacing] = useState(false);
  const [allHistory, setAllHistory] = useState(false);
  useEffect(() => {
    setReplacing(false);
    setAllHistory(false);
    body.current?.scrollTo({ top: 0 });
  }, [node.id]);

  const parent = findNode(tree.root, node.parentId);
  const chain = ancestors(tree.root, node.id);
  const region = node.kind === "region";
  const pm = node.kind === "pm";
  const empty = node.kind === "director" && !hasStructure(node);
  const tone: OrgTone = region && !node.personName ? "warning" : node.tone;
  const personal = !region && (node.personName !== null || needsPerson(node));
  const free = unopened(node.own);
  const noSvr = pm ? regionsWithoutSvr(node) : [];

  const roleLabel = region
    ? parent
      ? t("Регион · {pm}", { pm: nodeLabel(parent) })
      : t("Регион")
    : pm
      ? `${node.title} · ${t("Региональный менеджер")}`
      : node.title;

  const subordination = (p: OrgNode) => (lang === "ru" ? `Подчиняется ${dativeRole(p.title)}` : t("Подчиняется: {role}", { role: p.title.split(" · ")[0] }));

  // ---------- Шапка ----------
  const chip = "inline-flex h-7 max-w-full items-center gap-1.5 rounded-full border px-2.5 text-[12px] font-medium";
  const plain = `${chip} border-line bg-muted text-ink-2`;
  const header = (
    <div
      className="relative shrink-0 border-b border-line px-5 pb-5 pt-[18px] md:pl-6"
      style={{ backgroundImage: `linear-gradient(180deg, color-mix(in srgb, ${TONE_VAR[tone]} 13%, transparent), transparent 85%)` }}
    >
      <div className="flex items-center gap-2">
        {onBack && (
          <button
            type="button"
            onClick={onBack}
            title={backTitle}
            aria-label={t("Назад: {name}", { name: backTitle ?? "" })}
            className="flex h-[26px] shrink-0 items-center gap-0.5 rounded-full pl-1 pr-2.5 text-[12.5px] font-medium text-accent-strong hover:bg-muted"
          >
            <ChevronLeft aria-hidden className="size-4" />
            {t("Назад")}
          </button>
        )}
        <span className={`inline-flex h-[26px] min-w-0 items-center gap-2 rounded-full px-2.5 ${toneSoft[tone]}`}>
          <span aria-hidden className={`size-1.5 shrink-0 rounded-full ${toneDot[tone]}`} />
          <span className="truncate text-[11px] font-bold uppercase tracking-[0.5px]">{roleLabel}</span>
        </span>
        <span className="flex-1" />
        {node.personName && (
          <Link
            href={hrHref(node)}
            aria-label={t("Открыть в HR")}
            title={t("Открыть в HR")}
            className="grid size-[34px] shrink-0 place-items-center rounded-full border border-line-strong bg-muted text-ink-2 hover:text-ink"
          >
            <ExternalLink aria-hidden className="size-4" />
          </Link>
        )}
        <button
          type="button"
          data-autofocus
          onClick={onClose}
          aria-label={t("Закрыть")}
          title={t("Закрыть")}
          className="grid size-[34px] shrink-0 place-items-center rounded-full border border-line-strong bg-muted text-ink-2 hover:text-ink"
        >
          <X aria-hidden className="size-4" />
        </button>
      </div>

      <div className="mt-4 flex items-center gap-4">
        {personal ? (
          <span aria-hidden className={`grid size-14 shrink-0 place-items-center rounded-full text-[22px] font-bold text-white ${TONE_SOLID[tone]}`}>
            {(initials(node.personName) || "—").slice(0, 2)}
          </span>
        ) : (
          <span aria-hidden className={`grid size-14 shrink-0 place-items-center rounded-2xl ${toneSoft[tone]}`}>
            {region ? <MapPin className="size-6" /> : node.kind === "group" ? <Store className="size-6" /> : <Users className="size-6" />}
          </span>
        )}
        <div className="min-w-0">
          <h2 id={titleId} className={`text-[22px] font-bold leading-tight ${personal && !node.personName ? "text-warn" : "text-ink"}`}>
            {region ? node.title : personal ? (node.personName ?? t("ФИО не указано")) : node.title}
          </h2>
          {region ? (
            <p className={`mt-1 text-[13px] ${node.personName ? "text-ink-2" : "text-warn"}`}>
              {node.personName ? t("СВР: {name}", { name: node.personName }) : t("СВР не назначен — регион ведёт «общий»")}
            </p>
          ) : (
            (node.meta ?? node.departmentName) && <p className="mt-1 text-[13px] text-ink-2">{node.meta ?? node.departmentName}</p>
          )}
        </div>
      </div>

      <div className="mt-4 flex flex-wrap gap-1.5">
        {!parent ? (
          <span className={plain}>
            <Users aria-hidden className="size-[13px] shrink-0 text-ink-3" />
            {t("Управляющая команда")}
          </span>
        ) : (
          <button type="button" onClick={() => onOpen(parent.id)} className={`${plain} hover:border-line-strong hover:text-ink`}>
            <GitFork aria-hidden className="size-[13px] shrink-0 text-ink-3" />
            <span className="truncate">{region ? nodeLabel(parent) : subordination(parent)}</span>
          </button>
        )}
        {region && node.meta && (
          <span className={plain}>
            <MapIcon aria-hidden className="size-[13px] shrink-0 text-ink-3" />
            <span className="truncate">{node.meta}</span>
          </span>
        )}
        {!region && !pm && node.children.length > 0 && (
          <span className={plain}>
            <GitFork aria-hidden className="size-[13px] shrink-0 text-ink-3" />
            {subordinatesLabel(node.children.length, t)}
          </span>
        )}
        {!region && node.regions > 0 && (
          <span className={plain}>
            <MapPin aria-hidden className="size-[13px] shrink-0 text-ink-3" />
            {regionsLabel(node.regions, t)}
          </span>
        )}
        {pm && node.regionsWithoutSvr > 0 && (
          <span className={`${chip} border-transparent bg-warn-soft text-warn`}>
            <UserRoundX aria-hidden className="size-[13px] shrink-0" />
            {t("{n} без СВР", { n: node.regionsWithoutSvr })}
          </span>
        )}
      </div>
    </div>
  );

  // ---------- Подвал ----------
  const secondary =
    "flex h-10 min-w-0 items-center justify-center gap-2 rounded-[10px] border border-line-strong bg-muted px-3 text-[13.5px] font-semibold text-ink hover:border-accent/50";
  const assign = !tree.canEdit ? null : region ? (
    <button type="button" onClick={() => onEdit("person")} className={secondary}>
      <UserPlus aria-hidden className="size-4 shrink-0" />
      <span className="truncate">{t("Назначить СВР")}</span>
    </button>
  ) : pm && noSvr.length > 0 ? (
    <Menu
      label={t("Назначить СВР")}
      trigger={
        <>
          <UserPlus aria-hidden className="size-4 shrink-0" />
          <span className="truncate">{t("Назначить СВР")}</span>
        </>
      }
      triggerClass={`${secondary} w-full`}
      align="left"
    >
      {(done) => (
        <>
          <div className="px-3 pb-1 pt-2 text-[11.5px] font-semibold uppercase tracking-[0.04em] text-ink-3">{t("Регионы без СВР")}</div>
          {noSvr.map((r) => (
            <MenuItem
              key={r.id}
              onClick={() => {
                done();
                onAssign(r.id);
              }}
              icon={<UserRoundX aria-hidden className="size-4 text-warn" />}
            >
              <span className="min-w-0 flex-1 truncate">{r.title}</span>
              <span className="shrink-0 text-[12px] tabular-nums text-ink-3">{t("{filled} из {positions}", { filled: r.total.filled, positions: r.total.positions })}</span>
            </MenuItem>
          ))}
        </>
      )}
    </Menu>
  ) : personal ? (
    <button type="button" onClick={() => onEdit("person")} className={secondary}>
      <UserPlus aria-hidden className="size-4 shrink-0" />
      <span className="truncate">{t("Назначить сотрудника")}</span>
    </button>
  ) : null;
  const vacancy = (
    <Link href={`/hr/recruitment/requests?orgNode=${node.id}`} className={secondary}>
      <BriefcaseBusiness aria-hidden className="size-4 shrink-0" />
      <span className="truncate">{openVacancyLabel(free, t)}</span>
    </Link>
  );

  const more = (
    <MoreMenu
      node={node}
      canEdit={tree.canEdit}
      canReplace={node.personName !== null && !replacing}
      onReplace={() => {
        setReplacing(true);
        requestAnimationFrame(() => body.current?.scrollTo({ top: 0, behavior: "smooth" }));
      }}
      onHistory={() => {
        setAllHistory(true);
        requestAnimationFrame(() => historyRef.current?.scrollIntoView({ behavior: "smooth", block: "start" }));
      }}
      onToast={onToast}
      onDeleted={onDeleted}
    />
  );
  // HR: назначить + вакансия, ниже «Изменить» и «⋯». Без права правки — одна строка: вакансия и «⋯».
  const footer = tree.canEdit ? (
    <div className="grid gap-2">
      {!empty && <div className={`grid gap-2 ${assign ? "grid-cols-2" : "grid-cols-1"}`}>{assign}{vacancy}</div>}
      <div className="flex gap-2">
        <button
          type="button"
          onClick={() => onEdit()}
          className="flex h-10 flex-1 items-center justify-center gap-2 rounded-[10px] bg-accent text-[14px] font-semibold text-white hover:bg-accent-strong"
        >
          <Pencil aria-hidden className="size-4" />
          {t("Изменить")}
        </button>
        {more}
      </div>
    </div>
  ) : (
    <div className="flex gap-2">
      <div className="grid min-w-0 flex-1">{!empty && vacancy}</div>
      {more}
    </div>
  );

  return (
    <OrgDrawer labelledBy={titleId} highlightId={node.id} onClose={onClose} suspended={suspended} header={header} footer={footer} bodyRef={body}>
      <div className="grid gap-6 px-5 py-5 md:px-6">
        {replacing && <ReplaceNodeForm node={node} onCancel={() => setReplacing(false)} />}

        {empty ? (
          <EmptyStructure canEdit={tree.canEdit} onAdd={onAdd} />
        ) : (
          <>
            {region && node.total.positions > 0 && node.total.filled === 0 && <NobodyAlert node={node} />}
            <Staffing node={node} />
            {!region && <WhereNeeded node={node} onOpen={onOpen} />}
            {pm ? (
              <NoVacancies node={node} onOpen={onOpen} canEdit={tree.canEdit} onAdd={onAdd} />
            ) : (
              !region && (node.children.length > 0 || tree.canEdit) && <Subordinates node={node} onOpen={onOpen} canEdit={tree.canEdit} onAdd={onAdd} />
            )}
            {region && <Leadership node={node} chain={chain} onOpen={onOpen} />}
            {region && onRegionAgent && <RegionPeopleSection node={node} onAgent={onRegionAgent} />}
            {replacements.length > 0 && (
              <Section title={t("На замену")} aside={<span className="text-[12px] font-semibold text-bad">{replacements.length}</span>}>
                <div className="overflow-hidden rounded-[14px] border border-bad/25 bg-muted">
                  {replacements.map((c) => (
                    <button
                      key={c.agentId}
                      type="button"
                      onClick={() => onAgent?.(c.agentId)}
                      className="flex w-full items-center gap-3 border-b border-line px-4 py-3 text-left last:border-b-0 hover:bg-surface"
                    >
                      <UserRoundX aria-hidden className="size-4 shrink-0 text-bad" />
                      <span className="min-w-0 flex-1">
                        <span className="block truncate text-[14px] font-semibold text-ink">{c.name}</span>
                        <span className="block text-[12px] text-bad">
                          {c.months.map((m) => (m.execution === null ? "—" : `${Math.round(m.execution * 100)}%`)).join(" · ")}
                        </span>
                      </span>
                      <ChevronRight aria-hidden className="size-4 shrink-0 text-ink-3" />
                    </button>
                  ))}
                </div>
              </Section>
            )}
          </>
        )}

        <HistorySection node={node} tree={tree} all={allHistory} onAll={() => setAllHistory(true)} sectionRef={historyRef} />
      </div>
    </OrgDrawer>
  );
}

// ---------- Блоки тела ----------

function Section({
  title,
  aside,
  children,
  sectionRef,
}: {
  title: string;
  aside?: React.ReactNode;
  children: React.ReactNode;
  sectionRef?: React.Ref<HTMLElement>;
}) {
  return (
    <section ref={sectionRef} className="scroll-mt-4">
      <div className="mb-3 flex items-center justify-between gap-3">
        <h3 className="text-[12px] font-bold uppercase tracking-[0.06em] text-ink-2">{title}</h3>
        {aside}
      </div>
      {children}
    </section>
  );
}

/** ШТАТ: ставок / занято / вакансий, полоска 8 px цветом порога, пояснение — откуда ставки (свои или у подчинённых). */
function Staffing({ node }: { node: OrgNode }) {
  const t = useT();
  const s = node.total;
  const pct = fillPct(s);
  const tone = fillTone(s);
  const ratio = fillRatio(s) ?? 0;
  const tile = "rounded-xl border bg-muted px-4 py-3.5";
  return (
    <Section title={t("Штат")} aside={pct !== null && <span className={`text-[12.5px] font-semibold ${FILL_TEXT[tone]}`}>{t("{pct}% укомплектовано", { pct })}</span>}>
      <div className="grid grid-cols-3 gap-2.5">
        <div className={`${tile} border-line`}>
          <span className="block text-[24px] font-bold leading-none tabular-nums text-ink">{s.positions}</span>
          <span className="mt-2 block text-[12px] text-ink-3">{t("Ставок")}</span>
        </div>
        <div className={`${tile} border-line`}>
          <span className="block text-[24px] font-bold leading-none tabular-nums text-ink">{s.filled}</span>
          <span className="mt-2 block text-[12px] text-ink-3">{t("Занято")}</span>
        </div>
        <div className={`${tile} ${s.vacancies > 0 ? "border-bad/25" : "border-line"}`}>
          <span className={`block text-[24px] font-bold leading-none tabular-nums ${s.vacancies > 0 ? "text-bad" : "text-ink"}`}>{s.vacancies}</span>
          <span className="mt-2 block text-[12px] text-ink-3">{t("Вакансий")}</span>
        </div>
      </div>
      {s.positions > 0 && (
        <div className="mt-3.5 h-2 overflow-hidden rounded-full bg-muted" aria-hidden>
          <div className={`h-full rounded-full ${FILL_BAR[tone]}`} style={{ width: `${Math.max(ratio > 0 ? 2 : 0, ratio * 100)}%` }} />
        </div>
      )}
      {node.children.length > 0 && (
        <p className="mt-3 flex items-start gap-2 text-[12px] leading-snug text-ink-3">
          <Info aria-hidden className="mt-px size-4 shrink-0" />
          <span>
            {node.own.positions === 0
              ? t("Собственных ставок нет — все {positions} у подчинённых подразделений.", { positions: positionsLabel(s.positions, t) })
              : t("Свои: {positions} · {filled} занято. Остальное — подчинённые.", { positions: positionsLabel(node.own.positions, t), filled: node.own.filled })}
          </span>
        </p>
      )}
    </Section>
  );
}

/** ГДЕ НУЖНЫ ЛЮДИ: откуда складываются вакансии (по убыванию, 6 строк и «Ещё N»), полоса ∝ вакансиям, клик — панель узла. */
function WhereNeeded({ node, onOpen }: { node: OrgNode; onOpen: (id: string) => void }) {
  const t = useT();
  const [more, setMore] = useState(false);
  useEffect(() => setMore(false), [node.id]);
  if (node.total.vacancies <= 0 || node.children.length === 0) return null;
  const rows = vacancyBreakdown(node);
  if (rows.length === 0) return null;
  const max = Math.max(...rows.map((r) => r.vacancies));
  const shown = more ? rows : rows.slice(0, VACANCY_ROWS);
  return (
    <Section title={t("Где нужны люди")} aside={<span className="text-[12.5px] font-semibold text-bad">{vacanciesLabel(node.total.vacancies, t)}</span>}>
      <div className="grid gap-1">
        {shown.map((r) => {
          const n = r.node;
          const sub = r.own
            ? { text: t("свои ставки"), warn: false }
            : r.via
              ? { text: nodeLabel(r.via), warn: false }
              : n.kind === "region"
                ? {
                    text: `${t("{filled} из {positions}", { filled: n.total.filled, positions: n.total.positions })} · ${n.personName ?? t("СВР вакансия")}`,
                    warn: !n.personName,
                  }
                : n.kind === "pm"
                  ? { text: pmSubtitle(n) ?? t("ФИО не указано"), warn: pmSubtitle(n) === null }
                  : { text: n.personName ?? n.meta ?? (needsPerson(n) ? t("ФИО не указано") : ""), warn: !n.personName && !n.meta && needsPerson(n) };
          const share = r.vacancies / max;
          return (
            <button
              key={`${n.id}${r.own ? ":own" : ""}`}
              type="button"
              onClick={() => onOpen(n.id)}
              className="-mx-2 grid grid-cols-[minmax(130px,170px)_1fr_auto] items-center gap-3 rounded-lg px-2 py-2 text-left hover:bg-muted md:grid-cols-[minmax(150px,190px)_1fr_auto]"
            >
              <span className="min-w-0">
                <span className="line-clamp-2 text-[13px] font-semibold leading-snug text-ink">{nodeLabel(n)}</span>
                {sub.text && <span className={`mt-0.5 block truncate text-[11px] ${sub.warn ? "text-warn" : "text-ink-3"}`}>{sub.text}</span>}
              </span>
              <span className="h-2 overflow-hidden rounded-full bg-muted" aria-hidden>
                <span className={`block h-full rounded-full ${share >= 0.6 ? "bg-bad" : "bg-bad/50"}`} style={{ width: `${Math.max(4, share * 100)}%` }} />
              </span>
              <span className="min-w-6 text-right text-[13px] font-bold tabular-nums text-bad">{r.vacancies}</span>
            </button>
          );
        })}
      </div>
      {rows.length > VACANCY_ROWS && (
        <button type="button" onClick={() => setMore((v) => !v)} className="mt-1.5 text-[12.5px] font-medium text-accent-strong hover:underline">
          {more ? t("Свернуть") : t("Ещё {n}", { n: rows.length - VACANCY_ROWS })}
        </button>
      )}
    </Section>
  );
}

/** ПОДЧИНЁННЫЕ · N: одна карточка, строки с аватаром, «занято из ставок», бейдж вакансий, шеврон; «+ Добавить ставку» — HR. */
function Subordinates({ node, onOpen, canEdit, onAdd }: { node: OrgNode; onOpen: (id: string) => void; canEdit: boolean; onAdd: () => void }) {
  const t = useT();
  return (
    <Section title={`${t("Подчинённые")} · ${node.children.length}`} aside={canEdit && <AddButton onAdd={onAdd} />}>
      {node.children.length === 0 ? (
        <p className="text-[13px] text-ink-3">{t("Подчинённых нет")}</p>
      ) : (
        <div className="overflow-hidden rounded-[14px] border border-line bg-muted">
          {node.children.map((c) => (
            <ChildRow key={c.id} node={c} onOpen={onOpen} />
          ))}
        </div>
      )}
    </Section>
  );
}

function ChildRow({ node: c, onOpen }: { node: OrgNode; onOpen: (id: string) => void }) {
  const t = useT();
  const region = c.kind === "region";
  const person = !region && (c.personName !== null || needsPerson(c));
  const name = region ? c.title : person ? (c.personName ?? t("ФИО не указано")) : c.title;
  const role = region
    ? c.personName
      ? t("СВР: {name}", { name: c.personName })
      : t("СВР вакансия · общий")
    : person
      ? [c.title, c.kind === "pm" ? c.meta : null].filter(Boolean).join(" · ")
      : (c.meta ?? "");
  const tone: OrgTone = region && !c.personName ? "warning" : c.tone;
  return (
    <button type="button" onClick={() => onOpen(c.id)} className="flex w-full items-center gap-3 border-b border-line px-4 py-3 text-left last:border-b-0 hover:bg-surface">
      {person ? (
        <span aria-hidden className={`grid size-9 shrink-0 place-items-center rounded-full text-[13px] font-semibold ${toneSoft[tone]}`}>
          {(initials(c.personName) || "—").slice(0, 2)}
        </span>
      ) : (
        <span aria-hidden className={`grid size-9 shrink-0 place-items-center rounded-[10px] ${toneSoft[tone]}`}>
          {region ? <MapPin className="size-4" /> : c.kind === "group" ? <Store className="size-4" /> : <Users className="size-4" />}
        </span>
      )}
      <span className="min-w-0 flex-1">
        <span className={`block truncate text-[14px] font-semibold ${person && !c.personName ? "text-warn" : "text-ink"}`}>{name}</span>
        {role && <span className={`block truncate text-[12px] ${region && !c.personName ? "text-warn" : "text-ink-3"}`}>{role}</span>}
      </span>
      <span className="flex shrink-0 flex-col items-end gap-1">
        <span className="text-[13px] font-bold tabular-nums text-ink-2">{t("{filled} из {positions}", { filled: c.total.filled, positions: c.total.positions })}</span>
        <VacBadge n={c.total.vacancies} />
      </span>
      <ChevronRight aria-hidden className="size-4 shrink-0 text-ink-3" />
    </button>
  );
}

/** БЕЗ ВАКАНСИЙ (PM): регионы, где вакансий нет, — кто ведёт (СВР — зелёным, «СВР вакансия» — оранжевым). */
function NoVacancies({ node, onOpen, canEdit, onAdd }: { node: OrgNode; onOpen: (id: string) => void; canEdit: boolean; onAdd: () => void }) {
  const t = useT();
  const list = withoutVacancies(node);
  if (list.length === 0 && !(canEdit && node.children.length === 0)) return null;
  return (
    <Section title={node.children.length === 0 ? t("Регионы") : t("Без вакансий")} aside={canEdit && <AddButton onAdd={onAdd} />}>
      {list.length === 0 ? (
        <p className="text-[13px] text-ink-3">{t("Регионов пока нет")}</p>
      ) : (
        <div className="overflow-hidden rounded-[14px] border border-line bg-muted">
          {list.map((c) => {
            const svr = c.kind !== "region" || c.personName !== null;
            const who = c.kind === "region" ? (c.personName ?? t("СВР вакансия")) : (c.personName ?? c.meta);
            return (
              <button
                key={c.id}
                type="button"
                onClick={() => onOpen(c.id)}
                className="grid w-full grid-cols-[minmax(0,0.9fr)_minmax(0,1.6fr)] items-center gap-3 border-b border-line px-4 py-3 text-left last:border-b-0 hover:bg-surface"
              >
                <span className="truncate text-[13.5px] text-ink-2">{nodeLabel(c)}</span>
                <span className={`flex min-w-0 items-center gap-2 text-[13.5px] font-semibold ${svr ? "text-ok" : "text-warn"}`}>
                  {svr ? <UserRoundCheck aria-hidden className="size-4 shrink-0" /> : <UserRoundX aria-hidden className="size-4 shrink-0" />}
                  <span className="truncate">
                    {t("{filled} из {positions}", { filled: c.total.filled, positions: c.total.positions })}
                    {who ? ` · ${who}` : ""}
                  </span>
                </span>
              </button>
            );
          })}
        </div>
      )}
    </Section>
  );
}

/** «В регионе никого нет»: занято 0 — сколько вакансий в работе у HR и сколько ставок без открытой вакансии. */
function NobodyAlert({ node }: { node: OrgNode }) {
  const t = useT();
  const s = node.total;
  const left = unopened(s);
  const detail =
    s.vacancies > 0 && left > 0
      ? t("{vacancies} в работе у HR, ещё {free} без открытой вакансии.", { vacancies: vacanciesLabel(s.vacancies, t), free: positionsLabel(left, t) })
      : s.vacancies > 0
        ? t("{vacancies} в работе у HR.", { vacancies: vacanciesLabel(s.vacancies, t) })
        : t("Вакансии не открыты: {free}.", { free: positionsLabel(left, t) });
  return (
    <div role="status" className="flex gap-3 rounded-2xl border border-bad/25 bg-bad-soft p-4">
      <span aria-hidden className="grid size-8 shrink-0 place-items-center rounded-[10px] bg-bad/15 text-bad">
        <UserRoundX className="size-[18px]" />
      </span>
      <div className="min-w-0">
        <p className="text-[14px] font-bold text-ink">{t("В регионе никого нет")}</p>
        <p className="mt-1 text-[13px] leading-snug text-ink-2">
          {t("Занято 0 из {positions}.", { positions: positionsLabel(s.positions, t) })} {detail}
        </p>
      </div>
    </div>
  );
}

/** РУКОВОДСТВО (регион): СВР или «Не назначен», кто замещает, PM и РОП — имена открывают их панели. */
function Leadership({ node, chain, onOpen }: { node: OrgNode; chain: OrgNode[]; onOpen: (id: string) => void }) {
  const t = useT();
  const [pm, rop] = chain;
  const row = "grid grid-cols-[minmax(0,0.9fr)_minmax(0,1.4fr)] items-center gap-3 border-b border-line px-4 py-3 last:border-b-0";
  const key = "text-[13px] text-ink-3";
  const person = (n: OrgNode, extra: string | null) => (
    <button type="button" onClick={() => onOpen(n.id)} className="flex min-w-0 items-center gap-2 text-left text-[13.5px] font-semibold text-ink hover:text-accent-strong">
      <UserRound aria-hidden className="size-4 shrink-0 text-ink-3" />
      <span className={`truncate ${n.personName ? "" : "text-warn"}`}>
        {n.personName ?? t("ФИО не указано")}
        {extra ? ` · ${extra}` : ""}
      </span>
    </button>
  );
  return (
    <Section title={t("Руководство")}>
      <div className="overflow-hidden rounded-[14px] border border-line bg-muted">
        <div className={row}>
          <span className={key}>{t("Супервайзер (СВР)")}</span>
          {node.personName ? (
            <span className="flex min-w-0 items-center gap-2 text-[13.5px] font-semibold text-ink">
              <UserRoundCheck aria-hidden className="size-4 shrink-0 text-ok" />
              <span className="truncate">{node.personName}</span>
            </span>
          ) : (
            <span className="flex items-center gap-2 text-[13.5px] font-semibold text-warn">
              <UserRoundX aria-hidden className="size-4 shrink-0" />
              {t("Не назначен")}
            </span>
          )}
        </div>
        {!node.personName && (
          <div className={row}>
            <span className={key}>{t("Замещает")}</span>
            <span className="text-[13.5px] font-semibold text-ink">{t("«общий»")}</span>
          </div>
        )}
        {pm && (
          <div className={row}>
            <span className={key}>{t("Руководитель")}</span>
            {person(pm, pm.kind === "pm" ? pm.title : null)}
          </div>
        )}
        {rop && (
          <div className={row}>
            <span className={`${key} truncate`}>{rop.title.split(" · ")[0]}</span>
            {person(rop, null)}
          </div>
        )}
      </div>
    </Section>
  );
}

/** Директор без структуры: пустое состояние с «+ Заполнить структуру» (HR). */
function EmptyStructure({ canEdit, onAdd }: { canEdit: boolean; onAdd: () => void }) {
  const t = useT();
  return (
    <div className="flex flex-col items-center rounded-2xl border border-line-strong bg-muted px-6 py-9 text-center">
      <span aria-hidden className="grid size-[52px] place-items-center rounded-2xl bg-accent-soft text-accent-strong">
        <FolderTree className="size-6" />
      </span>
      <p className="mt-4 text-[17px] font-bold text-ink">{t("Структура отдела не заполнена")}</p>
      <p className="mt-2 max-w-[340px] text-[13.5px] leading-snug text-ink-2">
        {t("Добавьте подразделения и ставки — здесь появятся укомплектованность, вакансии и подчинённые.")}
      </p>
      {canEdit && (
        <button
          type="button"
          onClick={onAdd}
          className="mt-5 flex h-10 items-center gap-2 rounded-[10px] bg-accent px-4 text-[13.5px] font-semibold text-white hover:bg-accent-strong"
        >
          <Plus aria-hidden className="size-4" />
          {t("Заполнить структуру")}
        </button>
      )}
    </div>
  );
}

function AddButton({ onAdd }: { onAdd: () => void }) {
  const t = useT();
  return (
    <button type="button" onClick={onAdd} className="flex items-center gap-1 text-[12.5px] font-medium text-accent-strong hover:underline">
      <Plus aria-hidden className="size-3.5" />
      {t("Добавить ставку")}
    </button>
  );
}

const FIELD: Record<string, string> = {
  title: "Роль",
  tag: "Метка",
  meta: "Территория / обязанности",
};

/** ИСТОРИЯ: 5 последних изменений (дата, кто, что), «Вся история»; пусто — данные стартового расписания. */
function HistorySection({
  node,
  tree,
  all,
  onAll,
  sectionRef,
}: {
  node: OrgNode;
  tree: OrgTree;
  all: boolean;
  onAll: () => void;
  sectionRef: React.Ref<HTMLElement>;
}) {
  const t = useT();
  const locale = useLocale();
  const [history, setHistory] = useState<Entry[] | null>(null);
  const [error, setError] = useState(false);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    let alive = true;
    setHistory(null);
    setError(false);
    bff<Entry[]>(`hr/org/nodes/${node.id}/history`)
      .then((x) => alive && setHistory(x))
      .catch(() => alive && setError(true));
    return () => {
      alive = false;
    };
  }, [node.id, node.updatedAt, attempt]);

  const value = (v: string | null) => v ?? "—";
  const lines = (e: Entry): string[] => {
    if (e.action === "created") return [t("Ставка добавлена в расписание")];
    if (e.action === "deleted") return [t("Ставка удалена")];
    const out: string[] = [];
    for (const c of e.changes) {
      const from = value(c.from);
      const to = value(c.to);
      if (c.field === "person") {
        const svr = node.kind === "region";
        if (!c.from && c.to) out.push(svr ? t("Назначен СВР: {name}", { name: c.to }) : t("Назначен: {name}", { name: c.to }));
        else if (c.from && !c.to) out.push(svr ? t("СВР снят: {name}", { name: c.from }) : t("Ставка освобождена: {name}", { name: c.from }));
        else out.push(svr ? t("СВР: {from} → {to}", { from, to }) : t("Сотрудник: {from} → {to}", { from, to }));
      } else if (c.field === "vacancies") {
        out.push(Number(c.to) - Number(c.from) === 1 ? t("Открыта вакансия · {from} → {to}", { from, to }) : t("Вакансий {from} → {to}", { from, to }));
      } else if (c.field === "positions") out.push(t("Ставок {from} → {to}", { from, to }));
      else if (c.field === "filled") out.push(t("Занято {from} → {to}", { from, to }));
      else if (c.field === "parentId") {
        const name = (id: string | null) => (id ? (findNode(tree.root, id)?.title ?? "—") : "—");
        out.push(t("Руководитель: {from} → {to}", { from: name(c.from), to: name(c.to) }));
      } else out.push(`${t(FIELD[c.field] ?? c.field)}: ${from} → ${to}`);
    }
    return out.length > 0 ? out : [t("Изменено")];
  };

  const shown = history ? (all ? history : history.slice(0, HISTORY_ROWS)) : [];
  return (
    <Section title={t("История")} sectionRef={sectionRef}>
      {error ? (
        <div className="flex items-center justify-between gap-3 rounded-[14px] border border-line bg-muted px-4 py-3.5">
          <span className="flex items-center gap-2 text-[13px] text-ink-2">
            <TriangleAlert aria-hidden className="size-4 shrink-0 text-warn" />
            {t("Не удалось загрузить данные")}
          </span>
          <button type="button" onClick={() => setAttempt((a) => a + 1)} className="text-[13px] font-semibold text-accent-strong hover:underline">
            {t("Повторить")}
          </button>
        </div>
      ) : history === null ? (
        <div className="grid gap-2" aria-busy="true" aria-label={t("Загрузка…")}>
          {[0, 1].map((i) => (
            <div key={i} className="h-[58px] animate-pulse rounded-[14px] bg-muted" />
          ))}
        </div>
      ) : history.length === 0 ? (
        <div className="flex items-center gap-3.5 rounded-[14px] border border-line bg-muted px-4 py-4">
          <span aria-hidden className="grid size-9 shrink-0 place-items-center rounded-full bg-surface text-ink-3">
            <History className="size-[18px]" />
          </span>
          <span className="min-w-0">
            <span className="block text-[14px] font-semibold text-ink">{t("Изменений пока не было")}</span>
            <span className="mt-0.5 block text-[12.5px] text-ink-3">{t("Показаны данные стартового штатного расписания")}</span>
          </span>
        </div>
      ) : (
        <>
          <ol className="overflow-hidden rounded-[14px] border border-line bg-muted">
            {shown.map((e, i) => (
              <li key={i} className="border-b border-line px-4 py-3 last:border-b-0">
                <div className="text-[12px] text-ink-3">
                  <span className="tabular-nums">{formatDate(new Date(e.at), locale, { day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit" })}</span>
                  {" · "}
                  {e.actor ?? t("Система")}
                </div>
                <ul className="mt-1 grid gap-0.5 text-[13px] text-ink">
                  {lines(e).map((l, j) => (
                    <li key={j}>{l}</li>
                  ))}
                </ul>
              </li>
            ))}
          </ol>
          {!all && history.length > HISTORY_ROWS && (
            <button type="button" onClick={onAll} className="mt-2 text-[12.5px] font-medium text-accent-strong hover:underline">
              {t("Вся история")} · {history.length}
            </button>
          )}
        </>
      )}
    </Section>
  );
}

// ---------- Меню ----------

/** Всплывающее меню над кнопкой: клик вне и Esc закрывают (Esc не закрывает панель), стрелки — по пунктам. */
function Menu({
  label,
  trigger,
  triggerClass,
  align = "right",
  children,
}: {
  label: string;
  trigger: React.ReactNode;
  triggerClass: string;
  align?: "left" | "right";
  children: (done: () => void) => React.ReactNode;
}) {
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    if (!open) return;
    const onDown = (e: PointerEvent) => !box.current?.contains(e.target as Node) && setOpen(false);
    document.addEventListener("pointerdown", onDown);
    requestAnimationFrame(() => box.current?.querySelector<HTMLElement>("[role='menuitem']:not([disabled])")?.focus());
    return () => document.removeEventListener("pointerdown", onDown);
  }, [open]);
  const done = () => {
    setOpen(false);
    button.current?.focus();
  };
  return (
    <div
      ref={box}
      className="relative"
      onKeyDown={(e) => {
        if (!open) return;
        if (e.key === "Escape") {
          e.preventDefault();
          done();
        } else if (e.key === "ArrowDown" || e.key === "ArrowUp") {
          e.preventDefault();
          const items = [...(box.current?.querySelectorAll<HTMLElement>("[role='menuitem']:not([disabled])") ?? [])];
          const i = items.indexOf(document.activeElement as HTMLElement);
          items[(i + (e.key === "ArrowDown" ? 1 : -1) + items.length) % items.length]?.focus();
        }
      }}
    >
      <button ref={button} type="button" aria-haspopup="menu" aria-expanded={open} aria-label={label} title={label} onClick={() => setOpen((v) => !v)} className={triggerClass}>
        {trigger}
      </button>
      {open && (
        <div
          role="menu"
          aria-label={label}
          className={`absolute bottom-[calc(100%+8px)] z-10 max-h-[60vh] min-w-[260px] max-w-[calc(100vw-32px)] overflow-y-auto rounded-xl border border-line-strong bg-surface-solid py-1.5 shadow-[0_12px_40px_rgb(0_0_0/0.45)] ${align === "right" ? "right-0" : "left-0"}`}
        >
          {children(done)}
        </div>
      )}
    </div>
  );
}

function MenuItem({
  onClick,
  href,
  icon,
  danger = false,
  disabled = false,
  children,
}: {
  onClick?: () => void;
  href?: string;
  icon: React.ReactNode;
  danger?: boolean;
  disabled?: boolean;
  children: React.ReactNode;
}) {
  const cls = `flex w-full items-center gap-2.5 px-3 py-2.5 text-left text-[13.5px] outline-none focus-visible:bg-muted enabled:hover:bg-muted disabled:opacity-50 ${danger ? "text-bad" : "text-ink"}`;
  if (href)
    return (
      <Link role="menuitem" href={href} onClick={onClick} className={`${cls} hover:bg-muted`}>
        {icon}
        {children}
      </Link>
    );
  return (
    <button type="button" role="menuitem" onClick={onClick} disabled={disabled} className={cls}>
      {icon}
      {children}
    </button>
  );
}

/** «⋯»: предложить на замену, перейти в HR, скопировать ссылку, история изменений, удалить ставку (HR, только без подчинённых, с подтверждением). */
function MoreMenu({
  node,
  canEdit,
  canReplace,
  onReplace,
  onHistory,
  onToast,
  onDeleted,
}: {
  node: OrgNode;
  canEdit: boolean;
  canReplace: boolean;
  onReplace: () => void;
  onHistory: () => void;
  onToast: (text: string) => void;
  onDeleted: () => Promise<void>;
}) {
  const t = useT();
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    setConfirm(false);
    setError(null);
  }, [node.id]);

  const copy = async (done: () => void) => {
    done();
    const url = nodeLink(window.location.origin, node.id);
    try {
      await navigator.clipboard.writeText(url);
      onToast(t("Ссылка скопирована"));
    } catch {
      onToast(url);
    }
  };
  const remove = async (done: () => void) => {
    if (!confirm) return setConfirm(true);
    setBusy(true);
    setError(null);
    try {
      await bff<void>(`hr/org/nodes/${node.id}`, { method: "DELETE" });
      done();
      await onDeleted();
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
      setConfirm(false);
    }
  };

  return (
    <Menu
      label={t("Ещё действия")}
      trigger={<Ellipsis aria-hidden className="size-5" />}
      triggerClass="grid size-10 shrink-0 place-items-center rounded-[10px] border border-line-strong bg-muted text-ink-2 hover:text-ink"
    >
      {(done) => (
        <>
          {canReplace && (
            <MenuItem
              onClick={() => {
                done();
                onReplace();
              }}
              icon={<UserRoundX aria-hidden className="size-4 shrink-0 text-ink-3" />}
            >
              {t("Предложить на замену")}
            </MenuItem>
          )}
          {node.personName && (
            <MenuItem href={hrHref(node)} icon={<ExternalLink aria-hidden className="size-4 shrink-0 text-ink-3" />}>
              {t("Перейти в HR")}
            </MenuItem>
          )}
          <MenuItem onClick={() => void copy(done)} icon={<Link2 aria-hidden className="size-4 shrink-0 text-ink-3" />}>
            {t("Скопировать ссылку")}
          </MenuItem>
          <MenuItem
            onClick={() => {
              done();
              onHistory();
            }}
            icon={<History aria-hidden className="size-4 shrink-0 text-ink-3" />}
          >
            {t("История изменений")}
          </MenuItem>
          {canEdit && (
            <>
              <div className="my-1.5 border-t border-line" />
              <MenuItem
                danger
                disabled={busy || node.children.length > 0}
                onClick={() => void remove(done)}
                icon={<Trash2 aria-hidden className="size-4 shrink-0" />}
              >
                <span className="min-w-0">
                  <span className="block">{confirm ? t("Точно удалить ставку?") : t("Удалить ставку")}</span>
                  {node.children.length > 0 && <span className="block text-[11.5px] text-ink-3">{t("Сначала удалите или переподчините подчинённых")}</span>}
                  {confirm && <span className="block text-[11.5px] text-ink-3">{t("Нажмите ещё раз — история изменений останется в журнале")}</span>}
                </span>
              </MenuItem>
              {error && <p className="mx-3 my-1 rounded-lg bg-bad-soft px-2.5 py-1.5 text-[12px] text-bad">{error}</p>}
            </>
          )}
        </>
      )}
    </Menu>
  );
}

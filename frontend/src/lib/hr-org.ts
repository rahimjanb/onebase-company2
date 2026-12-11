// HR → «Оргструктура»: типы ответа /api/hr/org и чистые помощники экрана (цвет укомплектованности, поиск, фильтры, плоский список, подписи).
// Модуль без «@/»-импортов — его проверяет node --test src/lib/hr-org.test.mjs.
import type { T } from "../i18n/core.ts";

export type OrgKind = "director" | "head" | "pm" | "region" | "role" | "group";
export type OrgTone = "accent" | "success" | "warning" | "violet";
export type OrgStaffing = { positions: number; filled: number; vacancies: number };

/** Узел дерева: own — свои ставки узла, total — свои + все подчинённые (считает сервер). */
export type OrgNode = {
  id: string;
  parentId: string | null;
  kind: OrgKind;
  title: string;
  tag: string | null;
  personName: string | null;
  meta: string | null;
  tone: OrgTone;
  own: OrgStaffing;
  total: OrgStaffing;
  regions: number;
  regionsWithoutSvr: number;
  pms: number;
  sortOrder: number;
  departmentId: string | null;
  departmentName: string | null;
  employeeId: string | null;
  updatedAt: string | null;
  children: OrgNode[];
};

export type OrgTree = {
  root: OrgNode[];
  totals: OrgStaffing;
  regions: number;
  regionsWithoutSvr: number;
  updatedAt: string | null;
  canEdit: boolean;
};

export type OrgFilter = "all" | "vacancies" | "nosvr" | "ops";
export type FillTone = "ok" | "warn" | "bad" | "none";

const same: T = (text, vars) => (vars ? text.replace(/\{(\w+)\}/g, (m, k: string) => (k in vars ? String(vars[k]) : m)) : text);
const ruPlural = new Intl.PluralRules("ru-RU");
const pick = (n: number, one: string, few: string, many: string) => {
  const k = ruPlural.select(n);
  return k === "one" ? one : k === "few" ? few : many;
};

/** Доля занятых ставок; ставок нет — null. */
export const fillRatio = (s: OrgStaffing): number | null => (s.positions > 0 ? Math.min(1, s.filled / s.positions) : null);

/** Цвет укомплектованности: 85% и выше — зелёный, 50–84% — оранжевый, ниже 50% — красный; ставок нет — без цвета. */
export function fillTone(s: OrgStaffing): FillTone {
  const r = fillRatio(s);
  if (r === null) return "none";
  return r >= 0.85 ? "ok" : r >= 0.5 ? "warn" : "bad";
}

/** Процент укомплектованности целым числом; ставок нет — null. */
export const fillPct = (s: OrgStaffing): number | null => {
  const r = fillRatio(s);
  return r === null ? null : Math.round(r * 100);
};

/** Есть что показать под карточкой директора: ставки или подчинённые. Нет — «Структура не заполнена». */
export const hasStructure = (n: OrgNode) => n.total.positions > 0 || n.children.length > 0;

/** У роли нужен конкретный человек (директор, руководитель, PM, одиночная ставка); у группы и «пула» ставок (мерчендайзеры) — нет. */
export const needsPerson = (n: OrgNode) =>
  n.kind === "director" || n.kind === "head" || n.kind === "pm" || (n.kind === "role" && n.own.positions <= 1);

/** Все узлы по порядку дерева (руководитель раньше подчинённых). */
export function flatten(nodes: OrgNode[], depth = 0, out: { node: OrgNode; depth: number }[] = []) {
  for (const node of nodes) {
    out.push({ node, depth });
    flatten(node.children, depth + 1, out);
  }
  return out;
}

/** Путь от управляющей команды до узла (id по порядку) или null. */
export function pathTo(nodes: OrgNode[], id: string, trail: string[] = []): string[] | null {
  for (const n of nodes) {
    const next = [...trail, n.id];
    if (n.id === id) return next;
    const found = pathTo(n.children, id, next);
    if (found) return found;
  }
  return null;
}

export const findNode = (nodes: OrgNode[], id: string | null | undefined): OrgNode | null =>
  id ? (flatten(nodes).find((x) => x.node.id === id)?.node ?? null) : null;

const norm = (s: string) => s.toLowerCase().replace(/ё/g, "е").replace(/[«»"'’`]/g, "").replace(/\s+/g, " ").trim();

/** Поиск по ФИО, роли, региону, территории, метке PM и отделу — найденные узлы по порядку дерева. Короче 2 символов — ничего. */
export function searchOrg(nodes: OrgNode[], query: string): OrgNode[] {
  const q = norm(query);
  if (q.length < 2) return [];
  return flatten(nodes)
    .map((x) => x.node)
    .filter((n) => [n.title, n.personName, n.meta, n.tag, n.departmentName].some((v) => v && norm(v).includes(q)));
}

/**
 * Какие узлы видны с фильтром: подходящие и все их руководители (чтобы не терять контекст). «Все» — null (видно всё).
 * С вакансиями — узлы, где есть открытые вакансии (у руководителя — в его ветке); без СВР — регионы без СВР; сети и операции — группы с их ролями.
 */
export function visibleIds(nodes: OrgNode[], filter: OrgFilter): Set<string> | null {
  if (filter === "all") return null;
  const visible = new Set<string>();
  const walk = (list: OrgNode[], parents: string[], inGroup: boolean) => {
    for (const n of list) {
      const group = inGroup || n.kind === "group";
      const match =
        filter === "vacancies" ? n.total.vacancies > 0 : filter === "nosvr" ? n.kind === "region" && !n.personName : group;
      if (match) for (const id of [...parents, n.id]) visible.add(id);
      walk(n.children, [...parents, n.id], group);
    }
  };
  walk(nodes, [], false);
  return visible;
}

/** Директор, ветка которого раскрыта по умолчанию: с наибольшим числом ставок (коммерческий директор). */
export function defaultDirector(root: OrgNode[]): OrgNode | null {
  return [...root].sort((a, b) => b.total.positions - a.total.positions)[0] ?? null;
}

/** Подчинённый, чья ветка раскрывается уровнем ниже: первый, у кого подчинённые сами имеют подчинённых (РОП). */
export function deepChild(node: OrgNode | null): OrgNode | null {
  return node?.children.find((c) => c.children.some((g) => g.children.length > 0)) ?? null;
}

/** PM, раскрытый на телефоне по умолчанию: с наибольшим числом вакансий. */
export function defaultOpenPm(node: OrgNode | null): string | null {
  const pms = (node?.children ?? []).filter((c) => c.kind === "pm");
  return [...pms].sort((a, b) => b.total.vacancies - a.total.vacancies)[0]?.id ?? null;
}

/** «4 PM · 22 региона · сети, логистика, RITM» — у руководителя с PM, иначе подпись узла как есть. */
export function metaLine(n: OrgNode, t: T = same): string | null {
  if (n.kind !== "head" || n.pms === 0) return n.meta;
  const parts = [t("{n} PM", { n: n.pms }), t(pick(n.regions, "{n} регион", "{n} региона", "{n} регионов"), { n: n.regions })];
  if (n.meta) parts.push(n.meta);
  return parts.join(" · ");
}

export const regionsLabel = (n: number, t: T = same) => t(pick(n, "{n} регион", "{n} региона", "{n} регионов"), { n });
export const directorsLabel = (n: number, t: T = same) => t(pick(n, "{n} директор", "{n} директора", "{n} директоров"), { n });
export const directionsLabel = (n: number, t: T = same) => t(pick(n, "{n} направление", "{n} направления", "{n} направлений"), { n });
export const positionsLabel = (n: number, t: T = same) => t(pick(n, "{n} ставка", "{n} ставки", "{n} ставок"), { n });

/**
 * Кому подчиняются: «коммерческому директору», «РОП», «HR-директору». Русская роль ставится в дательный падеж (прилагательные на -ий/-ый/-ой
 * → -ому, первое существительное → -у/-ю; аббревиатура — без изменений), остальное после первого существительного — как есть.
 */
export function dativeRole(title: string): string {
  const head = title.split(" · ")[0].split(" — ")[0].trim();
  const out: string[] = [];
  let done = false;
  for (const word of head.split(/\s+/)) {
    if (done) {
      out.push(word);
      continue;
    }
    if (/^[A-ZА-ЯЁ0-9]+$/.test(word) || /\d/.test(word)) {
      out.push(word);
      done = true;
      continue;
    }
    const lower = /^[А-ЯЁ][а-яё-]+$/.test(word) ? word[0].toLowerCase() + word.slice(1) : word;
    if (/(ий|ый|ой)$/.test(lower)) {
      out.push(lower.replace(/(ий|ый|ой)$/, "ому"));
      continue;
    }
    out.push(/ь$/.test(lower) ? lower.replace(/ь$/, "ю") : /[бвгджзклмнпрстфхцчшщ]$/.test(lower) ? `${lower}у` : lower);
    done = true;
  }
  return out.join(" ");
}

// ---------- Панель узла ----------

/** Короткая территория PM без «·» («Юг», «Долина»): идёт в название; длинная («Ташкент · Ташобласть · Сырдарья») — в подпись. */
const shortMeta = (n: OrgNode) => (n.meta && !n.meta.includes("·") ? n.meta : null);

/** Название узла в списках панели: PM — «PM 3 — Юг» / «PM 1 — Аваз», регион и прочие — название как есть. */
export function nodeLabel(n: OrgNode): string {
  if (n.kind !== "pm") return n.title;
  const extra = shortMeta(n) ?? n.personName;
  return extra ? `${n.title} — ${extra}` : n.title;
}

/** Подпись PM под названием: человек, если в названии территория (нет — null → «ФИО не указано»), иначе территория. */
export const pmSubtitle = (n: OrgNode): string | null => (shortMeta(n) ? n.personName : n.meta);

/** Строка «Где нужны люди»: узел с вакансиями, через кого (родитель, если узел поднят из ветки), сколько вакансий, свои ли это ставки уровня. */
export type VacancyRow = { node: OrgNode; via: OrgNode | null; vacancies: number; own: boolean };

/**
 * Откуда складываются вакансии узла (учитываются на любой глубине), по убыванию. Если все вакансии узла — у одного подчинённого без своих
 * вакансий, список строится уровнем ниже (у коммерческого директора — сразу PM и роли РОП, а не одна строка «РОП»). Группа или роль без
 * своих вакансий, у которой они в одном под-узле, заменяется этим под-узлом с подписью родителя («Мерчендайзеры · КАМ — сети»); PM остаётся
 * строкой, даже если вакансии в одном его регионе. Свои вакансии
 * уровня — отдельной строкой. При равенстве — порядок дерева.
 */
export function vacancyBreakdown(node: OrgNode): VacancyRow[] {
  const withVacancies = (n: OrgNode) => n.children.filter((c) => c.total.vacancies > 0);
  let level = node;
  for (;;) {
    const only = withVacancies(level);
    if (level.own.vacancies > 0 || only.length !== 1 || only[0].own.vacancies > 0 || withVacancies(only[0]).length === 0) break;
    level = only[0];
  }
  const collapse = (c: OrgNode): VacancyRow => {
    let current = c;
    let via: OrgNode | null = null;
    for (;;) {
      const only = withVacancies(current);
      if (current.own.vacancies > 0 || only.length !== 1 || (current.kind !== "group" && current.kind !== "role")) break;
      via = current;
      current = only[0];
    }
    return { node: current, via, vacancies: c.total.vacancies, own: false };
  };
  const rows = withVacancies(level).map(collapse);
  if (level.own.vacancies > 0) rows.push({ node: level, via: null, vacancies: level.own.vacancies, own: true });
  return rows.map((r, i) => ({ r, i })).sort((a, b) => b.r.vacancies - a.r.vacancies || a.i - b.i).map((x) => x.r);
}

/** Подчинённые без открытых вакансий (у PM — регионы «Без вакансий»). */
export const withoutVacancies = (node: OrgNode) => node.children.filter((c) => c.total.vacancies === 0);

/** Регионы ветки без СВР (для «Назначить СВР» у PM), по порядку дерева. */
export const regionsWithoutSvr = (node: OrgNode) =>
  flatten(node.children)
    .map((x) => x.node)
    .filter((n) => n.kind === "region" && !n.personName);

/** Своих ставок без открытой вакансии: ставок − занято − вакансий (не меньше 0) — «ещё 2 ставки без открытой вакансии», «Открыть 2 вакансии». */
export const unopened = (s: OrgStaffing) => Math.max(0, s.positions - s.filled - s.vacancies);

/** Руководители узла снизу вверх: родитель, его родитель… (для «Руководства» региона). */
export function ancestors(nodes: OrgNode[], id: string): OrgNode[] {
  const path = pathTo(nodes, id) ?? [];
  return path
    .slice(0, -1)
    .reverse()
    .map((x) => findNode(nodes, x))
    .filter((n): n is OrgNode => n !== null);
}

export const subordinatesLabel = (n: number, t: T = same) => t(pick(n, "{n} подчинённый", "{n} подчинённых", "{n} подчинённых"), { n });
export const vacanciesLabel = (n: number, t: T = same) => t(pick(n, "{n} вакансия", "{n} вакансии", "{n} вакансий"), { n });
/** «Открыть вакансию» или «Открыть 2 вакансии» — сколько своих ставок без открытой вакансии. */
export const openVacancyLabel = (n: number, t: T = same) =>
  n <= 1 ? t("Открыть вакансию") : t(pick(n, "Открыть {n} вакансию", "Открыть {n} вакансии", "Открыть {n} вакансий"), { n });

/** Ссылка на узел: страница «Оргструктура» сразу открывает его панель. */
export const nodeLink = (origin: string, id: string) => `${origin}/hr/org?node=${encodeURIComponent(id)}`;

export type OrgRow = {
  node: OrgNode;
  depth: number;
  path: string;
};

export type OrgSort = "tree" | "title" | "positions" | "filled" | "pct" | "vacancies";

/** Строки «Списка»: узлы с отступом по уровню; сортировка по колонке — плоско, с путём к узлу. */
export function orgRows(nodes: OrgNode[], visible: Set<string> | null, sort: OrgSort = "tree", desc = false): OrgRow[] {
  const rows: OrgRow[] = [];
  const walk = (list: OrgNode[], depth: number, path: string[]) => {
    for (const n of list) {
      if (!visible || visible.has(n.id)) rows.push({ node: n, depth, path: path.join(" › ") });
      walk(n.children, depth + 1, [...path, n.tag ?? n.title]);
    }
  };
  walk(nodes, 0, []);
  if (sort === "tree") return rows;
  const key = (r: OrgRow): number | string =>
    sort === "title"
      ? norm(r.node.title)
      : sort === "pct"
        ? (fillRatio(r.node.total) ?? -1)
        : sort === "positions"
          ? r.node.total.positions
          : sort === "filled"
            ? r.node.total.filled
            : r.node.total.vacancies;
  const sorted = [...rows].sort((a, b) => {
    const x = key(a);
    const y = key(b);
    const c = typeof x === "string" && typeof y === "string" ? x.localeCompare(y, "ru") : (x as number) - (y as number);
    return desc ? -c : c;
  });
  return sorted;
}

/** Инициалы для аватара: «Testov Test» → «TT», «Иван» → «И». */
export function initials(name: string | null | undefined): string {
  const words = (name ?? "").replace(/\(.*?\)/g, "").split(/[\s,]+/).filter((w) => /[\p{L}]/u.test(w));
  return words
    .slice(0, 2)
    .map((w) => w.match(/\p{L}/u)?.[0]?.toUpperCase() ?? "")
    .join("");
}

// ---------- Агенты на замену ----------

export type ReplacementMonth = {
  year: number;
  month: number;
  planKg: number | null;
  factKg: number;
  execution: number | null;
  visits: number;
  orders: number;
  revenue: number;
};

export type ReplacementAction = "kept" | "task";

export type ReplacementDecision = {
  id: string;
  action: ReplacementAction;
  reason: string | null;
  taskId: string | null;
  taskTitle: string | null;
  taskStatus: string | null;
  actor: string | null;
  at: string;
  year: number;
  month: number;
};

/** Действующая заявка на замену человека: поданная (Submitted) или одобренная с незакрытой вакансией (Approved). */
export type ReplacementRequestRef = {
  id: string;
  number: number;
  status: "Submitted" | "Approved" | string;
  source: "manager" | "system" | null;
  vacancyId: string | null;
  vacancyNumber: number | null;
  vacancyStatus: string | null;
};

export type ReplacementAssignee = { id: string; name: string; role: string };

export type ReplacementCandidate = {
  agentId: number;
  name: string;
  regionId: string | null;
  regionName: string;
  supervisor: string | null;
  directionName: string | null;
  manager: string | null;
  months: ReplacementMonth[];
  avgExecution: number;
  /** new — решения нет; requested — подана заявка на замену; recruiting — по заявке открыта вакансия; kept — оставлен; task — задача СВР / PM. */
  status: "new" | "requested" | "recruiting" | ReplacementAction;
  decisions: ReplacementDecision[];
  assignees: ReplacementAssignee[];
  orgNodeId: string | null;
  orgNodeTitle: string | null;
  request: ReplacementRequestRef | null;
};

export type Replacements = {
  available: boolean;
  reason: string | null;
  months: string[];
  threshold: number;
  candidates: ReplacementCandidate[];
  /** HR с правом «Подбор: управление» — подтверждает предложения OneBase. */
  canConfirm: boolean;
  /** Руководитель отдела или HR — может выдвинуть на замену. */
  canRequest: boolean;
};

/** ТП региона оргструктуры: выполнение по месяцам (три закрытых и текущий), предложен ли на замену, заявка. */
export type RegionAgent = {
  agentId: number;
  name: string;
  isVacancy: boolean;
  regionName: string;
  months: ReplacementMonth[];
  proposed: boolean;
  request: ReplacementRequestRef | null;
};

export type RegionPeople = { available: boolean; reason: string | null; branches: string[]; agents: RegionAgent[]; canRequest: boolean };

/** В работе — все, кроме оставленных до следующего закрытого месяца. */
export const activeReplacements = (list: ReplacementCandidate[]) => list.filter((c) => c.status !== "kept");

/** Заявка на замену по агенту: подана или по ней открыта вакансия (null — заявки нет). */
export const activeRequest = (c: { request: ReplacementRequestRef | null }) => c.request;

/** Поставленная задача, которая ещё не выполнена и не отменена. */
export const openTask = (c: ReplacementCandidate) =>
  c.decisions.find((d) => d.action === "task" && d.taskId && d.taskStatus !== "Done" && d.taskStatus !== "Cancelled") ?? null;

/** Сколько агентов на замену (в работе) в каждом регионе оргструктуры — для отметки на строке региона. */
export function replacementsByNode(list: ReplacementCandidate[]): Map<string, ReplacementCandidate[]> {
  const map = new Map<string, ReplacementCandidate[]>();
  for (const c of activeReplacements(list)) {
    if (!c.orgNodeId) continue;
    map.set(c.orgNodeId, [...(map.get(c.orgNodeId) ?? []), c]);
  }
  return map;
}

/** Масштаб структуры: шаги кнопок «−» и «+»; 100% — исходный. */
export const ZOOM_STEPS = [0.5, 0.6, 0.7, 0.8, 0.9, 1, 1.1, 1.25, 1.4, 1.6];

export function zoomStep(current: number, direction: 1 | -1): number {
  const i = ZOOM_STEPS.findIndex((z) => Math.abs(z - current) < 0.001);
  const at = i >= 0 ? i : ZOOM_STEPS.findIndex((z) => z > current) - (direction > 0 ? 1 : 0);
  return ZOOM_STEPS[Math.min(ZOOM_STEPS.length - 1, Math.max(0, at + direction))];
}

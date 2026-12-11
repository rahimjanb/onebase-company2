// Главная «Обзор» → блок «Кадры: нехватка и замены» (ТЗ obzor-kadry-prompt.md): чистые функции поверх ответов /api/hr/org (штатное расписание)
// и /api/hr/org/replacements (ТП на замену). Без «@/»-импортов — проверяется node --test src/lib/dashboard-staffing.test.mjs.
import type { OrgNode, OrgStaffing, OrgTree, ReplacementCandidate, Replacements } from "./hr-org.ts";

/** Не хватает людей на узле (ставок − занято, не меньше нуля). */
export const shortageOf = (s: OrgStaffing) => Math.max(0, s.positions - s.filled);

/** Строка подразделения: нехватка делится на «в подборе» (открытые вакансии, не больше нехватки) и «вакансия не открыта». */
export type StaffingUnit = {
  nodeId: string;
  name: string;
  /** Кто ведёт (ФИО) или, у пула ставок (мерчендайзеры), — чей он; personMissing — ФИО нужно, но не указано. */
  person: string | null;
  personMissing: boolean;
  positions: number;
  filled: number;
  shortage: number;
  recruiting: number;
  notOpened: number;
};

export type StaffingDepartment = {
  nodeId: string;
  name: string;
  /** Кто отвечает за нехватку: «РОП Testov Test» (уровень, где нехватка начинает делиться) или директор. */
  head: string | null;
  positions: number;
  filled: number;
  shortage: number;
  vacancies: number;
  /** До 6 подразделений по убыванию нехватки; more — сколько ещё. */
  units: StaffingUnit[];
  more: number;
};

export type Staffing = {
  positions: number;
  filled: number;
  shortage: number;
  /** Открытые вакансии (как ведёт HR). */
  vacancies: number;
  /** Нехватка без открытой вакансии; вакансий больше, чем пустых ставок, — 0 и vacanciesOver. */
  withoutVacancy: number;
  vacanciesOver: boolean;
  departments: StaffingDepartment[];
  /** Отделы, где структура не заполнена (нет ставок) — нехватку посчитать нельзя. */
  unfilled: { nodeId: string; name: string }[];
  /** Ни в одном отделе нет ставок — блок сворачивается в одну плашку. */
  noStructure: boolean;
  regionsWithoutSvr: { nodeId: string; name: string }[];
};

/** Нужен ли конкретный человек (как в «Оргструктуре»): директор, руководитель, PM, одиночная ставка; у пула ставок — нет. */
const needsPerson = (n: OrgNode) => n.kind === "director" || n.kind === "head" || n.kind === "pm" || (n.kind === "role" && n.own.positions <= 1);

/**
 * Спуск к уровню, где нехватка делится: пока у узла нет своей нехватки и нехватка есть ровно у одного подчинённого — идём к нему.
 * «Коммерческий директор» → «РОП»; «Сети и операции» → «КАМ — сети» → «Мерчендайзеры». Возвращает узел и его руководителя.
 */
export function descend(node: OrgNode, parent: OrgNode | null = null): { node: OrgNode; parent: OrgNode | null } {
  let current = node;
  let above = parent;
  for (let guard = 0; guard < 64; guard++) {
    const short = current.children.filter((c) => shortageOf(c.total) > 0);
    if (shortageOf(current.own) > 0 || short.length !== 1) break;
    above = current;
    current = short[0];
  }
  return { node: current, parent: above };
}

/** Подпись роли без пояснения: «РОП · руководитель отдела продаж» → «РОП». */
const shortRole = (title: string) => title.split(" · ")[0].trim();

function unitOf(node: OrgNode, parent: OrgNode | null, own = false): StaffingUnit {
  const s = own ? node.own : node.total;
  const shortage = shortageOf(s);
  const recruiting = Math.min(own ? node.own.vacancies : node.total.vacancies, shortage);
  const pool = !needsPerson(node);
  return {
    nodeId: node.id,
    name: node.kind === "pm" && node.meta ? `${node.title} — ${node.meta}` : node.title,
    person: pool ? (parent?.title ?? null) : node.personName,
    personMissing: !pool && !node.personName,
    positions: s.positions,
    filled: s.filled,
    shortage,
    recruiting,
    notOpened: shortage - recruiting,
  };
}

function departmentOf(root: OrgNode): StaffingDepartment {
  const { node: focus } = descend(root);
  const units = focus.children
    .filter((c) => shortageOf(c.total) > 0)
    .map((c) => {
      const d = descend(c, focus);
      return unitOf(d.node, d.parent);
    });
  // Свои пустые ставки уровня — отдельной строкой, чтобы сумма строк сходилась с нехваткой отдела.
  if (shortageOf(focus.own) > 0) units.push(unitOf(focus, null, true));
  units.sort((a, b) => b.shortage - a.shortage || a.name.localeCompare(b.name, "ru"));
  const head = focus.personName ? `${shortRole(focus.title)} ${focus.personName}` : null;
  return {
    nodeId: root.id,
    name: root.departmentName ?? root.title,
    head,
    positions: root.total.positions,
    filled: root.total.filled,
    shortage: shortageOf(root.total),
    vacancies: root.total.vacancies,
    units: units.slice(0, 6),
    more: Math.max(0, units.length - 6),
  };
}

function walk(nodes: OrgNode[], visit: (n: OrgNode) => void) {
  for (const n of nodes) {
    visit(n);
    walk(n.children, visit);
  }
}

/** Кадры по штатному расписанию: итоги, отделы с нехваткой (по убыванию), незаполненные отделы, регионы без СВР. */
export function staffingOf(tree: OrgTree): Staffing {
  const shortage = shortageOf(tree.totals);
  const withStructure = tree.root.filter((r) => r.total.positions > 0);
  const regions: { nodeId: string; name: string }[] = [];
  walk(tree.root, (n) => {
    if (n.kind === "region" && !n.personName) regions.push({ nodeId: n.id, name: n.title });
  });
  return {
    positions: tree.totals.positions,
    filled: tree.totals.filled,
    shortage,
    vacancies: tree.totals.vacancies,
    withoutVacancy: Math.max(0, shortage - tree.totals.vacancies),
    vacanciesOver: tree.totals.vacancies > shortage,
    departments: withStructure
      .map(departmentOf)
      .filter((d) => d.shortage > 0)
      .sort((a, b) => b.shortage - a.shortage),
    unfilled: tree.root.filter((r) => r.total.positions === 0).map((r) => ({ nodeId: r.id, name: r.departmentName ?? r.title })),
    noStructure: withStructure.length === 0,
    regionsWithoutSvr: regions,
  };
}

/** Ширины сегментов полосы (0–100 %): длина полосы ∝ нехватке строки к наибольшей в отделе. */
export function barOf(unit: StaffingUnit, max: number): { recruiting: number; notOpened: number } {
  if (max <= 0 || unit.shortage <= 0) return { recruiting: 0, notOpened: 0 };
  const total = (unit.shortage / max) * 100;
  const recruiting = (unit.recruiting / unit.shortage) * total;
  return { recruiting, notOpened: total - recruiting };
}

// ---------- Сотрудники на замену ----------

const MONTHS_SHORT = ["Янв", "Фев", "Мар", "Апр", "Май", "Июн", "Июл", "Авг", "Сен", "Окт", "Ноя", "Дек"];
const MONTHS_LONG = ["январь", "февраль", "март", "апрель", "май", "июнь", "июль", "август", "сентябрь", "октябрь", "ноябрь", "декабрь"];

/** «2026-09» → «Сен» / «сентябрь» (ключи словаря: переводятся на экране). */
export const monthShort = (ym: string) => MONTHS_SHORT[Number(ym.slice(5, 7)) - 1] ?? ym;
export const monthLong = (ym: string) => MONTHS_LONG[Number(ym.slice(5, 7)) - 1] ?? ym;

export type ReplacementRow = {
  agentId: number;
  name: string;
  initials: string;
  region: string;
  direction: string | null;
  /** Выполнение плана по трём закрытым месяцам, % (null — нет плана). */
  months: { key: string; pct: number | null }[];
  avg: number;
  /** Заявка на замену уже подана или по ней идёт подбор. */
  requested: boolean;
};

const initialsOf = (name: string) =>
  name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((p) => p[0]?.toUpperCase() ?? "")
    .join("");

/** ТП на замену для главной: без оставленных до следующего месяца, худшие (по среднему за три месяца) сверху. */
export function replacementRows(data: Replacements): ReplacementRow[] {
  return data.candidates
    .filter((c: ReplacementCandidate) => c.status !== "kept")
    .map((c) => ({
      agentId: c.agentId,
      name: c.name,
      initials: initialsOf(c.name),
      region: c.regionName,
      direction: c.directionName,
      months: data.months.map((key) => {
        const m = c.months.find((x) => `${x.year}-${String(x.month).padStart(2, "0")}` === key);
        return { key, pct: m?.execution == null ? null : Math.round(m.execution * 100) };
      }),
      avg: c.avgExecution,
      requested: c.request != null || c.status === "requested" || c.status === "recruiting",
    }))
    .sort((a, b) => a.avg - b.avg || a.name.localeCompare(b.name, "ru"));
}

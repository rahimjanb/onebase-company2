// «Заявки на сотрудника» → «Вакансии оргструктуры»: типы ответа /api/hr/org/vacancies и чистые помощники экрана (фильтры, поиск, группы,
// переход из «Оргструктуры» на ветку). Модуль без «@/»-импортов — его проверяет node --test src/lib/org-vacancies.test.mjs.

/** Заявка, которая закрывает ставки узла: поданная или одобренная, пока вакансия не закрыта. */
export type OrgVacancyRequest = {
  id: string;
  number: number;
  kind: "New" | "Replacement";
  status: "Submitted" | "Approved";
  headcount: number;
  replacedName: string | null;
  vacancyId: string | null;
  vacancyCode: string | null;
  vacancyStatus: string | null;
  createdBy: string | null;
  createdAt: string;
};

/** Узел с вакансиями: vacancies — по штатному расписанию, covered — уже в заявках, free — без заявки; path — руководители сверху вниз. */
export type OrgVacancyRow = {
  nodeId: string;
  kind: string;
  title: string;
  tag: string | null;
  path: string[];
  personName: string | null;
  positions: number;
  filled: number;
  vacancies: number;
  covered: number;
  free: number;
  departmentId: string | null;
  department: string | null;
  position: string;
  city: string | null;
  requests: OrgVacancyRequest[];
  canRequest: boolean;
  ancestorIds: string[];
};

export type OrgVacancies = {
  available: boolean;
  reason: string | null;
  rows: OrgVacancyRow[];
  vacancies: number;
  covered: number;
  free: number;
  canOpen: boolean;
  canRequest: boolean;
};

export type OrgVacancyFilter = "free" | "work" | "all";

/** Без заявки — есть свободные ставки; в работе — есть заявки по узлу; все. */
export function filterVacancies(rows: OrgVacancyRow[], filter: OrgVacancyFilter): OrgVacancyRow[] {
  if (filter === "free") return rows.filter((r) => r.free > 0);
  if (filter === "work") return rows.filter((r) => r.requests.length > 0);
  return rows;
}

/** Сколько узлов в каждом фильтре. */
export function vacancyCounts(rows: OrgVacancyRow[]): Record<OrgVacancyFilter, number> {
  return { free: filterVacancies(rows, "free").length, work: filterVacancies(rows, "work").length, all: rows.length };
}

const norm = (s: string) => s.toLocaleLowerCase("ru").replace(/ё/g, "е").trim();

/** Поиск по узлу, должности, цепочке руководителей и человеку на ставке. */
export function searchVacancies(rows: OrgVacancyRow[], query: string): OrgVacancyRow[] {
  const q = norm(query);
  if (!q) return rows;
  return rows.filter((r) => [r.title, r.position, r.personName ?? "", ...r.path].some((s) => norm(s).includes(q)));
}

/** Переход из «Оргструктуры» (?orgNode=): сам узел и все узлы его ветки (PM → вакансии его регионов). */
export function rowsForNode(rows: OrgVacancyRow[], nodeId: string | null): OrgVacancyRow[] {
  if (!nodeId) return rows;
  return rows.filter((r) => r.nodeId === nodeId || r.ancestorIds.includes(nodeId));
}

/** Группы по непосредственному руководителю («PM 1», «Сети и операции»), в порядке расписания; без руководителя — «Управляющая команда». */
export function groupVacancies(rows: OrgVacancyRow[]): { key: string; title: string; rows: OrgVacancyRow[] }[] {
  const groups: { key: string; title: string; rows: OrgVacancyRow[] }[] = [];
  for (const r of rows) {
    const key = r.ancestorIds.at(-1) ?? "root";
    const last = groups.at(-1);
    if (last && last.key === key) last.rows.push(r);
    else groups.push({ key, title: r.path.at(-1) ?? "Управляющая команда", rows: [r] });
  }
  return groups;
}

/** Цепочка над узлом одной строкой: «Коммерческий директор › РОП · руководитель отдела продаж › PM 1». */
export function pathLine(row: OrgVacancyRow): string {
  return row.path.join(" › ");
}

/** Сколько человек можно попросить: от 1 до свободных ставок. */
export function clampHeadcount(value: string | number, free: number): number {
  const n = Math.trunc(Number(value));
  if (!Number.isFinite(n) || n < 1) return 1;
  return Math.min(n, Math.max(1, free));
}

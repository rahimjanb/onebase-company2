"use client";

import { useLang, useT } from "@/i18n/client";
import { dativeRole, type OrgNode, type OrgTree, type ReplacementCandidate } from "@/lib/hr-org";

/** Общие свойства видов дерева (ноутбук и телефон): что раскрыто, что видно с фильтром, что найдено поиском, действия. */
export type OrgViewProps = {
  tree: OrgTree;
  /** Директор, ветка которого раскрыта. */
  director: OrgNode | null;
  /** Подчинённый директора, чья ветка раскрыта уровнем ниже (РОП). */
  deep: OrgNode | null;
  /** Видимые узлы с фильтром; null — все. */
  visible: Set<string> | null;
  /** Найденные поиском. */
  matches: Set<string>;
  /** Текущий результат поиска (к нему прокручено). */
  current: string | null;
  /** Раскрытые PM на телефоне. */
  openPms: Set<string>;
  onDirector: (id: string) => void;
  onDeep: (id: string) => void;
  onTogglePm: (id: string) => void;
  onOpen: (id: string) => void;
  /** Агенты на замену по регионам оргструктуры (отметка на строке региона). */
  replacements: Map<string, ReplacementCandidate[]>;
  /** Масштаб структуры (CSS zoom): линии связей пересчитываются в координатах до масштаба. */
  zoom: number;
};

/** «Подчиняются коммерческому директору» (русский — дательный падеж роли), по-узбекски — «… ga bo'ysunadi» с названием роли. */
export function useSubordinationLabel() {
  const t = useT();
  const lang = useLang();
  return (n: OrgNode) => (lang === "ru" ? `Подчиняются ${dativeRole(n.title)}` : t("Подчиняются: {role}", { role: n.title.split(" · ")[0] }));
}

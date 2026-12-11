"use client";

import { ArrowDown, ArrowUp } from "lucide-react";
import { useState } from "react";
import { useT } from "@/i18n/client";
import { fillPct, fillTone, orgRows, type OrgSort, type OrgTree } from "@/lib/hr-org";
import { FillBar, VacBadge } from "./OrgBits";

const pctTone = { ok: "text-ok", warn: "text-warn", bad: "text-bad", none: "text-ink-3" } as const;

/**
 * «Список»: та же оргструктура таблицей — подразделение с отступом по уровню, руководитель, ставок, занято, %, вакансий, СВР.
 * Клик по заголовку — сортировка (по возрастанию → по убыванию → по дереву); отсортированная таблица — плоская, с путём к узлу.
 */
export function OrgList({
  tree,
  visible,
  matches,
  current,
  onOpen,
}: {
  tree: OrgTree;
  visible: Set<string> | null;
  matches: Set<string>;
  current: string | null;
  onOpen: (id: string) => void;
}) {
  const t = useT();
  const [sort, setSort] = useState<OrgSort>("tree");
  const [desc, setDesc] = useState(false);
  const rows = orgRows(tree.root, visible, sort, desc);

  const head = (key: OrgSort, label: string, right = false) => {
    const active = sort === key;
    return (
      <th scope="col" aria-sort={active ? (desc ? "descending" : "ascending") : "none"} className={`px-3 py-2.5 font-medium ${right ? "text-right" : "text-left"}`}>
        <button
          type="button"
          onClick={() => {
            if (!active) {
              setSort(key);
              setDesc(key !== "title");
            } else if (desc === (key !== "title")) setDesc(!desc);
            else setSort("tree");
          }}
          className={`inline-flex items-center gap-1 hover:text-ink ${active ? "text-ink" : ""}`}
        >
          {label}
          {active && (desc ? <ArrowDown aria-hidden className="size-3" /> : <ArrowUp aria-hidden className="size-3" />)}
        </button>
      </th>
    );
  };

  return (
    <div className="overflow-x-auto rounded-2xl border border-line bg-surface">
      <table className="w-full min-w-[900px] border-collapse text-[13.5px]">
        <thead className="border-b border-line text-[12.5px] text-ink-3">
          <tr>
            {head("title", t("Подразделение"))}
            <th scope="col" className="px-3 py-2.5 text-left font-medium">
              {t("Руководитель")}
            </th>
            {head("positions", t("Ставок"), true)}
            {head("filled", t("Занято"), true)}
            {head("pct", "%", true)}
            {head("vacancies", t("Вакансий"), true)}
            <th scope="col" className="px-3 py-2.5 text-left font-medium">
              {t("СВР")}
            </th>
          </tr>
        </thead>
        <tbody>
          {rows.map(({ node, depth, path }) => {
            const pct = fillPct(node.total);
            const region = node.kind === "region";
            return (
              <tr
                key={node.id}
                data-org-id={node.id}
                onClick={() => onOpen(node.id)}
                className={`cursor-pointer border-b border-line last:border-b-0 hover:bg-muted ${current === node.id ? "bg-accent-soft" : matches.has(node.id) ? "bg-accent-soft/50" : ""}`}
              >
                <td className="px-3 py-2.5">
                  <div style={{ paddingLeft: sort === "tree" ? depth * 20 : 0 }}>
                    <button type="button" onClick={() => onOpen(node.id)} className="text-left font-semibold text-ink focus-visible:underline focus-visible:outline-none">
                      {node.tag && !node.title.replace(/\s/g, "").includes(node.tag.replace(/\s/g, "")) ? `${node.tag} · ` : ""}
                      {node.title}
                    </button>
                    {sort !== "tree" && path && <div className="text-[12px] text-ink-3">{path}</div>}
                  </div>
                </td>
                <td className="px-3 py-2.5 text-ink-2">{region ? "—" : (node.personName ?? (node.kind === "group" ? "—" : <span className="text-warn">{t("ФИО не указано")}</span>))}</td>
                <td className="px-3 py-2.5 text-right tabular-nums text-ink">{node.total.positions}</td>
                <td className="px-3 py-2.5 text-right tabular-nums text-ink">{node.total.filled}</td>
                <td className="px-3 py-2.5 text-right">
                  {pct === null ? (
                    <span className="text-ink-3">—</span>
                  ) : (
                    <span className="inline-flex items-center gap-2">
                      <FillBar s={node.total} size={3} className="w-12" />
                      <span className={`w-9 tabular-nums ${pctTone[fillTone(node.total)]}`}>{pct}%</span>
                    </span>
                  )}
                </td>
                <td className="px-3 py-2.5 text-right">{node.total.vacancies > 0 ? <VacBadge n={node.total.vacancies} /> : <span className="tabular-nums text-ink-3">0</span>}</td>
                <td className="px-3 py-2.5">
                  {region ? node.personName ? <span className="text-ink-2">{node.personName}</span> : <span className="text-warn">{t("вакансия · общий")}</span> : null}
                </td>
              </tr>
            );
          })}
          {rows.length === 0 && (
            <tr>
              <td colSpan={7} className="px-3 py-8 text-center text-ink-3">
                {t("Ничего не найдено с этим фильтром")}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </div>
  );
}

"use client";

import { AlertTriangle, CornerDownRight, Undo2 } from "lucide-react";
import { useT } from "@/i18n/client";
import { stepKindLabel } from "@/lib/procurement-process";
import { assigneeText, conditionSize, dueSummary, edgeTitle, edgeTone, stepList, type Assignee, type SetupCatalog, type WfGraph, type WfNode } from "@/lib/procurement-setup";

const toneText = { ok: "text-ok", bad: "text-bad", warn: "text-warn", muted: "text-ink-3" } as const;

/** Кто на этапе: исполнители, согласующие, получатели — через запятую. */
export function useAssignees(catalog: SetupCatalog) {
  const t = useT();
  return (list: Assignee[] | null | undefined) =>
    (list ?? [])
      .map((a) => {
        const { key, name } = assigneeText(a, catalog);
        const role = a.role === "co" ? ` (${t("соисполнитель")})` : a.role === "backup" ? ` (${t("замещающий")})` : "";
        return t(key, { name: t(name) }) + role;
      })
      .join(", ");
}

/** Одна строка о настройке этапа: кто, срок, условие, ожидание — для холста и списка. */
export function useNodeSummary(catalog: SetupCatalog) {
  const t = useT();
  const people = useAssignees(catalog);
  return (node: WfNode): string | null => {
    const due = dueSummary(node);
    const dueText = due ? t("срок {due}", { due: t(due.key, due.vars) }) : null;
    const join = (...parts: (string | null | undefined)[]) => parts.filter(Boolean).join(" · ") || null;
    switch (node.kind) {
      case "task":
      case "check":
        return join(people(node.assignees) || t("исполнители не назначены"), dueText);
      case "approval":
        return join(
          node.approval?.source === "levels"
            ? t("уровней: {n}", { n: node.approval.levels?.length ?? 0 })
            : t("по правилам согласования"),
          dueText,
        );
      case "condition":
        return t("условий: {n}", { n: conditionSize(node.condition) });
      case "wait": {
        const w = node.wait ?? {};
        if (w.event) return t(catalog.workflow.events.find((e) => e.code === w.event)?.title ?? w.event);
        if (w.field) return t(catalog.workflow.fields.find((f) => f.code === w.field)?.title ?? w.field);
        const d = dueSummary({ dueDays: w.days, dueHours: w.hours, businessDays: w.businessDays });
        return d ? t(d.key, d.vars) : null;
      }
      case "payment":
        return join(node.payment?.party === "client" ? t("график клиента") : t("график поставщику"), dueText);
      case "document":
        return join(
          (node.documents ?? []).map((d) => t(catalog.documentTypes.find((x) => x.value === d.type)?.title ?? d.type)).join(", ") || t("документы не выбраны"),
          dueText,
        );
      case "notify":
        return people(node.notify?.recipients) || t("получатели не выбраны");
      case "action":
        return (node.actions ?? []).map((a) => t(catalog.workflow.actions.find((x) => x.code === a.code)?.title ?? a.code)).join(", ") || t("действия не выбраны");
      default:
        return null;
    }
  };
}

/**
 * Процесс списком этапов — на телефоне вместо схемы (только просмотр) и в предпросмотре: по порядку от начала, у каждого — кто и срок,
 * куда ведут выходы, на какие этапы можно вернуть. Этапы, до которых нельзя дойти, — в конце с пометкой.
 */
export function StepList({ graph, catalog, problems }: { graph: WfGraph; catalog: SetupCatalog; problems?: Map<string, string[]> }) {
  const t = useT();
  const summary = useNodeSummary(catalog);
  const items = stepList(graph);
  if (items.length === 0) return <p className="text-sm text-ink-3">{t("В схеме нет этапов.")}</p>;
  return (
    <ol className="space-y-2">
      {items.map((s) => {
        const line = summary(s.node);
        const errors = problems?.get(s.node.key) ?? [];
        return (
          <li key={s.node.key} className={`rounded-xl border bg-surface p-3 ${errors.length > 0 ? "border-bad/50" : "border-line"}`}>
            <div className="flex items-start gap-3">
              <span className="grid size-7 shrink-0 place-items-center rounded-full bg-muted text-xs font-semibold text-ink-2">{s.number ?? "?"}</span>
              <div className="min-w-0 flex-1">
                <p className="flex flex-wrap items-center gap-2">
                  <span className="font-medium text-ink">{s.node.name?.trim() || s.node.key}</span>
                  <span className="rounded-full bg-accent-soft px-2 py-0.5 text-[11px] font-medium text-accent-strong">{t(stepKindLabel[s.node.kind] ?? s.node.kind)}</span>
                </p>
                {line && <p className="mt-0.5 text-sm text-ink-2">{line}</p>}
                {s.number === null && <p className="mt-0.5 text-xs text-warn">{t("До этапа нельзя дойти от начала.")}</p>}
                {s.exits.length > 0 && (
                  <ul className="mt-1.5 space-y-0.5 text-xs">
                    {s.exits.map((e) => (
                      <li key={e.kind} className="flex items-center gap-1.5 text-ink-2">
                        <CornerDownRight className={`size-3.5 ${toneText[edgeTone[e.kind] ?? "muted"]}`} aria-hidden />
                        {e.kind !== "next" && <span className={`font-medium ${toneText[edgeTone[e.kind] ?? "muted"]}`}>{t(edgeTitle[e.kind] ?? e.kind)}:</span>}
                        <span>{e.toNumber ? `${e.toNumber}. ${e.toName}` : e.toName}</span>
                      </li>
                    ))}
                  </ul>
                )}
                {s.returnTo.length > 0 && (
                  <p className="mt-1 flex items-center gap-1.5 text-xs text-ink-3">
                    <Undo2 className="size-3.5" aria-hidden />
                    {t("можно вернуть на: {list}", { list: s.returnTo.join(", ") })}
                  </p>
                )}
                {errors.map((m, i) => (
                  <p key={i} className="mt-1 flex items-start gap-1.5 text-xs text-bad">
                    <AlertTriangle className="mt-0.5 size-3.5 shrink-0" aria-hidden />
                    {t(m)}
                  </p>
                ))}
              </div>
            </div>
          </li>
        );
      })}
    </ol>
  );
}

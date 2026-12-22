"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { Loader2, Pencil, Plus, Trash2 } from "lucide-react";
import { LookupPicker } from "@/components/requests/process/LookupPicker";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { money } from "@/lib/procurement";
import type { ApprovalRuleInput, ApprovalRuleRow, SetupCatalog } from "@/lib/procurement-setup";
import { LevelsEditor } from "./AssigneesEditor";
import { Check, input, Labeled, NumberInput, Pick, ReadOnlyNote, useBusy, useNames } from "./kit";
import { useAssignees } from "./StepList";

const button = "inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50";
const primary = "inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-4 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50";

const blank: ApprovalRuleInput = {
  name: "",
  isActive: true,
  priority: 100,
  typeId: null,
  departmentId: null,
  supplierId: null,
  minAmount: null,
  maxAmount: null,
  levels: [{ approvers: [], mode: "any" }],
};

/**
 * Правила согласования для этапов «Согласование» по правилам: условия (тип, отдел, поставщик, сумма закупки от и до) и уровни согласующих.
 * Подходят все правила, чьи условия совпали; их уровни складываются по приоритету (меньше — раньше), одинаковый согласующий — один раз.
 * Уровни закрепляются за заявкой при входе в этап — правка правил идущие согласования не меняет.
 */
export function ApprovalRulesSettings({ rules, catalog }: { rules: ApprovalRuleRow[]; catalog: SetupCatalog }) {
  const t = useT();
  const router = useRouter();
  const people = useAssignees(catalog);
  const [editing, setEditing] = useState<ApprovalRuleRow | "new" | null>(null);
  const [deleting, setDeleting] = useState<ApprovalRuleRow | null>(null);
  const { busy, error, setError, run } = useBusy();
  const { names, add } = useNames([], rules.map((r) => r.supplierId));
  const can = catalog.canWorkflow;
  const title = (list: { value: string; title: string }[], id: string | null) => (id ? (list.find((x) => x.value === id)?.title ?? t("удалён")) : null);

  const conditions = (r: ApprovalRuleRow) =>
    [
      r.typeId && t("тип: {name}", { name: title(catalog.types, r.typeId) ?? "" }),
      r.departmentId && t("отдел: {name}", { name: title(catalog.departments, r.departmentId) ?? "" }),
      r.supplierId && t("поставщик: {name}", { name: names[r.supplierId] ?? "…" }),
      r.minAmount !== null && t("сумма от {n}", { n: money(r.minAmount) }),
      r.maxAmount !== null && t("сумма до {n}", { n: money(r.maxAmount) }),
    ].filter(Boolean) as string[];

  return (
    <div>
      {!can && <ReadOnlyNote right="Процессы закупок" />}
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <p className="min-w-0 flex-1 text-sm text-ink-2">
          {t("Кто согласует закупку на этапах «Согласование по правилам». Подходят все правила с совпавшими условиями; их уровни идут по приоритету — меньше число, раньше уровень.")}
        </p>
        {can && (
          <button type="button" className={primary} onClick={() => setEditing("new")}>
            <Plus className="size-4" />
            {t("Новое правило")}
          </button>
        )}
      </div>

      <ul className="space-y-2">
        {rules.map((r) => {
          const cond = conditions(r);
          return (
            <li key={r.id} className={`rounded-2xl border border-line bg-surface p-4 ${r.isActive ? "" : "opacity-60"}`}>
              <div className="flex flex-wrap items-start gap-3">
                <span className="grid size-8 shrink-0 place-items-center rounded-full bg-muted text-xs font-semibold text-ink-2" title={t("Приоритет")}>
                  {r.priority}
                </span>
                <div className="min-w-0 flex-1 basis-64">
                  <p className="font-semibold text-ink">
                    {r.name}
                    {!r.isActive && <span className="ml-2 rounded-full bg-muted px-2 py-0.5 text-xs font-normal text-ink-2">{t("выключено")}</span>}
                  </p>
                  <p className="mt-0.5 text-sm text-ink-2">{cond.length > 0 ? cond.join(" · ") : t("для всех закупок")}</p>
                  <ol className="mt-2 space-y-0.5 text-sm text-ink">
                    {r.levels.map((l, i) => (
                      <li key={i}>
                        <span className="text-ink-3">{t("Уровень {n}:", { n: i + 1 })} </span>
                        {people(l.approvers) || "—"}
                        {l.approvers.length > 1 && <span className="text-ink-3"> · {l.mode === "all" ? t("нужны все") : t("достаточно одного")}</span>}
                      </li>
                    ))}
                  </ol>
                </div>
                {can && (
                  <div className="flex gap-2">
                    <button type="button" className={button} onClick={() => setEditing(r)}>
                      <Pencil className="size-4" />
                      {t("Изменить")}
                    </button>
                    <button type="button" className={button} onClick={() => setDeleting(r)} aria-label={t("Удалить правило {name}", { name: r.name })}>
                      <Trash2 className="size-4" />
                    </button>
                  </div>
                )}
              </div>
            </li>
          );
        })}
      </ul>
      {rules.length === 0 && <p className="py-8 text-center text-sm text-ink-3">{t("Правил нет — на этапах «по правилам» согласующего назначат вручную (этап попадёт в «Нужно назначить»).")}</p>}

      <Sheet open={editing !== null} onClose={() => setEditing(null)} title={editing === "new" ? t("Новое правило согласования") : t("Правило согласования")} size="xl">
        {editing !== null && (
          <RuleForm
            key={editing === "new" ? "new" : editing.id}
            target={editing}
            catalog={catalog}
            names={names}
            onName={add}
            onSaved={() => {
              setEditing(null);
              router.refresh();
            }}
          />
        )}
      </Sheet>

      <Sheet
        open={deleting !== null}
        onClose={() => {
          setDeleting(null);
          setError(null);
        }}
        title={t("Удалить правило?")}
        subtitle={deleting?.name}
        footer={
          <div className="flex justify-end gap-2">
            <button type="button" className={button} onClick={() => setDeleting(null)}>
              {t("Отмена")}
            </button>
            <button
              type="button"
              className="inline-flex h-9 items-center gap-2 rounded-lg border border-bad/30 bg-surface px-3 text-sm font-medium text-bad hover:bg-bad-soft disabled:opacity-50"
              disabled={busy}
              onClick={() =>
                deleting &&
                run(async () => {
                  await bff(`procurement/setup/approval-rules/${deleting.id}`, { method: "DELETE" });
                  setDeleting(null);
                  router.refresh();
                })
              }
            >
              <Trash2 className="size-4" />
              {t("Удалить")}
            </button>
          </div>
        }
      >
        <div className="space-y-3 p-4">
          <p className="text-sm text-ink-2">{t("Идущие согласования не изменятся. Удалённое правило можно вернуть из истории настроек.")}</p>
          <ErrorNote text={error} />
        </div>
      </Sheet>
    </div>
  );
}

function RuleForm({
  target,
  catalog,
  names,
  onName,
  onSaved,
}: {
  target: ApprovalRuleRow | "new";
  catalog: SetupCatalog;
  names: Record<string, string>;
  onName: (id: string, name: string) => void;
  onSaved: () => void;
}) {
  const t = useT();
  const [form, setForm] = useState<ApprovalRuleInput>(() => (target === "new" ? blank : { ...target }));
  const { busy, error, run } = useBusy();
  const set = <K extends keyof ApprovalRuleInput>(key: K, value: ApprovalRuleInput[K]) => setForm((f) => ({ ...f, [key]: value }));
  return (
    <form
      className="grid gap-5 p-4 lg:grid-cols-2"
      onSubmit={(e) => {
        e.preventDefault();
        run(async () => {
          const body = { ...form, name: form.name.trim(), version: target === "new" ? null : target.version };
          if (target === "new") await bff("procurement/setup/approval-rules", { method: "POST", body: JSON.stringify(body) });
          else await bff(`procurement/setup/approval-rules/${target.id}`, { method: "PUT", body: JSON.stringify(body) });
          onSaved();
        });
      }}
    >
      <div className="space-y-3">
        <Labeled label="Название">
          <input className={input} value={form.name} maxLength={200} onChange={(e) => set("name", e.target.value)} required autoFocus />
        </Labeled>
        <div className="grid grid-cols-2 gap-3">
          <Labeled label="Приоритет" hint="Меньше — раньше.">
            <NumberInput label="Приоритет" value={form.priority} min={0} max={10000} step={1} onChange={(v) => set("priority", v ?? 0)} />
          </Labeled>
          <div className="pt-6">
            <Check checked={form.isActive} onChange={(v) => set("isActive", v)} label="Правило действует" />
          </div>
        </div>
        <p className="pt-2 text-sm font-semibold text-ink">{t("Когда применять")}</p>
        <p className="-mt-2 text-xs text-ink-3">{t("Пустое условие — подходит любое значение.")}</p>
        <Labeled label="Тип закупки">
          <Pick label="Тип закупки" value={form.typeId} options={catalog.types} translate={false} empty="— любой —" onChange={(v) => set("typeId", v)} />
        </Labeled>
        <Labeled label="Отдел заявки">
          <Pick label="Отдел заявки" value={form.departmentId} options={catalog.departments} empty="— любой —" onChange={(v) => set("departmentId", v)} />
        </Labeled>
        <div>
          <span className="mb-1 block text-xs font-medium text-ink-2">{t("Поставщик")}</span>
          <LookupPicker
            path="procurement/setup/lookup/suppliers"
            label={t("Поставщик")}
            hideLabel
            placeholder={t("Любой — или найдите поставщика")}
            value={form.supplierId ? { id: form.supplierId, name: names[form.supplierId] ?? "…", hint: null } : null}
            onChange={(v) => {
              if (v) onName(v.id, v.name);
              set("supplierId", v?.id ?? null);
            }}
          />
        </div>
        <div className="grid grid-cols-2 gap-3">
          <Labeled label="Сумма закупки от, сум">
            <NumberInput label="Сумма закупки от" value={form.minAmount} min={0} step="any" onChange={(v) => set("minAmount", v)} />
          </Labeled>
          <Labeled label="до, сум">
            <NumberInput label="Сумма закупки до" value={form.maxAmount} min={0} step="any" onChange={(v) => set("maxAmount", v)} />
          </Labeled>
        </div>
      </div>
      <div className="space-y-2">
        <p className="text-sm font-semibold text-ink">{t("Кто согласует")}</p>
        <LevelsEditor value={form.levels} onChange={(levels) => set("levels", levels)} catalog={catalog} />
      </div>
      <div className="space-y-3 lg:col-span-2">
        <ErrorNote text={error} />
        <div className="flex justify-end">
          <button type="submit" className={primary} disabled={busy}>
            {busy && <Loader2 className="size-4 animate-spin" />}
            {target === "new" ? t("Создать правило") : t("Сохранить")}
          </button>
        </div>
      </div>
    </form>
  );
}

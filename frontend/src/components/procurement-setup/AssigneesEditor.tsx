"use client";

import { Plus, X } from "lucide-react";
import { useT } from "@/i18n/client";
import { newAssignee, type ApprovalLevel, type Assignee, type AssigneeRole, type SetupCatalog } from "@/lib/procurement-setup";
import { iconButton, Pick, small } from "./kit";

const roleOptions: { value: AssigneeRole; title: string }[] = [
  { value: "main", title: "главный" },
  { value: "co", title: "соисполнитель" },
  { value: "backup", title: "замещающий" },
];

/**
 * Исполнители (согласующие, получатели): способ назначения из каталога (сотрудник, роль, руководитель отдела заявки, право, сотрудник из
 * заявки, место из настроек снабжения, автор) и значение; роль — главный, соисполнитель или замещающий (получает этап, если главный
 * отключён). roles=false — без роли (получатели уведомления, согласующие уровня).
 */
export function AssigneesEditor({
  value,
  onChange,
  catalog,
  disabled = false,
  roles = true,
  addLabel = "Добавить исполнителя",
}: {
  value: Assignee[];
  onChange: (value: Assignee[]) => void;
  catalog: SetupCatalog;
  disabled?: boolean;
  roles?: boolean;
  addLabel?: string;
}) {
  const t = useT();
  const set = (i: number, a: Assignee) => onChange(value.map((x, j) => (j === i ? a : x)));
  const userFields = catalog.workflow.fields.filter((f) => f.type === "user").map((f) => ({ value: f.code, title: f.title }));
  const slots = catalog.workflow.slots.map((s) => ({ value: s.code, title: s.title }));

  return (
    <div className="space-y-2">
      {value.length === 0 && <p className="text-xs text-ink-3">{t("Никто не выбран.")}</p>}
      {value.map((a, i) => (
        <div key={i} className="flex flex-wrap items-center gap-2 rounded-lg border border-line p-2">
          <Pick
            label="Способ назначения"
            value={a.kind}
            options={catalog.assigneeKinds}
            disabled={disabled}
            onChange={(kind) => kind && set(i, newAssignee(kind, catalog, a.role))}
            className="h-9 min-w-0 flex-1 basis-44"
          />
          {a.kind === "user" && (
            <Pick label="Сотрудник" value={a.userId} options={catalog.users} translate={false} disabled={disabled}
              onChange={(v) => set(i, { ...a, userId: v })} className="h-9 min-w-0 flex-1 basis-44" />
          )}
          {a.kind === "role" && (
            <Pick label="Роль" value={a.roleId} options={catalog.roles} disabled={disabled} onChange={(v) => set(i, { ...a, roleId: v })}
              className="h-9 min-w-0 flex-1 basis-44" />
          )}
          {a.kind === "permission" && (
            <Pick label="Право" value={a.permission} options={catalog.permissions} disabled={disabled} onChange={(v) => set(i, { ...a, permission: v })}
              className="h-9 min-w-0 flex-1 basis-44" />
          )}
          {a.kind === "field" && (
            <Pick label="Поле заявки" value={a.field} options={userFields} disabled={disabled} onChange={(v) => set(i, { ...a, field: v })}
              className="h-9 min-w-0 flex-1 basis-44" />
          )}
          {a.kind === "slot" && (
            <Pick label="Место" value={a.slot} options={slots} disabled={disabled} onChange={(v) => set(i, { ...a, slot: v })}
              className="h-9 min-w-0 flex-1 basis-44" />
          )}
          {roles && (
            <Pick label="Роль в этапе" value={a.role} options={roleOptions} disabled={disabled}
              onChange={(v) => set(i, { ...a, role: (v ?? "main") as AssigneeRole })} className="h-9 w-40 shrink-0" />
          )}
          {!disabled && (
            <button type="button" className={iconButton} onClick={() => onChange(value.filter((_, j) => j !== i))} aria-label={t("Убрать")}>
              <X className="size-4" />
            </button>
          )}
        </div>
      ))}
      {!disabled && (
        <button type="button" className={small} onClick={() => onChange([...value, newAssignee(value.length === 0 ? "user" : "role", catalog)])}>
          <Plus className="size-3.5" />
          {t(addLabel)}
        </button>
      )}
    </div>
  );
}

/** Уровни согласования по порядку: согласующие уровня и «достаточно одного» или «нужны все». Не больше 10 уровней. */
export function LevelsEditor({
  value,
  onChange,
  catalog,
  disabled = false,
}: {
  value: ApprovalLevel[];
  onChange: (value: ApprovalLevel[]) => void;
  catalog: SetupCatalog;
  disabled?: boolean;
}) {
  const t = useT();
  return (
    <div className="space-y-2">
      {value.map((level, i) => (
        <div key={i} className="space-y-2 rounded-lg border border-line p-2">
          <div className="flex items-center gap-2">
            <span className="text-xs font-semibold text-ink-2">{t("Уровень {n}", { n: i + 1 })}</span>
            <Pick
              label="Как решают"
              value={level.mode}
              options={[
                { value: "any", title: "достаточно одного" },
                { value: "all", title: "нужны все" },
              ]}
              disabled={disabled}
              onChange={(mode) => onChange(value.map((l, j) => (j === i ? { ...l, mode: (mode ?? "any") as "any" | "all" } : l)))}
              className="h-8 w-auto flex-1"
            />
            {!disabled && value.length > 1 && (
              <button type="button" className={iconButton} onClick={() => onChange(value.filter((_, j) => j !== i))} aria-label={t("Убрать уровень")}>
                <X className="size-4" />
              </button>
            )}
          </div>
          <AssigneesEditor value={level.approvers} roles={false} addLabel="Добавить согласующего" catalog={catalog} disabled={disabled}
            onChange={(approvers) => onChange(value.map((l, j) => (j === i ? { ...l, approvers } : l)))} />
        </div>
      ))}
      {!disabled && value.length < 10 && (
        <button type="button" className={small} onClick={() => onChange([...value, { approvers: [], mode: "any" }])}>
          <Plus className="size-3.5" />
          {t("Добавить уровень")}
        </button>
      )}
    </div>
  );
}

"use client";

import { FolderPlus, Plus, X } from "lucide-react";
import { LookupPicker } from "@/components/requests/process/LookupPicker";
import { useT } from "@/i18n/client";
import type { CatalogField, Condition, SetupCatalog, SetupOption } from "@/lib/procurement-setup";
import { iconButton, input, NumberInput, Pick, small } from "./kit";

/** Справочники ссылочных полей: тип и отдел — из каталога; клиент и поставщик — поиском на сервере, имена — из names. */
const lookupPath: Record<string, string> = { client: "procurement/setup/lookup/clients", supplier: "procurement/setup/lookup/suppliers" };

type Props = {
  value: Condition | null | undefined;
  onChange: (value: Condition) => void;
  catalog: SetupCatalog;
  disabled?: boolean;
  /** Имена клиентов и поставщиков по id (в условии хранится только id). */
  names: Record<string, string>;
  onName: (id: string, name: string) => void;
};

/**
 * Условие развилки — дерево без кода: группа «все» или «любое из» и сравнения поля каталога с оператором по типу поля. Значение вводится
 * по типу: число, дата, вариант из списка, сотрудник, тип закупки, отдел, клиент или поставщик (поиском). Вложенные группы — до 4 уровней
 * (сервер принимает 5 с корнем).
 */
export function ConditionEditor(props: Props) {
  const root: Condition = props.value && (props.value.all || props.value.any) ? props.value : { all: props.value?.field ? [props.value] : [] };
  return <Group {...props} value={root} depth={1} />;
}

function Group({ value, onChange, depth, onRemove, ...rest }: Props & { value: Condition; depth: number; onRemove?: () => void }) {
  const t = useT();
  const mode = value.any ? "any" : "all";
  const items = value.any ?? value.all ?? [];
  const setItems = (next: Condition[]) => onChange(mode === "any" ? { any: next } : { all: next });
  const firstField = rest.catalog.workflow.fields[0];
  const disabled = rest.disabled;

  return (
    <div className={`space-y-2 ${depth > 1 ? "rounded-lg border border-dashed border-line p-2" : ""}`}>
      <div className="flex flex-wrap items-center gap-2">
        <select
          aria-label={t("Как сочетать условия")}
          className={`${input} h-9 w-auto`}
          value={mode}
          disabled={disabled}
          onChange={(e) => onChange(e.target.value === "any" ? { any: items } : { all: items })}
        >
          <option value="all">{t("Выполнены все условия")}</option>
          <option value="any">{t("Выполнено любое из условий")}</option>
        </select>
        {onRemove && !disabled && (
          <button type="button" className={iconButton} onClick={onRemove} aria-label={t("Убрать группу")}>
            <X className="size-4" />
          </button>
        )}
      </div>
      {items.length === 0 && <p className="text-xs text-ink-3">{t("Условий нет — добавьте хотя бы одно.")}</p>}
      {items.map((item, i) => {
        const set = (c: Condition) => setItems(items.map((x, j) => (j === i ? c : x)));
        const remove = () => setItems(items.filter((_, j) => j !== i));
        return item.all || item.any ? (
          <Group key={i} {...rest} value={item} depth={depth + 1} onChange={set} onRemove={remove} />
        ) : (
          <Compare key={i} {...rest} value={item} onChange={set} onRemove={remove} />
        );
      })}
      {!disabled && (
        <div className="flex flex-wrap gap-2">
          <button
            type="button"
            className={small}
            onClick={() => firstField && setItems([...items, blank(firstField, rest.catalog)])}
          >
            <Plus className="size-3.5" />
            {t("Условие")}
          </button>
          {depth < 4 && (
            <button type="button" className={small} onClick={() => setItems([...items, { any: [] }])}>
              <FolderPlus className="size-3.5" />
              {t("Группа условий")}
            </button>
          )}
        </div>
      )}
    </div>
  );
}

function blank(field: CatalogField, catalog: SetupCatalog): Condition {
  return { field: field.code, op: catalog.operatorsByType[field.type]?.[0] ?? "eq" };
}

function Compare({
  value,
  onChange,
  onRemove,
  catalog,
  disabled,
  names,
  onName,
}: Omit<Props, "value" | "onChange"> & { value: Condition; onChange: (c: Condition) => void; onRemove: () => void }) {
  const t = useT();
  const field = catalog.workflow.fields.find((f) => f.code === value.field);
  const ops = (field ? (catalog.operatorsByType[field.type] ?? []) : []).map((code) => ({ value: code, title: catalog.operators.find((o) => o.code === code)?.title ?? code }));
  const op = catalog.operators.find((o) => o.code === value.op);

  return (
    <div className="flex flex-wrap items-start gap-2 rounded-lg border border-line p-2">
      <Pick
        label="Поле"
        value={value.field}
        options={catalog.workflow.fields.map((f) => ({ value: f.code, title: f.title }))}
        disabled={disabled}
        onChange={(code) => {
          const f = catalog.workflow.fields.find((x) => x.code === code);
          if (f) onChange(blank(f, catalog));
        }}
        className="h-9 min-w-0 flex-1 basis-48"
      />
      <Pick
        label="Оператор"
        value={value.op}
        options={ops}
        disabled={disabled}
        onChange={(code) => {
          const next = catalog.operators.find((o) => o.code === code);
          onChange({ field: value.field, op: code ?? undefined, ...(next && op && next.value === op.value ? { value: value.value } : {}) });
        }}
        className="h-9 w-44 shrink-0"
      />
      {field && op && op.value !== "none" && (
        <div className="min-w-0 flex-1 basis-56">
          <ValueInput field={field} kind={op.value} value={value.value} onChange={(v) => onChange({ ...value, value: v })} catalog={catalog}
            disabled={disabled} names={names} onName={onName} />
        </div>
      )}
      {!disabled && (
        <button type="button" className={iconButton} onClick={onRemove} aria-label={t("Убрать условие")}>
          <X className="size-4" />
        </button>
      )}
    </div>
  );
}

function refOptions(field: CatalogField, catalog: SetupCatalog): SetupOption[] | null {
  if (field.type === "enum") return field.options ?? [];
  if (field.type === "user") return catalog.users;
  if (field.ref === "type") return catalog.types;
  if (field.ref === "department") return catalog.departments;
  return null;
}

function ValueInput({
  field,
  kind,
  value,
  onChange,
  catalog,
  disabled,
  names,
  onName,
}: {
  field: CatalogField;
  kind: "one" | "many" | "days" | "none";
  value: unknown;
  onChange: (v: unknown) => void;
  catalog: SetupCatalog;
  disabled?: boolean;
  names: Record<string, string>;
  onName: (id: string, name: string) => void;
}) {
  const t = useT();
  if (kind === "days") {
    return <NumberInput label="Дней" value={typeof value === "number" ? value : null} min={0} max={3650} onChange={onChange} disabled={disabled} className="h-9" placeholder="дней" />;
  }
  const options = refOptions(field, catalog);
  const translate = field.type === "enum";
  const path = field.ref ? lookupPath[field.ref] : undefined;

  if (kind === "many") {
    const list = Array.isArray(value) ? (value as string[]) : [];
    const toggle = (id: string) => onChange(list.includes(id) ? list.filter((x) => x !== id) : [...list, id]);
    if (options) {
      return (
        <div className="flex max-h-40 flex-wrap gap-1.5 overflow-y-auto rounded-lg border border-line p-2">
          {options.map((o) => (
            <label key={o.value} className={`inline-flex items-center gap-1.5 rounded-md px-2 py-1 text-xs ${list.includes(o.value) ? "bg-accent-soft text-accent-strong" : "bg-muted text-ink-2"}`}>
              <input type="checkbox" className="size-3.5 accent-[var(--color-accent)]" checked={list.includes(o.value)} disabled={disabled} onChange={() => toggle(o.value)} />
              {translate ? t(o.title) : o.title}
            </label>
          ))}
        </div>
      );
    }
    if (path) {
      return (
        <div className="space-y-1.5">
          <div className="flex flex-wrap gap-1.5">
            {list.map((id) => (
              <span key={id} className="inline-flex items-center gap-1 rounded-md bg-accent-soft px-2 py-1 text-xs text-accent-strong">
                {names[id] ?? t("не найден")}
                {!disabled && (
                  <button type="button" onClick={() => toggle(id)} aria-label={t("Убрать")}>
                    <X className="size-3" />
                  </button>
                )}
              </span>
            ))}
          </div>
          {!disabled && (
            <LookupPicker
              path={path}
              value={null}
              hideLabel
              label={t(field.title)}
              placeholder={t("Добавить…")}
              onChange={(v) => {
                if (!v || list.includes(v.id)) return;
                onName(v.id, v.name);
                onChange([...list, v.id]);
              }}
            />
          )}
        </div>
      );
    }
  }

  if (kind === "one") {
    if (options) {
      return <Pick label="Значение" value={typeof value === "string" ? value : null} options={options} translate={translate} empty="— выберите —" disabled={disabled} onChange={onChange} className="h-9" />;
    }
    if (path) {
      const id = typeof value === "string" ? value : null;
      return (
        <LookupPicker
          path={path}
          value={id ? { id, name: names[id] ?? t("не найден"), hint: null } : null}
          hideLabel
          label={t(field.title)}
          placeholder={t("Найти…")}
          disabled={disabled}
          onChange={(v) => {
            if (v) onName(v.id, v.name);
            onChange(v?.id ?? null);
          }}
        />
      );
    }
    if (field.type === "number" || field.type === "money") {
      return <NumberInput label="Значение" value={typeof value === "number" ? value : null} step="any" onChange={onChange} disabled={disabled} className="h-9" />;
    }
    if (field.type === "date") {
      return (
        <input type="date" aria-label={t("Дата")} className={`${input} h-9`} value={typeof value === "string" ? value.slice(0, 10) : ""} disabled={disabled}
          onChange={(e) => onChange(e.target.value || null)} />
      );
    }
    return <input aria-label={t("Значение")} className={`${input} h-9`} value={typeof value === "string" ? value : ""} disabled={disabled} onChange={(e) => onChange(e.target.value)} />;
  }
  return null;
}

/** Id клиентов и поставщиков в условии — чтобы загрузить их имена. */
export function conditionRefs(c: Condition | null | undefined, fields: CatalogField[], out: { clients: Set<string>; suppliers: Set<string> }) {
  if (!c) return out;
  for (const x of [...(c.all ?? []), ...(c.any ?? [])]) conditionRefs(x, fields, out);
  const ref = fields.find((f) => f.code === c.field)?.ref;
  const values = Array.isArray(c.value) ? c.value : c.value != null ? [c.value] : [];
  for (const v of values) {
    if (typeof v !== "string") continue;
    if (ref === "client") out.clients.add(v);
    if (ref === "supplier") out.suppliers.add(v);
  }
  return out;
}

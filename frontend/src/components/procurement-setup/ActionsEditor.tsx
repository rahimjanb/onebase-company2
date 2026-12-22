"use client";

import { Plus, X } from "lucide-react";
import { useT } from "@/i18n/client";
import type { Assignee, SetupCatalog, WfAction } from "@/lib/procurement-setup";
import { AssigneesEditor } from "./AssigneesEditor";
import { iconButton, input, Labeled, NumberInput, Pick, small } from "./kit";

export const partyOptions = [
  { value: "supplier", title: "Поставщик" },
  { value: "client", title: "Клиент" },
];

/**
 * Автоматические действия из каталога (проверить остатки, резерв, задача, график платежей, уведомление …) с их параметрами: текст, число,
 * исполнители, чей график. Только из каталога — произвольного кода нет.
 */
export function ActionsEditor({
  value,
  onChange,
  catalog,
  disabled = false,
  addLabel = "Добавить действие",
}: {
  value: WfAction[];
  onChange: (value: WfAction[]) => void;
  catalog: SetupCatalog;
  disabled?: boolean;
  addLabel?: string;
}) {
  const t = useT();
  const specs = catalog.workflow.actions;
  const set = (i: number, a: WfAction) => onChange(value.map((x, j) => (j === i ? a : x)));

  return (
    <div className="space-y-2">
      {value.map((a, i) => {
        const spec = specs.find((s) => s.code === a.code);
        const params = a.params ?? {};
        const setParam = (name: string, v: unknown) => {
          const next = { ...params };
          if (v === null || v === undefined || v === "") delete next[name];
          else next[name] = v;
          set(i, { ...a, params: Object.keys(next).length > 0 ? next : null });
        };
        return (
          <div key={i} className="space-y-2 rounded-lg border border-line p-2">
            <div className="flex items-center gap-2">
              <Pick
                label="Действие"
                value={a.code}
                options={specs.map((s) => ({ value: s.code, title: s.title }))}
                disabled={disabled}
                onChange={(code) => code && set(i, { code, params: null })}
                className="h-9 min-w-0 flex-1"
              />
              {!disabled && (
                <button type="button" className={iconButton} onClick={() => onChange(value.filter((_, j) => j !== i))} aria-label={t("Убрать действие")}>
                  <X className="size-4" />
                </button>
              )}
            </div>
            {spec?.description && <p className="text-xs text-ink-3">{t(spec.description)}</p>}
            {spec?.params.map((p) => {
              const label = p.required ? `${t(p.title)} *` : t(p.title);
              if (p.type === "assignees") {
                return (
                  <div key={p.name}>
                    <p className="mb-1 text-xs font-medium text-ink-2">{label}</p>
                    <AssigneesEditor
                      value={Array.isArray(params[p.name]) ? (params[p.name] as Assignee[]) : []}
                      onChange={(list) => setParam(p.name, list.length > 0 ? list : null)}
                      catalog={catalog}
                      disabled={disabled}
                      roles={false}
                      addLabel="Добавить получателя"
                    />
                  </div>
                );
              }
              if (p.type === "party") {
                return (
                  <Labeled key={p.name} label={label}>
                    <Pick label={p.title} value={(params[p.name] as string) ?? null} options={partyOptions} empty="— выберите —" disabled={disabled}
                      onChange={(v) => setParam(p.name, v)} className="h-9" />
                  </Labeled>
                );
              }
              if (p.type === "int") {
                return (
                  <Labeled key={p.name} label={label}>
                    <NumberInput label={p.title} value={typeof params[p.name] === "number" ? (params[p.name] as number) : null} min={0} max={365} step={1}
                      onChange={(v) => setParam(p.name, v)} disabled={disabled} className="h-9" />
                  </Labeled>
                );
              }
              return (
                <Labeled key={p.name} label={label}>
                  <input className={`${input} h-9`} value={(params[p.name] as string) ?? ""} maxLength={2000} disabled={disabled}
                    onChange={(e) => setParam(p.name, e.target.value)} />
                </Labeled>
              );
            })}
          </div>
        );
      })}
      {!disabled && specs.length > 0 && (
        <button type="button" className={small} onClick={() => onChange([...value, { code: specs[0].code, params: null }])}>
          <Plus className="size-3.5" />
          {t(addLabel)}
        </button>
      )}
    </div>
  );
}

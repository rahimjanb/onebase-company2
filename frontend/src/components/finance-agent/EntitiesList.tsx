"use client";

import { useState } from "react";
import { Loader2, Pencil, Plus, Trash2 } from "lucide-react";
import { Modal } from "@/components/files/Modal";
import { button, field, primary } from "@/components/ai/form";
import { useT } from "@/i18n/client";
import { accessLevelLabel, type AccessLevel, type FinLegalEntity, type FinLegalEntityInput, type UserOption } from "@/lib/finance-agent";
import { financeAgentApi } from "@/lib/finance-agent-api";

/** Свои юрлица и доступ сотрудников: без строки доступа юрлицо сотруднику не видно и документы в него он не присылает. */
export function EntitiesList({ initial, users }: { initial: FinLegalEntity[]; users: UserOption[] }) {
  const t = useT();
  const [entities, setEntities] = useState(initial);
  const [editing, setEditing] = useState<FinLegalEntity | "new" | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [adding, setAdding] = useState<Record<string, string>>({});

  async function reload() {
    setEntities(await financeAgentApi.entities());
  }

  async function setAccess(entity: string, user: string, level: AccessLevel | null) {
    setError(null);
    try {
      await financeAgentApi.setAccess(entity, user, level);
      await reload();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  }

  return (
    <>
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <p className="flex-1 text-sm text-ink-2">{t("Юрлица, по которым ведутся документы. Доступ «подтверждать» действует только у сотрудников с правом подтверждения операций.")}</p>
        <button type="button" className={primary} onClick={() => setEditing("new")}>
          <Plus className="size-4" />
          {t("Юрлицо")}
        </button>
      </div>
      {error && <p className="mb-3 text-sm text-bad">{error}</p>}
      {entities.length === 0 ? (
        <p className="rounded-xl border border-line bg-surface p-6 text-center text-sm text-ink-3">{t("Юрлиц пока нет — добавьте первое.")}</p>
      ) : (
        <div className="grid gap-3 lg:grid-cols-2">
          {entities.map((e) => (
            <article key={e.id} className={`rounded-xl border border-line bg-surface p-4 ${e.active ? "" : "opacity-70"}`}>
              <div className="flex items-start gap-2">
                <div className="min-w-0 flex-1">
                  <h3 className="truncate font-semibold">{e.name}</h3>
                  <p className="text-xs text-ink-3">
                    {e.inn ? t("ИНН {inn}", { inn: e.inn }) : t("ИНН не указан")} · {t("групп: {n}", { n: e.groups })} · {t("документов: {n}", { n: e.documents })}
                    {!e.active && ` · ${t("выключено")}`}
                  </p>
                </div>
                <button type="button" className="rounded-md p-1.5 text-ink-3 hover:bg-muted hover:text-ink" title={t("Изменить")} onClick={() => setEditing(e)}>
                  <Pencil className="size-4" />
                </button>
              </div>
              <ul className="mt-3 divide-y divide-line rounded-lg border border-line">
                {e.access.length === 0 && <li className="p-3 text-xs text-ink-3">{t("Доступа нет ни у кого.")}</li>}
                {e.access.map((a) => (
                  <li key={a.userId} className="flex items-center gap-2 px-3 py-1.5 text-sm">
                    <span className="min-w-0 flex-1 truncate">{a.name}</span>
                    <select className="rounded-md border border-line bg-surface px-2 py-1 text-xs" value={a.level} onChange={(ev) => setAccess(e.id, a.userId, ev.target.value as AccessLevel)}>
                      {(Object.keys(accessLevelLabel) as AccessLevel[]).map((l) => (
                        <option key={l} value={l}>{t(accessLevelLabel[l])}</option>
                      ))}
                    </select>
                    <button type="button" className="rounded-md p-1 text-ink-3 hover:text-bad" title={t("Убрать доступ")} onClick={() => setAccess(e.id, a.userId, null)}>
                      <Trash2 className="size-3.5" />
                    </button>
                  </li>
                ))}
              </ul>
              <div className="mt-2 flex gap-2">
                <select className={field} value={adding[e.id] ?? ""} onChange={(ev) => setAdding({ ...adding, [e.id]: ev.target.value })}>
                  <option value="">{t("Открыть доступ сотруднику…")}</option>
                  {users.filter((u) => !e.access.some((a) => a.userId === u.id)).map((u) => (
                    <option key={u.id} value={u.id}>{u.name}{u.position ? ` · ${u.position}` : ""}</option>
                  ))}
                </select>
                <button
                  type="button"
                  className={button}
                  disabled={!adding[e.id]}
                  onClick={async () => {
                    await setAccess(e.id, adding[e.id], "submit");
                    setAdding({ ...adding, [e.id]: "" });
                  }}
                >
                  {t("Добавить")}
                </button>
              </div>
            </article>
          ))}
        </div>
      )}
      {editing && (
        <EntityEditor
          entity={editing === "new" ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={async () => {
            await reload();
            setEditing(null);
          }}
        />
      )}
    </>
  );
}

function EntityEditor({ entity, onClose, onSaved }: { entity: FinLegalEntity | null; onClose: () => void; onSaved: () => Promise<void> }) {
  const t = useT();
  const [input, setInput] = useState<FinLegalEntityInput>({
    name: entity?.name ?? "",
    inn: entity?.inn ?? null,
    oneCOrganizationId: entity?.oneCOrganizationId ?? null,
    active: entity?.active ?? true,
    sortOrder: entity?.sortOrder ?? 0,
  });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function save() {
    setBusy(true);
    setError(null);
    try {
      if (entity) await financeAgentApi.updateEntity(entity.id, input);
      else await financeAgentApi.createEntity(input);
      await onSaved();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal title={entity ? entity.name : t("Новое юрлицо")} onClose={onClose}>
      <div className="grid gap-3">
        <label className="grid gap-1 text-sm">
          <span className="text-ink-2">{t("Название")}</span>
          <input className={field} value={input.name} maxLength={200} onChange={(e) => setInput({ ...input, name: e.target.value })} />
        </label>
        <label className="grid gap-1 text-sm">
          <span className="text-ink-2">{t("ИНН")}</span>
          <input className={field} inputMode="numeric" value={input.inn ?? ""} onChange={(e) => setInput({ ...input, inn: e.target.value.replace(/\D/g, "") || null })} />
        </label>
        <label className="grid gap-1 text-sm">
          <span className="text-ink-2">{t("Организация в 1С (id, если база подключена)")}</span>
          <input className={field} value={input.oneCOrganizationId ?? ""} onChange={(e) => setInput({ ...input, oneCOrganizationId: e.target.value || null })} />
        </label>
        <label className="grid gap-1 text-sm">
          <span className="text-ink-2">{t("Порядок в списках")}</span>
          <span className="w-24">
            <input className={field} inputMode="numeric" value={input.sortOrder} onChange={(e) => setInput({ ...input, sortOrder: Number(e.target.value.replace(/\D/g, "")) || 0 })} />
          </span>
        </label>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={input.active} onChange={(e) => setInput({ ...input, active: e.target.checked })} />
          {t("Действует")}
        </label>
      </div>
      {error && <p className="mt-3 text-sm text-bad">{error}</p>}
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className={button} onClick={onClose}>{t("Отмена")}</button>
        <button type="button" className={primary} onClick={save} disabled={busy || input.name.trim().length === 0}>
          {busy && <Loader2 className="size-4 animate-spin" />}
          {t("Сохранить")}
        </button>
      </div>
    </Modal>
  );
}

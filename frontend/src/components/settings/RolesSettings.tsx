"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useState } from "react";
import { Loader2, Lock, Pencil, Plus, ShieldCheck, Trash2 } from "lucide-react";
import { button, danger, field, primary } from "@/components/ai/form";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import type { RoleEditorRow, RolesEditorView } from "@/lib/users";

/** Вкладки «Настройки → Пользователи и роли». */
export function UsersTabs() {
  const t = useT();
  const pathname = usePathname();
  const tabs = [
    { href: "/settings/users", label: "Пользователи" },
    { href: "/settings/users/roles", label: "Роли" },
  ];
  return (
    <nav aria-label={t("Пользователи и роли")} className="-mx-4 mb-6 overflow-x-auto border-b border-line px-4 sm:mx-0 sm:px-0">
      <div className="flex min-w-max gap-1">
        {tabs.map((tab) => {
          const active = pathname === tab.href;
          return (
            <Link
              key={tab.href}
              href={tab.href}
              aria-current={active ? "page" : undefined}
              className={`-mb-px border-b-2 px-3 py-2.5 text-sm font-medium ${active ? "border-accent text-ink" : "border-transparent text-ink-2 hover:text-ink"}`}
            >
              {t(tab.label)}
            </Link>
          );
        })}
      </div>
    </nav>
  );
}

/**
 * Редактор ролей: свои роли с набором прав и правка прав системных ролей. Выдать и снять можно только свои права; роль администратора не
 * редактируется; системную роль нельзя переименовать или удалить; права и отдел своей роли не меняются; роль с сотрудниками не удаляется.
 * Правка сразу действует для всех сотрудников с ролью и пишется в журнал аудита.
 */
export function RolesSettings({ view }: { view: RolesEditorView }) {
  const t = useT();
  const router = useRouter();
  const [editing, setEditing] = useState<RoleEditorRow | "new" | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const labels = new Map(view.permissions.map((p) => [p.code, p.label]));

  return (
    <div>
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <p className="min-w-0 flex-1 text-sm text-ink-2">
          {t("Роль — набор прав. Выдать роли можно только те права, которые есть у вас; роль администратора всегда имеет все права.")}
        </p>
        <button
          type="button"
          className={primary}
          onClick={() => {
            setMessage(null);
            setEditing("new");
          }}
        >
          <Plus className="size-4" />
          {t("Новая роль")}
        </button>
      </div>
      {message && (
        <p role="status" className="mb-3 rounded-lg bg-ok-soft px-3 py-2 text-sm text-ok">
          {message}
        </p>
      )}
      <ul className="grid gap-3 md:grid-cols-2 xl:grid-cols-3">
        {view.roles.map((r) => (
          <li key={r.id} className="flex flex-col rounded-2xl border border-line bg-surface p-4">
            <div className="flex items-start gap-2">
              <div className="min-w-0 flex-1">
                <p className="font-semibold text-ink">{t(r.name)}</p>
                <p className="text-xs text-ink-3">
                  {[
                    r.system ? t("системная") : t("своя"),
                    r.department && t(r.department),
                    t("сотрудников: {n}", { n: r.users }),
                    r.usersInactive > 0 && t("отключённых: {n}", { n: r.usersInactive }),
                    r.own && t("ваша роль"),
                  ]
                    .filter(Boolean)
                    .join(" · ")}
                </p>
              </div>
              {r.admin && <ShieldCheck className="size-5 shrink-0 text-accent-strong" aria-label={t("Администратор")} />}
            </div>
            {r.description && <p className="mt-2 line-clamp-2 text-sm text-ink-2">{r.description}</p>}
            <p className="mt-2 line-clamp-3 text-xs text-ink-2">
              {r.admin ? t("Все права OneBase.") : r.permissions.length > 0 ? r.permissions.map((c) => t(labels.get(c) ?? c)).join(", ") : t("Прав нет.")}
            </p>
            <div className="mt-auto pt-3">
              {r.editable ? (
                <button
                  type="button"
                  className={button}
                  onClick={() => {
                    setMessage(null);
                    setEditing(r);
                  }}
                >
                  <Pencil className="size-4" />
                  {t("Изменить")}
                </button>
              ) : (
                <span className="inline-flex items-center gap-1.5 text-xs text-ink-3">
                  <Lock className="size-3.5" aria-hidden />
                  {r.admin ? t("не редактируется") : t("только администратор")}
                </span>
              )}
            </div>
          </li>
        ))}
      </ul>

      <Sheet
        open={editing !== null}
        onClose={() => setEditing(null)}
        title={editing === "new" ? t("Новая роль") : t("Роль")}
        subtitle={editing && editing !== "new" ? t(editing.name) : undefined}
        size="xl"
      >
        {editing !== null && (
          <RoleForm
            key={editing === "new" ? "new" : editing.id}
            target={editing}
            view={view}
            onDone={(text) => {
              setEditing(null);
              setMessage(text);
              router.refresh();
            }}
          />
        )}
      </Sheet>
    </div>
  );
}

function RoleForm({ target, view, onDone }: { target: RoleEditorRow | "new"; view: RolesEditorView; onDone: (message: string) => void }) {
  const t = useT();
  const existing = target === "new" ? null : target;
  const [name, setName] = useState(existing?.name ?? "");
  const [description, setDescription] = useState(existing?.description ?? "");
  const [departmentId, setDepartmentId] = useState(existing?.departmentId ?? "");
  const [chosen, setChosen] = useState<string[]>(existing?.permissions ?? []);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const known = new Set(view.permissions.map((p) => p.code));
  const unknown = chosen.filter((c) => !known.has(c));
  const own = existing?.own ?? false;

  const save = async (remove = false) => {
    setBusy(true);
    setError(null);
    try {
      if (remove && existing) {
        await bff(`users/roles/${existing.id}`, { method: "DELETE" });
        onDone(t("Роль «{name}» удалена.", { name: existing.name }));
        return;
      }
      const body = JSON.stringify({
        name: name.trim(),
        description: description.trim() || null,
        departmentId: departmentId || null,
        // Права, которых нет в списке (выключенные модули), отправляются как есть: сервер сохранит их, а снимет только неизвестные коды.
        permissions: chosen,
        updatedAt: existing?.updatedAt ?? null,
      });
      if (existing) await bff(`users/roles/${existing.id}`, { method: "PUT", body });
      else await bff("users/roles", { method: "POST", body });
      onDone(existing ? t("Роль «{name}» сохранена — права сотрудников с этой ролью обновлены.", { name: name.trim() }) : t("Роль «{name}» создана.", { name: name.trim() }));
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <form
      className="space-y-4 p-4"
      onSubmit={(e) => {
        e.preventDefault();
        save();
      }}
    >
      <div className="grid gap-3 md:grid-cols-3">
        <label className="block">
          <span className="mb-1 block text-xs font-medium text-ink-2">{t("Название")}</span>
          <input className={field} value={name} maxLength={100} disabled={existing?.system} onChange={(e) => setName(e.target.value)} required autoFocus={!existing} />
          {existing?.system && <span className="mt-1 block text-xs text-ink-3">{t("Системную роль нельзя переименовать.")}</span>}
        </label>
        <label className="block">
          <span className="mb-1 block text-xs font-medium text-ink-2">{t("Отдел")}</span>
          <select className={field} value={departmentId} disabled={own} onChange={(e) => setDepartmentId(e.target.value)}>
            <option value="">{t("— без отдела —")}</option>
            {view.departments.map((d) => (
              <option key={d.id} value={d.id}>
                {t(d.name)}
              </option>
            ))}
          </select>
        </label>
        <label className="block">
          <span className="mb-1 block text-xs font-medium text-ink-2">{t("Описание")}</span>
          <input className={field} value={description} maxLength={500} onChange={(e) => setDescription(e.target.value)} />
        </label>
      </div>
      {own && <p className="rounded-lg bg-muted px-3 py-2 text-sm text-ink-2">{t("Это ваша роль: её права и отдел меняет другой администратор.")}</p>}
      {unknown.length > 0 && (
        <p className="rounded-lg bg-muted px-3 py-2 text-sm text-ink-2">
          {t("У роли есть права не из списка: {list}. Права выключенных модулей сохранятся, устаревшие коды при сохранении снимутся.", { list: unknown.join(", ") })}
        </p>
      )}
      <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        {view.groups.map((g) => {
          const items = view.permissions.filter((p) => p.group === g.key);
          if (items.length === 0) return null;
          return (
            <fieldset key={g.key} className="rounded-xl border border-line p-3">
              <legend className="px-1 text-xs font-semibold uppercase tracking-wide text-ink-3">{t(g.title)}</legend>
              <div className="space-y-1.5">
                {items.map((p) => {
                  const on = chosen.includes(p.code);
                  const locked = own || !p.grantable;
                  return (
                    <label key={p.code} className={`flex items-start gap-2 text-sm ${locked ? "opacity-60" : "cursor-pointer"}`} title={!p.grantable ? t("Этого права нет у вас — выдать его нельзя") : undefined}>
                      <input
                        type="checkbox"
                        className="mt-0.5 size-4 shrink-0 accent-[var(--color-accent)]"
                        checked={on}
                        disabled={locked}
                        onChange={(e) => setChosen((list) => (e.target.checked ? [...list, p.code] : list.filter((c) => c !== p.code)))}
                      />
                      <span className="text-ink">{t(p.label)}</span>
                    </label>
                  );
                })}
              </div>
            </fieldset>
          );
        })}
      </div>
      <ErrorNote text={error} />
      <div className="flex flex-wrap justify-end gap-2">
        {existing?.deletable && (
          <button type="button" className={danger} disabled={busy} onClick={() => save(true)}>
            <Trash2 className="size-4" />
            {t("Удалить роль")}
          </button>
        )}
        <button type="submit" className={primary} disabled={busy}>
          {busy && <Loader2 className="size-4 animate-spin" />}
          {existing ? t("Сохранить") : t("Создать роль")}
        </button>
      </div>
    </form>
  );
}

"use client";

import { useRouter } from "next/navigation";
import { useMemo, useState } from "react";
import { Bell, Loader2, Pencil, Plus, Trash2, Zap } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import {
  emptyCondition,
  hasOffset,
  offsetHint,
  type AutomationRuleInput,
  type AutomationRuleRow,
  type NotificationRuleInput,
  type NotificationRuleRow,
  type SetupCatalog,
} from "@/lib/procurement-setup";
import { ActionsEditor } from "./ActionsEditor";
import { AssigneesEditor } from "./AssigneesEditor";
import { ConditionEditor, conditionRefs } from "./ConditionEditor";
import { Check, input, Labeled, NumberInput, Pick, ReadOnlyNote, textarea, useBusy, useNames } from "./kit";
import { useAssignees } from "./StepList";

const button = "inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50";
const primary = "inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-4 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50";
const dangerButton =
  "inline-flex h-9 items-center gap-2 rounded-lg border border-bad/30 bg-surface px-3 text-sm font-medium text-bad hover:bg-bad-soft disabled:opacity-50";

function useTitles(catalog: SetupCatalog) {
  const t = useT();
  return {
    event: (code: string) => t(catalog.workflow.events.find((e) => e.code === code)?.title ?? code),
    type: (id: string | null) => (id ? (catalog.types.find((x) => x.value === id)?.title ?? t("удалён")) : t("все типы")),
    action: (code: string) => t(catalog.workflow.actions.find((a) => a.code === code)?.title ?? code),
  };
}

/** Удаление правила или уведомления: подтверждение в шторке. */
function DeleteSheet({ target, path, onClose }: { target: { id: string; name: string } | null; path: string; onClose: () => void }) {
  const t = useT();
  const router = useRouter();
  const { busy, error, setError, run } = useBusy();
  return (
    <Sheet
      open={target !== null}
      onClose={() => {
        setError(null);
        onClose();
      }}
      title={t("Удалить?")}
      subtitle={target?.name}
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" className={button} onClick={onClose}>
            {t("Отмена")}
          </button>
          <button
            type="button"
            className={dangerButton}
            disabled={busy}
            onClick={() =>
              target &&
              run(async () => {
                await bff(`${path}/${target.id}`, { method: "DELETE" });
                onClose();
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
        <p className="text-sm text-ink-2">{t("Уже отправленное не отзывается. Удалённое можно вернуть из истории настроек.")}</p>
        <ErrorNote text={error} />
      </div>
    </Sheet>
  );
}

// ---------- Уведомления ----------

const blankNotice: NotificationRuleInput = {
  name: "",
  typeId: null,
  event: "approval.waiting",
  recipients: [],
  offsetDays: null,
  title: "",
  body: null,
  isActive: true,
};

/**
 * «Уведомления»: по событию процесса закупки (новая заявка, согласование, сроки платежей, заказ, приёмка …) — получателям (сотрудник,
 * роль, руководитель, поле заявки, слот) уведомление в OneBase и на устройство. Каждое срабатывает по заявке один раз; сроки — по каждой
 * дате платежа или этапа. Новое уведомление не рассылает прошлые события.
 */
export function NotificationRulesSettings({ rules, catalog }: { rules: NotificationRuleRow[]; catalog: SetupCatalog }) {
  const t = useT();
  const router = useRouter();
  const people = useAssignees(catalog);
  const titles = useTitles(catalog);
  const [editing, setEditing] = useState<NotificationRuleRow | "new" | null>(null);
  const [deleting, setDeleting] = useState<NotificationRuleRow | null>(null);
  const can = catalog.canWorkflow;
  return (
    <div>
      {!can && <ReadOnlyNote right="Процессы закупок" />}
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <p className="min-w-0 flex-1 text-sm text-ink-2">
          {t("Уведомления приходят в OneBase и на устройство (push). По заявке каждое срабатывает один раз; сроки — по каждой дате платежа или этапа. Проверка — раз в минуту.")}
        </p>
        {can && (
          <button type="button" className={primary} onClick={() => setEditing("new")}>
            <Plus className="size-4" />
            {t("Новое уведомление")}
          </button>
        )}
      </div>
      <ul className="space-y-2">
        {rules.map((r) => (
          <li key={r.id} className={`rounded-2xl border border-line bg-surface p-4 ${r.isActive ? "" : "opacity-60"}`}>
            <div className="flex flex-wrap items-start gap-3">
              <Bell className="mt-0.5 size-4 shrink-0 text-accent-strong" aria-hidden />
              <div className="min-w-0 flex-1 basis-64">
                <p className="font-semibold text-ink">
                  {r.name}
                  {!r.isActive && <span className="ml-2 rounded-full bg-muted px-2 py-0.5 text-xs font-normal text-ink-2">{t("выключено")}</span>}
                </p>
                <p className="mt-0.5 text-sm text-ink-2">
                  {titles.event(r.event)}
                  {hasOffset(r.event) && ` · ${t("сдвиг {n} дн.", { n: r.offsetDays ?? offsetHint(r.event)!.fallback })}`} · {titles.type(r.typeId)}
                </p>
                <p className="mt-0.5 text-sm text-ink">
                  <span className="text-ink-3">{t("Кому:")} </span>
                  {people(r.recipients) || "—"}
                </p>
                <p className="mt-0.5 text-sm text-ink-2">«{r.title}»</p>
              </div>
              {can && (
                <div className="flex gap-2">
                  <button type="button" className={button} onClick={() => setEditing(r)}>
                    <Pencil className="size-4" />
                    {t("Изменить")}
                  </button>
                  <button type="button" className={button} onClick={() => setDeleting(r)} aria-label={t("Удалить {name}", { name: r.name })}>
                    <Trash2 className="size-4" />
                  </button>
                </div>
              )}
            </div>
          </li>
        ))}
      </ul>
      {rules.length === 0 && <p className="py-8 text-center text-sm text-ink-3">{t("Уведомлений нет.")}</p>}

      <Sheet open={editing !== null} onClose={() => setEditing(null)} title={editing === "new" ? t("Новое уведомление") : t("Уведомление")} size="xl">
        {editing !== null && (
          <NoticeForm
            key={editing === "new" ? "new" : editing.id}
            target={editing}
            catalog={catalog}
            onSaved={() => {
              setEditing(null);
              router.refresh();
            }}
          />
        )}
      </Sheet>
      <DeleteSheet target={deleting} path="procurement/setup/notifications" onClose={() => setDeleting(null)} />
    </div>
  );
}

function NoticeForm({ target, catalog, onSaved }: { target: NotificationRuleRow | "new"; catalog: SetupCatalog; onSaved: () => void }) {
  const t = useT();
  const [form, setForm] = useState<NotificationRuleInput>(() => (target === "new" ? blankNotice : { ...target }));
  const { busy, error, run } = useBusy();
  const set = <K extends keyof NotificationRuleInput>(key: K, value: NotificationRuleInput[K]) => setForm((f) => ({ ...f, [key]: value }));
  const events = catalog.workflow.events.map((e) => ({ value: e.code, title: e.title }));
  const offset = offsetHint(form.event);
  return (
    <form
      className="grid gap-5 p-4 lg:grid-cols-2"
      onSubmit={(e) => {
        e.preventDefault();
        run(async () => {
          const body: NotificationRuleInput = {
            ...form,
            name: form.name.trim(),
            title: form.title.trim(),
            body: form.body?.trim() || null,
            offsetDays: hasOffset(form.event) ? form.offsetDays : null,
            version: target === "new" ? null : target.version,
          };
          if (target === "new") await bff("procurement/setup/notifications", { method: "POST", body: JSON.stringify(body) });
          else await bff(`procurement/setup/notifications/${target.id}`, { method: "PUT", body: JSON.stringify(body) });
          onSaved();
        });
      }}
    >
      <div className="space-y-3">
        <Labeled label="Название">
          <input className={input} value={form.name} maxLength={200} onChange={(e) => set("name", e.target.value)} required autoFocus />
        </Labeled>
        <Labeled label="Событие">
          <Pick label="Событие" value={form.event} options={events} onChange={(v) => set("event", v ?? events[0].value)} />
        </Labeled>
        {offset && (
          <Labeled label={offset.label} hint={offset.hint}>
            <NumberInput label={offset.label} value={form.offsetDays} min={0} max={365} step={1} onChange={(v) => set("offsetDays", v)} />
          </Labeled>
        )}
        <Labeled label="Тип закупки">
          <Pick label="Тип закупки" value={form.typeId} options={catalog.types} translate={false} empty="— все типы —" onChange={(v) => set("typeId", v)} />
        </Labeled>
        <Labeled label="Заголовок">
          <input className={input} value={form.title} maxLength={200} onChange={(e) => set("title", e.target.value)} required />
        </Labeled>
        <Labeled label="Текст" hint="Под текстом — заявка и подробности события (сумма и дата платежа, этап, заказ).">
          <textarea className={textarea} rows={3} maxLength={2000} value={form.body ?? ""} onChange={(e) => set("body", e.target.value)} />
        </Labeled>
        <Check checked={form.isActive} onChange={(v) => set("isActive", v)} label="Уведомление действует" />
      </div>
      <div className="space-y-2">
        <p className="text-sm font-semibold text-ink">{t("Кому")}</p>
        <AssigneesEditor value={form.recipients} onChange={(v) => set("recipients", v)} catalog={catalog} addLabel="Добавить получателя" />
      </div>
      <div className="space-y-3 lg:col-span-2">
        <ErrorNote text={error} />
        <div className="flex justify-end">
          <button type="submit" className={primary} disabled={busy}>
            {busy && <Loader2 className="size-4 animate-spin" />}
            {target === "new" ? t("Создать") : t("Сохранить")}
          </button>
        </div>
      </div>
    </form>
  );
}

// ---------- Автоматизация ----------

const blankRule: AutomationRuleInput = {
  name: "",
  typeId: null,
  trigger: "request.created",
  condition: null,
  actions: [],
  sortOrder: 100,
  isActive: true,
};

/**
 * «Автоматизация»: правила «ЕСЛИ событие (и условие) → ТО действия» из каталога (уведомить, задача, ответственный, склад, график платежей).
 * Каждое правило по заявке срабатывает один раз; на события, которые записало правило, правила не срабатывают (без циклов). Правила не
 * согласуют и не оплачивают — это делают люди на этапах процесса.
 */
export function AutomationRulesSettings({ rules, catalog }: { rules: AutomationRuleRow[]; catalog: SetupCatalog }) {
  const t = useT();
  const router = useRouter();
  const titles = useTitles(catalog);
  const [editing, setEditing] = useState<AutomationRuleRow | "new" | null>(null);
  const [deleting, setDeleting] = useState<AutomationRuleRow | null>(null);
  const refs = useMemo(() => {
    const out = { clients: new Set<string>(), suppliers: new Set<string>() };
    for (const r of rules) conditionRefs(r.condition, catalog.workflow.fields, out);
    return out;
  }, [rules, catalog.workflow.fields]);
  const { names, add } = useNames([...refs.clients], [...refs.suppliers]);
  const can = catalog.canWorkflow;
  return (
    <div>
      {!can && <ReadOnlyNote right="Процессы закупок" />}
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <p className="min-w-0 flex-1 text-sm text-ink-2">
          {t("ЕСЛИ случилось событие и выполнено условие — ТО выполнить действия. По заявке правило срабатывает один раз; правила не согласуют и не оплачивают.")}
        </p>
        {can && (
          <button type="button" className={primary} onClick={() => setEditing("new")}>
            <Plus className="size-4" />
            {t("Новое правило")}
          </button>
        )}
      </div>
      <ul className="space-y-2">
        {rules.map((r) => (
          <li key={r.id} className={`rounded-2xl border border-line bg-surface p-4 ${r.isActive ? "" : "opacity-60"}`}>
            <div className="flex flex-wrap items-start gap-3">
              <Zap className="mt-0.5 size-4 shrink-0 text-accent-strong" aria-hidden />
              <div className="min-w-0 flex-1 basis-64">
                <p className="font-semibold text-ink">
                  {r.name}
                  {!r.isActive && <span className="ml-2 rounded-full bg-muted px-2 py-0.5 text-xs font-normal text-ink-2">{t("выключено")}</span>}
                </p>
                <p className="mt-0.5 text-sm text-ink-2">
                  <span className="text-ink-3">{t("Если:")} </span>
                  {titles.event(r.trigger)}
                  {!emptyCondition(r.condition) && <span className="text-ink-3"> {t("и условие")}</span>} · {titles.type(r.typeId)}
                </p>
                <p className="mt-0.5 text-sm text-ink">
                  <span className="text-ink-3">{t("Тогда:")} </span>
                  {r.actions.map((a) => titles.action(a.code)).join(", ") || "—"}
                </p>
              </div>
              {can && (
                <div className="flex gap-2">
                  <button type="button" className={button} onClick={() => setEditing(r)}>
                    <Pencil className="size-4" />
                    {t("Изменить")}
                  </button>
                  <button type="button" className={button} onClick={() => setDeleting(r)} aria-label={t("Удалить {name}", { name: r.name })}>
                    <Trash2 className="size-4" />
                  </button>
                </div>
              )}
            </div>
          </li>
        ))}
      </ul>
      {rules.length === 0 && <p className="py-8 text-center text-sm text-ink-3">{t("Правил нет.")}</p>}

      <Sheet open={editing !== null} onClose={() => setEditing(null)} title={editing === "new" ? t("Новое правило") : t("Правило")} size="xl">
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
      <DeleteSheet target={deleting} path="procurement/setup/rules" onClose={() => setDeleting(null)} />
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
  target: AutomationRuleRow | "new";
  catalog: SetupCatalog;
  names: Record<string, string>;
  onName: (id: string, name: string) => void;
  onSaved: () => void;
}) {
  const t = useT();
  const [form, setForm] = useState<AutomationRuleInput>(() => (target === "new" ? blankRule : { ...target }));
  const { busy, error, run } = useBusy();
  const set = <K extends keyof AutomationRuleInput>(key: K, value: AutomationRuleInput[K]) => setForm((f) => ({ ...f, [key]: value }));
  const events = catalog.workflow.events.map((e) => ({ value: e.code, title: e.title }));
  return (
    <form
      className="grid gap-5 p-4 lg:grid-cols-2"
      onSubmit={(e) => {
        e.preventDefault();
        run(async () => {
          const body: AutomationRuleInput = {
            ...form,
            name: form.name.trim(),
            condition: emptyCondition(form.condition) ? null : form.condition,
            version: target === "new" ? null : target.version,
          };
          if (target === "new") await bff("procurement/setup/rules", { method: "POST", body: JSON.stringify(body) });
          else await bff(`procurement/setup/rules/${target.id}`, { method: "PUT", body: JSON.stringify(body) });
          onSaved();
        });
      }}
    >
      <div className="space-y-3">
        <Labeled label="Название">
          <input className={input} value={form.name} maxLength={200} onChange={(e) => set("name", e.target.value)} required autoFocus />
        </Labeled>
        <Labeled label="Если — событие">
          <Pick label="Если — событие" value={form.trigger} options={events} onChange={(v) => set("trigger", v ?? events[0].value)} />
        </Labeled>
        <div className="grid grid-cols-2 gap-3">
          <Labeled label="Тип закупки">
            <Pick label="Тип закупки" value={form.typeId} options={catalog.types} translate={false} empty="— все типы —" onChange={(v) => set("typeId", v)} />
          </Labeled>
          <Labeled label="Порядок" hint="Меньше — раньше.">
            <NumberInput label="Порядок" value={form.sortOrder} min={0} max={10000} step={1} onChange={(v) => set("sortOrder", v ?? 0)} />
          </Labeled>
        </div>
        <Check checked={form.isActive} onChange={(v) => set("isActive", v)} label="Правило действует" />
        <p className="pt-2 text-sm font-semibold text-ink">{t("И условие")}</p>
        <p className="-mt-2 text-xs text-ink-3">{t("Пусто — без условия.")}</p>
        <ConditionEditor value={form.condition} onChange={(c) => set("condition", c)} catalog={catalog} names={names} onName={onName} />
      </div>
      <div className="space-y-2">
        <p className="text-sm font-semibold text-ink">{t("Тогда — действия")}</p>
        <ActionsEditor value={form.actions} onChange={(v) => set("actions", v)} catalog={catalog} />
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

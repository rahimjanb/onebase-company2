"use client";

import { useState } from "react";
import { Loader2, Settings2, TriangleAlert } from "lucide-react";
import { Modal } from "@/components/files/Modal";
import { button, field, primary } from "@/components/ai/form";
import { useT } from "@/i18n/client";
import {
  fileKinds,
  groupBlindSpot,
  groupStatusLabel,
  tashkentTime,
  type FileKind,
  type FinAgentBot,
  type FinAgentGroup,
  type FinAgentGroupInput,
  type GroupStatus,
  type UserOption,
} from "@/lib/finance-agent";
import { financeAgentApi } from "@/lib/finance-agent-api";

const tone: Record<GroupStatus, string> = {
  pending: "bg-warn-soft text-warn",
  active: "bg-ok-soft text-ok",
  disabled: "bg-muted text-ink-3",
  left: "bg-bad-soft text-bad",
};

/** Группы Telegram, куда добавили бота: подключить к юрлицу, включить, кто может присылать документы. */
export function GroupsList({
  initial,
  entities,
  users,
  bot,
}: {
  initial: FinAgentGroup[];
  entities: { id: string; name: string; active: boolean }[];
  users: UserOption[];
  bot: Pick<FinAgentBot, "username" | "canReadAllGroupMessages">;
}) {
  const t = useT();
  const [groups, setGroups] = useState(initial);
  const [editing, setEditing] = useState<FinAgentGroup | null>(null);

  return (
    <>
      <p className="mb-3 text-sm text-ink-2">
        {bot.username
          ? t("Добавьте @{bot} в рабочую группу Telegram — она появится здесь. Подключите её к юрлицу: документы из группы записываются только в него.", { bot: bot.username })
          : t("Сначала подключите бота на вкладке «Бот».")}
      </p>
      {groups.length === 0 ? (
        <p className="rounded-xl border border-line bg-surface p-6 text-center text-sm text-ink-3">{t("Бот ещё не добавлен ни в одну группу.")}</p>
      ) : (
        <div className="grid gap-3 md:grid-cols-2 xl:grid-cols-3">
          {groups.map((g) => (
            <article key={g.id} className="rounded-xl border border-line bg-surface p-4">
              <div className="flex items-start gap-2">
                <div className="min-w-0 flex-1">
                  <h3 className="truncate font-semibold" title={g.title}>{g.title}</h3>
                  <p className="flex flex-wrap gap-x-1.5 text-xs text-ink-3">
                    <span className="truncate">{g.legalEntityName ?? t("юрлицо не выбрано")}</span>
                    <span aria-hidden>·</span>
                    <span className="whitespace-nowrap">{t("документов: {n}", { n: g.documents })}</span>
                  </p>
                </div>
                <span className={`shrink-0 rounded-md px-2 py-0.5 text-xs font-medium ${tone[g.status]}`}>{t(groupStatusLabel[g.status])}</span>
              </div>
              {groupBlindSpot(g, bot) && (
                <p className="mt-2 flex gap-1.5 text-xs text-warn">
                  <TriangleAlert className="mt-0.5 size-3.5 shrink-0" />
                  {t("Бот не видит файлы в этой группе: сделайте его администратором группы или выключите privacy mode в @BotFather.")}
                </p>
              )}
              <p className="mt-2 text-xs text-ink-3">
                {g.onlyListedUsers ? t("Присылают только сотрудники из списка ({n})", { n: g.users.length }) : t("Присылают все с доступом к юрлицу")}
              </p>
              <p className="text-xs text-ink-3">{t("Последнее сообщение: {date}", { date: tashkentTime(g.lastMessageAt) })}</p>
              <button type="button" className={`${button} mt-3`} onClick={() => setEditing(g)}>
                <Settings2 className="size-4" />
                {g.status === "pending" ? t("Подключить") : t("Настроить")}
              </button>
            </article>
          ))}
        </div>
      )}
      {editing && (
        <GroupEditor
          group={editing}
          entities={entities}
          users={users}
          onClose={() => setEditing(null)}
          onSaved={async () => {
            setGroups(await financeAgentApi.groups());
            setEditing(null);
          }}
        />
      )}
    </>
  );
}

function GroupEditor({
  group,
  entities,
  users,
  onClose,
  onSaved,
}: {
  group: FinAgentGroup;
  entities: { id: string; name: string; active: boolean }[];
  users: UserOption[];
  onClose: () => void;
  onSaved: () => Promise<void>;
}) {
  const t = useT();
  const [input, setInput] = useState<FinAgentGroupInput>({
    status: group.status === "active" ? "active" : group.status === "pending" ? "active" : "disabled",
    legalEntityId: group.legalEntityId,
    autoAnalyze: group.autoAnalyze,
    requireApproval: group.requireApproval,
    onlyListedUsers: group.onlyListedUsers,
    kinds: group.allowedKinds.length === fileKinds.length ? null : group.allowedKinds,
    users: group.users.map((u) => ({ userId: u.userId, canSubmit: u.canSubmit, canApprove: u.canApprove })),
  });
  const [adding, setAdding] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const kinds = input.kinds ?? fileKinds.map((k) => k.key);
  const nameOf = (id: string) => users.find((u) => u.id === id)?.name ?? group.users.find((u) => u.userId === id)?.name ?? id;

  const setKinds = (next: FileKind[]) => setInput({ ...input, kinds: next.length === fileKinds.length ? null : next });

  async function save() {
    setBusy(true);
    setError(null);
    try {
      await financeAgentApi.saveGroup(group.id, input);
      await onSaved();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal title={group.title} onClose={onClose} wide>
      <div className="grid gap-4 md:grid-cols-2">
        <div className="grid gap-3">
          <label className="grid gap-1 text-sm">
            <span className="text-ink-2">{t("Юрлицо группы")}</span>
            <select className={field} value={input.legalEntityId ?? ""} onChange={(e) => setInput({ ...input, legalEntityId: e.target.value || null })}>
              <option value="">{t("— не выбрано —")}</option>
              {entities.filter((e) => e.active || e.id === input.legalEntityId).map((e) => (
                <option key={e.id} value={e.id}>{e.name}</option>
              ))}
            </select>
          </label>
          <label className="grid gap-1 text-sm">
            <span className="text-ink-2">{t("Состояние")}</span>
            <select
              className={field}
              value={input.status}
              disabled={group.status === "left"}
              onChange={(e) => setInput({ ...input, status: e.target.value as FinAgentGroupInput["status"] })}
            >
              <option value="active">{t("Работает")}</option>
              <option value="disabled">{t("Выключена")}</option>
            </select>
          </label>
          {group.status === "left" && <p className="text-xs text-bad">{t("Бота удалили из группы — включить её можно после того, как его вернут.")}</p>}
          <Check label={t("Разбирать документы сразу")} checked={input.autoAnalyze} onChange={(v) => setInput({ ...input, autoAnalyze: v })} />
          <Check label={t("Операции — только после подтверждения")} checked={input.requireApproval} onChange={(v) => setInput({ ...input, requireApproval: v })} />
          <div>
            <p className="text-sm text-ink-2">{t("Какие файлы принимать в группе")}</p>
            <div className="mt-1 flex flex-wrap gap-1.5">
              {fileKinds.map((k) => (
                <label key={k.key} className="inline-flex items-center gap-1.5 rounded-md border border-line px-2 py-1 text-xs">
                  <input type="checkbox" checked={kinds.includes(k.key)} onChange={(e) => setKinds(e.target.checked ? [...kinds, k.key] : kinds.filter((x) => x !== k.key))} />
                  {t(k.label)}
                </label>
              ))}
            </div>
          </div>
        </div>
        <div>
          <Check
            label={t("Присылать могут только сотрудники из списка")}
            checked={input.onlyListedUsers}
            onChange={(v) => setInput({ ...input, onlyListedUsers: v })}
          />
          <p className="mt-1 text-xs text-ink-3">{t("Без списка — все сотрудники с привязанным Telegram и доступом к юрлицу группы.")}</p>
          <ul className="mt-2 divide-y divide-line rounded-lg border border-line">
            {input.users.length === 0 && <li className="p-3 text-xs text-ink-3">{t("Список пуст.")}</li>}
            {input.users.map((u) => (
              <li key={u.userId} className="flex flex-wrap items-center gap-3 px-3 py-2 text-sm">
                <span className="min-w-0 flex-1 truncate">{nameOf(u.userId)}</span>
                <label className="inline-flex items-center gap-1 text-xs">
                  <input
                    type="checkbox"
                    checked={u.canSubmit}
                    onChange={(e) => setInput({ ...input, users: input.users.map((x) => (x.userId === u.userId ? { ...x, canSubmit: e.target.checked } : x)) })}
                  />
                  {t("присылает")}
                </label>
                <label className="inline-flex items-center gap-1 text-xs">
                  <input
                    type="checkbox"
                    checked={u.canApprove}
                    onChange={(e) => setInput({ ...input, users: input.users.map((x) => (x.userId === u.userId ? { ...x, canApprove: e.target.checked } : x)) })}
                  />
                  {t("подтверждает")}
                </label>
                <button type="button" className="text-xs text-ink-3 hover:text-bad" onClick={() => setInput({ ...input, users: input.users.filter((x) => x.userId !== u.userId) })}>
                  {t("убрать")}
                </button>
              </li>
            ))}
          </ul>
          <div className="mt-2 flex gap-2">
            <select className={field} value={adding} onChange={(e) => setAdding(e.target.value)}>
              <option value="">{t("Добавить сотрудника…")}</option>
              {users.filter((u) => !input.users.some((x) => x.userId === u.id)).map((u) => (
                <option key={u.id} value={u.id}>{u.name}{u.position ? ` · ${u.position}` : ""}</option>
              ))}
            </select>
            <button
              type="button"
              className={button}
              disabled={!adding}
              onClick={() => {
                setInput({ ...input, users: [...input.users, { userId: adding, canSubmit: true, canApprove: false }] });
                setAdding("");
              }}
            >
              {t("Добавить")}
            </button>
          </div>
        </div>
      </div>
      {error && <p className="mt-3 text-sm text-bad">{error}</p>}
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className={button} onClick={onClose}>{t("Отмена")}</button>
        <button type="button" className={primary} onClick={save} disabled={busy}>
          {busy && <Loader2 className="size-4 animate-spin" />}
          {t("Сохранить")}
        </button>
      </div>
    </Modal>
  );
}

function Check({ label, checked, onChange }: { label: string; checked: boolean; onChange: (value: boolean) => void }) {
  return (
    <label className="flex items-center gap-2 text-sm">
      <input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} />
      {label}
    </label>
  );
}

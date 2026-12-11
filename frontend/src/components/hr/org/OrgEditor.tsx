"use client";

import { Link2, Trash2, X } from "lucide-react";
import { useEffect, useMemo, useRef, useState } from "react";
import { Modal } from "@/components/files/Modal";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import type { HrEmployeeRow, PageResult } from "@/lib/hr";
import { findNode, flatten, type OrgKind, type OrgNode, type OrgTone, type OrgTree } from "@/lib/hr-org";

export type EditorState = { mode: "create"; parentId: string | null } | { mode: "edit"; id: string; focus?: "person" };

const KINDS: { key: OrgKind; label: string }[] = [
  { key: "director", label: "Директор (управляющая команда)" },
  { key: "head", label: "Руководитель направления" },
  { key: "pm", label: "PM — региональный менеджер" },
  { key: "region", label: "Регион / филиал" },
  { key: "role", label: "Роль / должность" },
  { key: "group", label: "Группа ролей" },
];

const TONES: { key: OrgTone | ""; label: string }[] = [
  { key: "", label: "По виду узла" },
  { key: "accent", label: "Управление (синий)" },
  { key: "success", label: "Поддержка (зелёный)" },
  { key: "warning", label: "Сети и операции (оранжевый)" },
  { key: "violet", label: "Экспорт (фиолетовый)" },
];

/** Вид нового подчинённого по руководителю: директор → руководитель, руководитель → PM, PM → регион, остальные → роль. */
const childKind = (parent: OrgNode | null): OrgKind =>
  !parent ? "director" : parent.kind === "director" ? "head" : parent.kind === "head" ? "pm" : parent.kind === "pm" ? "region" : "role";

type Form = {
  parentId: string;
  kind: OrgKind;
  title: string;
  tag: string;
  personName: string;
  employeeId: string | null;
  meta: string;
  tone: OrgTone | "";
  positions: string;
  filled: string;
  vacancies: string;
};

/**
 * «Добавить ставку» и правка узла (только HR): руководитель, вид, роль, кто на ставке (вручную или сотрудник HR из Verifix), территория,
 * свои ставки / занято / вакансии, цвет роли. Проверяет сервер (занято ≤ ставок, без циклов подчинения); удалить — только без подчинённых.
 */
export function OrgEditor({
  state,
  tree,
  onClose,
  onSaved,
  onDeleted,
}: {
  state: EditorState;
  tree: OrgTree;
  onClose: () => void;
  onSaved: (id: string) => Promise<void>;
  onDeleted: () => Promise<void>;
}) {
  const t = useT();
  const node = state.mode === "edit" ? findNode(tree.root, state.id) : null;
  const parent = state.mode === "create" ? findNode(tree.root, state.parentId) : findNode(tree.root, node?.parentId);
  const [form, setForm] = useState<Form>(() =>
    node
      ? {
          parentId: node.parentId ?? "",
          kind: node.kind,
          title: node.title,
          tag: node.tag ?? "",
          personName: node.personName ?? "",
          employeeId: node.employeeId,
          meta: node.meta ?? "",
          tone: node.tone === (node.kind === "group" ? "warning" : "accent") ? "" : node.tone,
          positions: String(node.own.positions),
          filled: String(node.own.filled),
          vacancies: String(node.own.vacancies),
        }
      : { parentId: parent?.id ?? "", kind: childKind(parent), title: "", tag: "", personName: "", employeeId: null, meta: "", tone: "", positions: "1", filled: "0", vacancies: "0" },
  );
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const set = <K extends keyof Form>(k: K, v: Form[K]) => setForm((f) => ({ ...f, [k]: v }));

  // Руководителем нельзя выбрать сам узел и его подчинённых.
  const parents = useMemo(() => {
    const banned = new Set(node ? flatten([node]).map((x) => x.node.id) : []);
    return flatten(tree.root).filter((x) => !banned.has(x.node.id) && x.node.kind !== "region");
  }, [tree, node]);

  const region = form.kind === "region";
  const save = async () => {
    setBusy(true);
    setError(null);
    try {
      const body = {
        parentId: form.parentId || null,
        kind: form.kind,
        title: form.title,
        tag: form.tag || null,
        personName: form.personName || null,
        meta: form.meta || null,
        tone: form.tone || null,
        positions: Number(form.positions || 0),
        filled: Number(form.filled || 0),
        vacancies: Number(form.vacancies || 0),
        sortOrder: null,
        departmentId: node?.departmentId ?? null,
        employeeId: form.employeeId,
      };
      const saved =
        state.mode === "edit"
          ? await bff<OrgNode>(`hr/org/nodes/${state.id}`, { method: "PUT", body: JSON.stringify(body) })
          : await bff<OrgNode>("hr/org/nodes", { method: "POST", body: JSON.stringify(body) });
      await onSaved(saved.id);
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
    }
  };

  const remove = async () => {
    if (state.mode !== "edit") return;
    setBusy(true);
    setError(null);
    try {
      await bff<void>(`hr/org/nodes/${state.id}`, { method: "DELETE" });
      await onDeleted();
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
      setConfirmDelete(false);
    }
  };

  const label = "mb-1 block text-[12.5px] font-medium text-ink-2";
  const input = "h-10 w-full rounded-[9px] border border-line bg-surface px-3 text-[14px] text-ink outline-none focus:border-accent focus:ring-2 focus:ring-accent/25";

  return (
    <Modal title={state.mode === "edit" ? t("Изменить: {name}", { name: node?.title ?? "" }) : t("Добавить ставку")} onClose={onClose}>
      <form
        onSubmit={(e) => {
          e.preventDefault();
          void save();
        }}
        className="grid gap-3.5"
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <label className="sm:col-span-2">
            <span className={label}>{t("Руководитель")}</span>
            <select value={form.parentId} onChange={(e) => set("parentId", e.target.value)} className={input}>
              <option value="">{t("— Управляющая команда (только директор)")}</option>
              {parents.map(({ node: n, depth }) => (
                <option key={n.id} value={n.id}>
                  {`${"  ".repeat(depth)}${n.tag ?? n.title}${n.personName ? ` — ${n.personName}` : ""}`}
                </option>
              ))}
            </select>
          </label>
          <label>
            <span className={label}>{t("Вид")}</span>
            <select value={form.kind} onChange={(e) => set("kind", e.target.value as OrgKind)} className={input}>
              {KINDS.map((k) => (
                <option key={k.key} value={k.key}>
                  {t(k.label)}
                </option>
              ))}
            </select>
          </label>
          <label>
            <span className={label}>{t("Цвет роли")}</span>
            <select value={form.tone} onChange={(e) => set("tone", e.target.value as OrgTone | "")} className={input}>
              {TONES.map((k) => (
                <option key={k.key} value={k.key}>
                  {t(k.label)}
                </option>
              ))}
            </select>
          </label>
          <label className={form.kind === "pm" ? "" : "sm:col-span-2"}>
            <span className={label}>{region ? t("Регион") : t("Роль или название")} *</span>
            <input
              value={form.title}
              onChange={(e) => set("title", e.target.value)}
              required
              maxLength={200}
              placeholder={region ? t("Ташкент город") : t("Менеджер экспорта")}
              className={input}
              autoFocus={state.mode === "create"}
            />
          </label>
          {form.kind === "pm" && (
            <label>
              <span className={label}>{t("Метка на карточке")}</span>
              <input value={form.tag} onChange={(e) => set("tag", e.target.value)} maxLength={16} placeholder="PM5" className={input} />
            </label>
          )}
          <div className="sm:col-span-2">
            <PersonField
              label={region ? t("СВР региона") : t("Кто на ставке")}
              hint={region ? t("Пусто — «СВР вакансия · общий»") : t("Пусто — «ФИО не указано»")}
              value={form.personName}
              employeeId={form.employeeId}
              autoFocus={state.mode === "edit" && state.focus === "person"}
              onChange={(personName, employeeId) => setForm((f) => ({ ...f, personName, employeeId }))}
            />
          </div>
          <label className="sm:col-span-2">
            <span className={label}>{t("Территория или обязанности")}</span>
            <input
              value={form.meta}
              onChange={(e) => set("meta", e.target.value)}
              maxLength={300}
              placeholder={t("Ташкент · Ташобласть · Сырдарья")}
              className={input}
            />
          </label>
        </div>

        <fieldset className="rounded-xl border border-line p-3">
          <legend className="px-1 text-[12.5px] font-medium text-ink-2">{t("Свои ставки узла")}</legend>
          <div className="grid grid-cols-3 gap-2.5">
            {(
              [
                ["positions", t("Ставок")],
                ["filled", t("Занято")],
                ["vacancies", t("Вакансий")],
              ] as const
            ).map(([k, l]) => (
              <label key={k}>
                <span className={label}>{l}</span>
                <input type="number" min={0} max={10000} inputMode="numeric" value={form[k]} onChange={(e) => set(k, e.target.value)} className={`${input} tabular-nums`} />
              </label>
            ))}
          </div>
          <p className="mt-2 text-[12px] leading-snug text-ink-3">
            {t("Без подчинённых: у PM — его собственная ставка, у региона — ставки региона. Итоги уровней считаются сами. Вакансии — открытые вакансии из HR, не «ставок − занято».")}
          </p>
        </fieldset>

        {error && <p className="rounded-lg bg-bad-soft px-3 py-2 text-[13px] text-bad">{error}</p>}

        <div className="flex flex-wrap items-center gap-2 pt-1">
          {state.mode === "edit" &&
            (confirmDelete ? (
              <span className="flex items-center gap-2 text-[13px] text-bad">
                {t("Удалить узел?")}
                <button type="button" disabled={busy} onClick={() => void remove()} className="h-9 rounded-[9px] bg-bad px-3 font-semibold text-white disabled:opacity-60">
                  {t("Удалить")}
                </button>
                <button type="button" onClick={() => setConfirmDelete(false)} className="h-9 rounded-[9px] px-2 text-ink-2 hover:text-ink">
                  {t("Отмена")}
                </button>
              </span>
            ) : (
              <button
                type="button"
                onClick={() => setConfirmDelete(true)}
                disabled={(node?.children.length ?? 0) > 0}
                title={(node?.children.length ?? 0) > 0 ? t("Сначала удалите или переподчините подчинённых.") : undefined}
                className="flex h-9 items-center gap-1.5 rounded-[9px] px-2.5 text-[13px] text-bad hover:bg-bad-soft disabled:cursor-not-allowed disabled:opacity-40"
              >
                <Trash2 aria-hidden className="size-3.5" />
                {t("Удалить")}
              </button>
            ))}
          <span className="flex-1" />
          <button type="button" onClick={onClose} className="h-10 rounded-[10px] border border-line px-4 text-[13.5px] font-medium text-ink hover:bg-muted">
            {t("Отмена")}
          </button>
          <button type="submit" disabled={busy} className="h-10 rounded-[10px] bg-accent px-4 text-[13.5px] font-semibold text-white hover:bg-accent-strong disabled:opacity-60">
            {busy ? t("Сохранение…") : t("Сохранить")}
          </button>
        </div>
      </form>
    </Modal>
  );
}

/** Кто на ставке: ввод вручную или выбор сотрудника HR (Verifix) по ФИО — тогда узел связан с карточкой сотрудника. */
function PersonField({
  label,
  hint,
  value,
  employeeId,
  autoFocus,
  onChange,
}: {
  label: string;
  hint: string;
  value: string;
  employeeId: string | null;
  autoFocus: boolean;
  onChange: (name: string, employeeId: string | null) => void;
}) {
  const t = useT();
  const [found, setFound] = useState<HrEmployeeRow[]>([]);
  const [open, setOpen] = useState(false);
  const seq = useRef(0);
  // «Назначить СВР / сотрудника»: сразу в поле. Атрибут autoFocus не годится — окно (Modal) после открытия фокусирует себя.
  const field = useRef<HTMLInputElement>(null);
  useEffect(() => {
    if (!autoFocus) return;
    const frame = requestAnimationFrame(() => field.current?.focus());
    return () => cancelAnimationFrame(frame);
  }, [autoFocus]);

  useEffect(() => {
    const q = value.trim();
    if (!open || employeeId || q.length < 2) {
      setFound([]);
      return;
    }
    const id = ++seq.current;
    const timer = window.setTimeout(() => {
      bff<PageResult<HrEmployeeRow>>(`hr/employees?search=${encodeURIComponent(q)}&pageSize=6`)
        .then((r) => id === seq.current && setFound(r.items))
        .catch(() => id === seq.current && setFound([]));
    }, 250);
    return () => window.clearTimeout(timer);
  }, [value, open, employeeId]);

  return (
    <div className="relative">
      <span className="mb-1 block text-[12.5px] font-medium text-ink-2">{label}</span>
      <div className="relative">
        <input
          ref={field}
          value={value}
          maxLength={300}
          onFocus={() => setOpen(true)}
          onBlur={() => window.setTimeout(() => setOpen(false), 150)}
          onChange={(e) => onChange(e.target.value, null)}
          placeholder={t("ФИО или найти сотрудника HR")}
          aria-label={label}
          className="h-10 w-full rounded-[9px] border border-line bg-surface px-3 pr-9 text-[14px] text-ink outline-none focus:border-accent focus:ring-2 focus:ring-accent/25"
        />
        {value && (
          <button type="button" onClick={() => onChange("", null)} aria-label={t("Очистить")} className="absolute right-2 top-2 grid size-6 place-items-center rounded-md text-ink-3 hover:bg-muted">
            <X aria-hidden className="size-3.5" />
          </button>
        )}
      </div>
      <span className="mt-1 block text-[12px] text-ink-3">
        {employeeId ? (
          <span className="inline-flex items-center gap-1 text-ok">
            <Link2 aria-hidden className="size-3.5" />
            {t("Связано с сотрудником HR")}
          </span>
        ) : (
          hint
        )}
      </span>
      {open && found.length > 0 && (
        <div className="absolute inset-x-0 top-[68px] z-10 rounded-xl border border-line bg-surface-solid p-1 shadow-xl" role="listbox">
          {found.map((e) => (
            <button
              key={e.id}
              type="button"
              role="option"
              aria-selected={false}
              onMouseDown={(ev) => ev.preventDefault()}
              onClick={() => {
                onChange(e.fullName, e.id);
                setOpen(false);
              }}
              className="block w-full rounded-lg px-3 py-2 text-left hover:bg-muted"
            >
              <span className="block text-[14px] font-medium text-ink">{e.fullName}</span>
              <span className="block text-[12px] text-ink-3">{[e.job, e.division].filter(Boolean).join(" · ") || t("Сотрудник HR")}</span>
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

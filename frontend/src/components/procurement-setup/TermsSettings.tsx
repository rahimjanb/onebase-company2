"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { Archive, ArchiveRestore, Loader2, Pencil, Plus, Trash2, X } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { percentTotal, type SetupCatalog, type TermInput, type TermPart, type TermRow } from "@/lib/procurement-setup";
import { Check, iconButton, input, Labeled, NumberInput, Pick, ReadOnlyNote, small, textarea, useBusy } from "./kit";

const button = "inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50";
const primary = "inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-4 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50";

const parties = [
  { value: "Supplier", title: "Поставщику" },
  { value: "Client", title: "Клиента" },
];
const dayKinds = [
  { value: "Calendar", title: "Календарные дни" },
  { value: "Business", title: "Рабочие дни" },
];

const blank = (party: "Supplier" | "Client"): TermInput => ({
  name: "",
  party,
  currency: null,
  dayKind: "Calendar",
  individual: false,
  note: null,
  parts: [{ percent: 100, amount: null, base: party === "Supplier" ? "OrderDate" : "ClientShipment", offsetDays: 0 }],
});

/**
 * Условия оплаты — шаблоны графика платежей поставщику и клиента: части (процент или, в индивидуальных, сумма), от какого события считать
 * срок и через сколько дней, календарные или рабочие дни. Заявка закрепляет условия при отправке — правка шаблона идущие закупки не меняет.
 */
export function TermsSettings({ terms, catalog }: { terms: TermRow[]; catalog: SetupCatalog }) {
  const t = useT();
  const router = useRouter();
  const [archived, setArchived] = useState(false);
  const [editing, setEditing] = useState<TermRow | TermInput | null>(null);
  const [deleting, setDeleting] = useState<TermRow | null>(null);
  const { busy, error, setError, run } = useBusy();
  const can = catalog.canTerms;
  const visible = terms.filter((x) => archived || x.isActive);

  const archive = (row: TermRow) =>
    run(async () => {
      await bff(`procurement/setup/terms/${row.id}/archive`, { method: "POST", body: JSON.stringify({ archived: row.isActive }) });
      router.refresh();
    });

  const group = (party: "Supplier" | "Client", title: string) => {
    const rows = visible.filter((x) => x.party === party);
    return (
      <section className="mb-6">
        <div className="mb-2 flex items-center gap-3">
          <h2 className="flex-1 text-base font-semibold text-ink">{t(title)}</h2>
          {can && (
            <button type="button" className={button} onClick={() => setEditing(blank(party))}>
              <Plus className="size-4" />
              {t("Добавить")}
            </button>
          )}
        </div>
        {rows.length === 0 && <p className="text-sm text-ink-3">{t("Условий нет.")}</p>}
        <ul className="space-y-2">
          {rows.map((r) => (
            <li key={r.id} className={`rounded-2xl border border-line bg-surface p-4 ${r.isActive ? "" : "opacity-60"}`}>
              <div className="flex flex-wrap items-start gap-3">
                <div className="min-w-0 flex-1 basis-64">
                  <p className="font-semibold text-ink">
                    {r.name}
                    {!r.isActive && <span className="ml-2 rounded-full bg-muted px-2 py-0.5 text-xs font-normal text-ink-2">{t("в архиве")}</span>}
                  </p>
                  <p className="mt-0.5 text-sm text-ink-2">{t(r.summary)}</p>
                  <p className="mt-1 text-xs text-ink-3">
                    {[r.currency ?? t("валюта заказа"), t(r.dayKind === "Business" ? "рабочие дни" : "календарные дни"), r.individual && t("индивидуальные"), t("используется: {n}", { n: r.uses })]
                      .filter(Boolean)
                      .join(" · ")}
                  </p>
                  {r.note && <p className="mt-1 text-xs text-ink-3">{r.note}</p>}
                </div>
                {can && (
                  <div className="flex flex-wrap gap-2">
                    <button type="button" className={button} onClick={() => setEditing(r)}>
                      <Pencil className="size-4" />
                      {t("Изменить")}
                    </button>
                    <button type="button" className={button} onClick={() => archive(r)} disabled={busy}>
                      {r.isActive ? <Archive className="size-4" /> : <ArchiveRestore className="size-4" />}
                      {r.isActive ? t("В архив") : t("Из архива")}
                    </button>
                    {r.uses === 0 && (
                      <button type="button" className={button} onClick={() => setDeleting(r)} aria-label={t("Удалить условия {name}", { name: r.name })}>
                        <Trash2 className="size-4" />
                      </button>
                    )}
                  </div>
                )}
              </div>
            </li>
          ))}
        </ul>
      </section>
    );
  };

  return (
    <div>
      {!can && <ReadOnlyNote right="Условия оплаты закупок" />}
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <p className="min-w-0 flex-1 text-sm text-ink-2">
          {t("Шаблоны графика платежей. Заявка закрепляет условия при отправке — изменения действуют на новые заявки.")}
        </p>
        {terms.some((x) => !x.isActive) && <Check checked={archived} onChange={setArchived} label="Показать архив" />}
      </div>
      {!editing && !deleting && <ErrorNote text={error} />}
      {group("Supplier", "Поставщикам")}
      {group("Client", "условия::Клиентов")}

      <Sheet open={editing !== null} onClose={() => setEditing(null)} title={editing && "id" in editing ? t("Условия оплаты") : t("Новые условия оплаты")} size="xl">
        {editing !== null && (
          <TermForm
            key={"id" in editing ? editing.id : editing.party}
            target={editing}
            catalog={catalog}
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
        title={t("Удалить условия?")}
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
                  await bff(`procurement/setup/terms/${deleting.id}`, { method: "DELETE" });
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
          <p className="text-sm text-ink-2">{t("Условия нигде не выбраны. Удалённые условия можно вернуть из истории настроек.")}</p>
          <ErrorNote text={error} />
        </div>
      </Sheet>
    </div>
  );
}

function TermForm({ target, catalog, onSaved }: { target: TermRow | TermInput; catalog: SetupCatalog; onSaved: () => void }) {
  const t = useT();
  const existing = "id" in target ? target : null;
  const [form, setForm] = useState<TermInput>(() => ({ ...target, parts: target.parts.map((p) => ({ ...p })) }));
  const { busy, error, run } = useBusy();
  const set = <K extends keyof TermInput>(key: K, value: TermInput[K]) => setForm((f) => ({ ...f, [key]: value }));
  const setPart = (i: number, patch: Partial<TermPart>) => set("parts", form.parts.map((p, j) => (j === i ? { ...p, ...patch } : p)));
  // Отгрузка поставщиком — только в условиях поставщику, отгрузка клиенту — только в условиях клиента (как проверяет сервер).
  const bases = catalog.paymentBases.filter((b) => (form.party === "Supplier" ? b.value !== "ClientShipment" : b.value !== "SupplierShipment"));
  const total = percentTotal(form.parts);
  const onlyPercents = form.parts.every((p) => p.percent !== null);

  return (
    <form
      className="grid gap-5 p-4 lg:grid-cols-[1fr_1.4fr]"
      onSubmit={(e) => {
        e.preventDefault();
        run(async () => {
          const body: TermInput = {
            ...form,
            name: form.name.trim(),
            currency: form.currency?.trim().toUpperCase() || null,
            note: form.note?.trim() || null,
            parts: form.parts.map((p) => ({ ...p, note: p.note?.trim() || null })),
            version: existing?.version ?? null,
          };
          if (existing) await bff(`procurement/setup/terms/${existing.id}`, { method: "PUT", body: JSON.stringify(body) });
          else await bff("procurement/setup/terms", { method: "POST", body: JSON.stringify(body) });
          onSaved();
        });
      }}
    >
      <div className="space-y-3">
        <Labeled label="Название">
          <input className={input} value={form.name} maxLength={200} onChange={(e) => set("name", e.target.value)} required autoFocus />
        </Labeled>
        <div className="grid grid-cols-2 gap-3">
          <Labeled label="Чьи условия">
            <Pick
              label="Чьи условия"
              value={form.party}
              options={parties}
              onChange={(v) => {
                const party = (v ?? "Supplier") as "Supplier" | "Client";
                const wrong = party === "Supplier" ? "ClientShipment" : "SupplierShipment";
                const right = party === "Supplier" ? "SupplierShipment" : "ClientShipment";
                setForm((f) => ({ ...f, party, parts: f.parts.map((x) => (x.base === wrong ? { ...x, base: right } : x)) }));
              }}
            />
          </Labeled>
          <Labeled label="Валюта" hint="UZS, USD … или пусто — валюта заказа.">
            <input className={input} value={form.currency ?? ""} maxLength={3} placeholder={t("валюта заказа")} onChange={(e) => set("currency", e.target.value.toUpperCase() || null)} />
          </Labeled>
        </div>
        <Labeled label="Как считать дни">
          <Pick label="Как считать дни" value={form.dayKind} options={dayKinds} onChange={(v) => set("dayKind", (v ?? "Calendar") as "Calendar" | "Business")} />
        </Labeled>
        <Check checked={form.individual} onChange={(v) => set("individual", v)} label="Индивидуальные условия"
          hint="Части можно задать суммами или оставить пустыми — тогда их задают в сделке." />
        <Labeled label="Примечание">
          <textarea className={textarea} rows={2} maxLength={2000} value={form.note ?? ""} onChange={(e) => set("note", e.target.value)} />
        </Labeled>
      </div>

      <div className="space-y-2">
        <p className="flex items-center gap-2 text-sm font-semibold text-ink">
          {t("Части оплаты")}
          {onlyPercents && form.parts.length > 0 && (
            <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${total === 100 ? "bg-ok-soft text-ok" : "bg-warn-soft text-warn"}`}>
              {t("всего {n} %", { n: total })}
            </span>
          )}
        </p>
        {form.parts.map((p, i) => (
          <div key={i} className="grid grid-cols-[110px_1fr_110px_auto] items-end gap-2 rounded-lg border border-line p-2 max-sm:grid-cols-2">
            <Labeled label={p.amount !== null ? "Сумма" : "Процент"}>
              {p.amount !== null ? (
                <NumberInput label="Сумма" value={p.amount} min={0} step="any" onChange={(v) => setPart(i, { amount: v })} className="h-9" />
              ) : (
                <NumberInput label="Процент" value={p.percent} min={0} max={100} step="any" onChange={(v) => setPart(i, { percent: v })} className="h-9" />
              )}
            </Labeled>
            <Labeled label="От события">
              <Pick label="От события" value={p.base} options={bases} onChange={(v) => setPart(i, { base: v ?? bases[0].value })} className="h-9" />
            </Labeled>
            <Labeled label="Через, дней" hint={p.offsetDays < 0 ? "минус — до события" : undefined}>
              <NumberInput label="Через, дней" value={p.offsetDays} min={-365} max={365} step={1} onChange={(v) => setPart(i, { offsetDays: v ?? 0 })} className="h-9" />
            </Labeled>
            <div className="flex items-center gap-1 pb-0.5">
              {form.individual && (
                <button
                  type="button"
                  className={small}
                  onClick={() => setPart(i, p.amount !== null ? { amount: null, percent: 0 } : { percent: null, amount: 0 })}
                  title={t("Процент или сумма")}
                >
                  {p.amount !== null ? "%" : "∑"}
                </button>
              )}
              <button type="button" className={iconButton} onClick={() => set("parts", form.parts.filter((_, j) => j !== i))} aria-label={t("Убрать часть")}>
                <X className="size-4" />
              </button>
            </div>
          </div>
        ))}
        {form.parts.length < 12 && (
          <button
            type="button"
            className={small}
            onClick={() => set("parts", [...form.parts, { percent: Math.max(0, 100 - total), amount: null, base: bases[0].value, offsetDays: 0 }])}
          >
            <Plus className="size-3.5" />
            {t("Добавить часть")}
          </button>
        )}
        <p className="text-xs text-ink-3">{t("Дата вручную — дату платежа ставят при создании графика.")}</p>
      </div>

      <div className="space-y-3 lg:col-span-2">
        <ErrorNote text={error} />
        <div className="flex justify-end">
          <button type="submit" className={primary} disabled={busy}>
            {busy && <Loader2 className="size-4 animate-spin" />}
            {existing ? t("Сохранить") : t("Создать")}
          </button>
        </div>
      </div>
    </form>
  );
}

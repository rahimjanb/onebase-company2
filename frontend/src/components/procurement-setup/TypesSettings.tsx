"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { Archive, ArchiveRestore, Copy, Loader2, Pencil, Plus, Trash2, Workflow, Wrench } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import type { ProcurementTypeInput, ProcurementTypeRow, ServiceType, SetupCatalog, TermRow } from "@/lib/procurement-setup";
import { Check, input, Labeled, NumberInput, Pick, textarea, useBusy } from "./kit";

const button = "inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50";
const primary = "inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-4 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50";

const blank: ProcurementTypeInput = {
  code: "",
  name: "",
  description: null,
  baseKind: "Regular",
  sortOrder: 100,
  requiredFields: [],
  supplierTermId: null,
  clientTermId: null,
  warrantyClientTermId: null,
  warrantyAllowed: false,
  stockRules: { checkStock: true, reserve: true, serialNumbers: false, qualityCheck: false },
};

/**
 * Типы закупок: у каждого — процесс (схема с версиями), базовый вид, обязательные поля заявки, условия оплаты поставщику и клиенту, правила
 * склада и приёмки. Тип с заявками не удаляется — переводится в архив (новые заявки по нему не создаются, идущие доходят до конца).
 */
export function TypesSettings({
  types,
  terms,
  catalog,
  service = null,
}: {
  types: ProcurementTypeRow[];
  terms: TermRow[];
  catalog: SetupCatalog;
  service?: ServiceType | null;
}) {
  const t = useT();
  const router = useRouter();
  const [archived, setArchived] = useState(false);
  const [editing, setEditing] = useState<ProcurementTypeRow | "new" | null>(null);
  const [copying, setCopying] = useState<ProcurementTypeRow | null>(null);
  const [deleting, setDeleting] = useState<ProcurementTypeRow | null>(null);
  const { busy, error, setError, run } = useBusy();
  const can = catalog.canWorkflow;
  const visible = types.filter((x) => archived || !x.archivedAt);
  const archivedCount = types.filter((x) => x.archivedAt).length;
  const baseTitle = (v: string) => t(catalog.baseKinds.find((b) => b.value === v)?.title ?? v);
  const fieldTitle = (v: string) => t(catalog.requiredFields.find((f) => f.value === v)?.title ?? v);

  const archive = (row: ProcurementTypeRow) =>
    run(async () => {
      await bff(`procurement/setup/types/${row.id}/archive`, { method: "POST", body: JSON.stringify({ archived: !row.archivedAt }) });
      router.refresh();
    });

  return (
    <div>
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <p className="min-w-0 flex-1 text-sm text-ink-2">
          {t("Тип закупки задаёт процесс заявки: этапы, ответственных, согласование, документы и условия оплаты. Изменения схемы действуют на новые заявки.")}
        </p>
        {archivedCount > 0 && <Check checked={archived} onChange={setArchived} label="Показать архив" />}
        {can && (
          <button type="button" className={primary} onClick={() => setEditing("new")}>
            <Plus className="size-4" />
            {t("Новый тип")}
          </button>
        )}
      </div>
      {service && <ServiceTypePick service={service} types={types} can={can} />}
      {!editing && !copying && !deleting && error && (
        <div className="mb-3">
          <ErrorNote text={error} />
        </div>
      )}

      <div className="grid gap-3 lg:grid-cols-2">
        {visible.map((row) => (
          <article key={row.id} className={`flex flex-col rounded-2xl border border-line bg-surface p-4 ${row.archivedAt ? "opacity-70" : ""}`}>
            <div className="flex flex-wrap items-start gap-2">
              <div className="min-w-0 flex-1">
                <h3 className="font-semibold text-ink">{row.name}</h3>
                <p className="text-xs text-ink-3">
                  {row.code} · {baseTitle(row.baseKind)} · {t("заявок: {n}", { n: row.requests })}
                </p>
              </div>
              {row.archivedAt ? (
                <span className="rounded-full bg-muted px-2 py-0.5 text-xs text-ink-2">{t("в архиве")}</span>
              ) : row.publishedNumber ? (
                <span className="rounded-full bg-ok-soft px-2 py-0.5 text-xs font-medium text-ok">{t("версия {n}", { n: row.publishedNumber })}</span>
              ) : (
                <span className="rounded-full bg-warn-soft px-2 py-0.5 text-xs font-medium text-warn">{t("не опубликован")}</span>
              )}
              {row.hasDraft && <span className="rounded-full bg-warn-soft px-2 py-0.5 text-xs font-medium text-warn">{t("есть черновик")}</span>}
            </div>
            {row.description && <p className="mt-2 line-clamp-2 text-sm text-ink-2">{row.description}</p>}
            <dl className="mt-3 grid gap-1 text-xs text-ink-2">
              <div>
                <dt className="inline text-ink-3">{t("Обязательно в заявке:")} </dt>
                <dd className="inline">{row.requiredFields.length > 0 ? row.requiredFields.map(fieldTitle).join(", ") : t("ничего сверх обычного")}</dd>
              </div>
              <div>
                <dt className="inline text-ink-3">{t("Склад:")} </dt>
                <dd className="inline">
                  {[
                    row.stockRules.checkStock && t("проверка остатка"),
                    row.stockRules.reserve && t("резерв"),
                    row.stockRules.serialNumbers && t("серийные номера"),
                    row.stockRules.qualityCheck && t("контроль качества при приёмке"),
                  ]
                    .filter(Boolean)
                    .join(", ") || t("без проверок")}
                </dd>
              </div>
              <div>
                <dt className="inline text-ink-3">{t("Гарантия:")} </dt>
                <dd className="inline">{row.warrantyAllowed ? t("допускается") : t("нет")}</dd>
              </div>
            </dl>
            <div className="mt-4 flex flex-wrap gap-2">
              <Link href={`/settings/procurement/types/${row.id}`} className={primary}>
                <Workflow className="size-4" />
                {can ? t("Процесс") : t("Посмотреть процесс")}
              </Link>
              {can && (
                <>
                  <button type="button" className={button} onClick={() => setEditing(row)}>
                    <Pencil className="size-4" />
                    {t("Изменить")}
                  </button>
                  <button type="button" className={button} onClick={() => setCopying(row)}>
                    <Copy className="size-4" />
                    {t("Копия")}
                  </button>
                  <button type="button" className={button} onClick={() => archive(row)} disabled={busy}>
                    {row.archivedAt ? <ArchiveRestore className="size-4" /> : <Archive className="size-4" />}
                    {row.archivedAt ? t("Из архива") : t("В архив")}
                  </button>
                  {row.requests === 0 && (
                    <button type="button" className={button} onClick={() => setDeleting(row)}>
                      <Trash2 className="size-4" />
                      {t("Удалить")}
                    </button>
                  )}
                </>
              )}
            </div>
          </article>
        ))}
      </div>
      {visible.length === 0 && <p className="py-8 text-center text-sm text-ink-3">{t("Типов пока нет.")}</p>}

      <TypeDialog
        target={editing}
        terms={terms}
        catalog={catalog}
        onClose={() => setEditing(null)}
        onSaved={(id) => {
          setEditing(null);
          if (id) router.push(`/settings/procurement/types/${id}`);
          else router.refresh();
        }}
      />

      <Sheet
        open={copying !== null}
        onClose={() => setCopying(null)}
        title={t("Копия типа")}
        subtitle={copying?.name}
      >
        {copying && (
          <CopyForm
            source={copying}
            onDone={(id) => {
              setCopying(null);
              router.push(`/settings/procurement/types/${id}`);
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
        title={t("Удалить тип?")}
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
                  await bff(`procurement/setup/types/${deleting.id}`, { method: "DELETE" });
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
          <p className="text-sm text-ink-2">{t("Заявок по типу нет, поэтому его можно удалить вместе с процессом. Удаление записывается в историю настроек.")}</p>
          <ErrorNote text={error} />
        </div>
      </Sheet>
    </div>
  );
}

function CopyForm({ source, onDone }: { source: ProcurementTypeRow; onDone: (id: string) => void }) {
  const t = useT();
  const [code, setCode] = useState(`${source.code}-copy`.slice(0, 40));
  const [name, setName] = useState(`${source.name} (${t("копия")})`);
  const { busy, error, run } = useBusy();
  return (
    <form
      className="space-y-3 p-4"
      onSubmit={(e) => {
        e.preventDefault();
        run(async () => {
          const r = await bff<{ id: string }>(`procurement/setup/types/${source.id}/copy`, { method: "POST", body: JSON.stringify({ code: code.trim(), name: name.trim() }) });
          onDone(r.id);
        });
      }}
    >
      <p className="text-sm text-ink-2">{t("Копия получит настройки и действующую схему процесса (первой версией).")}</p>
      <Labeled label="Код" hint="Латиница в нижнем регистре, цифры, «_» и «-».">
        <input className={input} value={code} maxLength={40} onChange={(e) => setCode(e.target.value)} required />
      </Labeled>
      <Labeled label="Название">
        <input className={input} value={name} maxLength={200} onChange={(e) => setName(e.target.value)} required />
      </Labeled>
      <ErrorNote text={error} />
      <div className="flex justify-end">
        <button type="submit" className={primary} disabled={busy}>
          {busy ? <Loader2 className="size-4 animate-spin" /> : <Copy className="size-4" />}
          {t("Создать копию")}
        </button>
      </div>
    </form>
  );
}

function TypeDialog({
  target,
  terms,
  catalog,
  onClose,
  onSaved,
}: {
  target: ProcurementTypeRow | "new" | null;
  terms: TermRow[];
  catalog: SetupCatalog;
  onClose: () => void;
  /** id — новый тип (дальше — его процесс); null — правка. */
  onSaved: (id: string | null) => void;
}) {
  const t = useT();
  return (
    <Sheet open={target !== null} onClose={onClose} title={target === "new" ? t("Новый тип закупки") : t("Тип закупки")} subtitle={target && target !== "new" ? target.name : undefined} size="xl">
      {target !== null && <TypeForm key={target === "new" ? "new" : target.id} target={target} terms={terms} catalog={catalog} onSaved={onSaved} />}
    </Sheet>
  );
}

function TypeForm({ target, terms, catalog, onSaved }: { target: ProcurementTypeRow | "new"; terms: TermRow[]; catalog: SetupCatalog; onSaved: (id: string | null) => void }) {
  const t = useT();
  const [form, setForm] = useState<ProcurementTypeInput>(() => (target === "new" ? blank : { ...target }));
  const { busy, error, run } = useBusy();
  const set = <K extends keyof ProcurementTypeInput>(key: K, value: ProcurementTypeInput[K]) => setForm((f) => ({ ...f, [key]: value }));
  const termOptions = (party: "Supplier" | "Client") => terms.filter((x) => x.party === party && x.isActive).map((x) => ({ value: x.id, title: x.name }));

  const submit = () =>
    run(async () => {
      const body: ProcurementTypeInput = {
        ...form,
        code: form.code.trim(),
        name: form.name.trim(),
        description: form.description?.trim() || null,
        warrantyClientTermId: form.warrantyAllowed ? form.warrantyClientTermId : null,
        version: target === "new" ? null : target.version,
      };
      if (target === "new") {
        const r = await bff<{ id: string }>("procurement/setup/types", { method: "POST", body: JSON.stringify(body) });
        onSaved(r.id);
      } else {
        await bff(`procurement/setup/types/${target.id}`, { method: "PUT", body: JSON.stringify(body) });
        onSaved(null);
      }
    });

  return (
    <form
      className="grid gap-5 p-4 lg:grid-cols-2"
      onSubmit={(e) => {
        e.preventDefault();
        submit();
      }}
    >
      <div className="space-y-3">
        <Labeled label="Название">
          <input className={input} value={form.name} maxLength={200} onChange={(e) => set("name", e.target.value)} required autoFocus />
        </Labeled>
        <div className="grid grid-cols-2 gap-3">
          <Labeled label="Код" hint="Латиница, цифры, «_» и «-».">
            <input className={input} value={form.code} maxLength={40} onChange={(e) => set("code", e.target.value)} required />
          </Labeled>
          <Labeled label="Порядок в списке">
            <NumberInput label="Порядок в списке" value={form.sortOrder} min={0} max={10000} step={1} onChange={(v) => set("sortOrder", v ?? 0)} />
          </Labeled>
        </div>
        <Labeled label="Базовый вид" hint="Как заявка этого типа считается в отчётах.">
          <Pick label="Базовый вид" value={form.baseKind} options={catalog.baseKinds} onChange={(v) => set("baseKind", v ?? "Regular")} />
        </Labeled>
        <Labeled label="Описание" hint="Видно автору при выборе типа заявки.">
          <textarea className={textarea} rows={3} maxLength={2000} value={form.description ?? ""} onChange={(e) => set("description", e.target.value)} />
        </Labeled>
        <fieldset>
          <legend className="mb-1.5 text-xs font-medium text-ink-2">{t("Обязательные поля заявки")}</legend>
          <div className="grid gap-1.5 sm:grid-cols-2">
            {catalog.requiredFields.map((f) => (
              <Check
                key={f.value}
                label={f.title}
                checked={form.requiredFields.includes(f.value)}
                onChange={(on) => set("requiredFields", on ? [...form.requiredFields, f.value] : form.requiredFields.filter((x) => x !== f.value))}
              />
            ))}
          </div>
        </fieldset>
      </div>

      <div className="space-y-3">
        <Labeled label="Условия оплаты поставщику" hint="Шаблон графика платежей; у поставщика могут быть свои условия.">
          <Pick label="Условия оплаты поставщику" value={form.supplierTermId} options={termOptions("Supplier")} translate={false} empty="— не выбраны —"
            onChange={(v) => set("supplierTermId", v)} />
        </Labeled>
        <Labeled label="Условия оплаты клиента" hint="Для закупок под клиента; у клиента могут быть свои условия.">
          <Pick label="Условия оплаты клиента" value={form.clientTermId} options={termOptions("Client")} translate={false} empty="— не выбраны —"
            onChange={(v) => set("clientTermId", v)} />
        </Labeled>
        <Check checked={form.warrantyAllowed} onChange={(v) => set("warrantyAllowed", v)} label="Допускаются гарантийные заявки" />
        {form.warrantyAllowed && (
          <Labeled label="Условия клиента по гарантии">
            <Pick label="Условия клиента по гарантии" value={form.warrantyClientTermId} options={termOptions("Client")} translate={false} empty="— как обычно —"
              onChange={(v) => set("warrantyClientTermId", v)} />
          </Labeled>
        )}
        <fieldset className="rounded-xl border border-line p-3">
          <legend className="px-1 text-xs font-medium text-ink-2">{t("Склад и приёмка")}</legend>
          <div className="space-y-2">
            <Check checked={form.stockRules.checkStock} onChange={(v) => set("stockRules", { ...form.stockRules, checkStock: v })} label="Проверять остаток на складе"
              hint="Перед заказом — что уже есть на складе." />
            <Check checked={form.stockRules.reserve} onChange={(v) => set("stockRules", { ...form.stockRules, reserve: v })} label="Резервировать имеющееся"
              hint="То, что есть на складе, закрепляется за заявкой." />
            <Check checked={form.stockRules.serialNumbers} onChange={(v) => set("stockRules", { ...form.stockRules, serialNumbers: v })} label="Учитывать серийные номера" />
            <Check checked={form.stockRules.qualityCheck} onChange={(v) => set("stockRules", { ...form.stockRules, qualityCheck: v })}
              label="Контроль качества при приёмке" />
          </div>
        </fieldset>
        {target === "new" && <p className="text-xs text-ink-3">{t("Новый тип сразу получает начальный процесс (заявка → согласование по правилам → закупка); после создания откроется конструктор, чтобы его изменить.")}</p>}
      </div>

      <div className="space-y-3 lg:col-span-2">
        <ErrorNote text={error} />
        <div className="flex justify-end">
          <button type="submit" className={primary} disabled={busy}>
            {busy && <Loader2 className="size-4 animate-spin" />}
            {target === "new" ? t("Создать тип") : t("Сохранить")}
          </button>
        </div>
      </div>
    </form>
  );
}

/**
 * Запчасти сервисных заявок: по выбранному типу заявка снабжения из сервиса идёт его процессом (склад и резерв, КП поставщика, предоплата
 * клиента — по КП и оплатам сервиса, согласование, заказ, выдача). Пусто — прежний путь без процесса. Идущие заявки доходят старым путём.
 */
function ServiceTypePick({ service, types, can }: { service: ServiceType; types: ProcurementTypeRow[]; can: boolean }) {
  const t = useT();
  const router = useRouter();
  const { busy, error, run } = useBusy();
  const options = types.filter((x) => x.isActive && !x.archivedAt && x.publishedNumber !== null).map((x) => ({ value: x.id, title: x.name }));
  return (
    <div className="mb-4 rounded-xl border border-line bg-surface p-3">
      <div className="flex flex-wrap items-center gap-3">
        <Wrench className="size-4 shrink-0 text-ink-3" aria-hidden />
        <div className="min-w-0 flex-1">
          <p className="text-sm font-medium text-ink">{t("Запчасти сервисных заявок")}</p>
          <p className="text-xs text-ink-3">
            {t("Заявки снабжения из сервиса идут процессом выбранного типа. Пусто — прежний путь без процесса; уже идущие заявки доходят своим путём.")}
          </p>
        </div>
        <div className="w-full sm:w-64">
          <Pick
            label="Тип для запчастей сервиса"
            value={service.typeId}
            options={options}
            empty="Без процесса (прежний путь)"
            translate={false}
            disabled={!can || busy}
            onChange={(v) =>
              run(async () => {
                await bff("procurement/setup/service-type", { method: "PUT", body: JSON.stringify({ typeId: v }) });
                router.refresh();
              })
            }
          />
        </div>
        {busy && <Loader2 className="size-4 animate-spin text-ink-3" aria-hidden />}
      </div>
      {error && (
        <div className="mt-2">
          <ErrorNote text={error} />
        </div>
      )}
    </div>
  );
}

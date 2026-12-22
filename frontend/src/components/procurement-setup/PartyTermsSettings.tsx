"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { Loader2, Pencil, Trash2 } from "lucide-react";
import { LookupPicker } from "@/components/requests/process/LookupPicker";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { money, stampRu } from "@/lib/procurement";
import type { ClientTermsInput, ClientTermsView, SetupCatalog, SupplierTermsInput, SupplierTermsView, TermRow } from "@/lib/procurement-setup";
import { Check, input, Labeled, NumberInput, Pick, ReadOnlyNote, textarea, useBusy } from "./kit";

const button = "inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50";
const primary = "inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-4 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50";

// ---------- Клиенты ----------

/**
 * Условия клиентов в закупках: предоплата (нужна ли и сколько), можно ли без неё, гарантия без предоплаты, минимальная сумма заказа,
 * предел долга, свои условия оплаты и «главнее правил типа». Отсрочка платежа — в карточке клиента CRM, здесь только показывается.
 */
export function ClientTermsSettings({ rows, terms, catalog }: { rows: ClientTermsView[]; terms: TermRow[]; catalog: SetupCatalog }) {
  const t = useT();
  const router = useRouter();
  const [open, setOpen] = useState<ClientTermsView | null>(null);
  const { busy, error, run } = useBusy();
  const can = catalog.canTerms;
  const termName = (id: string | null) => (id ? (terms.find((x) => x.id === id)?.name ?? t("удалены")) : null);

  const pick = (clientId: string) =>
    run(async () => {
      const view = await bff<ClientTermsView>(`procurement/setup/clients/${clientId}`);
      leavePicker();
      setOpen(view);
    });

  const prepayment = (x: ClientTermsInput) =>
    x.requirePrepayment === null
      ? t("предоплата — как в типе закупки")
      : x.requirePrepayment
        ? x.prepaymentPercent !== null
          ? t("предоплата {n} %", { n: x.prepaymentPercent })
          : t("нужна предоплата")
        : t("без предоплаты");

  return (
    <div>
      {!can && <ReadOnlyNote right="Условия оплаты закупок" />}
      <p className="mb-3 text-sm text-ink-2">
        {t("Свои правила клиента для закупок под него. Отсрочка платежа задаётся в карточке клиента (CRM). Заявка закрепляет условия при отправке.")}
      </p>
      {can && (
        <div className="mb-4 max-w-md">
          <LookupPicker path="procurement/setup/lookup/clients" label={t("Клиент")} hideLabel placeholder={t("Найти клиента, чтобы задать условия")} value={null}
            onChange={(v) => v && pick(v.id)} />
        </div>
      )}
      {!open && <ErrorNote text={error} />}
      <ul className="space-y-2">
        {rows.map((r) => (
          <li key={r.clientId} className="flex flex-wrap items-start gap-3 rounded-2xl border border-line bg-surface p-4">
            <div className="min-w-0 flex-1 basis-64">
              <p className="font-semibold text-ink">{r.clientName}</p>
              <p className="mt-0.5 text-sm text-ink-2">
                {[
                  prepayment(r.terms),
                  r.terms.allowWithoutPrepayment && t("можно без предоплаты"),
                  r.terms.warrantyWithoutPrepayment && t("гарантия без предоплаты"),
                  r.terms.minOrderAmount !== null && t("заказ от {n}", { n: money(r.terms.minOrderAmount) }),
                  r.terms.debtLimit !== null && t("предел долга {n}", { n: money(r.terms.debtLimit) }),
                  termName(r.terms.paymentTermId),
                  r.terms.overrides && t("главнее правил типа"),
                ]
                  .filter(Boolean)
                  .join(" · ")}
              </p>
              <p className="mt-1 text-xs text-ink-3">
                {r.paymentTermDays !== null ? t("отсрочка в CRM: {n} дн.", { n: r.paymentTermDays }) : t("отсрочки в CRM нет")}
                {r.updatedAt && ` · ${t("изменено {date}", { date: stampRu(r.updatedAt) })}`}
              </p>
            </div>
            <button type="button" className={button} onClick={() => setOpen(r)}>
              <Pencil className="size-4" />
              {can ? t("Изменить") : t("Открыть")}
            </button>
          </li>
        ))}
      </ul>
      {rows.length === 0 && <p className="py-8 text-center text-sm text-ink-3">{t("Своих условий у клиентов пока нет — действуют условия типа закупки.")}</p>}

      <Sheet open={open !== null} onClose={() => setOpen(null)} title={t("Условия клиента")} subtitle={open?.clientName} size="xl">
        {open && (
          <ClientForm
            key={open.clientId}
            view={open}
            terms={terms}
            can={can}
            onSaved={() => {
              setOpen(null);
              router.refresh();
            }}
          />
        )}
      </Sheet>
      {busy && <Loader2 className="mt-3 size-4 animate-spin text-ink-3" />}
    </div>
  );
}

function ClientForm({ view, terms, can, onSaved }: { view: ClientTermsView; terms: TermRow[]; can: boolean; onSaved: () => void }) {
  const t = useT();
  const [form, setForm] = useState<ClientTermsInput>(() => ({ ...view.terms }));
  const { busy, error, run } = useBusy();
  const set = <K extends keyof ClientTermsInput>(key: K, value: ClientTermsInput[K]) => setForm((f) => ({ ...f, [key]: value }));
  const clientTerms = terms.filter((x) => x.party === "Client" && (x.isActive || x.id === form.paymentTermId)).map((x) => ({ value: x.id, title: x.name }));
  const require = form.requirePrepayment === null ? "type" : form.requirePrepayment ? "yes" : "no";

  return (
    <form
      className="grid gap-5 p-4 lg:grid-cols-2"
      onSubmit={(e) => {
        e.preventDefault();
        run(async () => {
          await bff(`procurement/setup/clients/${view.clientId}`, {
            method: "PUT",
            body: JSON.stringify({ ...form, note: form.note?.trim() || null, version: view.exists ? view.version : null }),
          });
          onSaved();
        });
      }}
    >
      <fieldset disabled={!can} className="space-y-3">
        <Labeled label="Предоплата">
          <Pick
            label="Предоплата"
            value={require}
            options={[
              { value: "type", title: "Как в типе закупки" },
              { value: "yes", title: "Нужна" },
              { value: "no", title: "Не нужна" },
            ]}
            onChange={(v) => set("requirePrepayment", v === "yes" ? true : v === "no" ? false : null)}
          />
        </Labeled>
        {form.requirePrepayment && (
          <Labeled label="Процент предоплаты">
            <NumberInput label="Процент предоплаты" value={form.prepaymentPercent} min={0} max={100} step="any" onChange={(v) => set("prepaymentPercent", v)} />
          </Labeled>
        )}
        <Check checked={form.allowWithoutPrepayment} onChange={(v) => set("allowWithoutPrepayment", v)} label="Можно заказать без предоплаты" />
        <Check checked={form.warrantyWithoutPrepayment} onChange={(v) => set("warrantyWithoutPrepayment", v)} label="Гарантийные случаи — без предоплаты" />
        <Check checked={form.overrides} onChange={(v) => set("overrides", v)} label="Эти правила главнее правил типа закупки" />
      </fieldset>
      <fieldset disabled={!can} className="space-y-3">
        <div className="grid grid-cols-2 gap-3">
          <Labeled label="Минимальная сумма заказа">
            <NumberInput label="Минимальная сумма заказа" value={form.minOrderAmount} min={0} step="any" onChange={(v) => set("minOrderAmount", v)} />
          </Labeled>
          <Labeled label="Предел долга">
            <NumberInput label="Предел долга" value={form.debtLimit} min={0} step="any" onChange={(v) => set("debtLimit", v)} />
          </Labeled>
        </div>
        <Labeled label="Условия оплаты клиента">
          <Pick label="Условия оплаты клиента" value={form.paymentTermId} options={clientTerms} translate={false} empty="— как в типе закупки —"
            onChange={(v) => set("paymentTermId", v)} />
        </Labeled>
        <p className="text-xs text-ink-3">
          {view.paymentTermDays !== null ? t("Отсрочка в карточке клиента: {n} дн.", { n: view.paymentTermDays }) : t("В карточке клиента отсрочки нет.")}
        </p>
        <Labeled label="Примечание">
          <textarea className={textarea} rows={3} maxLength={2000} value={form.note ?? ""} onChange={(e) => set("note", e.target.value)} />
        </Labeled>
      </fieldset>
      {can && (
        <div className="space-y-3 lg:col-span-2">
          <ErrorNote text={error} />
          <div className="flex flex-wrap justify-end gap-2">
            {view.exists && (
              <button
                type="button"
                className={button}
                disabled={busy}
                onClick={() =>
                  run(async () => {
                    await bff(`procurement/setup/clients/${view.clientId}?version=${view.version}`, { method: "DELETE" });
                    onSaved();
                  })
                }
              >
                <Trash2 className="size-4" />
                {t("Убрать свои условия")}
              </button>
            )}
            <button type="submit" className={primary} disabled={busy}>
              {busy && <Loader2 className="size-4 animate-spin" />}
              {t("Сохранить")}
            </button>
          </div>
        </div>
      )}
    </form>
  );
}

// ---------- Поставщики ----------

/**
 * Условия поставщика: шаблон оплаты, валюта, минимальная сумма заказа, условия доставки, ответственный менеджер, договорённости. Списка
 * «у кого заданы» сервер не даёт — поставщика находят поиском (недавно изменённые видны в истории настроек).
 */
export function SupplierTermsSettings({ terms, catalog }: { terms: TermRow[]; catalog: SetupCatalog }) {
  const t = useT();
  const [open, setOpen] = useState<SupplierTermsView | null>(null);
  const [saved, setSaved] = useState<string | null>(null);
  const { busy, error, run } = useBusy();
  const can = catalog.canTerms;

  return (
    <div>
      {!can && <ReadOnlyNote right="Условия оплаты закупок" />}
      <p className="mb-3 text-sm text-ink-2">
        {t("Условия поставщика подставляются в заказ и график платежей. Найдите поставщика — откроются его условия.")}
      </p>
      <div className="mb-4 max-w-md">
        <LookupPicker
          path="procurement/setup/lookup/suppliers"
          label={t("Поставщик")}
          hideLabel
          placeholder={t("Найти поставщика")}
          value={null}
          onChange={(v) =>
            v &&
            run(async () => {
              setSaved(null);
              const view = await bff<SupplierTermsView>(`procurement/setup/suppliers/${v.id}`);
              leavePicker();
              setOpen(view);
            })
          }
        />
      </div>
      {saved && (
        <p role="status" className="mb-3 rounded-lg bg-ok-soft px-3 py-2 text-sm text-ok">
          {saved}
        </p>
      )}
      {!open && <ErrorNote text={error} />}
      {busy && !open && <Loader2 className="size-4 animate-spin text-ink-3" />}
      <Sheet open={open !== null} onClose={() => setOpen(null)} title={t("Условия поставщика")} subtitle={open?.supplierName} size="xl">
        {open && (
          <SupplierForm
            key={open.supplierId}
            view={open}
            terms={terms}
            catalog={catalog}
            can={can}
            onSaved={() => {
              setSaved(t("Условия поставщика «{name}» сохранены.", { name: open.supplierName }));
              setOpen(null);
            }}
          />
        )}
      </Sheet>
    </div>
  );
}

function SupplierForm({
  view,
  terms,
  catalog,
  can,
  onSaved,
}: {
  view: SupplierTermsView;
  terms: TermRow[];
  catalog: SetupCatalog;
  can: boolean;
  onSaved: () => void;
}) {
  const t = useT();
  const [form, setForm] = useState<SupplierTermsInput>(() => ({ ...view.terms }));
  const { busy, error, run } = useBusy();
  const set = <K extends keyof SupplierTermsInput>(key: K, value: SupplierTermsInput[K]) => setForm((f) => ({ ...f, [key]: value }));
  const supplierTerms = terms.filter((x) => x.party === "Supplier" && (x.isActive || x.id === form.paymentTermId)).map((x) => ({ value: x.id, title: x.name }));
  return (
    <form
      className="grid gap-5 p-4 lg:grid-cols-2"
      onSubmit={(e) => {
        e.preventDefault();
        run(async () => {
          await bff(`procurement/setup/suppliers/${view.supplierId}`, {
            method: "PUT",
            body: JSON.stringify({
              ...form,
              currency: form.currency?.trim().toUpperCase() || null,
              deliveryTerms: form.deliveryTerms?.trim() || null,
              agreements: form.agreements?.trim() || null,
              seen: view.updatedAt,
            }),
          });
          onSaved();
        });
      }}
    >
      <fieldset disabled={!can} className="space-y-3">
        <Labeled label="Условия оплаты поставщику">
          <Pick label="Условия оплаты поставщику" value={form.paymentTermId} options={supplierTerms} translate={false} empty="— как в типе закупки —"
            onChange={(v) => set("paymentTermId", v)} />
        </Labeled>
        {view.paymentTermsNote && <p className="text-xs text-ink-3">{t("В карточке поставщика: {note}", { note: view.paymentTermsNote })}</p>}
        <div className="grid grid-cols-2 gap-3">
          <Labeled label="Валюта" hint="UZS, USD …">
            <input className={input} value={form.currency ?? ""} maxLength={3} onChange={(e) => set("currency", e.target.value.toUpperCase() || null)} />
          </Labeled>
          <Labeled label="Минимальная сумма заказа">
            <NumberInput label="Минимальная сумма заказа" value={form.minOrderAmount} min={0} step="any" onChange={(v) => set("minOrderAmount", v)} />
          </Labeled>
        </div>
        <Labeled label="Ответственный менеджер">
          <Pick label="Ответственный менеджер" value={form.managerId} options={catalog.users} translate={false} empty="— не выбран —" onChange={(v) => set("managerId", v)} />
        </Labeled>
      </fieldset>
      <fieldset disabled={!can} className="space-y-3">
        <Labeled label="Условия доставки">
          <textarea className={textarea} rows={3} maxLength={2000} value={form.deliveryTerms ?? ""} onChange={(e) => set("deliveryTerms", e.target.value)} />
        </Labeled>
        <Labeled label="Договорённости">
          <textarea className={textarea} rows={4} maxLength={2000} value={form.agreements ?? ""} onChange={(e) => set("agreements", e.target.value)} />
        </Labeled>
      </fieldset>
      {can && (
        <div className="space-y-3 lg:col-span-2">
          <ErrorNote text={error} />
          <div className="flex justify-end">
            <button type="submit" className={primary} disabled={busy}>
              {busy && <Loader2 className="size-4 animate-spin" />}
              {t("Сохранить")}
            </button>
          </div>
        </div>
      )}
    </form>
  );
}

/**
 * Окно после закрытия возвращает фокус туда, откуда его открыли; поле поиска раскрывает список при фокусе — поэтому перед окном
 * фокус из поиска убираем, иначе после сохранения над списком снова откроется выпадающий список.
 */
function leavePicker() {
  if (document.activeElement instanceof HTMLElement) document.activeElement.blur();
}

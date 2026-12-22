"use client";

import { AlertTriangle, Plus, Trash2, X } from "lucide-react";
import { useT } from "@/i18n/client";
import { kindTitleKey, type ApprovalLevel, type SetupCatalog, type WfGraph, type WfNode, type WfWait } from "@/lib/procurement-setup";
import { ActionsEditor, partyOptions } from "./ActionsEditor";
import { AssigneesEditor, LevelsEditor } from "./AssigneesEditor";
import { ConditionEditor } from "./ConditionEditor";
import { Check, iconButton, input, Labeled, NumberInput, Pick, small, textarea } from "./kit";

/** Этапы с людьми и сроком: у них срок, документы, возврат и действия при входе и завершении. */
const human = new Set(["task", "check", "approval", "document", "payment"]);
const withActions = new Set(["task", "check", "approval", "document", "payment", "wait"]);
const returnable = new Set(["task", "check", "approval"]);

/**
 * Настройки выбранного этапа по его виду: название и описание; исполнители, срок, документы, возврат на этап, действия при входе и
 * завершении; у проверки — вопрос; у согласования — по правилам или уровни этапа; у развилки — условие; у ожидания — событие, срок или
 * дата; у оплаты — чей график и ждать ли оплаты; у уведомления — кому и текст; у автоматического действия — действия. Ошибки проверки
 * этого этапа — сверху.
 */
export function NodeSettings({
  node,
  graph,
  catalog,
  problems,
  disabled,
  onChange,
  onDelete,
  names,
  onName,
}: {
  node: WfNode;
  graph: WfGraph;
  catalog: SetupCatalog;
  problems: string[];
  disabled: boolean;
  onChange: (patch: Partial<WfNode>) => void;
  onDelete: () => void;
  names: Record<string, string>;
  onName: (id: string, name: string) => void;
}) {
  const t = useT();
  const info = catalog.nodeKinds.find((k) => k.kind === node.kind);
  const returnTargets = graph.nodes
    .filter((n) => n.key !== node.key && (n.kind === "task" || n.kind === "check" || n.kind === "document"))
    .map((n) => ({ value: n.key, title: n.name?.trim() || n.key }));

  return (
    <div className="space-y-4">
      <div className="flex items-start justify-between gap-2">
        <div className="min-w-0">
          <p className="text-xs font-semibold uppercase tracking-wide text-accent-strong">{t(kindTitleKey(node.kind, catalog.nodeKinds))}</p>
          {info?.description && <p className="mt-0.5 text-xs text-ink-3">{t(info.description)}</p>}
        </div>
        {!disabled && node.kind !== "start" && (
          <button type="button" className={iconButton} onClick={onDelete} aria-label={t("Удалить этап")} title={t("Удалить этап")}>
            <Trash2 className="size-4" />
          </button>
        )}
      </div>

      {problems.length > 0 && (
        <ul className="space-y-1 rounded-lg bg-bad-soft px-3 py-2 text-xs text-bad" role="alert">
          {problems.map((p, i) => (
            <li key={i} className="flex gap-1.5">
              <AlertTriangle className="mt-0.5 size-3.5 shrink-0" aria-hidden />
              {t(p)}
            </li>
          ))}
        </ul>
      )}

      <Labeled label="Название этапа">
        <input className={input} value={node.name ?? ""} maxLength={120} disabled={disabled} onChange={(e) => onChange({ name: e.target.value })} />
      </Labeled>
      <Labeled label="Описание" hint="Видно исполнителю в карточке заявки.">
        <textarea className={textarea} rows={2} value={node.description ?? ""} maxLength={2000} disabled={disabled}
          onChange={(e) => onChange({ description: e.target.value || null })} />
      </Labeled>

      {node.kind === "check" && (
        <Labeled label="Вопрос проверки" hint="Исполнитель отвечает «Да» или «Нет» — по ответу процесс идёт дальше.">
          <input className={input} value={node.question ?? ""} maxLength={300} disabled={disabled} onChange={(e) => onChange({ question: e.target.value })} />
        </Labeled>
      )}

      {(node.kind === "task" || node.kind === "check") && (
        <Block title="Исполнители">
          <AssigneesEditor value={node.assignees ?? []} onChange={(assignees) => onChange({ assignees })} catalog={catalog} disabled={disabled} />
        </Block>
      )}

      {node.kind === "approval" && <ApprovalSettings node={node} catalog={catalog} disabled={disabled} onChange={onChange} />}

      {node.kind === "condition" && (
        <Block title="Условие" hint="Выполнено — по связи «Да», нет — по связи «Нет».">
          <ConditionEditor value={node.condition} onChange={(condition) => onChange({ condition })} catalog={catalog} disabled={disabled} names={names}
            onName={onName} />
        </Block>
      )}

      {node.kind === "wait" && <WaitSettings wait={node.wait ?? {}} catalog={catalog} disabled={disabled} onChange={(wait) => onChange({ wait })} />}

      {node.kind === "payment" && (
        <Block title="Оплата">
          <div className="grid gap-2 sm:grid-cols-2">
            <Labeled label="Чей график платежей">
              <Pick label="Чей график платежей" value={node.payment?.party ?? "supplier"} options={partyOptions} disabled={disabled}
                onChange={(party) => onChange({ payment: { await: node.payment?.await ?? "none", party: (party ?? "supplier") as "supplier" | "client" } })} />
            </Labeled>
            <Labeled label="Ждать оплаты">
              <Pick
                label="Ждать оплаты"
                value={node.payment?.await ?? "none"}
                options={[
                  { value: "none", title: "Не ждать" },
                  { value: "first", title: "Первого платежа" },
                  { value: "all", title: "Всех платежей" },
                ]}
                disabled={disabled}
                onChange={(a) => onChange({ payment: { party: node.payment?.party ?? "supplier", await: (a ?? "none") as "none" | "first" | "all" } })}
              />
            </Labeled>
          </div>
          <p className="mt-1 text-xs text-ink-3">{t("График строится по условиям оплаты, закреплённым в заявке.")}</p>
        </Block>
      )}

      {node.kind === "notify" && (
        <Block title="Уведомление" hint="Приходит в OneBase и на устройство.">
          <div className="space-y-2">
            <AssigneesEditor value={node.notify?.recipients ?? []} roles={false} addLabel="Добавить получателя" catalog={catalog} disabled={disabled}
              onChange={(recipients) => onChange({ notify: { title: node.notify?.title ?? "", body: node.notify?.body ?? null, recipients } })} />
            <Labeled label="Заголовок">
              <input className={input} maxLength={200} value={node.notify?.title ?? ""} disabled={disabled}
                onChange={(e) => onChange({ notify: { recipients: node.notify?.recipients ?? [], body: node.notify?.body ?? null, title: e.target.value } })} />
            </Labeled>
            <Labeled label="Текст">
              <textarea className={textarea} rows={3} maxLength={2000} value={node.notify?.body ?? ""} disabled={disabled}
                onChange={(e) => onChange({ notify: { recipients: node.notify?.recipients ?? [], title: node.notify?.title ?? "", body: e.target.value || null } })} />
            </Labeled>
          </div>
        </Block>
      )}

      {node.kind === "action" && (
        <Block title="Действия" hint="Выполняются сразу по порядку, процесс идёт дальше.">
          <ActionsEditor value={node.actions ?? []} onChange={(actions) => onChange({ actions })} catalog={catalog} disabled={disabled} />
        </Block>
      )}

      {(human.has(node.kind) || node.kind === "document") && (
        <Block title={node.kind === "document" ? "Какие документы получить" : "Документы этапа"}
          hint={node.kind === "document" ? undefined : "Обязательные нужно приложить, чтобы завершить этап."}>
          <DocumentsEditor value={node.documents ?? []} catalog={catalog} disabled={disabled} onChange={(documents) => onChange({ documents })} />
        </Block>
      )}

      {human.has(node.kind) && (
        <Block title="Срок">
          <div className="grid grid-cols-2 gap-2">
            <Labeled label="Дней">
              <NumberInput label="Дней" value={node.dueDays} min={0} max={365} step={1} disabled={disabled} onChange={(dueDays) => onChange({ dueDays })} />
            </Labeled>
            <Labeled label="Часов">
              <NumberInput label="Часов" value={node.dueHours} min={0} max={999} step={1} disabled={disabled} onChange={(dueHours) => onChange({ dueHours })} />
            </Labeled>
          </div>
          <div className="mt-2">
            <Check checked={!!node.businessDays} onChange={(businessDays) => onChange({ businessDays })} disabled={disabled} label="Рабочие дни"
              hint="Без суббот, воскресений и дней из календаря." />
          </div>
        </Block>
      )}

      {human.has(node.kind) && (
        <Block title="Как выполняется">
          <div className="space-y-2">
            {(node.kind === "task" || node.kind === "document" || node.kind === "payment") && (
              <Check checked={!!node.optional} onChange={(optional) => onChange({ optional })} disabled={disabled} label="Необязательный этап"
                hint="Исполнитель или тот, кто назначает ответственных, может пропустить этап с комментарием." />
            )}
            {node.kind !== "payment" && node.kind !== "document" && (
              <Check checked={!!node.canDelegate} onChange={(canDelegate) => onChange({ canDelegate })} disabled={disabled} label="Можно передать другому"
                hint="Исполнитель передаёт этап коллеге." />
            )}
            {node.kind === "task" && (
              <Check checked={!!node.confirm} onChange={(confirm) => onChange({ confirm })} disabled={disabled} label="Подтверждает главный исполнитель"
                hint="Соисполнители отмечают свою часть, этап завершает главный." />
            )}
          </div>
        </Block>
      )}

      {returnable.has(node.kind) && returnTargets.length > 0 && (
        <Block title="Возврат на этап" hint="На какие этапы можно вернуть заявку с этого этапа.">
          <div className="space-y-1.5">
            {returnTargets.map((r) => (
              <Check
                key={r.value}
                label={r.title}
                checked={(node.returnTo ?? []).includes(r.value)}
                disabled={disabled}
                onChange={(on) => {
                  const list = (node.returnTo ?? []).filter((x) => x !== r.value);
                  onChange({ returnTo: on ? [...list, r.value] : list });
                }}
              />
            ))}
          </div>
        </Block>
      )}

      {withActions.has(node.kind) && (
        <>
          <Block title="При входе в этап">
            <ActionsEditor value={node.onEnter ?? []} onChange={(onEnter) => onChange({ onEnter: onEnter.length > 0 ? onEnter : null })} catalog={catalog}
              disabled={disabled} />
          </Block>
          <Block title="При завершении этапа">
            <ActionsEditor value={node.onComplete ?? []} onChange={(onComplete) => onChange({ onComplete: onComplete.length > 0 ? onComplete : null })}
              catalog={catalog} disabled={disabled} />
          </Block>
        </>
      )}

      <p className="text-[11px] text-ink-3">{t("Ключ этапа: {key}", { key: node.key })}</p>
    </div>
  );
}

function Block({ title, hint, children }: { title: string; hint?: string; children: React.ReactNode }) {
  const t = useT();
  return (
    <section className="border-t border-line pt-3">
      <h3 className="text-sm font-semibold text-ink">{t(title)}</h3>
      {hint && <p className="mb-2 text-xs text-ink-3">{t(hint)}</p>}
      <div className={hint ? "" : "mt-2"}>{children}</div>
    </section>
  );
}

function DocumentsEditor({
  value,
  onChange,
  catalog,
  disabled,
}: {
  value: { type: string; required: boolean }[];
  onChange: (value: { type: string; required: boolean }[]) => void;
  catalog: SetupCatalog;
  disabled: boolean;
}) {
  const t = useT();
  return (
    <div className="space-y-2">
      {value.map((d, i) => (
        <div key={i} className="flex flex-wrap items-center gap-2">
          <Pick label="Вид документа" value={d.type} options={catalog.documentTypes} disabled={disabled}
            onChange={(type) => type && onChange(value.map((x, j) => (j === i ? { ...x, type } : x)))} className="h-9 min-w-0 flex-1 basis-40" />
          <Check checked={d.required} label="обязательный" disabled={disabled} onChange={(required) => onChange(value.map((x, j) => (j === i ? { ...x, required } : x)))} />
          {!disabled && (
            <button type="button" className={iconButton} onClick={() => onChange(value.filter((_, j) => j !== i))} aria-label={t("Убрать")}>
              <X className="size-4" />
            </button>
          )}
        </div>
      ))}
      {!disabled && catalog.documentTypes.length > 0 && (
        <button type="button" className={small} onClick={() => onChange([...value, { type: catalog.documentTypes[0].value, required: true }])}>
          <Plus className="size-3.5" />
          {t("Добавить документ")}
        </button>
      )}
    </div>
  );
}

function ApprovalSettings({ node, catalog, disabled, onChange }: { node: WfNode; catalog: SetupCatalog; disabled: boolean; onChange: (p: Partial<WfNode>) => void }) {
  const t = useT();
  const approval = node.approval ?? { source: "rules" as const };
  const levels = approval.levels ?? [];
  const setLevels = (next: ApprovalLevel[]) => onChange({ approval: { source: "levels", levels: next } });
  return (
    <Block title="Кто согласует">
      <div className="space-y-2">
        <Check
          checked={approval.source === "rules"}
          disabled={disabled}
          label="По правилам согласования"
          hint="Уровни берутся из вкладки «Согласование» по типу, сумме, отделу и поставщику и закрепляются при входе в этап."
          onChange={(on) => onChange({ approval: on ? { source: "rules" } : { source: "levels", levels: levels.length > 0 ? levels : [{ approvers: [], mode: "any" }] } })}
        />
        {approval.source === "levels" && <LevelsEditor value={levels} onChange={setLevels} catalog={catalog} disabled={disabled} />}
        <p className="text-xs text-ink-3">{t("Выходы: «Согласовано», «Отклонено» и необязательный «На доработку».")}</p>
      </div>
    </Block>
  );
}

function WaitSettings({ wait, catalog, disabled, onChange }: { wait: WfWait; catalog: SetupCatalog; disabled: boolean; onChange: (w: WfWait) => void }) {
  const t = useT();
  const mode = wait.event ? "event" : wait.field ? "date" : "time";
  const dateFields = catalog.workflow.fields.filter((f) => f.type === "date").map((f) => ({ value: f.code, title: f.title }));
  return (
    <Block title="Чего ждать">
      <div className="space-y-2">
        <Pick
          label="Чего ждать"
          value={mode}
          options={[
            { value: "time", title: "Срок от входа в этап" },
            { value: "event", title: "Событие" },
            { value: "date", title: "Дата из заявки" },
          ]}
          disabled={disabled}
          onChange={(m) =>
            onChange(
              m === "event"
                ? { event: catalog.workflow.events[0]?.code ?? null }
                : m === "date"
                  ? { field: dateFields[0]?.value ?? null, offsetDays: 0 }
                  : { days: 1 },
            )
          }
        />
        {mode === "event" && (
          <Pick label="Событие" value={wait.event} options={catalog.workflow.events.map((e) => ({ value: e.code, title: e.title }))} disabled={disabled}
            onChange={(event) => onChange({ event })} />
        )}
        {mode === "time" && (
          <div className="grid grid-cols-2 gap-2">
            <Labeled label="Дней">
              <NumberInput label="Дней" value={wait.days} min={0} max={365} step={1} disabled={disabled} onChange={(days) => onChange({ ...wait, days })} />
            </Labeled>
            <Labeled label="Часов">
              <NumberInput label="Часов" value={wait.hours} min={0} max={999} step={1} disabled={disabled} onChange={(hours) => onChange({ ...wait, hours })} />
            </Labeled>
          </div>
        )}
        {mode === "date" && (
          <div className="grid grid-cols-2 gap-2">
            <Labeled label="Дата">
              <Pick label="Дата" value={wait.field} options={dateFields} disabled={disabled} onChange={(field) => onChange({ ...wait, field })} />
            </Labeled>
            <Labeled label="Сдвиг, дней" hint="Минус — раньше даты.">
              <NumberInput label="Сдвиг, дней" value={wait.offsetDays ?? 0} min={-365} max={365} step={1} disabled={disabled}
                onChange={(offsetDays) => onChange({ ...wait, offsetDays: offsetDays ?? 0 })} />
            </Labeled>
          </div>
        )}
        {mode !== "event" && (
          <Check checked={!!wait.businessDays} onChange={(businessDays) => onChange({ ...wait, businessDays })} disabled={disabled} label="Рабочие дни" />
        )}
        <p className="text-xs text-ink-3">{t("Когда событие произойдёт или срок наступит, процесс пойдёт дальше сам.")}</p>
      </div>
    </Block>
  );
}

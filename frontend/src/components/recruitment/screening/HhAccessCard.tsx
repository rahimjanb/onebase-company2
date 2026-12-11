"use client";

import { useState } from "react";
import { CheckCircle2, Loader2, MinusCircle, ShieldQuestion, XCircle } from "lucide-react";
import { button } from "@/components/ai/form";
import { Card, ErrorText, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import { when } from "@/lib/recruitment";
import { hhApi, type HhAccess } from "@/lib/recruitment-flow";

const number = (n: number | null | undefined) => (n == null ? "—" : n.toLocaleString("ru-RU"));

/**
 * HH.uz → «Доступ к базе резюме»: кнопка «Проверить доступ HH» — что купил работодатель (поиск по базе, просмотр найденных резюме), остаток
 * пакета запросов API и дневной лимит просмотров менеджера. Только бесплатные справочные методы HH — ничего не списывается.
 */
export function HhAccessCard() {
  const t = useT();
  const [a, setA] = useState<HhAccess | null>(null);
  const { busy, error, run } = useAction();

  return (
    <Card
      title="Доступ к базе резюме HH"
      actions={
        <button type="button" className={button} disabled={!!busy} onClick={() => run("access", async () => setA(await hhApi.access()))}>
          {busy ? <Loader2 className="size-4 animate-spin" /> : <ShieldQuestion className="size-4" />}
          {t("Проверить доступ HH")}
        </button>
      }
    >
      <p className="text-[13px] leading-relaxed text-ink-2">
        {t("Поиск кандидатов по базе резюме hh.uz работает только при купленной услуге доступа к базе. Проверка вызывает бесплатные справочные методы HH и ничего не списывает.")}
      </p>
      {a && (
        <div className="mt-3 space-y-3">
          <ul className="space-y-1.5 text-sm">
            <Line ok={a.canSearch} label={t("Поиск по базе резюме")} />
            <Line ok={a.canViewFound} label={t("Просмотр полных резюме, найденных поиском")} />
            <li className="flex items-start gap-2">
              {a.unlimitedApi || (a.packageLeft ?? 0) > 0 ? (
                <CheckCircle2 className="mt-0.5 size-4 shrink-0 text-ok" />
              ) : (
                <MinusCircle className="mt-0.5 size-4 shrink-0 text-ink-3" />
              )}
              <span className="text-ink">
                {t("Пакет запросов к API")}:{" "}
                <span className="text-ink-2">
                  {a.unlimitedApi
                    ? t("без ограничения (услуга «Доступ к API HH»)")
                    : a.packageLeft != null
                      ? t("осталось {n} запросов", { n: number(a.packageLeft) })
                      : t("нет активных услуг API")}
                </span>
              </span>
            </li>
          </ul>

          {a.services.length > 0 && (
            <div className="rounded-xl border border-line px-3 py-2 text-[13px]">
              <p className="mb-1 font-medium text-ink">{t("Услуги API")}</p>
              <ul className="space-y-0.5 text-ink-2">
                {a.services.map((s) => (
                  <li key={s.id}>
                    {s.typeName ?? s.typeId}
                    {s.actual != null && ` · ${t("остаток {a} из {b}", { a: number(s.actual), b: number(s.initial) })}`}
                    {s.expiresAt && ` · ${t("до {when}", { when: when(s.expiresAt) })}`}
                  </li>
                ))}
              </ul>
            </div>
          )}

          {a.limits && (
            <div className="rounded-xl border border-line px-3 py-2 text-[13px]">
              <p className="mb-1 font-medium text-ink">{t("Дневной лимит просмотров резюме менеджера")}</p>
              <p className="text-ink-2 tabular-nums">
                {t("Всего: потрачено {s} из {l}, осталось {r}", { s: number(a.limits.spend), l: number(a.limits.limit), r: number(a.limits.left) })}
              </p>
              <p className="text-ink-2 tabular-nums">
                {t("Через API: потрачено {s} из {l}, осталось {r}", { s: number(a.limits.spendApi), l: number(a.limits.limitApi), r: number(a.limits.leftApi) })}
              </p>
            </div>
          )}

          {a.access.length > 0 && (
            <details className="text-[13px]">
              <summary className="cursor-pointer text-ink-2">{t("Все группы платных методов HH ({n})", { n: a.access.length })}</summary>
              <ul className="mt-1.5 space-y-1">
                {a.access.map((g) => (
                  <Line key={g.id} ok={g.hasAccess} label={g.description} />
                ))}
              </ul>
            </details>
          )}

          {a.errors.length > 0 && (
            <ul className="space-y-0.5 text-[13px] text-warn">
              {a.errors.map((e) => (
                <li key={e}>{e}</li>
              ))}
            </ul>
          )}
          <p className="text-[12px] text-ink-3">
            {t("Проверено {when}", { when: when(a.checkedAt) })}
            {a.employerName && ` · ${a.employerName}`}
          </p>
        </div>
      )}
      <ErrorText error={error} />
    </Card>
  );
}

function Line({ ok, label }: { ok: boolean | null; label: string }) {
  const t = useT();
  return (
    <li className="flex items-start gap-2">
      {ok == null ? (
        <MinusCircle className="mt-0.5 size-4 shrink-0 text-ink-3" />
      ) : ok ? (
        <CheckCircle2 className="mt-0.5 size-4 shrink-0 text-ok" />
      ) : (
        <XCircle className="mt-0.5 size-4 shrink-0 text-bad" />
      )}
      <span className="text-ink">
        {label}: <span className={ok == null ? "text-ink-3" : ok ? "text-ok" : "text-bad"}>{ok == null ? t("не проверено") : ok ? t("есть") : t("нет")}</span>
      </span>
    </li>
  );
}

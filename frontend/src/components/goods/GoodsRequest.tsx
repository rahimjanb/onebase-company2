"use client";

import { useEffect, useState } from "react";
import { RequestForm, type RequestPrefill } from "@/components/requests/RequestForm";
import { useT } from "@/i18n/client";
import { goodsPrefill, type GoodsRequestDraft } from "@/lib/goods";
import type { RequestFormData } from "@/lib/procurement";
import type { ProcurementTypeOption } from "@/lib/procurement-process";
import { todayInTashkent } from "@/lib/tasks";

/**
 * «План закупок → Создать заявку»: черновик заявки (название, причина, позиции поставщика) переносится на «Новую заявку» через
 * sessionStorage этой вкладки (позиций может быть много — в адрес не помещаются). Черновик живёт час; старше — форма пустая.
 */
const KEY = "onebase.goods.request";
const TTL = 60 * 60 * 1000;

export function saveGoodsRequest(draft: GoodsRequestDraft) {
  try {
    sessionStorage.setItem(KEY, JSON.stringify({ ...draft, at: Date.now() }));
  } catch {
    // Хранилище недоступно (приватный режим) — заявка откроется пустой.
  }
}

function readGoodsRequest(): GoodsRequestDraft | null {
  try {
    const raw = sessionStorage.getItem(KEY);
    if (!raw) return null;
    const draft = JSON.parse(raw) as GoodsRequestDraft & { at?: number };
    if (!draft.at || Date.now() - draft.at > TTL || !Array.isArray(draft.lines)) return null;
    return draft;
  } catch {
    return null;
  }
}

/** «Новая заявка» по ссылке из плана закупок: черновик читается после загрузки страницы (sessionStorage есть только в браузере). */
export function GoodsRequestForm({ form, types }: { form: RequestFormData; types: ProcurementTypeOption[] }) {
  const t = useT();
  const [state, setState] = useState<{ ready: boolean; prefill: RequestPrefill | null }>({ ready: false, prefill: null });
  useEffect(() => {
    const draft = readGoodsRequest();
    // Черновик доступен только в браузере: читаем после загрузки и один раз перерисовываем форму с позициями.
    setState({ ready: true, prefill: draft ? goodsPrefill(draft, form, todayInTashkent()) : null });
  }, [form]);
  if (!state.ready) return <div className="h-40 animate-pulse rounded-xl bg-muted" aria-busy="true" />;
  return (
    <>
      {state.prefill && (
        <p className="mb-4 rounded-xl border border-line bg-surface px-4 py-3 text-sm text-ink-2">
          {state.prefill.items?.some((i) => !i.categoryId)
            ? t("Заявка заполнена из плана закупок: проверьте количество и выберите категорию у позиций.")
            : t("Заявка заполнена из плана закупок: проверьте позиции и количество.")}
        </p>
      )}
      <RequestForm form={form} defaultKind="Regular" prefill={state.prefill} types={types} />
    </>
  );
}

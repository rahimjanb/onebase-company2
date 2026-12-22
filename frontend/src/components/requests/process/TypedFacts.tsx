"use client";

import { useT } from "@/i18n/client";
import { stampRu } from "@/lib/procurement";
import type { RequestTyped } from "@/lib/procurement-process";

function Row({ label, children }: { label: string; children: React.ReactNode }) {
  const t = useT();
  return (
    <div className="flex items-start justify-between gap-4 py-2 text-sm">
      <dt className="shrink-0 text-ink-3">{t(label)}</dt>
      <dd className="min-w-0 text-right text-ink">{children}</dd>
    </div>
  );
}

/**
 * Сведения заявки по типу закупки (в «Сведениях» карточки): тип, клиент, оборудование клиента, поставщик, гарантия и условия оплаты
 * поставщику и клиенту — те, что закрепились при отправке (правка настроек их уже не меняет).
 */
export function TypedFacts({ typed }: { typed: RequestTyped }) {
  const t = useT();
  const terms = typed.terms;
  return (
    <>
      <Row label="Тип закупки">{typed.typeName}</Row>
      {typed.clientName && <Row label="Клиент">{typed.clientName}</Row>}
      {typed.equipmentName && <Row label="Оборудование клиента">{typed.equipmentName}</Row>}
      <Row label="Поставщик">{typed.supplierName ?? <span className="text-ink-3">{t("не выбран")}</span>}</Row>
      {typed.warranty && <Row label="Гарантия">{t("да — без предоплаты клиента")}</Row>}
      {terms ? (
        <>
          <Row label="Оплата поставщику">
            {terms.supplier ? (
              <>
                {terms.supplier.name}
                <span className="block text-xs text-ink-3">{terms.supplier.summary}</span>
              </>
            ) : (
              <span className="text-ink-3">{t("не задана")}</span>
            )}
          </Row>
          {(typed.clientId || terms.client) && (
            <Row label="Оплата клиента">
              {terms.client ? (
                <>
                  {terms.client.name}
                  <span className="block text-xs text-ink-3">{terms.client.summary}</span>
                </>
              ) : (
                <span className="text-ink-3">{t("не задана")}</span>
              )}
            </Row>
          )}
          <Row label="Условия закреплены">{stampRu(terms.takenAt)}</Row>
        </>
      ) : (
        <Row label="Условия оплаты">
          <span className="text-ink-3">{t("закрепятся при отправке")}</span>
        </Row>
      )}
    </>
  );
}

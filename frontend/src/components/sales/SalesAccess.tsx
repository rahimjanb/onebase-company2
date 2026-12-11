"use client";

import { createContext, useContext } from "react";

/**
 * Что можно пользователю в разделе «Продажи» сверх просмотра — для кнопок: выгрузки Excel (право sales.export). limited — охват не «вся
 * организация» (РМ / СВР / ТП): страницы страны ему показывают только свои регионы («Мои регионы»). Значение кладёт layout раздела из
 * /api/auth/me; по умолчанию закрыто. Кнопка без права не показывается, а сервер всё равно отвечает 403.
 */
const SalesAccessContext = createContext({ canExport: false, limited: false });

export function SalesAccessProvider({ canExport, limited = false, children }: { canExport: boolean; limited?: boolean; children: React.ReactNode }) {
  return <SalesAccessContext.Provider value={{ canExport, limited }}>{children}</SalesAccessContext.Provider>;
}

export const useSalesAccess = () => useContext(SalesAccessContext);

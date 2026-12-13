// Нижняя панель на телефоне: что стоит на месте «Продаж», если прав на продажи нет. Тест: node --test src/lib/mobile-tabs.test.mjs.

/** Раздел роли вместо «Продаж»: снабженец — «Снабжение». */
export type RoleTab = "procurement";

/**
 * Вкладка роли: есть права на продажи — null (остаются «Продажи»); иначе раздел роли («Снабжение: обработка заявок»); нет своей роли —
 * null (место займёт раздел из веера, как раньше).
 */
export function roleTab(permissions: readonly string[]): RoleTab | null {
  if (permissions.includes("sales.read")) return null;
  if (permissions.includes("procurement.manage")) return "procurement";
  return null;
}

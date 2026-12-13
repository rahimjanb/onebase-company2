import { Suspense } from "react";
import { ChevronDown } from "lucide-react";
import { LinkTelegramButton } from "@/components/telegram/LinkTelegramButton";
import { WhatsNewMenuItem } from "@/components/whats-new/WhatsNew";
import { Tr } from "@/i18n/client";
import { departmentCodes, departmentOpen } from "@/lib/navigation";
import { initials, type Me } from "@/lib/users";
import { LogoutLink } from "./AppBridge";
import { LanguageToggle } from "./LanguageToggle";
import { MobileSearch } from "./MobileSearch";
import { NotificationBell } from "./NotificationBell";
import { ModuleNav } from "./ModuleNav";
import { Logo } from "./Sidebar";
import { ThemeToggle } from "./ThemeToggle";
import { Breadcrumbs, TopbarSearch } from "./TopbarSearch";

/**
 * Верхняя панель — одна на все страницы (живёт в layout, поэтому не перерисовывается и не пропадает при переходах).
 * На компьютере (ТЗ dashboard): высота 64, название раздела, в модулях с разделами — «‹», название модуля и вкладки с «Ещё» (ModuleNav), поиск по центру,
 * справа тема, язык, уведомления, разделитель и меню пользователя с градиентным аватаром.
 * На телефоне это тёмная шапка приложения (ТЗ 1base-mobile-home): логотип и справа три круглые кнопки 40×40 — поиск, уведомления, аватар;
 * тема и язык — в «Профиле» нижней панели; кнопки разделов — второй строкой.
 * Отступ сверху — под вырез экрана и строку состояния в установленном приложении (safe area). Панель стоит над областью прокрутки.
 * Слой выше нижней панели (z-40 против z-30): уведомления и меню аватара, открытые вниз, не прячутся под неё.
 */
export function Topbar({ me, permissions }: { me: Me | null; permissions: readonly string[] | null }) {
  // Отделы в поиске — только доступные пользователю.
  const openDepartments = me && permissions ? departmentCodes.filter((code) => departmentOpen(code, permissions, me.departments)) : null;
  return (
    <div data-topbar className="relative z-40 shrink-0 bg-sidebar pt-[env(safe-area-inset-top)] text-sidebar-text lg:border-b lg:border-line lg:bg-transparent lg:pt-0 lg:text-ink-2">
      {/* На компьютере — одна строка: не помещающиеся кнопки разделов прокручиваются, а не уезжают отдельной строкой над меню. */}
      <div className="flex flex-wrap items-center gap-1 pl-[20px] pr-[16px] sm:px-6 lg:h-16 lg:flex-nowrap lg:gap-5 lg:px-8">
        <div className="flex h-[52px] items-center lg:hidden">
          <Logo />
        </div>
        <Breadcrumbs />
        <Suspense fallback={null}>
          {/* Права с признаками из /api/auth/me (departments.open, выключенные модули) — по ним вкладки разделов. */}
          <ModuleNav permissions={permissions ? [...permissions] : (me?.permissions ?? null)} userId={me?.id ?? null} salesScope={me?.salesScope ?? null} />
        </Suspense>
        <TopbarSearch />
        {/* Справа всегда у края: в разделах с кнопками в шапке (Продажи, Задачи) поиска нет, и без ml-auto блок вставал сразу за кнопками. */}
        <div className="ml-auto flex h-[52px] shrink-0 items-center gap-[6px] lg:h-16 lg:gap-1.5">
          <MobileSearch permissions={permissions} departments={openDepartments} />
          <span className="hidden lg:contents">
            <ThemeToggle />
            <LanguageToggle />
          </span>
          {me && <NotificationBell permissions={permissions} />}
          {me && (
            <>
              <span aria-hidden className="mx-1.5 hidden h-6 w-px bg-line lg:block" />
              <details className="relative lg:ml-0">
                <summary className="flex cursor-pointer list-none items-center gap-2.5 rounded-full text-left lg:rounded-lg lg:p-1 transition-colors duration-150 hover:bg-white/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent lg:rounded-[9px] lg:hover:bg-muted [&::-webkit-details-marker]:hidden">
                  <span className="grid size-[40px] place-items-center rounded-full border border-white/10 bg-white/10 text-xs font-semibold text-white lg:size-[34px] lg:border-0 lg:bg-gradient-to-br lg:from-brand-from lg:to-violet lg:font-bold">
                    {initials(me)}
                  </span>
                  {/* В модулях с вкладками (data-crowded ставит ModuleNav) — только аватар: место вкладкам. */}
                  <span data-user-name className="hidden lg:block [[data-crowded]_&]:hidden">
                    <span className="block max-w-[220px] truncate text-[13px] font-semibold leading-tight text-ink">{me.name || me.login}</span>
                    <span className="block max-w-[220px] truncate text-[11.5px] leading-tight text-ink-4">{me.roles[0] ?? me.position ?? me.login}</span>
                  </span>
                  <ChevronDown className="mr-1 hidden size-[15px] text-ink-3 lg:block" />
                </summary>
                <div className="absolute right-0 z-40 mt-2 w-56 rounded-lg border border-line bg-surface-solid p-1.5 text-ink shadow-lg">
                  <div className="px-2.5 py-2 text-xs text-ink-3">
                    <span className="block truncate text-ink-2">{me.name || me.login}</span>
                    <span className="block truncate">{me.position ?? me.roles[0] ?? me.login}</span>
                  </div>
                  <LinkTelegramButton />
                  <WhatsNewMenuItem me={me} permissions={permissions} className="flex w-full items-center gap-2 rounded-md px-2.5 py-2 text-left text-sm text-ink hover:bg-muted" />
                  {/* Обычная ссылка: /logout при загрузке удаляет сессию, заранее его загружать нельзя. */}
                  <LogoutLink href="/logout" className="block rounded-md px-2.5 py-2 text-sm text-ink hover:bg-muted">
                    <Tr>Выйти</Tr>
                  </LogoutLink>
                </div>
              </details>
            </>
          )}
        </div>
      </div>
    </div>
  );
}

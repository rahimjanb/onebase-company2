"use client";

import { useActionState } from "react";
import { useT } from "@/i18n/client";
import { login, type LoginState } from "./actions";

const field =
  "h-11 w-full rounded-lg border border-line bg-surface px-3.5 text-sm text-ink placeholder:text-ink-3 focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/20";

/**
 * Форма входа OneBase. demo — общий вход
 * тестовой системы (deploy/preview): поля уже заполнены, над ними подсказка, что данные выдуманные.
 */
export function LoginForm({
  next,
  title = "Вход",
  hint,
  demo,
}: {
  next: string;
  title?: string;
  hint?: string;
  demo?: { login: string; password: string };
}) {
  const [state, action, pending] = useActionState<LoginState, FormData>(login, {});
  const t = useT();

  return (
    <form action={action} className="rounded-xl border border-line bg-surface p-6">
      <h1 className="text-lg font-semibold text-ink">{t(title)}</h1>
      {hint && <p className="mt-1 text-sm text-ink-3">{t(hint)}</p>}
      {demo && (
        <p className="mt-3 rounded-lg bg-accent/10 px-3 py-2 text-sm text-ink-2">
          {t("Демо-версия: компания и все данные выдуманные. Логин {login}, пароль {password} — уже введены.", {
            login: demo.login,
            password: demo.password,
          })}
        </p>
      )}
      <input type="hidden" name="next" value={next} />
      <label className="mt-5 block">
        <span className="mb-1.5 block text-sm text-ink-2">{t("Логин или почта")}</span>
        <input name="login" type="text" required autoComplete="username" defaultValue={demo?.login} className={field} />
      </label>
      <label className="mt-4 block">
        <span className="mb-1.5 block text-sm text-ink-2">{t("Пароль")}</span>
        <input name="password" type="password" required autoComplete="current-password" defaultValue={demo?.password} className={field} />
      </label>
      {state.error && <p className="mt-4 rounded-lg bg-bad-soft px-3 py-2 text-sm text-bad">{t(state.error)}</p>}
      <button
        type="submit"
        disabled={pending}
        className="mt-5 h-11 w-full rounded-lg bg-accent text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-60"
      >
        {pending ? t("Входим…") : t("Войти")}
      </button>
    </form>
  );
}

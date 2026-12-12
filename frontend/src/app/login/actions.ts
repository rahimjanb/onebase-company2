"use server";

import { cookies, headers } from "next/headers";
import { redirect } from "next/navigation";
import { homeFor } from "@/lib/navigation";
import { getT } from "@/i18n/server";
import { API_URL, SESSION_COOKIE, SESSION_MAX_AGE } from "@/lib/server-api";

export type LoginState = { error?: string };

export async function login(_: LoginState, form: FormData): Promise<LoginState> {
  const t = await getT();
  const login = String(form.get("login") ?? "").trim();
  const password = String(form.get("password") ?? "");
  const fallback = "/";
  const next = String(form.get("next") ?? fallback);

  // Вход идёт с сервера Next.js — без этого API видел бы один IP на всех, и лимит попыток был бы общим на компанию.
  // X-Real-IP ставит nginx (из CF-Connecting-IP), подделать его из браузера нельзя.
  const clientIp = (await headers()).get("x-real-ip");

  let response: Response;
  try {
    response = await fetch(`${API_URL}/api/auth/login`, {
      method: "POST",
      headers: { "Content-Type": "application/json", ...(clientIp ? { "X-Forwarded-For": clientIp } : {}) },
      body: JSON.stringify({ login, password }),
      cache: "no-store",
    });
  } catch {
    return { error: t("Сервер OneBase недоступен. Попробуйте позже.") };
  }

  if (response.status === 401) return { error: t("Неверный логин или пароль.") };
  if (response.status === 429) return { error: t("Слишком много попыток. Подождите минуту.") };
  if (!response.ok) return { error: t("Ошибка входа ({status}).", { status: response.status }) };

  // Сеанс — до выхода: cookie на 400 дней (дольше браузеры не хранят), proxy продлевает её при каждом заходе.
  const { accessToken } = (await response.json()) as { accessToken: string };
  (await cookies()).set(SESSION_COOKIE, accessToken, {
    httpOnly: true,
    sameSite: "lax",
    secure: process.env.NODE_ENV === "production",
    path: "/",
    maxAge: SESSION_MAX_AGE,
  });

  // По умолчанию — главная («Обзор», у роли «Сотрудник» — «Мой день»; без общих разделов главная сама ведёт в первый доступный).
  // Ссылка на «Продажи» без доступа к ним — в первый доступный раздел вместо «нет доступа».
  let target = safePath(next, fallback);
  if (target === "/sales") {
    const me = await fetch(`${API_URL}/api/auth/me`, { headers: { Authorization: `Bearer ${accessToken}` }, cache: "no-store" })
      .then((r) => (r.ok ? (r.json() as Promise<{ permissions: string[]; home?: string }>) : null))
      .catch(() => null);
    if (me?.home === "my_day") target = "/";
    else if (me && !me.permissions.includes("sales.read")) target = homeFor(me.permissions);
  }

  redirect(target);
}

/**
 * Только путь этого сайта. «//host», «/\host» и «/<TAB>/host» браузер понял бы как другой сайт (табы и переводы строк он выбрасывает),
 * поэтому обратные слэши и управляющие символы отклоняются, а итог сверяется с разбором URL относительно условного адреса.
 */
function safePath(next: string, fallback: string): string {
  // Код 92 — обратный слэш, до 32 и 127 — управляющие символы.
  if (!next.startsWith("/") || [...next].some((c) => c.charCodeAt(0) < 32 || c.charCodeAt(0) === 127 || c.charCodeAt(0) === 92)) return fallback;
  const base = "http://onebase.invalid";
  try {
    const url = new URL(next, base);
    const path = `${url.pathname}${url.search}${url.hash}`;
    // Разбор схлопывает точки: «/.//evil.com» превращается в «//evil.com» — такой результат тоже чужой сайт.
    return url.origin === base && !path.startsWith("//") ? path : fallback;
  } catch {
    return fallback;
  }
}

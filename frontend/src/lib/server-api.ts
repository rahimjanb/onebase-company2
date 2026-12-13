import "server-only";
import { cache } from "react";
import { cookies } from "next/headers";
import { getLang, getT } from "@/i18n/server";
import { redirect } from "next/navigation";

/** Своё имя cookie: на localhost cookie общие для всех портов, и с «onebase_token» сессии company2 и OneBase №1 затирали бы друг друга. */
export const SESSION_COOKIE = "company2_token";
/**
 * Срок cookie сессии — 400 дней: дольше браузеры не хранят. Сеанс длится до выхода: proxy продлевает cookie при каждом заходе,
 * а токен внутри живёт 10 лет и закрывается на сервере выходом (как SESSION_MAX_AGE в proxy.ts).
 */
export const SESSION_MAX_AGE = 400 * 24 * 60 * 60;
export const API_URL = process.env.API_INTERNAL_URL ?? "http://localhost:5180"; // API company2 (5080 — OneBase №1)

export class ApiRequestError extends Error {
  constructor(
    public readonly status: number,
    message: string,
  ) {
    super(message);
  }
}

/** Запрос к backend с сервера Next.js. Без сессии или при 401 — на страницу входа. */
export async function apiGet<T>(path: string, returnTo = "/sales"): Promise<T> {
  const token = (await cookies()).get(SESSION_COOKIE)?.value;
  if (!token) redirect(`/login?next=${encodeURIComponent(returnTo)}`);

  const response = await fetch(`${API_URL}${path}`, {
    headers: { Authorization: `Bearer ${token}`, "Accept-Language": await getLang() },
    cache: "no-store",
  });

  if (response.status === 401) redirect(`/login?next=${encodeURIComponent(returnTo)}`);
  if (response.status === 403) redirect(`/no-access?from=${encodeURIComponent(returnTo)}`);
  if (!response.ok) {
    const text = await response.text();
    throw new ApiRequestError(response.status, text || (await getT())("Сервер OneBase ответил HTTP {status}", { status: response.status }));
  }
  return (await response.json()) as T;
}

/** То же, но 404 превращает в null (страница покажет notFound). */
export async function apiGetOrNull<T>(path: string, returnTo?: string): Promise<T | null> {
  try {
    return await apiGet<T>(path, returnTo);
  } catch (error) {
    if (error instanceof ApiRequestError && error.status === 404) return null;
    throw error;
  }
}

/**
 * Данные о текущей сессии для общего layout и страниц. Нет cookie — null (proxy уже отправил бы на вход).
 * 401 — токен недействителен или пользователь отключён: выход с очисткой cookie и страница входа.
 * API недоступен — null, без выхода: сессия может быть в порядке.
 * Обёрнуто в React cache: layout и страница в одном запросе получают один ответ, а не два похода к API.
 */
export const apiSession = cache(async <T>(path: string): Promise<T | null> => {
  const token = (await cookies()).get(SESSION_COOKIE)?.value;
  if (!token) return null;
  let response: Response;
  try {
    response = await fetch(`${API_URL}${path}`, { headers: { Authorization: `Bearer ${token}`, "Accept-Language": await getLang() }, cache: "no-store" });
  } catch {
    return null;
  }
  if (response.status === 401) redirect("/logout");
  return response.ok ? ((await response.json()) as T) : null;
});

/** Запрос для необязательного блока страницы: нет сессии, прав или ответа — null, без перехода на вход или «нет доступа». */
export async function apiTry<T>(path: string): Promise<T | null> {
  const token = (await cookies()).get(SESSION_COOKIE)?.value;
  if (!token) return null;
  try {
    const response = await fetch(`${API_URL}${path}`, { headers: { Authorization: `Bearer ${token}`, "Accept-Language": await getLang() }, cache: "no-store" });
    return response.ok ? ((await response.json()) as T) : null;
  } catch {
    return null;
  }
}

/**
 * Запрос для карточки, которая отличает «нет доступа» от сбоя: нет сессии, 401 или 403 — forbidden (карточка без числа), сеть или другой
 * ответ — error (карточка «Не удалось загрузить» и «Повторить»).
 */
export async function apiOutcome<T>(path: string): Promise<{ state: "ok"; data: T } | { state: "forbidden" } | { state: "error" }> {
  const token = (await cookies()).get(SESSION_COOKIE)?.value;
  if (!token) return { state: "forbidden" };
  try {
    const response = await fetch(`${API_URL}${path}`, { headers: { Authorization: `Bearer ${token}`, "Accept-Language": await getLang() }, cache: "no-store" });
    if (response.status === 401 || response.status === 403) return { state: "forbidden" };
    return response.ok ? { state: "ok", data: (await response.json()) as T } : { state: "error" };
  } catch {
    return { state: "error" };
  }
}

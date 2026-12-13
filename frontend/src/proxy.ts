import { NextResponse, type NextRequest } from "next/server";

/** Имя cookie сессии — как SESSION_COOKIE в lib/server-api.ts (proxy не должен тянуть серверные модули). */
const SESSION_COOKIE = "company2_token";
/** Срок cookie сессии — как SESSION_MAX_AGE в lib/server-api.ts: 400 дней, дольше браузеры не хранят. */
const SESSION_MAX_AGE = 400 * 24 * 60 * 60;

/** Страницы, открытые без входа. */
const PUBLIC_PATHS = ["/login", "/logout"];

/**
 * Без сессии — сразу на вход, с возвратом на запрошенную страницу. Иначе страницы, которые не запрашивают данные
 * (например, главная), открывались бы без входа. Недействительную сессию (401 от API) обрабатывает layout приложения.
 *
 * Сеанс длится до выхода: при каждом заходе cookie сессии продлевается ещё на 400 дней (токен внутри живёт 10 лет, закрывается выходом).
 */
export function proxy(request: NextRequest) {
  return extendSession(request, route(request));
}

function route(request: NextRequest) {
  const { pathname, search } = request.nextUrl;
  const isPublic = PUBLIC_PATHS.some((p) => pathname === p || pathname.startsWith(`${p}/`));
  if (!isPublic && !request.cookies.get(SESSION_COOKIE)?.value) {
    // Домен — из X-Forwarded-Host/Host, а не request.url: за nginx тот указывает на внутренний адрес сервера. Proxy требует абсолютный адрес.
    const host = (request.headers.get("x-forwarded-host") ?? request.headers.get("host"))?.split(",")[0].trim();
    const proto = request.headers.get("x-forwarded-proto")?.split(",")[0].trim() ?? request.nextUrl.protocol.replace(":", "");
    const login = new URL("/login", host ? `${proto}://${host}` : request.url);
    login.searchParams.set("next", pathname + search);
    return NextResponse.redirect(login);
  }

  return NextResponse.next();
}

/** Продлевает cookie сессии на страницах приложения (не на входе и выходе: выход её удаляет). */
function extendSession(request: NextRequest, response: NextResponse) {
  const token = request.cookies.get(SESSION_COOKIE)?.value;
  const { pathname } = request.nextUrl;
  if (token && !PUBLIC_PATHS.some((p) => pathname === p || pathname.startsWith(`${p}/`))) {
    response.cookies.set(SESSION_COOKIE, token, {
      httpOnly: true,
      sameSite: "lax",
      secure: process.env.NODE_ENV === "production",
      path: "/",
      maxAge: SESSION_MAX_AGE,
    });
  }

  return response;
}

export const config = {
  // Кроме статики, картинок, /bff (прокси к API сам отвечает 401 без сессии) и файлов веб-приложения:
  // манифест, service worker, офлайн-страницу и иконки браузер запрашивает без входа — иначе установка не работает.
  matcher: [
    "/((?!_next/static|_next/image|bff/|favicon.ico|robots.txt|manifest.webmanifest|sw.js|offline.html|icons/|brand/|.*\\.(?:png|jpg|jpeg|gif|svg|ico|webp|txt|woff2?|css|js|map|wasm)$).*)",
  ],
};

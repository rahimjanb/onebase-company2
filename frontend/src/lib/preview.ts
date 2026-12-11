import "server-only";

/**
 * Тестовая система для показа клиентам (deploy/preview, test.example.com): те же образы, что у рабочего OneBase, поэтому признак —
 * переменная окружения сайта при запуске (PREVIEW=true), а не сборки. Даёт метку «preview» у логотипа (атрибут data-preview
 * на <html>, стили в globals.css), демо-вход на странице входа и убирает плашку «Копия для проверки» (API там в режиме изоляции).
 */
export function isPreview(): boolean {
  return process.env.PREVIEW?.trim().toLowerCase() === "true";
}

/** Общий демо-вход тестовой системы: показывается на странице входа. Вне тестовой системы — null. */
export function previewLogin(): { login: string; password: string } | null {
  if (!isPreview()) return null;
  const login = process.env.PREVIEW_LOGIN?.trim();
  const password = process.env.PREVIEW_PASSWORD;
  return login && password ? { login, password } : null;
}

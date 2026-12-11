// Service worker OneBase: офлайн-заглушка для переходов — данные не кэшируются, приложение всегда показывает свежие цифры.
// v7: удаляет кэши прежних версий (в том числе кэш полевых продаж) при активации.
const CACHE = "onebase-offline-v7";
const OFFLINE_URL = "/offline.html";
// Офлайн-страница и её иконка: без сети отдаются из кэша (иначе на «Нет соединения» пропадает логотип).
const PRECACHE = [OFFLINE_URL, "/icons/icon-192.png"];

self.addEventListener("install", (event) => {
  event.waitUntil(
    caches
      .open(CACHE)
      .then((cache) => cache.addAll(PRECACHE))
      .then(() => self.skipWaiting()),
  );
});

self.addEventListener("activate", (event) => {
  event.waitUntil(
    caches
      .keys()
      .then((keys) => Promise.all(keys.filter((key) => key !== CACHE).map((key) => caches.delete(key))))
      .then(() => self.clients.claim()),
  );
});

self.addEventListener("fetch", (event) => {
  const request = event.request;
  if (request.method !== "GET") return;
  const url = new URL(request.url);

  if (request.mode === "navigate") {
    // Переход: сеть, а если её нет — страница «Нет соединения». Перенаправления браузер выполняет сам.
    event.respondWith(fetch(request).catch(() => caches.match(OFFLINE_URL)));
    return;
  }

  if (url.origin === self.location.origin && PRECACHE.includes(url.pathname)) {
    event.respondWith(fetch(request).catch(() => caches.match(url.pathname)));
  }
});

// ── Push-уведомления (Web Push) ──

/** Уведомление показываем всегда: без него Safari отзывает разрешение, а Chrome показывает своё «сайт обновлён в фоне». */
self.addEventListener("push", (event) => {
  let data = {};
  try {
    data = event.data ? event.data.json() : {};
  } catch {
    try {
      data = { notification: { body: event.data.text() } };
    } catch {
      data = {};
    }
  }
  const n = data.notification || data;
  const url = typeof n.navigate === "string" && n.navigate ? n.navigate : "/";
  const icon = "/icons/icon-192.png";
  event.waitUntil(
    (async () => {
      await self.registration.showNotification(n.title || "OneBase", {
        body: n.body || "",
        icon,
        badge: icon,
        tag: n.tag || undefined,
        lang: "ru",
        data: { url },
      });
      // Открытые окна перечитывают данные: новая задача сразу появляется в списке и в колокольчике.
      const windows = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
      for (const w of windows) w.postMessage({ type: "push-received" });
    })(),
  );
});

/** Страница приложения отвечает, что перейдёт сама (AppBridge); нет ответа — у окна нет оболочки (вход, офлайн, ошибка). */
function askToNavigate(client, url) {
  return new Promise((resolve) => {
    const channel = new MessageChannel();
    const timer = setTimeout(() => resolve(false), 1000);
    channel.port1.onmessage = () => {
      clearTimeout(timer);
      resolve(true);
    };
    client.postMessage({ type: "navigate", url }, [channel.port2]);
  });
}

/** Нажали на уведомление: открыть нужную страницу в уже открытом окне приложения, иначе — новое окно. */
self.addEventListener("notificationclick", (event) => {
  event.notification.close();
  const target = new URL((event.notification.data && event.notification.data.url) || "/", self.location.origin);
  event.waitUntil(
    (async () => {
      // Страница другого сайта — новым окном: окна чужого сайта worker не видит.
      if (target.origin !== self.location.origin) {
        await self.clients.openWindow(target.href);
        return;
      }
      // Только окна под этим worker — их можно перевести на другую страницу. Право открыть окно даётся на одно действие,
      // и focus его расходует, поэтому без подходящего окна сразу открываем новое.
      const windows = await self.clients.matchAll({ type: "window" });
      const client = windows.find((w) => w.focused) || windows.find((w) => w.visibilityState === "visible") || windows[0];
      if (!client) {
        await self.clients.openWindow(target.href);
        return;
      }
      await client.focus().catch(() => undefined);
      // Переход внутри приложения: Next.js загрузит только данные. Окно без оболочки не ответит — переводим его само.
      if (await askToNavigate(client, target.pathname + target.search)) return;
      await client.navigate(target.href).catch(() => undefined);
    })(),
  );
});

function urlBase64ToBytes(base64) {
  const padded = (base64 + "=".repeat((4 - (base64.length % 4)) % 4)).replace(/-/g, "+").replace(/_/g, "/");
  const raw = atob(padded);
  return Uint8Array.from(raw, (c) => c.charCodeAt(0));
}

/** Браузер сменил подписку сам — подписываемся заново и сохраняем за вошедшим пользователем (cookie сессии). */
self.addEventListener("pushsubscriptionchange", (event) => {
  event.waitUntil(
    (async () => {
      try {
        const keyResponse = await fetch("/bff/api/push/key");
        if (!keyResponse.ok) return;
        const { publicKey } = await keyResponse.json();
        const subscription = await self.registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: urlBase64ToBytes(publicKey) });
        const json = subscription.toJSON();
        await fetch("/bff/api/push/subscriptions", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ endpoint: json.endpoint, keys: json.keys, origin: self.location.origin }),
        });
      } catch {
        // при следующем запуске приложение проверит подписку само
      }
    })(),
  );
});

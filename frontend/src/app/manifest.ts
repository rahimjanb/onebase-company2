import type { MetadataRoute } from "next";

/**
 * Манифест веб-приложения: по нему Chrome, Edge, Firefox на Android и Safari на iOS предлагают
 * установить приложение на рабочий стол и открывают его без адресной строки. Отдаётся как /manifest.webmanifest.
 */
export default function manifest(): MetadataRoute.Manifest {
  return {
    id: "/",
    name: "OneBase",
    short_name: "OneBase",
    description: "Корпоративная платформа с AI-сотрудниками",
    lang: "ru",
    start_url: "/",
    scope: "/",
    display: "standalone",
    orientation: "any",
    // Экран запуска установленного приложения (Android, Chrome на компьютере) — цвета заставки 1Base, которая идёт следом (Splash):
    // без белой вспышки между нажатием на значок и анимацией. Значок на нём — тот же тёмно-синий квадрат, он сливается с фоном.
    // theme_color — строка состояния на этом экране; когда страница загрузилась, цвет задаёт её <meta name="theme-color">.
    background_color: "#001042",
    theme_color: "#001042",
    categories: ["business", "productivity"],
    icons: [
      { src: "/icons/icon-192.png", sizes: "192x192", type: "image/png" },
      { src: "/icons/icon-512.png", sizes: "512x512", type: "image/png" },
      { src: "/icons/icon-maskable-512.png", sizes: "512x512", type: "image/png", purpose: "maskable" },
    ],
  };
}

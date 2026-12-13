# AUDIT.md — аудит исходного OneBase перед созданием onebase-company2

Дата аудита: 2026-12-12.
Исходник: `https://github.com/rahimjanb/OneBase.git`, ветка `main`, коммит `68a4e31` (2026-12-11), 223 коммита, ветки `main` и `macbook-pro`.
Рабочая копия аудита: `/Users/mac/onebase-company2` (свежий клон; исходный репозиторий и локальная папка первого OneBase не изменялись).

Термины: **OneBase №1** — существующий экземпляр (репозиторий, сервер, домен `1base.uz`, база). **company2** — новый независимый экземпляр.

После аудита из company2 удалён блок HR целиком: сотрудники и оргструктура, табель и явка, подбор персонала (вакансии, кандидаты, канбан,
отбор, собеседования, AI-агент подбора, Telegram-бот HR) и поиск резюме (миграция `Company2_RemoveHr`, раздел 11). Строки о нём из этого
аудита убраны; итоговые числа (контроллеры, права, роли, таблицы, миграции, службы) остались числами исходника.

---

## 0. Итог в пяти пунктах

1. **Технически проект переносится целиком.** .NET 10 + Next.js 16 + PostgreSQL 16 + Redis + Qdrant + MinIO + nginx + Cloudflare Tunnel, всё в Docker Compose. Базовая сборка и тесты исходника проходят (раздел 9).
2. **Код и данные глубоко завязаны на бизнес первой компании**: продажи из Linko SFA, полевые продажи «Sales Base» (`sales.1base.uz`), промо-акции и «батлы» бренда первой компании, 1С Таджикистан, 1С VENKON, категории товаров, дилеры, часовой пояс Ташкента и валюта «сум». Переписывать это сейчас не нужно, но **отключить по умолчанию и убрать данные** — обязательно.
3. **Миграции и конфигурация вставляют данные первой компании в чистую базу**: промо-программу, дилеров с именами, оргструктуру с именами сотрудников, регионы Таджикистана, около 500 фото товаров, списки дилеров, кодов товаров и торговых точек в `appsettings.json`.
4. **Реальных секретов в репозитории и в истории git нет** (найдены только тестовые фикстуры). Ключ шифрования секретов хранится в самой БД, поэтому у чистой базы company2 он будет свой.
5. **Главные риски изоляции:** имя Docker-проекта `onebase` (общие тома с локальным OneBase №1), фоновая служба с жёстко прописанным внешним IP, значения по умолчанию с доменами `*.1base.uz`, и **публичный** исходный репозиторий.

---

## 1. Backend

| Параметр | Значение |
|---|---|
| Платформа | .NET 10 (`net10.0`, `Directory.Build.props`), C# latest, Nullable, ImplicitUsings |
| Решение | `backend/OneBase.slnx`: 7 проектов + 4 тестовых (xUnit) |
| Проекты | `OneBase.Domain`, `OneBase.Application`, `OneBase.AI`, `OneBase.Infrastructure`, `OneBase.Api`, `OneBase.Finance.Integration.Contracts`, `OneBase.Finance.Integration.Worker` (отдельный контейнер службы 1С) |
| Архитектура | Слои Domain → Application → Infrastructure / AI → Api. DI собирается в `Infrastructure/DependencyInjection.cs` и `AI/DependencyInjection.cs` |
| Ключевые пакеты | Npgsql EF Core 10, StackExchange.Redis, Minio 7, Qdrant.Client 1.19, WTelegramClient (MTProto), Lib.Net.Http.WebPush, DataProtection.EntityFrameworkCore, ClosedXML, QuestPDF, PdfPig, SkiaSharp, Anthropic SDK |
| API | 72 файла контроллеров (68 `[ApiController]`). Группы: `auth`, `me`, `users`, `sales/*`, `field/*`, `procurement`, `production`, `quality`, `finance`, `integrations/*`, `internal/onec`, `settings/*`, `telegram/*`, `ai/*`, `agents`, `analytik/*`, `data-manager`, `files`, `work`, `calendar`, `push`, `logs`, `audit`, `recovery`, `twin` (`production` и `twin` в company2 позже удалены). WebDAV — `/dav` или заголовок `X-Dav-Root` |
| Авторизация | JWT HS256 (`Jwt:SigningKey` ≥ 32 символов, иначе API не стартует). Токен несёт `sid` сеанса `UserSessions` и живёт 10 лет (`SessionDays=3650`). Сеанс и права перепроверяются на каждом запросе (кэш 1 мин). Пароли — `PasswordHasher<User>` (PBKDF2) |
| Права и роли | 38 кодов прав (`Application/Security/Permissions.cs`), 20 системных ролей (`SystemRoles.cs`), политика `[HasPermission]` → `perm:<код>`. Роли создаются при старте |
| Лимиты | вход — 10/мин на IP; AI — 20/мин на пользователя; голос — 60/мин |
| Миграции | EF Core, применяются при старте API (`Database:MigrateOnStartup=true`), затем `DbSeeder` и `AiSeeder` |
| Фоновые задачи | 25 `BackgroundService` в API + служба 1С. Без Hangfire и Quartz (таблица ниже) |
| Логи и мониторинг | Консоль + собственный журнал ошибок в БД (`SystemLogs`, маскирование секретов, 90 дней, «Настройки → Журнал»). `/health` проверяет **только PostgreSQL**. `/api/recovery/check` проверяет миграции, расшифровку секретов и ссылки на файлы. Метрик (Prometheus и т. п.) нет |
| Шифрование секретов | ASP.NET DataProtection, ключи — в таблице `public."DataProtectionKeys"` **той же базы** (`PersistKeysToDbContext`). Чистая база создаёт новые ключи |

### Фоновые службы, которые выходят наружу

| Служба | Что делает | Включена по умолчанию? |
|---|---|---|
| `LinkoSyncWorker` | Синхронизация Linko SFA каждые 30 мин | **Да** (`Sales:Sync:Enabled=true`); ждёт токен Linko |
| `TajikSyncWorker` | API дилера 1С Таджикистан | **Да** (`TajikSales:WorkerEnabled=true`, в БД `Enabled` по умолчанию `true`). **Адрес зашит в код: `http://62.60.x.x`**. Начнёт ходить туда, как только задан токен |
| `DataSourceSyncWorker`, `StockSheetImportWorker` | Google Sheets | Только для настроенных источников |
| Telegram (5 служб, 13 автоотчётов) | MTProto-аккаунты, рассылки, AI-ответы | `Telegram:Enabled=true` в коде; работают только с подключёнными аккаунтами |
| `AnalytikWorker`, `ProactiveAnalysisWorker`, `DailyPlanWorker` | AI-аналитика | Да, платные вызовы начнутся сразу после ввода ключа AI |
| `SalesProductPhotoSeedWorker` | Загружает фото товаров **первой компании** из `SeedData` в MinIO | **Да** (`Sales:ProductPhotos:SeedOnStart=true`) |
| `PushSender`, `FieldWorker`, `WorkTaskReminderWorker` | Web Push, напоминания | Да |
| 1С `SyncWorker` (отдельный контейнер) | 1С:Бухгалтерия → OneBase | Нет (профиль `onec`, `OneC__Enabled=false`) |

Режим `Recovery__Isolated=true` (используется в `deploy/preview`) снимает почти все эти службы и блокирует любые исходящие HTTP-запросы, Telegram и платный AI. На MinIO, Qdrant, Redis и контейнер 1С он не действует.

---

## 2. Frontend

| Параметр | Значение |
|---|---|
| Версии | Next.js 16.3.6 (App Router, `output: "standalone"`), React 19.3, TypeScript 5.9 (strict), Tailwind CSS 4.3 |
| Страницы | ~250 страниц в `src/app/(app)`. Отдельная оболочка «Sales Base» — `src/app/(field)` и `(field-auth)` |
| Админ-панель | **Отдельного приложения нет.** Администрирование — раздел `/settings/*` в том же приложении, карточки показываются по правам (`users.manage`, `integrations.manage`, `ai.settings.manage`…) |
| Авторизация | Server action логина → API → httpOnly-cookie `onebase_token` (400 дней). `src/proxy.ts` продлевает cookie и редиректит на `/login`. Браузер ходит в API только через BFF `/bff/api/*`: токен не попадает в JavaScript |
| API-клиент | `src/lib/server-api.ts` (серверные компоненты), `src/lib/bff.ts` (клиентские), `src/lib/field/api.ts` (Sales Base). `src/lib/api.ts` нигде не используется |
| Переменные окружения | Только runtime: `API_INTERNAL_URL`, `FIELD_HOST` (по умолчанию `sales.1base.uz`), `PUBLIC_HOST`, `PREVIEW*`. `NEXT_PUBLIC_*` нет, поэтому один образ подходит для любого домена |
| Адаптивность | Сильная: тысячи брейкпоинтов Tailwind, Sidebar на десктопе и нижняя навигация на телефоне (`MobileNav`), отдельный мобильный главный экран, PWA (manifest, service worker, 44 splash-экрана iOS), safe-area |
| i18n | Русский (основной) + узбекский (латиница, кириллица генерируется). Около 20 тыс. строк словарей |
| Бренд | «OneBase» в метаданных, manifest, логотипе (`public/brand/logo-light.png` — «1Base»), `offline.html`, push. «Что нового в 1Base» — `WhatsNew.tsx` |
| Линт и тесты | **ESLint не настроен, скрипта `npm run lint` нет** (в коде 72 устаревших комментария `eslint-disable`). Есть `npm run typecheck` (tsc) и `npm test` (`node --test`, 305 тестов). Файл `src/lib/sales/assortment-view.test.mjs` не попадает в маску тестов |

Видимые пользователю строки первой компании, зашитые в интерфейс (главное): «VENKON GROUP» в настройках 1С; `sales.1base.uz` и `files.1base.uz` в подсказках; бренды «Twizos», «Могул», «Yamelly» в разделах «Батл», «Акции», «Что нового»; категории товаров; «Филиал «Завод»»; «1С Таджикистан»; города и регионы Узбекистана в примерах; геометрия территории фабрики в `lib/twin-site.ts` (удалена вместе с цифровым двойником); «Время (Ташкент)».

**Связи веб-приложения с Flutter нет**: нет ссылок на магазины приложений, deep links и `/api/mobile`.

---

## 3. База данных

| Параметр | Значение |
|---|---|
| СУБД | PostgreSQL 16 (`postgres:16-alpine`), EF Core 10.0.12 |
| Объём схемы | ~309 таблиц в 17 схемах (четыре из них — HR, подбора, `production` и `twin`, 74 таблицы — в company2 удалены): `procurement` 40, `linko` 26, `telegram` 25, `ai` 24, `public` 23, `sales` 20, `onec` 20, `analytik` 18, `production` 16, `work` 14, `field` 13, `incentive` 6, `tajik` 5, `twin` 2, `battle` 1 |
| Индексы и связи | 592 индекса (155 уникальных), 278 внешних ключей |
| Миграции | 134 миграции (`Infrastructure/Persistence/Migrations`, 53 МБ), первая — `20260928155851_InitialCreate`, последняя на момент аудита — от 2026-12-11 |
| Сид (`DbSeeder`) | 6 отделов, 20 ролей с правами, гранты агентов, справочники закупок (категории и единицы), цели продаж, первый администратор из `Seed:AdminEmail` / `Seed:AdminPassword`. `AiSeeder` — агенты и модели AI. **Всё это нейтрально и переносимо** |
| Резервные копии | `deploy/backup.sh` — `pg_dump` + 14 копий. `deploy/onebase-backup.sh` (Python `deploy/dr/onebase_dr`) — полная зашифрованная копия (age): БД, все объекты MinIO, снапшоты Qdrant, `.env`, compose, git bundle. **Хранит только в локальной папке `~/onebase-backups`, выгрузки во внешнее хранилище нет** |

### Миграции, которые вставляют данные первой компании

| Миграция | Что вставляет |
|---|---|
| `20261105170717_Incentive1_Programs` | Промо-программа `twizos-2026q4` (бренд первой компании, призы, пороги) |
| `20261111233541_Incentive3_NovemberPromos`, `20261124213651_Incentive5_RouteGoalsV2` | Обновления этой программы (акции, цели на маршрут) |
| `20261126073255_Incentive6_SleepingAppendix1` | Список «спящих» торговых точек (ID Linko) для этой программы |
| `20261204115300_Sales_DealerSchedules` | Расписания дилеров: имена дилеров, города, машины |
| `20261207154244_Hr_OrgStructure` | Штатное расписание коммерческого блока **с именами сотрудников** (в company2 миграция без данных, а таблица удалена вместе с HR) |
| `20261126141612_TajikSales` | Регионы Таджикистана |
| `20261024201813_ReportDailyPlansAndHolidays` | Праздники Узбекистана на 2026 год (нейтрально, если company2 в Узбекистане) |
| `20261022225330_SwitchAiToClaude` и др. | Модели AI, права ролей — нейтрально |

---

## 4. Инфраструктура

| Компонент | Как сейчас |
|---|---|
| Docker Compose | `docker-compose.yml`, **`name: onebase`**. Сервисы: `postgres`, `redis`, `qdrant` (по digest, v1.19.1), `minio` (`pgsty/minio` по digest), `api`, `web`, `nginx` (1.27-alpine), `onec-worker` (профиль `onec`), `cloudflared` (профиль `tunnel`, образ `:latest`). Тома: `postgres-data`, `redis-data`, `qdrant-data`, `minio-data`. Сеть — по умолчанию |
| Порты | Наружу ничего: БД, Redis, Qdrant, MinIO и nginx привязаны к `127.0.0.1` (5432, 6379, 6333/6334, 9000/9001, 8080) |
| Nginx | Один шаблон `infra/nginx/nginx.conf`, три сайта на разных портах: `:80` — OneBase (`PUBLIC_HOST`), `:81` — Sales Base (`FIELD_HOST`), `:82` — WebDAV «Файлы отделов» (`FILE_STORAGE_DOMAIN`). Сайты различаются по порту, а не по `server_name`, потому что cloudflared подменяет Host. `/api/internal/` закрыт снаружи |
| Cloudflare Tunnel | Контейнер `cloudflared` с `TUNNEL_TOKEN`. Маршруты Public hostname → `nginx:80/81/82` настраиваются в панели Cloudflare. HTTPS завершается в Cloudflare |
| Тестовый стенд | `deploy/preview` — отдельный проект `onebase-preview` с изолированной сетью и `Recovery__Isolated=true` (удачный образец изоляции) |
| Скрипты | `setup-env.sh` (генерирует `.env`, не перезаписывает существующий), `update.sh` (`git pull` + сборка), `reset-admin.sh`, `restore-db.sh` (только в пустую базу), `restore-linko.sh`, `backup.sh`, `onebase-backup.sh` |
| CI/CD | **Нет** (нет `.github`, GitLab CI и т. п.). Выкладка вручную: `deploy/update.sh` на сервере |
| Мониторинг | Нет (только `/health` и журнал в БД) |
| Redis / Qdrant / MinIO | Имена внутри (`onebase:*` в Redis, коллекция `onebase_knowledge`, бакет `onebase-files`) изолированы отдельными контейнерами; на отдельном сервере не конфликтуют |

---

## 5. Зависимости от первой компании

### Домены
- `sales.1base.uz` — значение по умолчанию `FIELD_HOST` в `docker-compose.yml` (web и nginx) и `frontend/src/lib/field/host.ts`.
- `https://1base.uz` — запасной subject VAPID: `backend/src/OneBase.Infrastructure/Push/PushServices.cs:82`.
- `test.1base.uz` — `deploy/preview/preview.sh`, `deploy/preview/docker-compose.yml`.
- `files.1base.uz`, `sales.1base.uz` — подсказки в интерфейсе (`TeamManager.tsx:319`, `WindowsConnect.tsx:147-153`, `i18n/uz/field.ts`) и десятки комментариев в C#.
- `deploy/setup-env.sh` — пример «1base.uz» в вопросе о домене.
- `LINKO_BASE_URL=https://sfademo.linko.uz` в `.env.example` (демо-сервер поставщика Linko).

### IP-адреса
- `62.60.x.x` — **значение по умолчанию в коде** (`Infrastructure/Tajik/TajikApiClient.cs:14`) и подсказки в интерфейсе.
- `192.168.9.x` (1С), `192.168.9.y` (сервер OneBase №1) — подсказки, комментарии, тесты, документация.
- IP production-сервера первой компании в скриптах деплоя не зашит.

### Ключи и секреты
- В рабочем дереве и во всей истории git реальных ключей не найдено. Найдены только тестовые фикстуры: `AKIAIOSFODNN7EXAMPLE`, `sk-proj-SECRETSECRETSECRET1234`, тестовый PEM.
- Все рабочие секреты первой компании хранятся в её `.env` на сервере и **зашифрованными в её БД** (ключи AI, токены Linko, Telegram, Google SA, VAPID). **Дамп её БД переносить нельзя**: вместе с ним переедут и ключи, и все секреты.
- `mobile/ios/Runner.xcodeproj` — Apple Team ID `(скрыт)` (удаляется вместе с Flutter).

### Данные и бизнес-конфигурация
- `backend/src/OneBase.Api/appsettings.json` → `Sales`: филиалы «Завод», «К К Мерч»; ID торговых точек Linko; ~60 кодов топ-товаров и ~60 снятых; **16 имён дилеров** (`CashbackDealers`); регионы.
- `backend/src/OneBase.Api/SeedData/product-photos` — 508 фото товаров первой компании (14 МБ), загружаются в MinIO при старте.
- Миграции с данными (раздел 3).
- `SalesOptions.cs`, `BattleOptions.cs`, Incentive-модуль: бренды, категории, призы в сумах. Слово «Twizos» встречается в 94 файлах C# (в том числе в названиях enum).
- AI-промпты: «система продаж кондитерской компании (Узбекистан…)» (`AI/DataSources/SheetMappingAdvisor.cs`), примеры категорий в описаниях инструментов, словарь продуктов в `AI/Voice/VoiceService.cs`.
- Часовой пояс Ташкента (UTC+5) зашит примерно в 280 местах. «сум» — примерно в 71 генераторе отчётов.

### Документация
- 97 файлов в корне (`ONEBASE_*_AUDIT/REPORT.md`, `IMPLEMENTATION_PLAN_*.md`) — история внедрения у первой компании. 53 из них содержат её данные: имена сотрудников и агентов с показателями, ТЗ, внутренние IP.
- `docs/`: переиспользуемые без правок — `agents.md`, `ai-model-routing.md`, `analytik-intelligence.md`, `analytik-statistics.md`, `tasks.md`, `users.md`, `i18n.md`, `disaster-recovery.md`, `guide/user-rights.md`. С правкой доменов — `deploy.md`, `preview.md`, `department-files.md`. Специфичные для первой компании — `sales-linko.md`, `data-sources.md`, `incentive.md`, `battle.md`, `sales-base.md`, `ai-data-manager.md`, `ai-data-map.md`, `ai.md`, `analytik*.md`, `procurement-materials.md`, `finance.md`, `integrations/*`, `guide/*` (скриншоты с данными), `whats-new.md`.

---

## 6. Flutter (будет исключён)

- `mobile/` — 266 файлов, 4,4 МБ: пакет `onebase_mobile`, `applicationId` и bundle id `uz.onebase.mobile`, Apple Team ID первой компании. Firebase и FCM нет.
- `docs/mobile/` — 6 файлов.
- **Backend не содержит эндпоинтов только для мобильного приложения**: приложение использует общий `/api/*`. Push в backend — это Web Push для PWA, он остаётся.
- Удаление `mobile/` и `docs/mobile/` не ломает ни backend, ни frontend, ни Docker (проверено поиском ссылок; контексты сборки — `./backend` и `./frontend`). Нужна только мелкая правка двух упоминаний в `docs/whats-new.md` и `docs/sales-linko.md`.

---

## 7. Что переносится, что настраивается, что исключается

### Переносится без изменений
- Весь код backend (7 проектов) и тесты; архитектура слоёв, авторизация, права, роли, аудит, AI Gateway, Tool Registry, Human Approval, RAG.
- Весь код frontend: оболочка, адаптивная вёрстка, PWA, i18n, BFF.
- Схема БД и все миграции (как цепочка), `DbSeeder` и `AiSeeder`.
- Dockerfile backend и frontend, шаблон nginx (с параметризацией доменов), скрипты `reset-admin.sh`, `restore-db.sh`, `backup.sh` и инструмент DR `deploy/dr`.

### Требует отдельной настройки
- Имя Docker-проекта, тома, сети, контейнеры — с префиксом `company2`.
- Все секреты: `POSTGRES_PASSWORD`, `REDIS_PASSWORD`, `MINIO_ROOT_PASSWORD`, `JWT_SIGNING_KEY`, первый администратор, токен Cloudflare Tunnel, `Recovery__CheckToken`, ключ службы 1С. Ключи DataProtection и VAPID создадутся в чистой базе сами.
- Домены: `APP_DOMAIN` (основной сайт и веб-приложение), `ADMIN_DOMAIN`, `API_DOMAIN`, `STORAGE_DOMAIN` (WebDAV), `Push__Subject`.
- Интеграции (AI, Telegram, Google, Linko, 1С) — только через интерфейс и `.env` company2, со своими учётными записями.
- Часовой пояс и валюта — если company2 не в UTC+5 и не в сумах (код этого не поддерживает, см. риски).
- Внешнее хранилище для ежедневных резервных копий.

### Исключается
- `mobile/`, `docs/mobile/`.
- 97 отчётов первой компании в корне; специфичные документы `docs/` и `docs/guide`.
- `SeedData/product-photos` и бизнес-списки в `appsettings.json` (дилеры, торговые точки, коды товаров, филиалы).
- Данные первой компании, которые миграции вставляют в чистую базу. Их нужно нейтрализовать отдельной новой миграцией, не трогая исторические (раздел 10).
- Значения по умолчанию `*.1base.uz` и `62.60.x.x` в рабочих путях кода и конфигурации.
- `deploy/restore-linko.sh` и сценарий «перенос базы дампом» из `docs/deploy.md`: в company2 база чистая.

---

## 8. Риски

| # | Риск | Уровень | Мера |
|---|---|---|---|
| R1 | `docker-compose.yml` → `name: onebase`. Запуск compose в новом репозитории на этой машине **подключит тома `onebase_*` локального OneBase №1** (его базу, MinIO, Qdrant) и применит к ним миграции | **Критический** | До первой docker-команды — `name: company2` и отдельные имена томов и сетей. На этой машине — только порты, не занятые OneBase №1 (5433, 6333/6334, 6379, 9000/9001 уже заняты) |
| R2 | Служба Таджикистана включена по умолчанию и ходит на `http://62.60.x.x` (сервер дилера первой компании, ключ передаётся в строке запроса по HTTP) | Высокий | В company2 `TajikSales__WorkerEnabled=false`, адрес по умолчанию — пустой |
| R3 | Миграции и сид вставляют данные первой компании (дилеры с именами, оргструктура с именами сотрудников, промо, регионы), фото товаров уходят в MinIO | Высокий | Новая миграция очистки, `Sales__ProductPhotos__SeedOnStart=false`, удаление `SeedData`, очистка бизнес-списков в `appsettings.json` |
| R4 | Исходный репозиторий `rahimjanb/OneBase` **публичный**. В его коде и истории — данные первой компании (имена дилеров и сотрудников, показатели, внутренние IP) | Высокий (для OneBase №1) | Вне рамок задачи. **Рекомендуется владельцу OneBase №1 сделать его приватным** (сам аудит этого не делал). Репозиторий company2 — только приватный |
| R5 | Случайный `git push` в исходный репозиторий из новой копии | Средний | `upstream` — только fetch: `git remote set-url --push upstream DISABLED` |
| R6 | В истории git company2 останутся данные первой компании, если историю сохранить | Средний | Решение владельца (раздел 11). Эти данные уже публичны в исходном репозитории |
| R7 | Linko, Telegram, AI и Analytik включены по умолчанию: вставив токен «для проверки», можно начать синхронизацию или платные вызовы | Средний | В `.env.production.example` company2 — явные выключатели (`Sales__Sync__Enabled=false`, `TajikSales__WorkerEnabled=false`), включать осознанно |
| R8 | Часовой пояс Ташкента (около 280 мест) и «сум» (около 71 места) зашиты в код | Средний (если company2 не в UTC+5) | На этом этапе не менять. Параметризация — отдельная задача, если понадобится |
| R9 | Видимые пользователю строки первой компании (бренды, «VENKON GROUP», `*.1base.uz`, города, категории) | Средний | Убрать домены и названия из подсказок сейчас. Бизнес-модули скрыть позже, при доработке под company2 |
| R10 | `/health` проверяет только PostgreSQL; мониторинга нет | Низкий | Проверки Redis, MinIO и Qdrant в скриптах развёртывания; мониторинг — позже |
| R11 | Резервные копии только локальные (на том же сервере) | Высокий для production | Ежедневная выгрузка зашифрованного набора во внешнее S3-совместимое хранилище (например, Cloudflare R2 или Backblaze B2) |
| R12 | Нет ESLint и CI | Низкий | `npm run lint` нет — добавить ESLint (или явно зафиксировать `typecheck` как замену), CI — по желанию |
| R13 | `cloudflared:latest` без фиксации версии | Низкий | Зафиксировать тег в production compose company2 |
| R14 | Тесты с настоящим PostgreSQL (`ONEBASE_TEST_POSTGRES`) создают и удаляют базы (`DROP DATABASE … WITH (FORCE)`) | Средний на этой машине | Направлять переменную только на отдельный PostgreSQL company2, **никогда** на `onebase-postgres-1` |
| R15 | Единая точка отказа: один VPS, ключ шифрования секретов в той же БД | Средний | Зашифрованные копии вне сервера + ключ восстановления хранится отдельно |

---

## 9. Базовая проверка исходника (без изменений)

| Проверка | Результат |
|---|---|
| `dotnet restore backend/OneBase.slnx` | OK |
| `dotnet build` (Debug) | OK, 0 ошибок, 37 предупреждений (анализаторы xUnit и EF) |
| `dotnet test` | OK: 2270 пройдено, 0 упало, 543 пропущено (нужен `ONEBASE_TEST_POSTGRES`; специально не задавался — локально работает БД первой компании) |
| `npm ci` | OK |
| `npm run lint` | **Скрипта нет** (ESLint не настроен) |
| `npm run typecheck` | OK |
| `npm test` | OK: 305 из 305 |
| `npm run build` | OK (Next.js 16, 173 статические страницы) |
| Flutter | Не запускался (по заданию) |
| Docker | Не запускался: до смены имени проекта это опасно (R1) |

---

## 10. Что нужно сделать для независимого запуска

1. **Репозиторий:** приватный `onebase-company2`; `origin` → новый репозиторий, `upstream` → исходный только для fetch (push запрещён).
2. **Удаление:** `mobile/`, `docs/mobile/`, отчёты первой компании, `SeedData/product-photos`, специфичные документы.
3. **Конфигурация:**
   - нейтральный `appsettings.json` без списков первой компании;
   - значения по умолчанию без `*.1base.uz` и `62.60.x.x`;
   - `Push__Subject` из домена company2.
4. **Данные:** новая миграция `Company2_RemoveCompany1Seed`, которая удаляет вставленные историческими миграциями строки (промо-программу и её «спящие» точки, расписания дилеров, оргструктуру, регионы Таджикистана). Исторические миграции не меняются, поэтому цепочка остаётся совместимой с upstream.
5. **Docker:**
   - `docker-compose.prod.yml` с `name: company2`, явными томами `company2_*`, сетями `company2_internal` (без выхода в интернет для БД, Redis, Qdrant, MinIO) и `company2_edge`;
   - фиксированными версиями образов и healthcheck для всех сервисов;
   - выключенными по умолчанию интеграциями.
6. **Окружение:**
   - `.env.example` и `.env.production.example` с плейсхолдерами `APP_DOMAIN`, `API_DOMAIN`, `ADMIN_DOMAIN`, `STORAGE_DOMAIN`;
   - скрипт генерации секретов (не перезаписывает существующий `.env`).
7. **Nginx:**
   - отдельные порты: `APP_DOMAIN` (сайт и `/api`), `API_DOMAIN` (только `/api` и `/health`), `ADMIN_DOMAIN` (то же приложение, корень → `/settings`), `STORAGE_DOMAIN` (WebDAV);
   - Sales Base — опционально.
8. **Cloudflare:** свой аккаунт или зона, свой туннель и инструкция Public hostnames.
9. **Резервные копии:** ежедневный cron с `onebase-backup.sh` и выгрузкой во внешнее хранилище, плюс инструкция восстановления.
10. **Проверка:**
    - чистая база в изолированном Docker-проекте `company2` на свободных портах;
    - миграции с нуля;
    - отсутствие данных первой компании после старта;
    - health всех сервисов;
    - DB-тесты на отдельном PostgreSQL company2.
11. **Документация:** README, ARCHITECTURE, INSTALL, DEPLOY, ENV, BACKUP, RESTORE, CHANGELOG.

---

## 11. Решения владельца проекта (2026-12-12)

1. **GitHub:** приватный репозиторий `rahimjanb/onebase-company2`. Единственный контрибьютор — `rahimjanb`: коммиты от `rahimjanb@bk.ru`, без соавторов.
2. **История git:** начинается с одного чистого коммита (без истории исходного репозитория, без данных первой компании в истории). Обновления из исходного OneBase — точечно, через `git cherry-pick` (см. ARCHITECTURE.md).
3. **Sales Base** (полевые продажи на отдельном домене) — удаляется из company2.
4. **1С Таджикистан** — удаляется из company2.
5. Остальные модули (продажи Linko, акции и батлы, 1С:Бухгалтерия, Telegram, снабжение, AI) — код сохраняется, интеграции выключены по умолчанию, данные первой компании не переносятся. Производство, цифровой двойник и экраны лаборатории качества позже удалены (миграция `Company2_RemoveProduction`), модуль `quality` выключен по умолчанию.
6. **Регион:** не менялся (UTC+5, сум, RU/UZ) — до отдельного решения.
7. **HR и подбор персонала** (сотрудники, оргструктура, табель и явка, вакансии, кандидаты, поиск резюме) — удаляются из company2 целиком,
   включая их интеграции; схемы и данные — миграцией `Company2_RemoveHr`.

# OneBase

Корпоративная платформа с AI-сотрудниками: единое пространство для данных, файлов и процессов компании, где AI-агенты отделов работают под управлением AI Director — через контролируемые инструменты, с правами доступа, аудитом и подтверждением человеком.

## Стек

| Слой | Технологии |
|---|---|
| Backend | C#, .NET 10, ASP.NET Core Web API, EF Core, JWT, RBAC |
| Данные | PostgreSQL 16 (бизнес-данные, метаданные), Redis 7 (оперативное состояние, очереди), Qdrant (векторы, RAG, память), MinIO (файлы) |
| Frontend | Next.js, React, TypeScript, Tailwind CSS |
| AI | LLM API, AI Director + агенты отделов, Tool Registry, Human Approval, AI Audit Log, RAG |
| Инфраструктура | Docker Compose, Nginx, Cloudflare Tunnel, Ubuntu |

## Основной принцип

Бизнес-логика — в PostgreSQL, файлы — в MinIO, оперативное состояние и очереди — в Redis, знания и семантическая память — в Qdrant.
**AI никогда не ходит в базу напрямую**: только через `Tool Registry` → `ToolExecutor` (Permission Layer), который проверяет грант агента, отправляет критические действия на Human Approval и пишет всё в аудит.

```
Пользователь → AI Director → Sales / Finance / Supply / Marketing AI
                                 │
                                 └─ вызов инструмента → ToolExecutor
                                        ├─ нет гранта → отказ + аудит
                                        ├─ критическое → ApprovalRequest → человек одобряет → выполнение
                                        └─ иначе → выполнение + аудит
```

## Структура

```
backend/
  src/
    OneBase.Domain/          сущности: пользователи, роли, отделы, папки/файлы/версии, права, аудит, AI
    OneBase.Application/     интерфейсы (IAppDbContext, IFileStorage, IVectorStore, IAuditLogger), коды разрешений
    OneBase.AI/              AI Director, агенты, Tool Registry, ToolExecutor, Human Approval, память
    OneBase.Infrastructure/  EF Core + PostgreSQL, Redis, MinIO, Qdrant, аудит, сидинг
    OneBase.Api/             Web API: JWT, RBAC-политики, контроллеры
frontend/                    Next.js + TypeScript + Tailwind
infra/nginx/                 reverse proxy: /api → backend, / → frontend
docker-compose.yml           весь стек; cloudflared — в профиле "tunnel"
```

## Быстрый старт (разработка)

Нужны: .NET 10 SDK, Node.js 20+, Docker.

company2 полностью отделён от OneBase №1: свой Docker-проект `company2` (свои контейнеры и тома), свои порты и свои ключи.
Пароли, ключи AI и токены OneBase №1 сюда не копировать.

| | company2 | OneBase №1 (не использовать) |
|---|---|---|
| PostgreSQL / Redis | 127.0.0.1:55433 / 56379 | 5433 / 6379 |
| Qdrant / MinIO | 56333–56334 / 59000–59001 | 6333–6334 / 9000–9001 |
| API / UI (разработка) | localhost:5180 / 3180 | 5080 / 3000 |
| nginx на сервере | 127.0.0.1:58080 | 8080 |

```bash
cp .env.example .env                                   # и заменить все replace_me_… своими значениями
docker compose up -d postgres redis qdrant minio       # инфраструктура (проект company2)

# backend/.env — строки подключения API с паролями из .env (файл не коммитится):
#   ConnectionStrings__Postgres=Host=127.0.0.1;Port=55433;Database=onebase;Username=onebase;Password=…
#   ConnectionStrings__Redis=127.0.0.1:56379,password=…
#   Minio__SecretKey=…        Jwt__SigningKey=…        (openssl rand -hex 48)
cd backend && dotnet run --project src/OneBase.Api     # API на http://localhost:5180
cd frontend && npm install && npm run dev              # UI на http://localhost:3180
```

API берёт `backend/.env` из своего репозитория, откуда бы его ни запускали. Без него API не подключится к базе и не стартует:
запасные настройки указывают только на порты company2 и паролей не содержат.

При старте API применяет миграции и создаёт отделы, роль `Admin` и администратора из `Seed:AdminEmail` / `Seed:AdminPassword`.

Проверка:

```bash
curl -X POST http://localhost:5180/api/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email":"<Seed:AdminEmail>","password":"<Seed:AdminPassword>"}'
```

## Продакшен

Пошагово — [docs/deploy.md](docs/deploy.md): Cloudflare Tunnel, подготовка сервера, первый администратор, обновление.

```bash
bash deploy/setup-env.sh                        # .env: домен, токен туннеля, пароли (COMPOSE_PROFILES=tunnel)
docker compose up -d --build                    # всё за nginx (127.0.0.1:58080) и Cloudflare Tunnel
bash deploy/reset-admin.sh ЛОГИН                # первый администратор
```

## API

| Метод | Путь | Разрешение |
|---|---|---|
| POST | `/api/auth/login` | — |
| POST | `/api/auth/logout` | авторизован |
| GET | `/api/auth/me` | авторизован |
| GET | `/api/agents` | авторизован |
| POST | `/api/agents/director/tasks` | `ai.agents.run` |
| GET | `/api/approvals?status=Pending` | `ai.approvals.decide` |
| POST | `/api/approvals/{id}/approve` · `/reject` | `ai.approvals.decide` |
| GET | `/api/audit` | `audit.read` |
| GET | `/health` | — |

**Сеанс входа длится, пока пользователь сам не выйдет.** Вход создаёт сеанс (`UserSessions`), токен несёт его номер (claim `sid`)
и живёт `Jwt:SessionDays` (10 лет); сервер проверяет сеанс на каждом запросе (кэш на минуту). Cookie `onebase_token` хранится 400 дней
(дольше браузеры не держат) и продлевается при каждом заходе на страницу. Выход (`/logout` → `POST /api/auth/logout`) закрывает
только этот сеанс — другие устройства остаются; смена пароля администратором закрывает все сеансы пользователя (свой текущий вход
администратор сохраняет), отключение пользователя — доступ сразу. Токены, выданные до сеансов (без `sid`), действуют до своего срока — 12 часов.

## Миграции

```bash
cd backend
dotnet tool restore        # dotnet-ef из dotnet-tools.json
dotnet ef migrations add <Name> -p src/OneBase.Infrastructure -s src/OneBase.Api -o Persistence/Migrations
```

## Дальше

- [x] AI Gateway: OpenAI и Anthropic, резервная модель, эмбеддинги, учёт токенов и стоимости — см. [docs/ai.md](docs/ai.md)
- [x] Консультант и AI-сотрудники отделов: маршрутизация, параллельный анализ, инструменты с данными OneBase, память
- [x] RAG: база знаний (MinIO + PostgreSQL full-text + Qdrant)
- [x] Проактивный анализ, AI Dashboard, AI-журнал
- [ ] Данные отделов, которых пока нет в OneBase: финансы (расходы, бюджеты), маркетинг, закупки
- [ ] Files API: папки, загрузка, версии, права на папки/файлы
- [ ] Бизнес-инструменты агентов (заявки, счета, закупки…) с грантами и флагом `IsCritical`
- [ ] Event Bus, Workflow Engine, фоновые задачи, триггеры агентов
- [ ] UI: вход, файлы, чат с AI Director, очередь подтверждений, журнал аудита

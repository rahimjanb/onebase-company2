# Выкладка на сервер

Схема: Ubuntu + Docker, сайт открывается через **Cloudflare Tunnel**. HTTPS даёт Cloudflare, порты сервера наружу не открываются
(`cloudflared → nginx → web / api`). База на сервере создаётся пустой. При первом запуске API применяет миграции и создаёт
отделы, роли и справочники CRM. Первого администратора создаёт `deploy/reset-admin.sh`, сотрудников — администратор
в «Настройки → Пользователи и роли».

Что нужно на сервере: Ubuntu 22.04 или 24.04, от 4 ГБ памяти и 2 ядер, swap 8 ГБ (обязателен при 4 ГБ — см. ниже), от 30 ГБ диска,
доступ по SSH. Домен — в Cloudflare. Название компании-клиента в домене, имени туннеля и именах на сервере не используется.

## 1. Cloudflare Tunnel

1. Cloudflare → **Zero Trust** → **Networks → Tunnels** → **Create a tunnel** → **Cloudflared**, имя `onebase`.
2. На шаге установки скопируйте **токен** — длинную строку после `--token` в показанной команде. Саму команду запускать
   не нужно: cloudflared запустится в Docker.
3. **Public hostname**: домен (или поддомен) → **Service**: тип `HTTP`, адрес `nginx:80` → **Save**.
4. Если нужны «Файлы отделов» как сетевой диск Windows ([department-files.md](department-files.md)) — ещё один Public hostname,
   например `files.<домен>` → `HTTP`, `nginx:82`, и в `.env` строка `FILE_STORAGE_DOMAIN=files.<домен>`.

Токен — секрет: его вводят только на сервере (`setup-env.sh` спросит его скрыто), в чат и git он не попадает.

## 2. Подготовка сервера

```bash
sudo apt update && sudo apt install -y git curl openssl python3 age
curl -fsSL https://get.docker.com | sudo sh          # Docker и docker compose v2
sudo usermod -aG docker "$USER"                     # затем выйти и зайти по SSH заново
```

**Swap 8 ГБ.** Компилятор API на пике берёт около 3,2 ГБ — на сервере с 4 ГБ без swap он убивается (`exit code 137`),
а `deploy/update.sh` без swap сборку не начинает. Работающей системе хватает обычной памяти (около 1–1,5 ГБ): swappiness 10 —
swap используется только при нехватке, то есть во время сборки.

```bash
swapon --show                                       # пусто — swap нет
sudo fallocate -l 8G /swapfile && sudo chmod 600 /swapfile && sudo mkswap /swapfile && sudo swapon /swapfile
echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab   # swap и после перезагрузки
echo 'vm.swappiness=10' | sudo tee /etc/sysctl.d/99-onebase.conf && sudo sysctl -p /etc/sysctl.d/99-onebase.conf
free -h                                             # Swap: 8,0Gi
```

Репозиторий закрытый — сервер читает его своим ключом (deploy key, только чтение):

```bash
ssh-keygen -t ed25519 -N "" -f ~/.ssh/onebase_deploy -C onebase-server
cat ~/.ssh/onebase_deploy.pub
```

Открытый ключ → GitHub: репозиторий → **Settings → Deploy keys → Add deploy key**, галочку «Allow write access» не ставить.

```bash
cat >> ~/.ssh/config <<'EOF'
Host github-onebase
  HostName github.com
  User git
  IdentityFile ~/.ssh/onebase_deploy
  IdentitiesOnly yes
EOF
git clone git@github-onebase:rahimjanb/onebase-company2.git ~/onebase-company2
```

## 3. Запуск

```bash
cd ~/onebase-company2
bash deploy/setup-env.sh                  # спросит домен и токен туннеля; пароли и ключ JWT сгенерирует сам
docker compose build api                  # по одному образу: вместе не помещаются в память небольшого сервера
docker compose build web
docker compose up -d                      # на 2 ядрах: API — 10–20 минут, сайт — 5–10

curl -s http://127.0.0.1:58080/health     # ответ: Healthy
docker compose ps                         # все сервисы Up, cloudflared тоже
bash deploy/reset-admin.sh ЛОГИН          # первый администратор; пароль от 8 символов, вводится скрыто
```

Откройте `https://ваш-домен` и войдите этим логином.

Файл `.env` — секреты (`chmod 600`), в git он не попадает. Сохраните его копию в менеджере паролей.
Пароль PostgreSQL из `.env` задаётся базе при первом запуске: если потом поменять его только в `.env`, API не подключится
к базе — менять нужно и в самой базе (`ALTER USER`).

## 4. После запуска

- «Настройки → Пользователи и роли» — сотрудники с ролями компании ([users.md](users.md#роли-компании)).
- «Настройки → Отделы» — руководители отделов; у «Снабжения» там же маршрут согласования заявок (финансист, директор, лимит).
- «Настройки → AI» — ключ AI-провайдера этой компании (ключи OneBase №1 не использовать). Telegram — [telegram.md](telegram.md).
- Резервные копии: ключ восстановления и ночная копия — [disaster-recovery.md](disaster-recovery.md), разделы 1–3.
  Копии лучше периодически забирать с сервера.

## Обновление

```bash
cd ~/onebase-company2 && bash deploy/update.sh
```

Скрипт забирает новую версию из GitHub, по очереди пересобирает `api` и `web` (на 2 ядрах — 15–30 минут; система
в это время работает, но медленнее — обновлять лучше вечером), перезапускает и ждёт ответа `/health`.
Миграции базы применяются при старте API. Данные (тома Docker) не затрагиваются. Если изменилась конфигурация nginx
или `docker-compose.yml`, скрипт сам пересоздаёт контейнер nginx.

## Если что-то не так

| Симптом | Что смотреть |
|---|---|
| Сайт не открывается | `docker compose logs --tail 50 cloudflared` — токен туннеля, Public hostname → `nginx:80` |
| 502 / ошибка сервера | `docker compose logs --tail 100 api` и `docker compose logs --tail 100 web` |
| «This page couldn't load», в логе web — `does not match origin` | В `.env` нет `PUBLIC_HOST=ваш-домен`; добавить и `docker compose up -d` |
| После входа снова страница входа | Сайт открыт по http — сессия ставится только по https. nginx перенаправляет сам, если задан `PUBLIC_HOST` |
| «Неверный логин или пароль» у администратора | `bash deploy/reset-admin.sh ЛОГИН` — новый пароль (вводится скрыто), вход включается, роль «Администратор»; логина нет — создаётся |
| Сборка падает: `exit code 137`, `"csc" exited with code 137` | Не хватило памяти: swap (раздел 2), образы собирать по одному — `docker compose build api`, затем `docker compose build web` |

#!/usr/bin/env bash
# Обновление сервера до последней версии из GitHub: сборка образов и перезапуск. Данные (тома docker) не трогаются.
# Запуск из корня репозитория: bash deploy/update.sh
set -euo pipefail
cd "$(dirname "$0")/.."

# Сборка API берёт до ~3,2 ГБ памяти, а система при этом работает: без swap на сервере 4 ГБ компилятор убивается (код 137).
if [[ -r /proc/meminfo ]]; then
  total_kb=$(awk '/^(MemTotal|SwapTotal):/{s+=$2} END{print s}' /proc/meminfo)
  if (( total_kb < 8 * 1024 * 1024 )); then
    echo "Памяти вместе со swap меньше 8 ГБ — сборка API не поместится. Сначала swap: docs/deploy.md, раздел 2." >&2
    exit 1
  fi
fi

before=$(git rev-parse HEAD)
git pull --ff-only
# Служба 1С (профиль «onec») собирается вместе с API, если профиль включён в .env (COMPOSE_PROFILES=…,onec):
# иначе после обновления она осталась бы на старой версии внутреннего API.
services="api web"
if docker compose config --services 2>/dev/null | grep -qx onec-worker; then
  services="$services onec-worker"
fi
# По одному образу: сборка API и фронтенда вместе не помещается в память небольшого сервера.
for service in $services; do
  docker compose build "$service"
done
docker compose up -d
# nginx читает шаблон только при старте: если конфигурация изменилась, пересоздаём контейнер,
# иначе новые настройки не применятся.
if ! git diff --quiet "$before" HEAD -- infra/nginx docker-compose.yml; then
  echo "Конфигурация nginx или docker-compose изменилась — пересоздаю nginx"
  docker compose up -d --force-recreate --no-deps nginx
fi
docker image prune -f >/dev/null

echo "Жду, пока API поднимется (миграции базы применяются при старте)…"
for _ in $(seq 1 60); do
  if curl -fs http://127.0.0.1:58080/health >/dev/null; then
    echo "OneBase работает: $(git log -1 --format='%h %s')"
    docker compose ps --format 'table {{.Service}}\t{{.Status}}'
    exit 0
  fi
  sleep 3
done

echo "API не ответил за 3 минуты. Журнал: docker compose logs --tail 100 api" >&2
exit 1

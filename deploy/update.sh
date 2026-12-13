#!/usr/bin/env bash
# Обновление сервера до последней версии из GitHub: сборка образов и перезапуск. Данные (тома docker) не трогаются.
# Запуск из корня репозитория: bash deploy/update.sh
set -euo pipefail
cd "$(dirname "$0")/.."

before=$(git rev-parse HEAD)
git pull --ff-only
# Служба 1С (профиль «onec») собирается вместе с API, если профиль включён в .env (COMPOSE_PROFILES=…,onec):
# иначе после обновления она осталась бы на старой версии внутреннего API.
services="api web"
if docker compose config --services 2>/dev/null | grep -qx onec-worker; then
  services="$services onec-worker"
fi
docker compose build $services
docker compose up -d
# nginx читает шаблон только при старте: если конфигурация изменилась (например, добавился сайт Sales Base на :81),
# пересоздаём контейнер, иначе новые настройки не применятся.
if ! git diff --quiet "$before" HEAD -- infra/nginx docker-compose.yml; then
  echo "Конфигурация nginx или docker-compose изменилась — пересоздаю nginx"
  docker compose up -d --force-recreate --no-deps nginx
fi
docker image prune -f >/dev/null

echo "Жду, пока API поднимется (миграции базы применяются при старте)…"
for _ in $(seq 1 60); do
  if curl -fs http://127.0.0.1:58080/health >/dev/null; then
    echo "OneBase работает: $(git log -1 --format='%h %s')"
    # Sales Base (порт 81 внутри nginx): основной сайт уже работает, поэтому только предупреждение.
    if docker compose exec -T nginx wget -qO- http://127.0.0.1:81/health >/dev/null 2>&1; then
      echo "Sales Base отвечает (nginx :81)"
    else
      echo "Внимание: Sales Base (nginx :81) не ответил. Журнал: docker compose logs --tail 50 nginx" >&2
    fi
    docker compose ps --format 'table {{.Service}}\t{{.Status}}'
    # Тестовая система для клиентов (deploy/preview, если настроена): те же образы — перезапуск на новой версии.
    if [[ -f deploy/preview/.env ]]; then
      echo "Тестовая система: перезапускаю на новых образах"
      bash deploy/preview/preview.sh up || echo "Внимание: тестовая система не поднялась. Журнал: bash deploy/preview/preview.sh logs" >&2
    fi
    exit 0
  fi
  sleep 3
done

echo "API не ответил за 3 минуты. Журнал: docker compose logs --tail 100 api" >&2
exit 1

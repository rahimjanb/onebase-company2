#!/usr/bin/env bash
# Резервная копия базы: ~/company2-backups/onebase-ГГГГ-ММ-ДД_ЧЧММ.dump, хранятся последние 14.
# Каталог свой, не ~/onebase-backups OneBase №1: иначе на общем сервере очистка старых копий удаляла бы его дампы.
# Запуск из корня репозитория: bash deploy/backup.sh
# Каждую ночь в 03:00 (crontab -e):  0 3 * * * cd ~/onebase-company2 && bash deploy/backup.sh >> ~/company2-backups/backup.log 2>&1
set -euo pipefail
cd "$(dirname "$0")/.."

dir="$HOME/company2-backups"
mkdir -p "$dir"
chmod 700 "$dir"
file="$dir/onebase-$(date +%F_%H%M).dump"

umask 077
docker compose exec -T postgres sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' > "$file.part"
mv "$file.part" "$file"
echo "$(date '+%F %T') копия: $file ($(du -h "$file" | cut -f1))"

ls -1t "$dir"/onebase-*.dump | tail -n +15 | xargs -r rm --

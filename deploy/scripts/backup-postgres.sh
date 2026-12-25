#!/usr/bin/env sh
set -eu

BACKUP_DIR="${BACKUP_DIR:-./backups}"
mkdir -p "$BACKUP_DIR"
STAMP="$(date -u +%Y%m%d_%H%M%S)"
OUT="$BACKUP_DIR/azumi_float_${STAMP}.sql.gz"

docker compose exec -T postgres pg_dump -U "${POSTGRES_USER:-azumi}" "${POSTGRES_DB:-azumi_float}" | gzip > "$OUT"
echo "Backup saved to $OUT"

# Keep last 14 days
find "$BACKUP_DIR" -name "azumi_float_*.sql.gz" -mtime +14 -delete

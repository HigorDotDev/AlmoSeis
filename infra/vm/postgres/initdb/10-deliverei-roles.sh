#!/bin/bash
# Primeira subida do PostgreSQL da VM (volume vazio): cria os papéis e logins de 05 §5.1 com as senhas do .env.
# Roda pelo docker-entrypoint-initdb.d da imagem oficial, como `postgres`, só quando o PGDATA está vazio.
# Numa restauração (backup-fetch) o initdb NÃO roda: os papéis já vêm na base.
#
# Sem `set -u`/`set -e` próprios: sem o bit de execução (checkout no Windows) o entrypoint faz `source` deste arquivo,
# e opções de shell alteradas aqui valeriam para o resto do entrypoint. O entrypoint já roda com `set -e`.

for deliverei_var in DELIVEREI_MIGRATOR_DB_PASSWORD DELIVEREI_APP_DB_PASSWORD DELIVEREI_PLATFORM_DB_PASSWORD; do
  if [ -z "${!deliverei_var:-}" ]; then
    echo "10-deliverei-roles: $deliverei_var vazio no .env" >&2
    exit 1
  fi
done

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
  -v migrator_password="$DELIVEREI_MIGRATOR_DB_PASSWORD" \
  -v app_password="$DELIVEREI_APP_DB_PASSWORD" \
  -v platform_password="$DELIVEREI_PLATFORM_DB_PASSWORD" \
  -f /deliverei-db/create-logins.sql

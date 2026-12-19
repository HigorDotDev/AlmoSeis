#!/usr/bin/env bash
# Funções comuns dos scripts da VM (ADR-0060). Uso: `source "$(dirname "$0")/../scripts/lib.sh"`.
#
# Caminhos (sobrescrevíveis por variável de ambiente, para o teste local):
#   DELIVEREI_HOME          /opt/deliverei                  raiz na VM
#   DELIVEREI_ENV_FILE      $DELIVEREI_HOME/.env            segredos e configuração (chmod 600)
#   DELIVEREI_IMAGES_FILE   $DELIVEREI_HOME/images.env      tags das imagens, escrito pelo deploy
#   DELIVEREI_PROJECT       deliverei                       nome do projeto do compose
#   APP_WEB_DIR            $DELIVEREI_HOME/app-web         export do app web servido pelo Caddy (alternativa ao Pages)

DELIVEREI_HOME="${DELIVEREI_HOME:-/opt/deliverei}"
DELIVEREI_ENV_FILE="${DELIVEREI_ENV_FILE:-$DELIVEREI_HOME/.env}"
DELIVEREI_IMAGES_FILE="${DELIVEREI_IMAGES_FILE:-$DELIVEREI_HOME/images.env}"
DELIVEREI_PROJECT="${DELIVEREI_PROJECT:-deliverei}"
DELIVEREI_VM_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DELIVEREI_COMPOSE_FILE="${DELIVEREI_COMPOSE_FILE:-$DELIVEREI_VM_DIR/docker-compose.yml}"

log() { echo "[$(date '+%Y-%m-%d %H:%M:%S%z')] $*"; }
die() { log "ERRO: $*" >&2; exit 1; }

dc() {
  # O diretório do app web é montado no Caddy: criado aqui (e não pelo Docker, que o criaria como root), legível pelo
  # Caddy (sem CAP_DAC_OVERRIDE) mesmo sob a umask 077 do deploy.sh.
  [ -d "$APP_WEB_DIR" ] || install -d -m 755 "$APP_WEB_DIR" 2>/dev/null || true
  local files=(--env-file "$DELIVEREI_ENV_FILE")
  if [ -f "$DELIVEREI_IMAGES_FILE" ]; then files+=(--env-file "$DELIVEREI_IMAGES_FILE"); fi
  docker compose -p "$DELIVEREI_PROJECT" "${files[@]}" -f "$DELIVEREI_COMPOSE_FILE" "$@"
}

# Valor de uma variável do .env sem fazer `source` (o .env tem PEM em várias linhas). Última ocorrência vale.
envval() {
  local key="$1" file="${2:-$DELIVEREI_ENV_FILE}"
  [ -f "$file" ] || return 0
  # Chave ausente não é erro (o grep sem resultado derrubaria quem usa `set -eo pipefail`).
  { grep -E "^${key}=" "$file" || true; } | tail -n 1 | cut -d= -f2- | sed -e 's/^"//' -e 's/"$//'
}

# Grava/atualiza KEY=VALUE num arquivo de variáveis (sem tocar no resto).
setenvval() {
  local key="$1" value="$2" file="${3:-$DELIVEREI_ENV_FILE}"
  if grep -qE "^${key}=" "$file"; then
    sed -i "s|^${key}=.*|${key}=${value}|" "$file"
  else
    printf '%s=%s\n' "$key" "$value" >> "$file"
  fi
}

# URL base a partir de um domínio do Caddy ("api.x.com" → https://api.x.com; "http://api.localhost" fica igual).
site_url() {
  case "$1" in
    http://*|https://*) echo "$1" ;;
    *) echo "https://$1" ;;
  esac
}

# curl contra o Caddy local, resolvendo o domínio para 127.0.0.1 (valida o certificado de verdade sem depender do DNS).
curl_local() {
  local url="$1" host port scheme
  scheme="${url%%://*}"
  host="${url#*://}"; host="${host%%/*}"; host="${host%%:*}"
  if [ "$scheme" = "https" ]; then port="$(envval HTTPS_PORT)"; port="${port:-443}"; else port="$(envval HTTP_PORT)"; port="${port:-80}"; fi
  local path="/${url#*://*/}"; [ "$path" = "/$url" ] && path="/"
  curl -fsS --max-time 10 --resolve "${host}:${port}:127.0.0.1" "${scheme}://${host}:${port}${path}"
}

# Diretório do app web (APP_WEB_DIR do .env, ou o padrão). Exportado: o compose usa o mesmo valor.
APP_WEB_DIR="${APP_WEB_DIR:-$(envval APP_WEB_DIR)}"
export APP_WEB_DIR="${APP_WEB_DIR:-$DELIVEREI_HOME/app-web}"

require_files() {
  [ -f "$DELIVEREI_ENV_FILE" ] || die "não achei $DELIVEREI_ENV_FILE (copie de .env.example)"
  local perm
  perm="$(stat -c '%a' "$DELIVEREI_ENV_FILE" 2>/dev/null || echo 600)"
  if [ "$perm" != "600" ] && [ "$perm" != "400" ]; then
    log "AVISO: $DELIVEREI_ENV_FILE com permissão $perm (esperado 600): chmod 600 $DELIVEREI_ENV_FILE"
  fi
}

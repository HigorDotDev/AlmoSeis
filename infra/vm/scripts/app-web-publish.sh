#!/usr/bin/env bash
# Publica o app do restaurante no navegador (export estático do Expo) no Caddy da VM: ALTERNATIVA ao Cloudflare Pages
# enquanto ele não existe (homologação provisória, infra/README.md). Exige APP_DOMAIN no .env.
#
# Na sua máquina, depois do deploy da API (ADR-0053 §6.4):
#   cd mobile
#   EXPO_PUBLIC_WEB_API_BASE_URL=https://<API_DOMAIN> EXPO_PUBLIC_API_BASE_URL=https://<API_DOMAIN> \
#   EXPO_PUBLIC_PUBLIC_PAGE_BASE_URL=https://<WEB_DOMAIN> npx expo export --platform web --output-dir dist
#   tar -czf - -C dist . | ssh deploy@<vm> bash /opt/deliverei/infra/vm/scripts/app-web-publish.sh
#
# Grava em $APP_WEB_DIR/releases/<data>, troca o link `current` de uma vez (o Caddy serve /srv/app-web/current) e
# mantém as 3 últimas versões. Voltar à anterior: `bash app-web-publish.sh --rollback`.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
require_files

releases="$APP_WEB_DIR/releases"
mkdir -p "$releases"
# O Caddy roda sem CAP_DAC_OVERRIDE: tudo legível para "outros" (nada aqui é segredo).
chmod 755 "$APP_WEB_DIR" "$releases"

switch_to() {
  # ln + mv -T: a troca do link é atômica (nenhuma requisição vê o diretório pela metade).
  ln -sfn "releases/$1" "$APP_WEB_DIR/current.new"
  mv -Tf "$APP_WEB_DIR/current.new" "$APP_WEB_DIR/current"
  log "app web: current → releases/$1"
}

if [ "${1:-}" = "--rollback" ]; then
  now="$(readlink "$APP_WEB_DIR/current" 2>/dev/null | sed 's|^releases/||')"
  # A mais recente entre as anteriores à atual (os nomes são datas, então a ordem alfabética é a cronológica).
  prev="$(ls -1 "$releases" | sort | awk -v now="${now:-}" '$0 < now' | tail -n 1)"
  [ -n "$prev" ] || die "não há versão anterior"
  switch_to "$prev"
  exit 0
fi

id="$(date -u +%Y%m%dT%H%M%SZ)"
dir="$releases/$id"
mkdir -p "$dir.tmp"
tar -xzf - -C "$dir.tmp"
[ -f "$dir.tmp/index.html" ] || { rm -rf "$dir.tmp"; die "o pacote não tem index.html (export do Expo?)"; }
chmod -R u=rwX,go=rX "$dir.tmp"
mv "$dir.tmp" "$dir"
switch_to "$id"

# Mantém as 3 mais recentes.
ls -1 "$releases" | sort | head -n -3 | while read -r old; do rm -rf "${releases:?}/$old"; done

domain="$(envval APP_DOMAIN)"
if [ -n "$domain" ]; then
  if curl_local "$(site_url "$domain")/" >/dev/null 2>&1; then log "app web no ar: $(site_url "$domain")/"
  else log "AVISO: $(site_url "$domain")/ não respondeu pelo Caddy local (APP_DOMAIN no .env e caddy recriado?)"; fi
else
  log "AVISO: APP_DOMAIN vazio no .env: o Caddy não serve o app web"
fi

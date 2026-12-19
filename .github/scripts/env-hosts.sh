#!/usr/bin/env bash
# Endereços de um ambiente (homolog | production), usados por deploy.yml e app-web.yml. Escreve em $GITHUB_OUTPUT:
#   api_domain, web_domain, app_domain  nomes sem esquema
#   api_url, site_url, app_url          com https://
#   app_hosting                         vm (Caddy da VM, scripts/app-web-publish.sh) | pages (Cloudflare Pages)
#
# Variáveis do repositório (Settings → Secrets and variables → Actions → Variables):
#   DELIVEREI_DOMAIN                     domínio próprio (ex.: deliverei.app.br). Produção: api.D, D, app.D.
#                                        Homologação: api-homolog.D, homolog.D, app-homolog.D.
#   HOMOLOG_API_DOMAIN / _WEB_DOMAIN / _APP_DOMAIN       sobrescrevem um nome (ex.: sem domínio próprio,
#   PRODUCTION_API_DOMAIN / _WEB_DOMAIN / _APP_DOMAIN    api.137-131-158-90.sslip.io)
#   HOMOLOG_APP_WEB_HOSTING / PRODUCTION_APP_WEB_HOSTING vm | pages (padrão pages)
set -euo pipefail

env="${1:?ambiente}"
domain="${DELIVEREI_DOMAIN:-}"
case "$env" in
  production) prefix=PRODUCTION; api="${domain:+api.$domain}"; web="$domain"; app="${domain:+app.$domain}" ;;
  homolog) prefix=HOMOLOG; api="${domain:+api-homolog.$domain}"; web="${domain:+homolog.$domain}"; app="${domain:+app-homolog.$domain}" ;;
  *) echo "::error::ambiente desconhecido: $env"; exit 1 ;;
esac

override() { local name="${prefix}_$1"; printf '%s' "${!name:-}"; }
api_o="$(override API_DOMAIN)"; [ -n "$api_o" ] && api="$api_o"
web_o="$(override WEB_DOMAIN)"; [ -n "$web_o" ] && web="$web_o"
app_o="$(override APP_DOMAIN)"; [ -n "$app_o" ] && app="$app_o"
hosting="$(override APP_WEB_HOSTING)"; hosting="${hosting:-pages}"

for pair in "api:$api" "web:$web" "app:$app"; do
  name="${pair%%:*}"; value="${pair#*:}"
  [ -n "$value" ] || { echo "::error::sem endereço '$name' para $env: defina DELIVEREI_DOMAIN ou ${prefix}_${name^^}_DOMAIN"; exit 1; }
  [[ "$value" =~ ^[a-z0-9.-]+$ ]] || { echo "::error::${prefix}_${name^^}_DOMAIN inválido (só o nome, sem https://)"; exit 1; }
done
case "$hosting" in vm|pages) ;; *) echo "::error::${prefix}_APP_WEB_HOSTING deve ser vm ou pages"; exit 1 ;; esac

{
  echo "api_domain=$api"
  echo "web_domain=$web"
  echo "app_domain=$app"
  echo "api_url=https://$api"
  echo "site_url=https://$web"
  echo "app_url=https://$app"
  echo "app_hosting=$hosting"
} >> "${GITHUB_OUTPUT:-/dev/stdout}"

#!/usr/bin/env bash
# Grava no .env da VM os valores que o pipeline manda (ADR-0060 §5, docs/09-devops.md §9.6).
#
# Chamado pelo .github/workflows/deploy.yml via SSH, ANTES do deploy.sh, com linhas KEY=VALUE na entrada padrão:
#   printf 'Maps__Provider=Google\n' | ssh deploy@<vm> bash /opt/deliverei/infra/vm/scripts/env-apply.sh
#
# Regras:
#   - só altera as chaves recebidas; o resto do .env fica como está (comentários incluídos);
#   - chave que só existe na VM (senhas do banco, chave do JWT, chave do backup) é RECUSADA: o GitHub nunca as tem;
#   - um valor por linha (sem quebra de linha); valor com espaço ou símbolo vai entre aspas simples;
#   - nada de valor no log: só os NOMES das chaves alteradas.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
require_files

# Só na VM, nunca vindos do GitHub.
VM_ONLY='^(POSTGRES_SUPERUSER_PASSWORD|DELIVEREI_(MIGRATOR|APP|PLATFORM)_DB_PASSWORD|Jwt__SigningKeyPem|WALG_LIBSODIUM_KEY|PublicPage__(IpHashSecret|TrackingTokenSecret|RendererKey)|Maps__AddressHashSecret|PGDATA_VOLUME|VOLUME_PREFIX)$'

umask 077
input="$(mktemp)"
trap 'rm -f "$input" "$input.out"' EXIT

changed=()
while IFS= read -r line || [ -n "$line" ]; do
  line="${line%$'\r'}"
  [ -z "$line" ] && continue
  case "$line" in \#*) continue ;; esac
  key="${line%%=*}"
  value="${line#*=}"
  [ "$key" != "$line" ] || die "linha sem '=': ${key:0:40}"
  [[ "$key" =~ ^[A-Za-z_][A-Za-z0-9_]*$ ]] || die "nome de variável inválido: ${key:0:40}"
  [[ "$key" =~ $VM_ONLY ]] && die "$key só pode ser alterada na VM, não pelo pipeline"
  if [[ "$value" =~ ^[A-Za-z0-9_./:@+=,-]*$ ]]; then
    formatted="$value"
  else
    [[ "$value" != *"'"* ]] || die "$key: valor com aspas simples não é aceito"
    formatted="'$value'"
  fi
  printf '%s\t%s\n' "$key" "$formatted" >> "$input"
  changed+=("$key")
done

[ ${#changed[@]} -gt 0 ] || { log "env-apply: nada a gravar"; exit 0; }

# Substitui a última ocorrência de cada chave (a que vale para o compose) e acrescenta as que faltam.
awk -F'\t' '
  NR == FNR { val[$1] = $2; order[++n] = $1; next }
  {
    line = $0
    if (match(line, /^[A-Za-z_][A-Za-z0-9_]*=/)) {
      k = substr(line, 1, RLENGTH - 1)
      if (k in val) { last[k] = FNR }
    }
    lines[FNR] = line
  }
  END {
    for (i = 1; i <= FNR; i++) {
      line = lines[i]
      if (match(line, /^[A-Za-z_][A-Za-z0-9_]*=/)) {
        k = substr(line, 1, RLENGTH - 1)
        if ((k in val) && last[k] == i) { print k "=" val[k]; done[k] = 1; continue }
      }
      print line
    }
    for (j = 1; j <= n; j++) { k = order[j]; if (!(k in done)) { print k "=" val[k]; done[k] = 1 } }
  }
' "$input" "$DELIVEREI_ENV_FILE" > "$input.out"

cp -p "$DELIVEREI_ENV_FILE" "$DELIVEREI_ENV_FILE.bak"
chmod 600 "$DELIVEREI_ENV_FILE.bak"
cat "$input.out" > "$DELIVEREI_ENV_FILE"
chmod 600 "$DELIVEREI_ENV_FILE"
log "env-apply: ${#changed[@]} valores gravados (${changed[*]}); anterior em $(basename "$DELIVEREI_ENV_FILE").bak"

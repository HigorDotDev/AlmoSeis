#!/usr/bin/env bash
# docker compose da VM com os dois arquivos de variáveis. Ex.:
#   bash /opt/deliverei/infra/vm/scripts/dc.sh ps
#   bash /opt/deliverei/infra/vm/scripts/dc.sh logs -f --tail 100 api
#   bash /opt/deliverei/infra/vm/scripts/dc.sh exec postgres psql -U postgres -d deliverei
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
dc "$@"

# 08. Mobile (React Native + Expo) — arquitetura tela por tela

> Implementa os ADRs 0001, 0010, 0017, 0019–0023, 0027, 0030, 0032–0036, 0038–0041 e 0049 (push dos pedidos do site) sobre os contratos de `06-contratos-api.md`. Diz **quais telas existem, de onde vêm os dados, o que cada ação envia e como o app se comporta sem conexão**. Payloads e `errorCode`s vêm **só** do `06`.

## 8.1 Stack e alvo

| Item | Escolha |
|---|---|
| Alvos | Android e iOS; navegador desktop (Chrome/Edge) com o mesmo código, §8.15 (ADR-0053) |
| Base | Expo SDK estável mais recente (Dev Client + EAS Build/Update, `runtimeVersion: fingerprint`), React Native com a New Architecture, Hermes, TypeScript `strict` |
| Navegação | Expo Router; abas superiores com `@react-navigation/material-top-tabs` via `withLayoutContext` |
| Servidor/cache | TanStack Query v5 + `@tanstack/query-async-storage-persister` sobre `expo-sqlite/kv-store` |
| Estado local | Zustand (sessão, preferências, conectividade) |
| Formulários | React Hook Form + Zod |
| Banco local | `expo-sqlite` (rascunhos, operações pendentes, metadados de sync) |
| Segredos | `expo-secure-store` (tokens, `deviceSecret`) |
| Tempo real | `@microsoft/signalr` |
| Outros | `expo-keep-awake`, `expo-audio` (aviso sonoro), `expo-notifications` (push dos pedidos do site, §8.6), `expo-image`, `expo-network`, `expo-application`, `expo-crypto` (`randomUUID`), `@shopify/flash-list`, `qrcode-generator` (QR da página de pedidos, JavaScript puro) |
| Testes | Jest + React Native Testing Library; fluxos E2E com Maestro em emulador (homolog) |

**Aparelho de referência** (RNF-001): Android de entrada, 2 GB de RAM, tela de 5,5", rede 4G instável. Toda tela de lista usa `FlashList`, imagens passam pelo `expo-image` com cache em disco, e nenhuma tela carrega mais de 100 itens sem paginação.

**Fora:** Axios (um `fetch` encapsulado basta), Redux, bibliotecas de i18n (textos pt-BR num único `strings.ts`), qualquer cálculo oficial de dinheiro no app.

## 8.2 Estrutura de pastas

```text
mobile/
  app/                                 # rotas (Expo Router) — só composição de tela
    _layout.tsx                        # Providers: SQLite, QueryClient(+persist), Session, Connectivity, Realtime, Theme
    update-required.tsx                # bloqueio 426
    (auth)/
      login.tsx  signup.tsx  forgot-password.tsx  reset-password.tsx
      invitation/[code].tsx
    (shared-device)/
      select-employee.tsx  pin.tsx
    (app)/
      _layout.tsx                      # guarda de sessão + AppHeader (menu) + ConnectivityBar + SubscriptionBanner
      (tabs)/
        _layout.tsx                    # abas superiores pelos módulos do tenant + permissão (ADR-0055)
        marmitas.tsx  salao.tsx  delivery.tsx  pedidos.tsx  fechamento.tsx
      business-day/open.tsx
      orders/
        new/marmita.tsx  new/pf.tsx  new/kilo.tsx  new/a-la-carte.tsx  new/delivery.tsx   # comanda à la carte (EP-003 fatia 3); pedido por telefone (fatia 4)
        [id]/index.tsx  [id]/add-items.tsx  [id]/weighings.tsx  [id]/pay.tsx
        [id]/history.tsx  [id]/alerts.tsx  [id]/edit.tsx
      closing/finalize.tsx  closing/cash-movement.tsx  closing/history.tsx  closing/[id].tsx  closing/monthly.tsx
      menu/                            # telas do menu expansível (§8.7)
        profile.tsx  tenant.tsx  employees/index.tsx  employees/[id].tsx  employees/invite.tsx  roles.tsx
        products/index.tsx  products/[id].tsx  products/new.tsx  sizes.tsx
        menus/today.tsx  menus/weekly.tsx  menus/history.tsx  menus/[id].tsx
        customers/index.tsx  customers/[id].tsx
        pricing.tsx  payment-methods.tsx  audit.tsx  settings.tsx  subscription.tsx  drafts.tsx  devices.tsx
        storefront.tsx                 # página de pedidos (EP-002 F-210)
        fixed-menu/                    # cardápio fixo da lanchonete (EP-003 fatia 2, §8.10)
          index.tsx  categories.tsx  dish.tsx  beverage.tsx  combo.tsx  addon-group.tsx
  src/
    api/          client.ts  errors.ts  headers.ts  endpoints/*.ts (um arquivo por recurso do 06)
    features/     auth/ orders/ production/ payments/ closing/ menu/ catalog/ customers/ employees/ sync/ realtime/ drafts/ storefront/ push/
                  tenant/ (comportamentos, rótulos e módulos, EP-003)  delivery/ (aba Delivery, EP-003)
                  fixedMenu/ (cardápio fixo, EP-003 fatia 2)  orders/aLaCarte.ts + aLaCarteComponents.tsx (pedido à la carte, fatia 3)
                  (cada uma com hooks/, components/, schemas.ts)
    components/ui/   design system (§8.10)
    db/           schema.ts  migrations.ts  draftsRepo.ts  pendingOpsRepo.ts  metaRepo.ts
    lib/          money.ts  weight.ts  dates.ts  phone.ts  ids.ts  strings.ts
    stores/       session.ts  connectivity.ts  preferences.ts
```

**Regra:** arquivos em `app/` só compõem componentes e hooks de `src/features`. Nenhum `fetch`, cálculo ou regra em `app/` (`docs/02-padroes.md` §2.3).

---

## 8.3 Camada de API

### `src/api/client.ts`

`apiRequest<T>(method, path, { body, idempotencyKey, ifMatch, signal })`:

1. Monta a URL `{API_BASE_URL}/api/v1{path}`. Acrescenta `Authorization`, `X-App-Version` (`Application.nativeApplicationVersion`), `X-App-Platform`, `Idempotency-Key` e `If-Match: "{n}"` quando aplicáveis.
2. Timeout de **15 s** (`AbortController`). Um timeout **não** é tratado como falha: vira `NetworkUnknownError` (resultado desconhecido, §8.5).
3. `401 Unauthenticated` → `refreshSingleFlight()` (uma renovação por vez; as demais requisições esperam) → repete **uma** vez. Falhou de novo → `session.signOut('expired')`.
4. `426` → navega para `/update-required`. `402` → `session.markReadOnly()`.
5. Resposta não-2xx → `ApiError { status, errorCode, title, detail, errors, extensions, traceId }`, a partir do `ProblemDetails`.
6. Lê o `ETag` e o expõe como `version` no resultado (`{ data, version, replayed }`).

`src/api/endpoints/orders.ts` (exemplo do padrão):

```ts
export const ordersApi = {
  list: (f: OrderFilters) => apiRequest<Page<OrderSummary>>('GET', `/orders${qs(f)}`),
  get: (id: string) => apiRequest<Order>('GET', `/orders/${id}`),
  create: (body: CreateOrderBody, key: string) => apiRequest<Order>('POST', '/orders', { body, idempotencyKey: key }),
  addItems: (id: string, body: AddItemsBody, key: string, version: number) =>
    apiRequest<Order>('POST', `/orders/${id}/items`, { body, idempotencyKey: key, ifMatch: version }),
  // ... um método por rota de 06 §6.9
};
```

Os tipos (`Order`, `OrderSummary`, `Payment`…) ficam em `src/api/types.ts`, **escritos à mão a partir do 06**, com o mesmo nome de campo. Dinheiro chega como `string` e assim permanece no tipo (`MoneyString`).

### Chaves do TanStack Query

| Chave | Fonte | `staleTime` |
|---|---|---|
| `['me']` | `GET /auth/me` | 5 min |
| `['businessDay', 'current']` | `GET /business-days/current` | 1 min |
| `['settings']` | `GET /tenant/settings` | 10 min |
| `['products', filtros]`, `['marmitaSizes']` | catálogo | 10 min |
| `['fixedMenu', includeInactive]` | `GET /fixed-menu` (cardápio fixo inteiro, com a disponibilidade derivada). A tela de cadastro e os formulários usam `includeInactive=true` | 2 min |
| `['menus', 'current', menuType]`, `['menus', id]`, `['menus', 'list', filtros]` | cardápios | 2 min |
| `['orders', 'list', filtros]`, `['orders', id]` | pedidos | 30 s |
| `['orders', 'list', 'awaiting']` | `GET /orders?acceptanceStatus=AWAITING_ACCEPTANCE` (faixa "Novos do site", ADR-0046); sob `['orders', 'list']`, invalidada junto | 15 s, `refetchInterval` 30 s |
| `['production', businessDayId]` | painel da cozinha | 15 s |
| `['orders', id, 'alerts' \| 'history' \| 'payments']` | detalhes | 30 s |
| `['customers', 'search', termo]`, `['customers', id]`, `['customers', id, 'pending']` | clientes | 1 min |
| `['closing', 'summary', businessDayId]`, `['closing', 'history', filtros]`, `['closing', id]`, `['closing', 'monthly', mês]` | fechamento | 15 s / 5 min |
| `['storefront']` | `GET /storefront` (página de pedidos, 06 §6.18). Fora do feed e sem evento: nenhum `entityType` a invalida; a resposta do `PUT` (ou o `current` do `409`) substitui o cache | 1 min |

**Persistência:** o cache persiste em SQLite (RN-014.2) com `maxAge` de 24 h, chaveado por `tenantId`. Trocar de tenant ou sair limpa o cache. Os dados persistidos aparecem com o selo "dados de HH:mm" quando estão offline (RN-014.5).

**Mapa `entityType` → invalidação** (06 §6.12), usado pelo feed e pelos eventos:

| entityType | Invalida |
|---|---|
| `ORDER` | `['orders', id]`, `['orders', 'list']`, `['production']`, `['customers']` (pendências) |
| `PAYMENT`, `PAYMENT_REVERSAL` | `['orders', orderId]`, `['orders', 'list']`, `['closing', 'summary']` |
| `MENU` | `['menus']` |
| `PRODUCT`, `MARMITA_SIZE`, `TENANT_SETTINGS` | `['products']`, `['marmitaSizes']`, `['settings']` |
| `DISH_CATEGORY`, `DISH`, `BEVERAGE_TYPE`, `COMBO`, `ADDON_GROUP` | `['fixedMenu']` (o cardápio fixo inteiro: pausar um prato tira de venda os combos que o usam sem entrada `COMBO`; o `CatalogUpdated` também invalida `['fixedMenu']`) |
| `CUSTOMER` | `['customers']` |
| `EMPLOYEE` | `['me']` (se for o próprio), `['employees']` |
| `BUSINESS_DAY`, `CASH_MOVEMENT`, `DAILY_CLOSING`, `CLOSING_ADJUSTMENT` | `['businessDay']`, `['closing']` |

---

## 8.4 Banco local (`src/db/schema.ts`)

```sql
CREATE TABLE IF NOT EXISTS meta (
  key   TEXT PRIMARY KEY,          -- 'schemaVersion', 'lastSeq:{tenantId}', 'lastSyncAt:{tenantId}'
  value TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS drafts (
  id          TEXT PRIMARY KEY,    -- uuid local
  tenant_id   TEXT NOT NULL,
  kind        TEXT NOT NULL,       -- NEW_ORDER_MARMITA | NEW_ORDER_PF | NEW_ORDER_KILO | NEW_ORDER_A_LA_CARTE | ADD_ITEMS | PAYMENT (texto livre: tipo novo sem migração)
  target_id   TEXT,                -- orderId quando o rascunho é de um pedido existente
  form_json   TEXT NOT NULL,       -- estado do formulário (RHF) serializado
  updated_at  TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS pending_operations (
  idempotency_key TEXT PRIMARY KEY,
  tenant_id       TEXT NOT NULL,
  employee_id     TEXT NOT NULL,   -- quem enviou: GET /operations só enxerga as chaves do próprio usuário (06 §6.12)
  draft_id        TEXT,
  method          TEXT NOT NULL,
  path            TEXT NOT NULL,
  body_json       TEXT,
  if_match        INTEGER,
  status          TEXT NOT NULL,   -- SENDING | UNKNOWN | FAILED
  description     TEXT NOT NULL,   -- "Pedido de marmita — João — R$ 55,00" (exibido ao usuário)
  created_at      TEXT NOT NULL,
  last_error      TEXT
);
```

- **Rascunhos (RN-014.3):** o formulário salva em `drafts` a cada mudança, com *debounce* de 500 ms, e o rascunho é apagado só depois de o servidor confirmar. Reabrir uma tela de criação oferece "Continuar rascunho de 11:42?". Rascunhos com mais de 3 dias são descartados ao abrir o app.
- **Operações pendentes:** só existem para escritas cujo resultado ficou **desconhecido** (§8.5). Elas **não** formam uma fila offline: sem conexão, as escritas ficam desabilitadas (ADR-0010).
- Tudo fica escopado por `tenant_id`; as pendências também por `employee_id` (no aparelho compartilhado, cada pessoa vê e resolve só as suas).
- Enquanto houver pendência da mesma ação (mesmo rascunho ou, sem rascunho, mesmo método e caminho), uma nova confirmação **não envia nada**: o app volta a acompanhar a pendência existente.
- Sair da conta apaga rascunhos e pendências **só depois de avisar**, se houver algum.

## 8.5 Escritas críticas e resultado desconhecido (ADR-0010, ADR-0033, ADR-0034)

Todo endpoint [I] ou [M] do 06 passa pelo hook `useCriticalMutation`, com uma exceção:

> **Exceção — telas de gestão (decisão do usuário, 2026-10-27).** Produto, tamanho, cardápio, cliente, funcionário, convite, configurações e estabelecimento usam mutação simples do TanStack Query. Essas rotas são só [M] (nenhuma é [I] no 06), então o `If-Match` continua indo sempre e um reenvio com a mesma versão dá `409`, nunca duplica. O `409 VersionConflict` aparece como mensagem de erro (sem a folha de diferença), e um `MutationCache` global recarrega as consultas ativas para a próxima tentativa já ir com a versão nova. Se alguma dessas rotas passar a ser [I], ela volta para `useCriticalMutation`.

```ts
const mutation = useCriticalMutation({
  describe: (vars) => `Pagamento de ${formatBRL(vars.body.amount)} — pedido #${order.orderNumber}`,
  request: (vars, key) => paymentsApi.register(order.id, vars.body, key, order.version),
  onConfirmed: (result) => { /* atualiza o cache de ['orders', id] com result.order */ },
  draftId,
});
```

Fluxo (RF-012, RN-014.4/14.11/14.12):

```text
1. Usuário toca "Salvar"/"Receber" → ConfirmDialog com operação + valores (RN-012.1/12.2). Cancelar → nada é gravado (RN-012.4).
2. Confirmou → key = randomUUID() → INSERT pending_operations (SENDING)            [antes de enviar]
3. Envia.
   ├─ 2xx                → onConfirmed; DELETE pending; DELETE draft; toast "Pedido #12 registrado"
   ├─ 4xx de negócio     → DELETE pending; mantém o draft; mostra a mensagem do errorCode (§8.11); formulário volta editável
   ├─ 409 VersionConflict→ DELETE pending; ConflictSheet com `current` (o que mudou) → "Refazer sobre a versão atual"
   └─ rede/timeout/5xx   → status = UNKNOWN; banner "Não sabemos se o pagamento foi registrado. Verificando…"
4. UNKNOWN → resolveUnknown(key) imediatamente se online, e de novo a cada reconexão:
     GET /operations/{key}
     ├─ COMPLETED  → limpa pending/draft → repete o envio com a MESMA key (o servidor devolve a resposta guardada, sem
     │               executar de novo, ADR-0033) → onConfirmed, como se a resposta não tivesse se perdido
     ├─ IN_PROGRESS→ nova consulta em 2 s (até 5 vezes; depois mantém UNKNOWN)
     └─ NOT_FOUND  → status FAILED + botão "Reenviar" (mesma key, mesmo corpo). Nunca reenvia sozinho.
5. Pendência com mais de 72 h (TTL da idempotência): `NOT_FOUND` já não prova que ela não chegou, então o app
   **nunca a reenvia**. Ela fica pendente com o aviso "confira no histórico"; se não estiver lá, a pessoa refaz a
   operação (a partir do rascunho) e descarta a pendência.
   `409 OperationInProgress` é tratado como resultado desconhecido (resolve pelo passo 4).
```

**Toque duplo / Enter repetido:** `run` tem uma trava síncrona (ref): enquanto uma execução do mesmo hook não terminou, uma segunda chamada devolve `{ kind: 'ignored' }` sem enviar nada, e a tela não reage a ela (a primeira ainda vai devolver o desfecho). O `state` do React sozinho não basta, porque só muda no próximo render. Entre hooks diferentes (duas telas, "Reenviar"), procurar a pendência da mesma ação e gravar a nova é uma seção exclusiva em `runCritical`: a segunda chamada concorrente recebe `blocked` com a pendência da primeira.

**Enquanto uma operação estiver `UNKNOWN`/`FAILED`:**
- o pedido afetado mostra o selo "Pendente de confirmação";
- o botão da mesma ação fica bloqueado, o que impede pagamento em dobro (RN-009.9);
- a tela `menu/drafts` lista rascunhos e pendências.

**Versão (`If-Match`):** sempre a `version` do cache no momento da confirmação. Uma escrita bem-sucedida atualiza o cache com o recurso devolvido, de modo que a próxima escrita já usa a versão nova.

## 8.6 Conectividade, sincronização e tempo real

### `stores/connectivity.ts`

`expo-network` + `NetInfo` → `online | offline`. Uma falha de requisição por rede marca `degraded` por 10 s.

A `ConnectivityBar` (topo, sempre visível) mostra:
- **Sem internet:** "Mostrando dados de 11:42. Pedidos novos ficam como rascunho." (RN-014.1);
- **Reconectando…**
- **Sincronizado.**

### `features/sync/syncEngine.ts`

Disparado ao voltar online, ao trazer o app para primeiro plano, a cada reconexão do SignalR e por evento com salto de `seq` (com intervalo mínimo de 10 s entre execuções):

```text
1. refreshIfExpiring()                                    // renova só se o access token vence em < 5 min (SYNC_REFRESH_MARGIN_MS);
                                                          // com ele válido, as chamadas abaixo revalidam a sessão (token revogado → 401 → refresh)
2. para cada pending UNKNOWN → resolveUnknown()           // §8.5 passo 4
3. loop GET /sync/changes?since={lastSeq}&limit=500 até hasMore=false
     → invalida as chaves de cada change (mapa §8.3) → grava lastSeq em meta
   410 SyncCursorExpired → queryClient.removeQueries(tenant) → lastSeq = extensions.currentSeq
4. realtime.ensureConnected()
5. drafts.unlockSubmit()                                  // libera o envio dos rascunhos válidos
```

Os conflitos (RN-014.9/14.10) aparecem no envio, via `409 VersionConflict` (§8.5). O app nunca mescla automaticamente.

### `features/realtime/useRealtime.ts`

- `HubConnectionBuilder().withUrl('/hubs/realtime?appVersion=…', { accessTokenFactory })`, com reconexão automática (0, 2, 5, 10, 30 s). O `accessTokenFactory` é assíncrono e renova o token antes se ele vence em menos de 1 min (`refreshIfExpiring`, mesmo caminho único de renovação). Depois que a automática desiste, a própria conexão agenda novo `start` em 5, 15, 30 e 60 s (depois a cada 60 s), além de reconectar ao voltar online ou ao primeiro plano (§8.15, "Token do hub").
- O evento `event`:
  1. ignora `eventId` repetido (memória com as últimas 500 entradas);
  2. invalida pelo mapa de §8.3;
  3. `seq` acima de `lastSeq + 1` → agenda o sync, porque algumas lacunas são esperadas: o feed é filtrado por permissão;
  4. `actorEmployeeId === me.employee.id` → **não** toca som nem mostra toast (RN-008.6) se a ação foi **neste aparelho** (`isOwnAction`: gravou algo nos últimos 5 s). O mesmo usuário em outro aparelho é avisado.
- `AccessRevoked` → tenta renovar o token. Falhou → sai, com o motivo.
- `SubscriptionStatusChanged` → invalida `['me']`.
- **Módulos (EP-003, ADR-0054 item 15):** `TenantModulesChanged` e a entrada `TENANT` do feed (`keysForEntity('TENANT')` = `['me']`, `['tenant']`) invalidam o `me`; o `useMeSync` grava o `me` novo na sessão, e as abas e o menu se remontam. Um `403 ModuleNotEnabled` em qualquer chamada também invalida o `['me']` (`onModuleNotEnabled` do cliente), porque o aparelho pode estar com módulos velhos. Um `me` guardado por um app anterior, sem `modules`, é tratado como restaurante até a recarga (06 §6.3).
- Só fica conectado com o app em primeiro plano. Em segundo plano desconecta, e ao voltar sincroniza (ADR-0036).

### Avisos na cozinha (ADR-0036)

Na aba Pedidos:
- `useKeepAwake()` mantém a tela ligada;
- o card do pedido novo ou mudado pisca uma vez.

Em qualquer aba (`features/orders/useOrderNotices.ts`, no layout de `(app)`), faixa na tela por 10 s (o toque abre o pedido) e, com "Som de pedidos" ligado, um som curto (`expo-audio`):

| Evento | Para quem | Faixa | Som |
|---|---|---|---|
| `OrderCreated` (exceto KILO) | `production.view` | "Novo pedido #12 · Mesa 5" | `new-order.wav` |
| `OrderAlertCreated` com `affectsProduction` | `production.view` | "O pedido #12 mudou" | `new-order.wav` |
| `OrderStatusChanged` com `to: COMPLETED` | todos | "Pedido #12 pronto · Mesa 5" | `order_ready.wav` |

Em qualquer aba (`features/orders/useWebOrderSound.ts`, montado no layout de `(app)`): `OrderAwaitingAcceptance` (pedido do site chegou, ADR-0046 item 23) toca o som próprio dos pedidos do site (`assets/sounds/web_order.wav`, o mesmo do canal de push `web-orders`, ADR-0049 item 7) para quem tem `orders.view`, com a mesma preferência "Som de pedidos". O app não lê o `data` desse evento (`marmitaCount`/`itemCount`, 06 §6.14): a faixa e o card leem a API; o texto do push ("3 itens · Retirada · aceite em até 10 min" no pedido da lanchonete, EP-003 fatia 5) é montado no servidor, e em primeiro plano o app não mostra notificação. Os eventos `OrderAwaitingAcceptance`, `OrderAccepted`, `OrderRejected` e `OrderFulfillmentChanged` têm `entityType: ORDER`: o mapa de §8.3 já invalida `['orders', 'list']` (inclusive a faixa) e `['production']`, e o sync faz o mesmo pelo feed.

### Push dos pedidos do site (ADR-0049, EP-002 F-209)

Só o pedido do site aguardando aceite e o lembrete aos 3 min geram push (06 §6.3 "Push dos pedidos do site"); o resto continua só em primeiro plano (ADR-0036). O push é **aviso, não estado**: tocar abre o pedido e o app busca tudo pela API.

| Peça | Onde | Como |
|---|---|---|
| Módulo | `expo-notifications` (plugin no `app.json` com `sounds: ["./assets/sounds/web_order.wav"]`, que também põe o som no pacote iOS; `icon` = `android-icon-monochrome.png`, `color` `#B23C0B`) | Módulo nativo: **muda o fingerprint e exige um build novo do Dev Client/APK**. Expo → FCM/APNs; sem `eas init` + credenciais FCM/APNs não há token |
| Interface | `features/push/notifications.ts` (nativo) / `notifications.web.ts` (no-op, `supported: false`) / `notifications.types.ts` | `init`, `getPermission`, `requestPermission`, `getToken`, `onTokenChange`, `openSettings` |
| Canal e som | `notifications.init` na raiz (`usePushNotifications` em `app/_layout.tsx`) | Canal Android `web-orders` ("Pedidos do site", importância alta, som `web_order.wav`, visível na tela bloqueada), criado antes de qualquer pedido de permissão (o Android 13+ exige um canal). `assets/sounds/web_order.wav`: dois toques sintetizados (dó–sol, duas vezes, 1,5 s), original. O mesmo arquivo toca dentro do app no `OrderAwaitingAcceptance` (`useOrderSound('webOrder')`) |
| Primeiro plano | `setNotificationHandler` | Sempre suprime (sem faixa, lista nem som): o SignalR + o som já avisaram (item 9). A de outro estabelecimento também |
| Toque | `init` → `parseWebOrderPushData` → `usePushTarget` (memória) → `usePushTargetOpener` no layout de `(app)` | `data` só com `tenantId`, `orderId` (UUID) e `kind` conhecido; o resto é ignorado. Inclui o toque que abriu o app fechado (`getLastNotificationResponse`, depois `clearLastNotificationResponse`; a mesma notificação não abre duas vezes). Sessão do mesmo `tenantId` → `router.push('/orders/{orderId}')` depois de 400 ms (a navegação do login assenta). Sem sessão → a guarda leva ao login (ou à seleção + PIN) e o destino espera; ao entrar no mesmo estabelecimento, abre. Outro estabelecimento → descarta. Toque com mais de 30 min → descarta |
| Registro | `features/push/registration.ts` + `usePushRegistration` no layout de `(app)` | `PUT /devices/push-token` `{ installationId, expoPushToken, platform, webOrdersEnabled }` ao entrar (senha, convite, PIN, troca de estabelecimento), a cada abertura, na volta ao primeiro plano e quando o token muda (`addPushTokenListener`). Com os mesmos dados (tenant, funcionário, instalação, token, opção) há menos de 12 h, não repete. Uma sincronização por vez. Só com a permissão concedida; sem ela, se este aparelho tinha registrado no estabelecimento (`meta.pushRegisteredTenant`), manda `DELETE`. A resposta (sem o token) vai para `usePushStatus`. `409 PushTokenInUse` (o token está com outra instalação em outro estabelecimento, 06 §6.1): nenhum erro na tela, o estado local fica como está e a próxima abertura tenta de novo, sem o intervalo de 12 h |
| Sem `projectId` | `notifications.getToken` lê `expoConfig.extra.eas.projectId` (ou `easConfig.projectId`) | Ausente (o `eas init` não foi feito): não pede token nem registra, um `console.warn` só em `__DEV__` e a tela de Configurações diz o motivo |
| Sair | `confirmSignOut` (`AppShell.tsx`) | Aparelho pessoal: `DELETE /devices/push-token` (5 s, erro ignorado) **antes** do `POST /auth/logout`, que também apaga. Aparelho compartilhado: não (o registro é do aparelho e vale o último PIN). Troca de estabelecimento, `AccessRevoked` e revogação: o servidor apaga |
| Permissão | `WebOrderPushPrompt` (`features/push/components.tsx`) | Nunca na abertura do app (item 6). Para quem tem `orders.accept`, no **primeiro uso dos pedidos do site**: dentro da faixa "Novos do site" (Marmitas, Delivery e Pedidos/Cozinha) e na tela "Página de pedidos" (`menu/storefront`). Primeiro a explicação ("Para não perder pedidos do site, permita as notificações…") com "Permitir avisos" (só então o pedido do sistema) e "Agora não" (`pushPromptDismissed`, esconde de vez; a opção fica em Configurações). Negada (ou sem poder perguntar de novo): uma linha discreta com "Configurações" (`Linking.openSettings`) e fechar |
| Preferência | `menu/settings` → seção "Pedidos do site com o app fechado" (`WebOrderPushSettings`) | Chave "Avisar pedidos do site com o app fechado" = `usePreferences.webOrdersPush` (`null` até mexer: vai `null` e o servidor mantém a dele, ligada no primeiro registro). Mudar grava no aparelho e manda o `PUT` (ligar sem a permissão ainda pedida mostra o pedido do sistema). Mostra a permissão, o motivo sem `projectId`, a falha do registro, "Seu perfil não aceita pedidos do site…" quando `receivesWebOrders = false`, a nota do aparelho compartilhado e a da economia de bateria (Xiaomi, Samsung) |
| Web | `notifications.web.ts` | Nada de push nesta fase (Web Push é P2, Q-26; a API recusa `WEB`). O bundle web não inclui o `expo-notifications`; Configurações explica que a aba aberta avisa pelo som e pelo título |

---

## 8.7 Sessão, entrada e dispositivo compartilhado (ADR-0018, ADR-0027)

### `stores/session.ts` (Zustand)

`{ status, tokens (só em memória; persistidos no SecureStore), me, sharedDevice?, readOnly }`.

`signIn(tokensMe)`, `signOut(reason)` (chama `/auth/logout`, limpa o cache do tenant, avisa se houver rascunhos ou pendências) e `switchTenant(id)`.

O `installationId` é gerado uma vez (`randomUUID`) e guardado no SecureStore.

### Telas de entrada

Login, cadastro, convite e senha usam o `AuthScreen` (`features/auth/AuthScreen.tsx`): coluna de até 440 px no meio da tela em qualquer aparelho. No login, a logo fica centralizada e o conteúdo também na vertical.

| Rota | Conteúdo | API | Observações |
|---|---|---|---|
| `(auth)/login` | Telefone ou e-mail + senha; "Esqueci a senha"; "Criar conta"; "Tenho um código de convite" | `POST /auth/login` | Envia `preferredTenantId` (último usado). `401` com `lockedUntil` → "Tente novamente às HH:mm" |
| `(auth)/signup` | 4 passos: **Você** (nome, celular, e-mail, senha), **Confirmação** (código do e-mail e, se ligado, do WhatsApp; pulado quando o servidor responde `nextStep: null` ou em "Já tenho conta"), **Estabelecimento** (nome, CPF/CNPJ, cidade/UF, **tipo** Restaurante/Lanchonete e **rótulos**), **Termos** (aceite) | `POST /auth/signup/verifications` (+ `/confirm`, `/resend`) → `POST /auth/signup` | E-mail e celular inválidos ou repetidos aparecem nos campos do primeiro passo (ADR-0062). O código é enviado sozinho ao completar 6 números; "Reenviar" com contagem de 60 s. Erro no envio final volta ao passo que o resolve. Tipo obrigatório e sem padrão (`tenant.behavior`, ADR-0054 item 3), com o aviso "Não dá para trocar depois". Os rótulos (`tenant.labels`, lista fixa em `features/tenant/establishment.ts`) aparecem só depois do tipo e só os dele; multisseleção, pelo menos um; trocar o tipo limpa os marcados. `422` em `tenant.behavior`/`tenant.labels` aparece no campo. Máscaras de CPF/CNPJ/telefone; o documento é conferido pelos dígitos verificadores e aceita o CNPJ com letras, por isso o teclado é o comum. `409 EmailAlreadyRegistered` → oferece "Entrar com essa conta" (`existingAccount`). `TrialAlreadyClaimed` → explica e mostra o contato do suporte. **Nenhum preço** (ADR-0017) |
| `(auth)/invitation/[code]` | Deep link `deliverei://convite/K7P3QZ` ou `https://deliverei.app.br/convite/…`; também acessível por "Tenho um código" | `GET /invitations/{code}` → `POST …/accept` | Mostra o estabelecimento e os perfis. Abas "Sou novo" / "Já tenho conta" |
| `(auth)/forgot-password`, `reset-password` | E-mail → "Se existir uma conta, enviamos um link". Código do proprietário + nova senha | `/auth/password/*` | O link do e-mail abre `reset-password?emailToken=` |
| `update-required` | Bloqueante: "Atualize o Deliverei para continuar" + botão da loja (`extensions.storeUrl`) | — | ADR-0035 |

### Dispositivo compartilhado

| Rota | Conteúdo | API |
|---|---|---|
| `menu/devices` | Quem tem `devices.manage`: "Usar este aparelho como compartilhado" (nome) e a lista de aparelhos com "Revogar" | `POST/GET /devices/shared`, `…/revoke` |
| `(shared-device)/select-employee` | Grade de nomes grandes, mostrada sempre que o aparelho compartilhado está sem sessão | `GET /devices/shared/{installationId}/employees` (`X-Device-Secret`, `X-Tenant-Id`) |
| `(shared-device)/pin` | Teclado numérico próprio (sem teclado do sistema) | `POST /auth/pin-login`. `401` mostra `attemptsLeft`; `423` mostra `lockedUntil` |

Ao registrar o aparelho, o `deviceSecret` vai para o SecureStore. O app entra em modo compartilhado e desloga a pessoa que fez o registro.

Em modo compartilhado:
- a inatividade de `sharedDeviceIdleSeconds` (de `/tenant/settings`) volta para a seleção de funcionário;
- o cabeçalho mostra o nome de quem está usando e o botão grande "Trocar";
- `/auth/me/pin` fica acessível no perfil de quem ainda não tem PIN.

---

## 8.8 Navegação principal

### `(app)/_layout.tsx`

- **Guarda:** sem sessão → `(auth)/login`, ou `(shared-device)/select-employee` em modo compartilhado.
- **`AppHeader`:** nome do estabelecimento; "Expediente 27/10 · aberto" ou "Sem expediente"; botão do menu expansível (`MenuSheet`); avatar com quem está logado.
- **`SubscriptionBanner`:**
  - `TRIALING` com até 2 dias ou `PAST_DUE` → aviso **sem preço nem link** (ADR-0017);
  - `canWrite = false` → "Modo somente leitura", e todas as ações de escrita desabilitadas, com explicação.

### Abas superiores (`(tabs)/_layout.tsx`), pelos módulos e pelas permissões (RF-001, ADR-0055)

As abas saem de `visibleTabs(me)` (`features/tenant/establishment.ts`): **só** `me.tenant.modules` e as permissões, nunca o comportamento nem o rótulo. Cada aba é um `TopTabs.Protected`; quando o `me` muda (ver "Módulos" em §8.6), as abas se remontam sozinhas.

| Aba | Aparece com | Sem expediente aberto |
|---|---|---|
| Marmitas | `MARMITA` + `orders.view` | Card "Abrir expediente" (`cash.open`) ou "Peça para o caixa abrir o expediente" |
| Salão | (`PF`, `KILO` ou `A_LA_CARTE`) + `orders.view` | idem (PF, Quilo e Comandas; o segmentado continua visível). O "Prepare seu restaurante" só aparece com o módulo `MARMITA` |
| Delivery | `DELIVERY` + `orders.view` | idem (card "Abrir expediente" ou "Peça para o caixa"). Ver "Aba Delivery" em §8.9 (EP-003 fatia 4) |
| Entregas | `deliveries.complete` sem `orders.view` (o entregador, ADR-0067) | lista vazia. Ver "Aba Entregas" em §8.9 |
| Pedidos / Cozinha | `production.view` | "Nenhum expediente aberto" |
| Fechamento | `closing.view` | Histórico de fechamentos + "Abrir expediente" |

- Restaurante (`MARMITA`, `PF`, `KILO`, `DAILY_MENU`): Marmitas · Salão · Pedidos · Fechamento, como antes.
- Lanchonete (`A_LA_CARTE`, `DELIVERY`, `FIXED_MENU`): Salão · Delivery · Cozinha · Fechamento.
- Os dois (só pelo admin): Marmitas · Salão · Delivery · Cozinha · Fechamento (sugestão do ADR-0055 item 4; Q-304 a confirmar).
- A rota de produção é sempre `pedidos`; o título é "Pedidos" quando o tenant não tem nenhum módulo da lanchonete e "Cozinha" nos outros casos (`productionTabTitle`, ADR-0055 item 5).
- Sub-abas do Salão (`salaoKinds`): PF e Quilo no restaurante; na lanchonete, **sem sub-abas**, só as comandas à la carte; com os dois, PF · Quilo · Comandas. Cada sub-aba lista só a sua modalidade (`GET /orders?orderType=`): uma comanda nunca mistura PF ou quilo com o cardápio fixo (ADR-0058 item 3). Ver "Aba Salão" em §8.9.

A aba inicial é a última usada no aparelho (o que permite a cozinha abrir direto na produção), **se ela ainda existe** para este tenant e este funcionário; senão, a primeira visível (`initialTab`, em `app/index.tsx`). O valor lembrado não é apagado: volta a valer se a aba voltar.

### Menu expansível (épico §2.1)

| Item | Rota | Permissão |
|---|---|---|
| Perfil do usuário | `menu/profile` (nome, PIN, trocar senha com `PUT /auth/me/password`, trocar de estabelecimento) | — |
| Dados do estabelecimento | `menu/tenant` (tipo só leitura, rótulos) | ver: `orders.view`; editar: `settings.manage` |
| Personalização | `menu/branding` (banner, foto de perfil, logo) | `settings.manage` |
| Funcionários | `menu/employees` | `employees.manage` |
| Perfis e permissões | `menu/roles` (somente leitura, ADR-0028) | — |
| Cardápio (fixo, lanchonete) | `menu/fixed-menu` (§8.10) | ver: `orders.view`; pausar: `catalog.availability`; cadastrar: `catalog.manage`. Módulo `FIXED_MENU` |
| Pratos e bebidas | `menu/products` | ver: `orders.view`; editar: `catalog.manage`. Módulo `MARMITA`, `PF`, `KILO` ou `DAILY_MENU` (o `Product` é o catálogo do restaurante, ADR-0056 item 4) |
| Tamanhos de marmita | `menu/sizes` | ver: `orders.view`; editar: `catalog.manage`. Módulo `MARMITA` |
| Cardápio do dia | `menu/menus/today` | `menu.manage` + `DAILY_MENU` |
| Cardápio semanal | `menu/menus/weekly` | `menu.manage` + `DAILY_MENU` |
| Histórico e reutilização de cardápios | `menu/menus/history` | `menu.manage` + `DAILY_MENU` |
| Clientes | `menu/customers` | `orders.view` |
| Página de pedidos | `menu/storefront` (EP-002 F-210) | ver e compartilhar: `orders.view`; alterar: `storefront.manage`. Aparece quando a página tem alguma seção (`storefrontSections`, `features/tenant/establishment.ts`, igual às `sections` do 06 §6.19): `MARMITA` com o módulo `MARMITA`; `A_LA_CARTE` (lanchonete, EP-003 fatia 5) com `FIXED_MENU` **e** `DELIVERY` (`MenuEntry.visible`) |
| Configuração de preços | `menu/pricing` (preço do quilo só com `KILO`, taxa de entrega) | `settings.manage` + `KILO` ou `MARMITA` |
| Formas de pagamento | `menu/payment-methods` | `settings.manage` |
| Histórico de operações | `menu/audit` | `audit.view` |
| Histórico de fechamentos | `closing/history` | `closing.view` |
| Configurações gerais | `menu/settings` (som, aviso dos pedidos do site com o app fechado, aparelho compartilhado, tamanho da fonte) | — |
| Aparelhos compartilhados | `menu/devices` | `devices.manage` |
| Rascunhos e pendências | `menu/drafts` | — |
| Assinatura e plano | `menu/subscription` | `subscription.view` |
| Encerrar sessão | ação | — |

---

## 8.9 Telas operacionais

Convenções:
- "Confirma" = `ConfirmDialog` com operação e valores (RF-012);
- [I]/[M] = passa por `useCriticalMutation` (§8.5);
- toda tela tem os estados *carregando* (skeleton), *vazio*, *erro* (com "Tentar de novo") e *offline* (dados do cache com o selo de horário).

### Aba Marmitas — `(tabs)/marmitas`

- **Dados:** `['orders', 'list', { orderType: 'MARMITA' }]` do expediente aberto (a lista comum só traz pedidos **aceitos**, padrão do `acceptanceStatus`), mais `['menus', 'current', 'MARMITA']` e a faixa `['orders', 'list', 'awaiting']`.
- **Layout:**
  - **faixa "Novos do site (n)"** no topo (abaixo);
  - filtro segmentado *Todos / A pagar / Entrega / Retirada*;
  - busca por nome;
  - cards `OrderCard` com número, cliente, entrega ou retirada, total, `PaymentBadge` (financeiro), `ProductionBadge` (produção), `SiteBadge` (pedido do site), `FulfillmentBadge` (atendimento) e o ponto de alerta; em entrega/retirada, o **próximo passo** do atendimento (abaixo);
  - FAB "Nova marmita".
- **Faixa "Novos do site"** (`NewWebOrdersSection`, ADR-0046 item 21, EP-002 RF-206). Sem pedidos aguardando, não ocupa espaço. Visível para `orders.view`; os botões só com `orders.accept` (sem ela: "Aguardando o balcão aceitar."). Um `WebOrderCard` por pedido:
  - selo "Site", entrega/retirada e a **contagem regressiva** até `acceptanceDeadline` ("Aceite em 9:41"; âmbar nos 3 min finais; "Prazo esgotado" no zero). A contagem usa o relógio do aparelho e é só aviso: os botões não somem no zero, quem decide é o servidor (`409 WebOrderExpired`);
  - cliente e total em destaque; itens, endereço, telefone com "telefone não verificado" (ADR-0044) e observação, lidos de `GET /orders/{id}` (a lista só traz `itemCount`, mostrado como "6 itens" enquanto o detalhe carrega). No pedido `A_LA_CARTE` do site (EP-003 fatia 5), o combo vem com as partes recuadas embaixo (`parts`: "1× X-Burguer" com "+ 1× Bacon" e "Obs.: Sem cebola", "1× Refrigerante Lata 350 ml · Coca-Cola Zero"), como no detalhe;
  - a forma de pagamento que o cliente escolheu (`expectedPaymentMethod`/`changeFor`, ADR-0044 item 19, EP-002 fatia 2): "Vai pagar em dinheiro, troco para R$ 50,00", "Vai pagar em dinheiro", "Vai pagar com Pix", "Vai pagar com cartão". É só intenção: **não** é pagamento e não muda o `PaymentBadge`; o recebimento continua pelo "Receber". Com `riskFlag = CAPTCHA_UNAVAILABLE` (ADR-0045 item 12), a linha discreta em âmbar "Verificação anti-robô indisponível no envio" (`WebOrderPaymentInfo`, também no detalhe);
  - entrega com a taxa da cotação da página (`deliveryFeeSource = DISTANCE`, ADR-0048 item 20, EP-002 fatia 4): "Entrega · 4,5 km · taxa R$ 3,60" (`DistanceFeeLine`, também no detalhe). Com `MANUAL` ou `FIXED_DEFAULT` não há distância;
  - **"Aceitar"** → Confirma ("Aceitar pedido do site?", cliente, atendimento, total) com o tempo estimado opcional em chips (*Sem estimativa / 15 / 30 / 45 / 60 min*, "o cliente vê") → `POST /orders/{id}/accept` [I][M] com `If-Match` = versão mais nova entre lista e detalhe. Sucesso: toast "Pedido do site aceito: #15", e o pedido sai da faixa e entra na lista (e na cozinha, pelo `OrderCreated`);
  - **"Recusar"** → Confirma de perigo com o motivo em chips (Item acabou, Fora da área de entrega, Muitos pedidos agora, Estamos fechando, Pedido suspeito, Outro motivo), a mensagem (opcional, 5–200 caracteres; obrigatória em "Outro"), a faixa "O cliente verá esta mensagem." e a prévia do que o cliente lê (em "Pedido suspeito", o texto não é mostrado) → `POST /orders/{id}/reject` [M];
  - `409 VersionConflict`: o `current` vira o texto do toast ("Já aceito por Bruno.", "Já recusado por Carla.", "O prazo acabou, o pedido expirou.", "O cliente desistiu deste pedido.") e nada é gravado; `409 WebOrderExpired` → "O prazo acabou, o pedido expirou."; `409 OrderNotAwaitingAcceptance` → texto pela extensão `acceptanceStatus`. Em todos, a faixa e o detalhe são recarregados;
  - resultado desconhecido do aceite: a pendência fica, o diálogo mostra "Verificando se o aceite entrou…" e confirmar de novo não reenvia (§8.5).
  - **"Possível duplicado"** (ADR-0046 item 21) ainda **não** aparece: o contrato não traz como saber se o mesmo telefone tem outro pedido nos últimos 30 min.
- **Sem cardápio** (`404 MenuNotFound`): o `MenuMissingCard` oferece "Usar o de ontem", "Usar o da semana passada" (`POST /menus/{id}/clone`), "Usar modelo semanal" e "Montar agora" (`menu/menus/today`), conforme `sources` (RN-003.2).
- **Primeiro uso — "Prepare seu restaurante"** (`docs/10-ux.md` D1): sem expediente aberto e com o cadastro incompleto (nenhum tamanho de marmita ativo **ou** nenhum prato principal ativo), quem tem `catalog.manage` vê o `SetupChecklist` no lugar do `NoBusinessDayCard`. Passos, cada um com uma frase de explicação e o atalho:
  1. Tamanhos de marmita (`/marmita-sizes`, feito com ≥ 1 ativo) → `menu/sizes` — "O preço da marmita vem do tamanho: P, M, G.";
  2. Pratos principais (`/products`, feito com ≥ 1 `MAIN_DISH` ativo) → `menu/products`;
  3. Formas de pagamento (só conferir, sem marca de feito) → `menu/payment-methods`, com `settings.manage`;
  4. Abrir o expediente → `business-day/open`, liberado depois dos passos 1 e 2 e com `cash.open`.

  O cardápio do dia vem depois da abertura, pelo `MenuMissingCard`. Sem `catalog.manage`, a pessoa vê o `NoBusinessDayCard` de sempre. Não há rota nova: tudo usa leituras que o app já faz.

### Nova marmita — `orders/new/marmita`

Formulário de uma página, **marmita primeiro** (`docs/10-ux.md` D5). O rascunho é salvo automaticamente.

1. **Tamanho:** blocos grandes com o preço (`/marmita-sizes`). Tocar num tamanho abre o `MarmitaBuilderSheet` já com ele escolhido:
   - tamanho (pode trocar), prato(s) principal(is) e acompanhamentos (multi-seleção) do cardápio do dia, com os indisponíveis desabilitados e riscados;
   - adicionais;
   - quantidade (`QuantityStepper`) e observação;
   - com o botão desabilitado, uma linha diz o que falta ("Escolha o prato principal").

   Cada marmita vira uma linha editável e duplicável ("+1 igual").
2. **Bebidas:** grade de bebidas disponíveis com stepper.
3. **Cliente:**
   - `CustomerPicker`: busca por telefone ou nome (`/customers?search=`), mostra as pendências do cliente ("Deve R$ 35,00");
   - com cliente salvo escolhido: **"Repetir último pedido"** — `GET /orders?customerId=&allDays=true&orderType=MARMITA&limit=1` e `GET /orders/{id}`; as marmitas e bebidas viram linhas do formulário, sem o que não está no cardápio de hoje ou não existe mais (avisa o que ficou de fora). Os preços são os de hoje;
   - ou nome e telefone livres + "Salvar cliente" (`saveCustomer`). Com o telefone completo (E.164) e nenhum cadastro escolhido, `POST /customers/lookup` com `{ "phoneNumber": e164 }` no corpo (leitura, sem `Idempotency-Key` nem `If-Match`; chave `['customers', 'byPhone', e164]`; só com `orders.create`, então a cozinha e o caixa nem perguntam) oferece "Este telefone é de um cliente cadastrado · Usar este cliente" (escolhe o cadastro e os endereços salvos, Q-313; nada muda sozinho); telefone novo: "o cliente é cadastrado pelo telefone ao registrar, sem endereço salvo" (o servidor vincula ou cria pelo telefone, ADR-0059 item 14);
   - **na entrega (marmita por telefone, Q-312)** o telefone é obrigatório ("Informe o telefone da entrega."); na retirada (balcão) continua "Telefone (opcional)".
4. **Atendimento:** Retirada / Entrega. Na entrega:
   - escolher um endereço salvo ou digitar um (rua, número, bairro, complemento, referência; os endereços salvos continuam, Q-313);
   - **taxa de entrega** (`DeliveryFeeField`): começa com a padrão de `['settings']` e **quem cria pode digitar outra** (Q-315; antes exigia `orders.delivery-fee.edit`). Igual à padrão vai `deliveryFee: null`; diferente, o valor ("Taxa digitada (a padrão é R$ 4,00). Depois de registrar, só gerente ou dono muda.").
4a. **Pagamento** (`ExpectedPaymentFields`, ADR-0059 item 5): forma prevista em chips, só as habilitadas (`enabledPaymentMethods`). **Obrigatória na entrega** ("Escolha a forma de pagamento prevista da entrega."), opcional na retirada (chip "Não informar"). Com dinheiro, "Troco para quanto?": "Sem troco", as três próximas cédulas e o `MoneyInput` "Troco para (opcional)", com "Levar troco: R$ 43,00"; abaixo da prévia → "O troco precisa ser para pelo menos R$ 57,00 (o total)." e não confirma. "É só para o entregador: nada fica pago." O corpo leva `expectedPaymentMethod` e `changeFor` (este só com `CASH` e valor; zero vira `null`). Rascunho antigo sem os campos é completado com `null` ao continuar.
5. **Observações do pedido.**
6. **Resumo fixo no rodapé:** "Prévia: R$ 55,00", calculada em centavos com os preços do cache, e o botão "Registrar R$ 55,00" → Confirma → `POST /orders` [I].

Sucesso → vai para `orders/[id]`, com o toast "Pedido #12 registrado".

Os problemas aparecem depois do primeiro "Registrar" e são recalculados a cada mudança (somem ao corrigir). O Confirma mostra a taxa ("(digitada)"), a forma prevista e o troco. `422 ValidationFailed` do servidor aparece no campo (`customerName`, `customerPhone`, `deliveryAddress`, `deliveryFee`, `expectedPaymentMethod`, `changeFor`); `422 PaymentMethodDisabled` → "Essa forma de pagamento está desabilitada." e as formas (`['settings']`) recarregam.

### Aba Entregas — `(tabs)/entregas` (ADR-0067)

Única aba do entregador. `GET /deliveries`, a cada 30 s e a cada evento do grupo `deliveries`. Duas seções: **Saiu para entrega** e **Prontos, esperando sair**. No card: número e nome, endereço, itens, observação, "Cobrar R$ 55,00 · Dinheiro" (ou "Já está pago. Não cobre nada."), o troco a levar, **Ver no mapa** (abre o app de mapas com a rua, o número, o bairro, a cidade e o CEP) e **Ligar**. **Entregue** só no que saiu, com confirmação e `If-Match`, só com internet. Sem `orders.view`, o cabeçalho não mostra o expediente e o app não consulta `/business-days/current` nem `/tenant/settings`. Pedido do site com `requiresCode`: a confirmação pede o **Código de entrega** (6 números) e continua aberta quando ele está errado. O mesmo campo aparece no "Entregue" do detalhe e dos cards; gerente e proprietário têm ali **Concluir sem o código**, com motivo. A chave fica em Página de pedidos → Entrega. Avisos com som: pedido pronto e saiu para entrega; o toque abre a aba.

### Aba Delivery — `(tabs)/delivery` (EP-003 fatia 4, ADR-0059 itens 10 a 12, RF-315)

- **Dados:** `GET /orders?orderType=A_LA_CARTE&fulfillmentType=DELIVERY&fulfillmentType=PICKUP` do expediente aberto (o `qs` repete o parâmetro de lista), com `fulfillmentType` de um só valor no filtro *Entrega*/*Retirada* e `fulfillmentStatus` nos chips (*Todos / Pendentes / Saiu para entrega / Entregues / Retirados*; o status que não existe no atendimento escolhido some e o filtro volta a *Todos*). Telefone (`origin: APP`) e site aceitos (`WEB`, selo "Site") na mesma lista.
- **"Novos do site"** no topo: o mesmo `NewWebOrdersSection` do EP-002, com `filters` = o escopo da aba (`['orders', 'list', 'awaiting', filtros]`, `acceptanceStatus=AWAITING_ACCEPTANCE`). A aba Marmitas passa `orderType=MARMITA`; a cozinha e o título da aba do navegador continuam com todos. Desde a fatia 5 do EP-003, os pedidos `A_LA_CARTE` da página da lanchonete (`origin: WEB`, `priceList: SITE`) chegam aqui: card com a árvore do combo, aceite e recusa iguais aos da marmita; aceito, entra na lista com o selo "Site". O detalhe mostra "Aguardando aceite", a árvore com o valor de cada combo (`itemTreeTotal`) e "Preços do site".
- **Card:** o `OrderCard` (número, cliente, total, `PaymentBadge`, `ProductionBadge`, `FulfillmentBadge`, o próximo passo do atendimento de `fulfillment.ts`) mais a linha da forma prevista `ExpectedPaymentLine`: "Paga com dinheiro · Levar troco para R$ 100,00 → troco R$ 43,00" (`changeFor − balance`, sem arredondar para zero; o troco some com o pedido quitado). A linha vale para toda entrega/retirada, inclusive na aba Marmitas. **"Troco para" abaixo do total** (`changeForBelowTotal: true`, ADR-0059 complementado em 2026-11-23, I2: um item, quantidade ou taxa incluído depois passou o total): a linha fica só "Paga com dinheiro" e o card mostra o alerta (`ChangeBelowTotalAlert`, `Banner` de aviso) "O troco para R$ 60,00 não cobre o total R$ 61,00 — confirme com o cliente", com o atalho "Editar troco" (`orders/[id]/edit`) para quem tem `orders.edit`, online, no pedido aceito; nunca um troco negativo ou zerado. Sem o campo (pedido guardado por um app anterior), o app compara o "troco para" com o total só para decidir o alerta.
- **FAB "Novo pedido"** (`orders.create`) → `orders/new/delivery`.

### Pedido por telefone — `orders/new/delivery` (EP-003 fatia 4, ADR-0059)

Lógica em `features/orders/delivery.ts` (sem plataforma), peças em `deliveryComponents.tsx`; itens com o mesmo cardápio e a mesma folha de montagem da comanda à la carte (`FixedMenuPicker`, `ALaCarteLineSheet`, `ALaCarteLineCard`).

1. **Telefone primeiro** (máscara BR). Completo → `POST /customers/lookup` com `{ "phoneNumber": "+55…" }` no corpo (o telefone nunca vai na URL; leitura sem `Idempotency-Key` nem `If-Match`; só com `orders.create`, a mesma permissão da tela): com cadastro, "Cliente cadastrado: Carla Souza" (e "Deve R$ X" se houver), e o **nome é preenchido uma vez, só se o campo estiver vazio**; nome digitado diferente → "O pedido vai com o nome digitado. O cadastro continua "Carla Souza" (muda só em Clientes)." (Q-314). Sem cadastro: "Telefone novo: o cliente é cadastrado ao registrar o pedido."
2. **Nome** (obrigatório).
3. **Entrega / Retirada.** Entrega: card "Endereço do último pedido" com "Usar endereço do último pedido" (`lastDeliveryAddress`, Q-313), os campos do endereço (`features/address/AddressFields.tsx`, ADR-0066: CEP primeiro, que preenche e trava rua, bairro, cidade e UF; o mesmo componente na marmita, na edição do pedido, no cadastro do cliente e no endereço do restaurante) e a taxa (`DeliveryFeeField`, como na marmita). Retirada: "sem endereço e sem taxa".
4. **Itens** do cardápio fixo, preço de balcão.
5. **Pagamento** (`ExpectedPaymentFields`, como na marmita): forma obrigatória na entrega, opcional na retirada; troco ≥ total.
6. **Observações.** Rodapé "Registrar R$ 57,00" → Confirma (cliente e telefone, atendimento, endereço, itens, taxa, forma prevista, troco, prévia; "A forma prevista não registra pagamento.") → `POST /orders` [I] com `orderType: A_LA_CARTE`, `customerId: null`, `saveCustomer: false`, `customerAddressId: null`, `deliveryAddress` (só na entrega), `deliveryFee` (`null` = padrão; `null` na retirada), `expectedPaymentMethod` e `changeFor`. O pedido nasce aceito, com número, e vai para a cozinha.
- **Rascunho e idempotência:** rascunho `NEW_ORDER_DELIVERY` ("Novo pedido por telefone" em Rascunhos) e `useCreateOrder` (chave, pendência, resultado desconhecido por `/operations` antes de reenviar). Erros como na marmita, mais os da comanda (`ProductUnavailable`, `ModuleNotEnabled` com `DELIVERY`).

### Aba Salão — `(tabs)/salao`

- **Layout:** segmentado pelos módulos (*PF / Quilo*, *PF / Quilo / Comandas* ou nenhum na lanchonete, §8.8), com a lista de comandas do expediente **da modalidade escolhida** (`GET /orders?orderType=PF|KILO|A_LA_CARTE&cancellationStatus=ACTIVE`; `isPaid=false` primeiro, depois as quitadas). Em *Comandas*, só as `DINE_IN`: o à la carte de entrega e retirada é da aba Delivery (ADR-0055 item 3).
- **Card:** o mesmo `OrderCard` nas três: mesa ou comanda, número, total, saldo e a situação (financeiro e produção).
- **FAB** (um só, segue o filtro, `docs/10-ux.md` D6): "Nova mesa" (PF), "Nova comanda" (quilo) ou **"Abrir comanda"** (à la carte → `orders/new/a-la-carte`).

### Nova mesa PF — `orders/new/pf`

1. Mesa (`tableLabel`, teclado numérico) e comanda opcional.
2. Pratos do cardápio PF em grade (nome + `pfPrice`), com stepper, observação e adicionais.
3. Bebidas.
4. "Abrir mesa" → Confirma → `POST /orders` [I].

### Abrir comanda à la carte — `orders/new/a-la-carte` (EP-003 fatia 3, ADR-0058)

Segue o fluxo do PF (ADR-0058 item 5), com itens **só do cardápio fixo** e preço de balcão (`priceList: COUNTER`). Lógica em `features/orders/aLaCarte.ts` (sem plataforma), peças em `aLaCarteComponents.tsx`.

1. Mesa (`tableLabel`) e/ou comanda (`tabNumber`), teclado numérico; nome do cliente opcional. Sem mesa nem comanda não vai ("Informe a mesa ou a comanda."). O balcão "para viagem" é uma comanda com número (Q-320).
2. **Cardápio** (`GET /fixed-menu?includeInactive=false`, `['fixedMenu', false]`) nas três partes do cadastro: **Pratos** por categoria (com o resumo de preço), **Bebidas** por tipo (um card por tamanho) e **Combos**. O que não está à venda (`isSellable: false`, sempre o do servidor) aparece **riscado, sem toque**, com o motivo: "Pausado", "Indisponível: todos os tamanhos pausados", "Indisponível: Batata frita G pausado" (os `name` dos componentes fora de venda). Tamanho, sabor e opção de adicional pausados aparecem desabilitados ("· pausado").
3. Tocar num item abre a **folha de montagem** (`ALaCarteLineSheet`), com o botão desabilitado dizendo o que falta:
   - **prato** → **tamanho** (chips com o preço; um só tamanho à venda já vem escolhido) → **adicionais** dos grupos do prato (`addonGroupIds`, de 0 a 10 por opção, "+ R$ 4,00"/"grátis") → **observação** → quantidade;
   - **bebida** → **sabor** (com o acréscimo, "Coca-Cola Zero + R$ 0,50"; obrigatório quando o tamanho tem sabores ativos). Bebida **sem** sabor entra direto, com o stepper na linha;
   - **combo** → para cada **parte de prato**, adicionais e observação próprios; para cada **parte de bebida**, o sabor; quantidade do combo. "Os adicionais são cobrados à parte, como o acréscimo do sabor."
4. Cada item vira uma linha ("Na comanda") com o nome no formato do snapshot do servidor ("Açaí 500 ml", "Refrigerante Lata 350 ml · Coca-Cola"), os adicionais, a observação, as partes do combo ("1× X-Burguer (+ 1× Bacon · Obs.: Sem cebola)"), a prévia, o stepper, "Editar"/"Sabor" e remover.
5. "Abrir comanda" → Confirma (mesa/comanda, cada linha com as partes e o valor, a prévia e "Preço de balcão. O total oficial vem do servidor.") → `POST /orders` [I] com `orderType: A_LA_CARTE`, `fulfillmentType: DINE_IN` e os itens `FIXED_DISH {dishId, dishSizeId, quantity, notes, groupAddons}`, `FIXED_BEVERAGE {beverageSizeId, beverageFlavorId, quantity, notes}` e `COMBO {comboId, quantity, parts}`. Em `parts` vão só os componentes com escolha (prato com observação ou adicional; bebida com sabor), como permite o 06.
- **Prévia** em centavos com os preços do cache: prato (preço único ou do tamanho) + adicional × quantidade; bebida = tamanho + acréscimo; combo = preço fechado × quantidade + acréscimo do sabor × parte × combo + adicional × parte × combo (2 combos com bacon e Coca Zero = R$ 73,00). Só prévia.
- **Rascunho e idempotência**: o mesmo mecanismo do PF (ADR-0010/0011): rascunho `NEW_ORDER_A_LA_CARTE` a cada mudança, "Continuar rascunho de 11:42?", `useCreateOrder` (`useCriticalMutation`, `Idempotency-Key`, pendência, resultado desconhecido resolvido por `/operations` antes de qualquer reenvio).
- **Erros:** `422 ProductUnavailable` → o `detail` do servidor ("X-Burguer + batata + refri está indisponível. Pausado: Batata frita P.") e o cardápio (`['fixedMenu']`, e também `['menus']`/`['products']`) recarrega, para o item já aparecer desabilitado; `403 ModuleNotEnabled` → "Comandas à la carte não está habilitado neste estabelecimento." (e o `me` recarrega); `422 ValidationFailed` → a primeira mensagem do servidor.

### Nova comanda de quilo — `orders/new/kilo`

1. Mesa e número da comanda física (`tabNumber`).
2. `WeightInput`: o usuário digita em kg com 3 casas ("0,452") e o app envia `weightGrams: 452`. A prévia por pesagem usa o preço/kg de `['settings']`. Sem preço configurado → aviso com link para `menu/pricing`.
3. Bebidas (opcional).
4. "Registrar comanda" → Confirma → `POST /orders` [I].

### Detalhe do pedido — `orders/[id]`

- **Cabeçalho:** "#12 · Marmita · Entrega" ("Pedido do site · Marmita · Entrega" enquanto não há número), cliente/mesa, telefone ("telefone não verificado" em pedido `WEB`), a forma de pagamento esperada, o aviso de anti-robô e "Entrega · 4,5 km · taxa R$ 3,60" (os mesmos da faixa), "por Ana" ou "pelo site" (`createdBy: null`), `SiteBadge`, `ProductionBadge`, `PaymentBadge` (só em pedido aceito) e `FulfillmentBadge` lado a lado, com formas e cores distintas (RNF-001).
- **Aceite (pedido do site, ADR-0046):** aguardando → card "Aguardando aceite" com a contagem e "Aceitar"/"Recusar" (os mesmos da faixa); aceito → faixa "Pedido do site aceito por Bruno às 12:03 · pronto em ~30 min"; recusado, expirado ou desistência → faixa com o desfecho ("Recusado por Carla: Item acabou — "A costela acabou."", "Ninguém aceitou no prazo", "O cliente desistiu") e "Não é venda". **Enquanto não é `ACCEPTED`, nenhuma escrita aparece** (itens, receber, editar, cancelar): o servidor responde `409 OrderNotAccepted` (item 4); só "Histórico" fica no menu.
- **Atendimento** (entrega/retirada aceitas e ativas, pedidos do site **e** do app, uso opcional, ADR-0046 itens 18 e 20): card com o status ("Pendente", "Pronto para retirar" — derivado de `isReadyForPickup` —, "Saiu para entrega · 12:15", "Entregue", "Retirado") e os botões de `features/orders/fulfillment.ts`:
  - entrega: "Saiu para entrega" → "Entregue"; com saída, também "Voltou sem entregar"; entregue: "Desfazer "Entregue"" (correção);
  - retirada: "Retirado"; retirado: "Desfazer "Retirado"";
  - produção não concluída: o avanço vira **"Concluir e marcar saída"/"Concluir e marcar retirado"** (`completeProduction: true`) para quem também tem `production.update`; sem ela, "fica disponível quando a cozinha concluir";
  - Confirma com "Atendimento: Pendente → Saiu para entrega" (e "Produção: Em produção → Concluído" no concluir e marcar) e a nota "O financeiro não muda" → `PATCH /orders/{id}/fulfillment` [M]. `409 ProductionNotCompleted` (a cozinha voltou o status) mostra a mensagem no diálogo e recarrega o pedido.
- **Depois da saída** (`OUT_FOR_DELIVERY`, `DELIVERED`, `PICKED_UP`): "Adicionar itens" some e a barra explica "O pedido já saiu: para incluir itens, crie outro pedido."; a tela de inclusão mostra o mesmo aviso e trava o envio; "Editar dados" não oferece trocar entrega ↔ retirada. Se a saída acontecer com a tela aberta, o `409 OrderAlreadyDispatched` mostra "Este pedido já saiu (ou foi retirado). Para incluir itens, crie outro pedido." (item 19).
- **Lista de itens:** composição, observação e adicionais.
  - **À la carte (árvore do 06 §6.9):** prato avulso com os adicionais de grupo e a observação; bebida com o sabor no nome; o **combo** com as **partes recuadas** embaixo (nome com tamanho/sabor, adicionais, observação e o acréscimo "+ R$ 1,00" quando houver). O valor da linha do combo é a árvore inteira, somando os `lineTotal` da API (R$ 73,00); o app não recalcula.
  - Ações por item (`orders.edit`, pedido não pago): alterar quantidade/observação (`PATCH …/items/{itemId}` [M]) e remover (`DELETE` [M]). Ambas passam pelo Confirma. No à la carte (ADR-0058 item 10, `itemEditMode`): o **combo** muda só a quantidade (reprecifica a árvore) e "Remover combo" ("O combo sai inteiro: as partes e os adicionais delas também."); a **parte de prato** muda só a observação (sem quantidade e sem remover: a parte não sai sozinha); a **parte de bebida** não tem ação. **Trocar o sabor de uma parte = remover o combo e incluir de novo** (Q-322): o app não oferece edição de parte, e a folha do combo diz isso.
  - Pesagens (quilo), com remover.
- **Bloco financeiro:** total, pago, saldo, lista de pagamentos (estornados riscados, com o motivo).
- **Barra de ações** (cada botão some sem permissão e fica desabilitado offline ou em somente leitura):
  - "Adicionar itens" → `orders/[id]/add-items` (bebidas, marmitas/PFs, adicionais em linha existente) → `POST …/items` [I][M], com várias inclusões numa só confirmação (RN-012.3). Na comanda à la carte (`AddALaCarteItems`): o mesmo cardápio e a mesma folha de montagem da abertura (pratos, bebidas, combos), mais **"Adicionais em pratos do pedido"**: chips dos pratos avulsos e das **partes de prato** dos combos que têm grupo de adicionais ("2× X-Burguer (X-Burguer + batata + refri)") → opções do grupo → `GROUP_ADDON {parentOrderItemId, addonOptionId, quantity, notes: null}`, com a prévia pela quantidade dos antepassados (Bacon numa parte de combo 2× = R$ 8,00). Não há parte nova num combo registrado. Rascunho `ADD_ITEMS` com "Continuar rascunho"; `409 VersionConflict` → `ConflictSheet` com o `current`, sem reenvio;
  - "Pesagem" (quilo) → `orders/[id]/weighings` → `POST …/weighings` [I][M];
  - "Receber" → `orders/[id]/pay`;
  - "Editar dados" → `orders/[id]/edit` (`PATCH /orders/{id}` [M]). Entrega ↔ retirada só aparece com o módulo do novo atendimento (marmita: `MARMITA`; à la carte: `DELIVERY`); sem ele, o atendimento aparece como texto. `403 ModuleNotEnabled` mostra "{módulo} não está habilitado neste estabelecimento." e recarrega o `me`; na entrega/retirada não quitada, também a **forma prevista e o "troco para"** (`ExpectedPaymentFields`, ADR-0059 complementado em 2026-11-23, I1; detalhes no item "Delivery por telefone" abaixo);
  - "Histórico" → `orders/[id]/history`;
  - menu ⋯: "Cancelar pedido" (`orders.cancel`, motivo obrigatório; com pagamentos, explica que é preciso estornar antes).
- **Delivery por telefone (EP-003 fatia 4):** o cabeçalho mostra a forma prevista de qualquer pedido ("Vai pagar em dinheiro, troco para R$ 100,00", agora também nos do app) e, com dinheiro e saldo, "Levar troco para R$ 100,00 → troco R$ 43,00" (`changeFor − balance`). No bloco financeiro, "Entrega (taxa digitada)" quando `deliveryFeeSource = MANUAL`. "Editar dados" vale também para o à la carte de entrega/retirada (cliente, telefone, entrega ↔ retirada, endereço). A **taxa depois de registrado** só fica editável com `orders.delivery-fee.edit` (Q-315) e só vai no `PATCH` quando muda (o Confirma mostra "R$ 5,00 → R$ 7,00"); sem a permissão, "Taxa de entrega: R$ 5,00. Depois de registrado, só gerente ou dono muda a taxa." e o campo não vai. `403 PermissionDenied` → "Você não tem permissão para isso. Peça a um gerente."
- **Forma prevista e "troco para" editáveis (2026-11-23, I1):** em `orders/[id]/edit`, a entrega/retirada não quitada (do app ou do site já aceito) mostra o `ExpectedPaymentFields` com a forma e o troco gravados. Só vai no `PATCH` o que mudou (`expectedPaymentPatch`): a forma quando muda ou quando o pedido vira entrega (Q-316: a forma vai no mesmo `PATCH`); o "troco para" só com dinheiro e quando muda ("Sem troco" → `changeFor: null`). **Saindo de dinheiro, o campo do troco some e o `changeFor` não vai** (o servidor apaga o gravado). Antes do Confirma (`expectedPaymentEditIssues`): virar entrega sem forma → "Escolha a forma de pagamento prevista da entrega." (uma entrega antiga sem forma continua editável nos outros campos); forma fora das habilitadas; "troco para" **editado** abaixo do total resultante (`editedTotalCents`: itens + a taxa que fica) → "O troco precisa ser para pelo menos R$ 57,00 (o total)." (o gravado abaixo do total não trava a edição). O Confirma mostra "Forma prevista: Dinheiro → Pix" e "Troco para: R$ 100,00 → Sem troco". `422` em `expectedPaymentMethod`/`changeFor` aparece no campo; `422 PaymentMethodDisabled` → "Essa forma de pagamento está desabilitada." e recarrega as formas; `409 OrderAlreadyPaid` (quitado com a tela aberta) → "Este pedido já foi quitado. Para corrigir, estorne um pagamento." e recarrega o pedido (a tela passa a "só observação, mesa e comanda"). No detalhe, com `changeForBelowTotal`, o alerta do card substitui o "Levar troco para…", com o mesmo atalho "Editar troco".
- **Expediente do pedido já fechado (ADR-0065, `useIsDayClosed`):** faixa "O expediente deste pedido já foi fechado. Só é possível receber ou estornar."; somem as ações por item, o atendimento, "Adicionar itens", "Pesagem", "Editar dados" e "Cancelar pedido". Continuam "Receber", "Pagamentos e estornos" e "Histórico".
- **Pedido pago:** itens e valores ficam em modo leitura, com a faixa "Pedido quitado. Para corrigir, estorne um pagamento."
- **Alertas:** com `pendingAlertCount > 0`, a faixa "Este pedido mudou" leva a `orders/[id]/alerts`, que mostra as mudanças (`summary`/`details`) e o botão "Ciente" (`POST …/alerts/acknowledge`). `404 NotFound` (pedido inexistente) mostra "Não encontrado." e recarrega `['orders']` e `['production']`; a lista de pagamentos (`GET /orders/{id}/payments`) com `404` simplesmente não aparece (o próprio pedido já mostra o erro).

### Receber — `orders/[id]/pay`

- **Saldo em destaque.** Formas de pagamento habilitadas (`['settings']`) em botões grandes.
- **Valor:** `MoneyInput`, pré-preenchido com o saldo.
- **Dinheiro:** campo "Recebido" opcional, com atalhos "Exato" e as três próximas cédulas acima do valor (de R$ 5, 10, 20, 50, 100, 200), e o troco em destaque ("Troco R$ 15,00").
- **"Dividir conta":**
  - *Igual entre N pessoas*: gera N parcelas (a última absorve os centavos);
  - *Por itens* (`itemSplit.ts`): em cada linha (item com adicionais, pesagem, taxa de entrega), quantas **unidades** a pessoa da vez paga; "Dividir" reparte cada unidade em até 20 partes ("1/3 Coca-Cola 2 L"). Quem toca em "Dividir" já fica com uma parte. "Marcar tudo o que falta" cobra o saldo. Depois de receber, a tela segue em "Por itens", com o que já foi pago descontado ("falta 2/3"); o estorno devolve. Recebimento sem item marcado (outro aparelho, valor livre) aparece como aviso e só abate do saldo.

  Cada parcela vira um pagamento separado com `label` "Pessoa N" ou o resumo dos itens (até 30 caracteres), confirmado um a um. Cada um é uma `useCriticalMutation` própria e usa a versão devolvida pelo anterior.
- "Confirmar recebimento" → Confirma ("Receber R$ 35,00 em dinheiro do pedido #12? Troco R$ 15,00") → `POST /orders/{id}/payments` [I][M].
- **Forma prevista** (site ou telefone, ADR-0059 item 8): vem **pré-selecionada** como sugestão, se estiver habilitada, com "Forma prevista: Dinheiro, troco para R$ 100,00. Confira o que chegou antes de confirmar."; o "troco para" vira mais um atalho de "Cliente deu". Nada é registrado sem o Confirma: a forma prevista nunca cria pagamento.
- **"Voltar"** embaixo do botão de receber, sempre; com o pedido quitado, vira o botão principal.
- **Pedido de outro dia** (fiado, RF-011): a confirmação avisa "Pedido de 26/10. O recebimento entra no caixa de hoje."
- **Estornar** (lista de pagamentos, `payments.reverse`): motivo → Confirma → `POST /payments/{id}/reverse` [I][M].

### Aba Pedidos (produção) — `(tabs)/pedidos`

- **Dados:** `['production', businessDayId]` (`GET /production/orders`).
- **Layout:** três colunas no tablet (largura ≥ 720 dp); no celular, um segmentado **Abertos (n) / Em produção (n) / Concluídos (n)** mostra um grupo por vez (`docs/10-ux.md` D7). Cada grupo vai do mais antigo para o mais novo (RN-007.4/7.5).
- **`ProductionCard`:**
  - número grande, rótulo (cliente/mesa), há quanto tempo foi criado ("há 12 min");
  - itens com composição e observações em destaque;
  - selo de alerta, que expande as mudanças e permite dar ciência ali mesmo.
- **Ação:** um botão de avanço ("Iniciar" → "Concluir"), e "Voltar status" no menu do card. Ambos passam pelo Confirma (RN-007.3) e chamam `PATCH /orders/{id}/status` [M].
- **Pedidos do site e atendimento (ADR-0046):** o painel só traz pedidos aceitos, ordenados pelo aceite. No topo, a faixa "Novos do site (n)" **recolhida** (só a contagem; "Ver" abre os cards; a cozinha não tem `orders.accept` e vê "Aguardando o balcão aceitar."). O card leva o selo "Site" e o selo de atendimento; nos **concluídos** de entrega/retirada, o avanço do atendimento ("Saiu para entrega", "Entregue", "Retirado") aparece no próprio card, com Confirma; as voltas ficam no detalhe.
- **À la carte (ADR-0058 itens 11 e 12):** o servidor já manda a lista normal dos pratos avulsos e das **partes de prato** com preparo, com o tamanho no nome ("Açaí 500 ml", "Batata frita P"), os adicionais de grupo e a observação, a quantidade da parte já multiplicada pelo combo; sem a linha do combo, sem bebidas e sem preço. O card só mostra o que vem (o rótulo sem `label` é "Comanda").
- **Comportamento da aba:** `useKeepAwake`, som (§8.6) e fonte maior, ajustável em `menu/settings`.

### Aba Fechamento — `(tabs)/fechamento`

- **Dados:** `['closing', 'summary', current]`.
- **Layout** (as tabelas do épico RF-010 viram cards):
  1. **Por modalidade:** Marmitas / PF / Quilo / **Salão / Delivery / Retirada** (o à la carte pelo atendimento) / **Total**, com Vendido, Recebido e Pendente. O servidor manda sempre as seis linhas; o app mostra as dos módulos do estabelecimento (Salão com `A_LA_CARTE`; Delivery e Retirada com `DELIVERY`) e as que tiveram movimento (`visibleOrderTypeRows`, também no mensal). Fechamento de antes de 2026-12-26 mostra a linha única "À la carte" (Q-311 revista). Abaixo do total, **"Vendido pelo site (já no total)"** (`siteSoldTotal`, ADR-0057 item 12: desde 2026-11-23, M1, só os itens a preço de site, **sem a taxa de entrega**) e **"Taxa de entrega do site (já no total)"** (`siteDeliveryFeeTotal`, já contida nas taxas de entrega), pelo `SiteSalesLines` (informativos, a cobrança e a base dela estão em aberto, Q-310); o resumo ou fechamento antigo sem um dos campos não mostra a linha dele;
  2. **Por forma de pagamento:** Dinheiro / Pix / Cartão, com estornos;
  3. **Caixa físico:** saldo inicial, recebido em dinheiro, suprimentos, retiradas, estornos em dinheiro, **esperado**;
  4. "Recebido de dias anteriores", Cancelamentos e Estornos;
  4a. **Pedidos do site e entregas** (só quando algum número não é zero; informativo, fora do vendido, RF-210, ADR-0046 itens 13 e 20): aguardando aceite (`webOrders.awaitingAcceptanceCount`, só no parcial), recusados ao fechar (`autoRejectedCount`, só no finalizado), não aceitos (`notAcceptedCount`) e "N entregas sem marcação de entregue" (`unmarkedDeliveryCount`);
  5. Botões: "Suprimento/Retirada" → `closing/cash-movement` ([I], motivo obrigatório); "Fechar expediente" → `closing/finalize` (`closing.finalize`); "Histórico".
- O resumo é atualizado por `ClosingUpdated`, ou puxando para baixo.

### Fechar expediente — `closing/finalize`

- **Passo 1, conferir:** o resumo, em modo leitura, e um aviso se existirem pedidos pendentes ("3 pedidos ficarão pendentes: R$ 220,00") e outro se houver pedidos do site aguardando aceite ("2 pedidos do site aguardando aceite serão recusados.", ADR-0046 item 13). O fechamento não fica bloqueado por eles; o mesmo aviso se repete no Confirma.
- **Passo 2, contar o dinheiro:** "Quanto há no caixa?" (`MoneyInput`), com uma calculadora opcional de cédulas e moedas que soma quantidades por valor de face. Mostra a diferença em tempo real, com cor e texto ("Faltam R$ 10,00").
- **Diferença ≠ 0:** justificativa obrigatória, com no mínimo 5 caracteres (RN-010.13).
- "Fechar expediente" → Confirma (valores e diferença) → `POST /closing/finalize` [I][M].
- `409 VersionConflict` → "Houve movimentação enquanto você conferia" → recarrega o resumo e volta ao passo 1.
- **Sucesso:** tela de comprovante (`closing/[id]`) e "Abrir próximo expediente".

### Abrir expediente — `business-day/open`

- **Saldo inicial**, sugerido com o dinheiro contado no último fechamento, se houver.
- "Abrir" → Confirma → `POST /business-days` [I].
- `409 BusinessDayClosedToday` → "Já houve um expediente hoje. Abrir outro?" → reenvia com `confirmSameDate: true` e uma **key nova**.
- **Sucesso:** informa os cardápios materializados ("Cardápio de marmitas criado a partir do modelo de terça").

### Histórico — `closing/history`, `closing/[id]`, `closing/monthly`

- **Lista:** fechamentos por data (`GET /closing/history`), com o total vendido e a diferença de caixa (vermelho quando ≠ 0).
- **Detalhe:** o mesmo layout do resumo, em modo leitura, com ajustes posteriores e o botão "Registrar ajuste" (`closing.adjust`, `POST /closing/{id}/adjustments` [I]).
- **Mensal:** seletor de mês, com totais (inclusive "Vendido pelo site" e "Taxa de entrega do site", somas dos snapshots do mês, `SiteSalesLines`), a lista por dia e "Por modalidade" com as mesmas linhas do resumo.

---

## 8.10 Telas de gestão (menu)

| Rota | Lista / formulário | API |
|---|---|---|
| `menu/products` | Abas Pratos / Acompanhamentos / Bebidas / Adicionais; busca; toggle de disponibilidade na própria linha (`PATCH` [M]). Editar exige `catalog.manage` **e** um módulo do catálogo (`MARMITA`, `PF`, `KILO` ou `DAILY_MENU`, `PRODUCT_CATALOG_MODULES`): a lanchonete pura não tem a entrada no menu e, por link direto, vê a lista e o formulário só leitura (o servidor daria `403 ModuleNotEnabled` no `POST`/`PATCH` e no `image-upload`) | `GET/POST/PATCH /products` |
| `menu/products/new`, `[id]` | Nome, tipo (bloqueado após venda), categoria, preço (regras por tipo, ADR-0020), "vai para a cozinha?", **"Aparece na página"** (`isVisibleOnPage`, só na edição do adicional; na bebida é o "Vende no site", abaixo; ADR-0044 item 5: vai no `PATCH`; o `POST` não tem o campo e o produto nasce visível; pratos e acompanhamentos mostram a nota "aparecem quando estão no cardápio do dia"; na lista, "· fora da página"), foto (câmera/galeria → `expo-image-manipulator` reduz para 1024 px JPEG 80% → `image-upload` → `PUT` no R2 → `PATCH imageStorageKey`; `features/catalog/imageUpload.ts`, o mesmo do prato e do combo). **Bebida (EP-003, Q-307):** o `isVisibleOnPage` é o "Vende no site" (`SiteSaleField`), com o preço de site **`>= 0`** (ADR-0057 item 2 complementado em 2026-11-23, I6: `0,00` vale, cortesia no site; `SiteSaleField` com `allowZero`, ligar a chave não troca o valor). O campo mostra o preço gravado ou, sem ele, o de balcão; **só vai no corpo quando a pessoa mexe** (sem mexer, o servidor grava o de balcão, mesmo `0,00`) e, mexido, vai como está, também `"0.00"`. No `POST`, "Preço no site" com a mesma regra (a bebida nasce vendendo no site); na lista, "· site R$ 6,50". Os demais preços de site continuam `> 0`. O adicional continua com "Aparece na página" e sem preço de site (Q-308) | |
| `menu/sizes` | Tamanhos P/M/G com preço e ordem; **"Vende no site"** e preço de site em cada tamanho (`SiteSaleField`, ADR-0057; na lista, "Site: R$ 21,90" / "Não vende no site"). O formulário **sempre envia `sellsOnSite`**, também no `POST` (`false` sem ligar a chave; ADR-0057 item 2 complementado em 2026-11-23: o servidor cria fora do site o tamanho sem a chave). Sem tamanho ativo que vende no site, a faixa "Nenhum tamanho de marmita vende no site…" (a página não ativa, 06 §6.18) | `/marmita-sizes` |
| `menu/fixed-menu` e filhas | **Cardápio da lanchonete** (EP-003 fatia 2). Ver abaixo | `/fixed-menu/*` |
| `menu/starter-items` | **Monte seu cardápio** / **Itens prontos** (ADR-0064). Ver abaixo | `/starter-items`, `/starter-items/import` |
| `menu/menus/today` | Duas abas (Marmita / PF): itens do dia em seções Pratos e Acompanhamentos; "+ Adicionar do catálogo"; **"+ Novo prato"** abre `products/new` em modal e volta com o prato já incluído (RN-002.4/3.7); toggle "acabou" (`PATCH /menus/{id}/items/{itemId}`); preço de PF editável | `GET /menus/current`, `PUT …/items`, `POST /menus` |
| `menu/menus/weekly` | 7 dias × 2 tipos; cada célula abre o editor do modelo | `GET /menus?kind=WEEKLY_TEMPLATE`, `POST /menus` |
| `menu/menus/history` | Dias anteriores; "Usar para hoje/amanhã" e "Salvar como modelo de quarta" | `GET /menus?kind=DAILY`, `POST /menus/{id}/clone` |
| `menu/customers`, `[id]` | Busca; detalhe com endereços, pendências ("Receber" leva ao pedido) e "Anonimizar" (`settings.manage`, com confirmação forte digitando o nome) | `/customers/*` |
| `menu/employees` | Lista ativa/inativa; detalhe com perfis (multi-seleção), desativar/reativar, "Gerar código de redefinição de senha" | `/employees/*` |
| `menu/employees/invite` | Perfis → `POST /employees/invitations` → tela com código grande, link e botão "Enviar pelo WhatsApp" (`Share.share` com texto pronto); lista de convites pendentes com revogar | `/employees/invitations*` |
| `menu/roles` | O que cada perfil pode fazer, em linguagem simples | `GET /roles` |
| `menu/pricing`, `menu/payment-methods` | Preço do quilo, taxa padrão, formas habilitadas | `PATCH /tenant/settings` [M] |
| `menu/tenant` | Dados do estabelecimento: nome, documento, cidade/UF, fuso; **Tipo de estabelecimento** (`behaviors`, só leitura: "O tipo é escolhido no cadastro…", sem botão de troca nem de contratação, ADR-0054 itens 4 e 5 e ADR-0017); **Rótulos** (chips dos comportamentos habilitados, pelo menos um; sem `settings.manage`, a lista em texto). Um "Salvar" para tudo; `labels` só vai no corpo quando mudou (troca o conjunto inteiro). A mutação fica fora do formulário; `409` → "Outra pessoa alterou os dados do estabelecimento…", o formulário volta com o servidor e nada é reenviado | `GET/PATCH /tenant` (If-Match) |
| `menu/branding` | **Personalização** (ADR-0063): banner (só com página de pedidos), foto de perfil e logo do cabeçalho, cada uma com prévia, "Enviar"/"Alterar" e "Remover". O app corta no centro (3:1 e 1:1), reduz e grava na hora | `POST /tenant/images/upload` → `PUT` no R2 → `PATCH /tenant` (If-Match) |
| `menu/audit` | Filtros (tipo, funcionário, período); linhas "Ana estornou R$ 35,00 do pedido #12 — 28/10 10:05" | `GET /audit-logs` |
| `menu/subscription` | Situação, dias restantes e texto de orientação. **Sem preço, plano ou link** (ADR-0017) | `GET /subscription` |
| `menu/drafts` | Rascunhos (continuar / descartar) e pendências (verificar / reenviar / descartar com confirmação) | SQLite + `GET /operations/{key}` |
| `menu/settings` | Som de pedidos, tamanho da fonte da cozinha, "Avisar pedidos do site com o app fechado" (§8.6 "Push dos pedidos do site"), modo compartilhado, versão do app | local; a chave do push vai no `PUT /devices/push-token` |
| `menu/storefront` | **Página de pedidos** (EP-002 F-210, RF-205, US-208/US-209). Ver abaixo | `GET/PUT /storefront` [M] |

**`menu/storefront` — Página de pedidos** (`features/storefront`, ADR-0044, ADR-0048; tela de gestão, §8.5 exceção):

- **Estado** (`status` do `GET`) num `Banner`: Aberta / Pausada / Fechada agora (sem expediente; atalho "Abrir expediente" com `cash.open`) / Desativada (página inativa) / Indisponível (página ativa, mas a assinatura não permite: texto de orientação, sem preço, ADR-0017).
- **Chaves rápidas** (só com `storefront.manage`): "Página ativa" (o texto de apoio segue o valor salvo: "Ativa: quem abre o link vê o cardápio do dia e pode pedir." / "Desativada: o link mostra “indisponível”."), "Pausar pedidos pelo site" e, com `offersDelivery`, "Pausar entrega" (`isDeliveryEnabled`, RN-205.2: a página fica só com retirada). Cada uma passa por `confirmAction` e manda o **objeto inteiro do servidor** com só a chave trocada (`isPageActive` / `isAcceptingOrders` / `isDeliveryEnabled`), com `If-Match`. Travadas enquanto o formulário tem alteração não salva ("Salve ou desfaça as alterações abaixo…"), para nunca gravar edição pela metade. Ativar sem endereço completo ou sem algo que vende no site numa das seções volta `422` em `isPageActive`; a mensagem do servidor aparece logo abaixo das chaves. Antes disso, `SiteSaleWarnings` avisa por seção (`storefront.ts`: `marmitaSectionReady`, `aLaCarteSectionReady`, `siteSaleWarnings`), lendo só a lista da seção que existe: `MARMITA` sem tamanho ativo que vende no site (`['marmitaSizes']`) → "Nenhum tamanho de marmita vende no site…" com o atalho "Abrir tamanhos de marmita" (EP-003, ADR-0057 item 3); `A_LA_CARTE` sem prato ativo que vende no site (no prato com tamanho, um tamanho ativo), nem combo ativo que vende no site (`['fixedMenu', true]`; a pausa não conta, só bebida não basta, RN-316.5/Q-318) → "Nenhum prato ou combo vende no site…" com o atalho "Abrir o Cardápio" (`menu/fixed-menu`). Os atalhos só com `catalog.manage`. Com os dois comportamentos, a seção vazia que não impede a ativação (a outra tem o que vender) vira um aviso informativo ("O cardápio fixo não aparece na página…"). Na lanchonete, os textos dizem "o cardápio" em vez de "o cardápio do dia" (`pageMenuWord`).
- **Link** `{EXPO_PUBLIC_PUBLIC_PAGE_BASE_URL}/{slug}` (padrão `http://localhost:3000` só em `__DEV__`; fora dele, sem a variável, a tela diz que o endereço não está configurado e não mostra link nem QR: o domínio é lacuna do ADR-0051 item 8). "Compartilhar link" (`lib/share.ts`: `Share` no celular; `share.web.ts`: `navigator.share`, senão copia e mostra "Link copiado"). "Mostrar QR code": `QrCode` (`qrcode-generator`, JavaScript puro, sem módulo nativo e sem novo build do Dev Client), preto no branco com margem de 4 módulos, inclusive no tema escuro; na web, "Imprimir QR code" abre uma folha com nome, QR (SVG) e link (`printQr.web.ts`); no celular, a orientação é mostrar no balcão ou tirar um print.
- **Formulário** (um "Salvar" para tudo, `PUT /storefront` [M] com o objeto inteiro): slug (normalizado ao digitar: minúsculas, sem acento, espaço vira hífen; formato conferido na tela, reservados e em uso só o servidor sabe), com a prévia do link e os links antigos (`previousSlugs`); trocar o slug pede confirmação ("o antigo continua levando para a página; depois de 5 trocas, só pelo suporte"); nome público; telefone de contato (máscara BR → E.164); horário (texto livre, "só informativo"); endereço (rua, número, complemento, bairro, cidade, UF, CEP com máscara); "Retirada no balcão"; "Entrega" (`offersDelivery`) e, ligada, a regra da taxa (ADR-0048): segmentado *Por distância* / *Taxa fixa* (`feeMode`); por distância, "Preço por km" (`MoneyInput`, zero vai `null`), "Taxa mínima" e "Raio máximo em km (opcional)" (digitado "6" ou "6,5", enviado `"6.0"`/`"6.5"`, vazio = `null`); taxa fixa mostra a `defaultDeliveryFee` de `['settings']` ("a taxa padrão de Configuração de preços", sem mapa). Erros `422` aparecem no campo (`errors` com as chaves `slug`, `publicName`, `contactPhone`, `address.state`, `delivery.maxDistanceKm`…). **O formulário nunca manda `location`**: sem o campo, o servidor mantém o ponto salvo; mudar o `address` o descarta e a API geocodifica de novo (06 §6.18).
- **Entrega pela página** (`pageDelivery`, do que está salvo): disponível → "A página oferece entrega agora."; senão, `missing` em linguagem simples, numa frase: "Para entregar pela página: ligue a entrega, informe o preço por km e confirme o ponto do restaurante." (`DELIVERY_OFF`, `PRICE_PER_KM`, `CONFIRMED_LOCATION`), e `MAPS_PROVIDER` à parte: "Cálculo de distância não configurado no servidor." Salvar com algo faltando não é erro.
- **Ponto do restaurante** (só com entrega por distância; ADR-0048 item 3). **Sem mapa nativo** (`react-native-maps` mudaria o fingerprint e exigiria novo build): as coordenadas com 6 casas e o selo "não confirmado"/"confirmado"; **"Ver no mapa"** abre `https://www.google.com/maps/search/?api=1&query=lat,lng` com `Linking.openURL` (navegador ou app de mapas; na web, nova aba); **"Confirmar este ponto"** (`confirmAction`) manda o objeto inteiro do servidor com `location: { latitude, longitude, isConfirmed: true }`. Sem ponto (endereço incompleto, não encontrado ou provedor desligado): orientação para salvar o endereço completo. **Modo avançado** "Corrigir o ponto à mão": latitude e longitude (ponto ou vírgula, arredondadas a 6 casas, −90…90 / −180…180), "Ver este ponto no mapa" e "Usar este ponto" (grava confirmado). Como as chaves rápidas, travado enquanto o formulário tem alteração não salva.
- **Conflito:** as mutações ficam no componente da tela, fora do formulário (que remonta a cada versão), para o aviso sobreviver à recarga. `409 VersionConflict` → o `current` entra no cache, o formulário volta com o que está no servidor e a faixa diz "Outra pessoa alterou a página enquanto você editava. Nada foi gravado…". Nunca reenvia sozinho.
- **Modo leitura** (só `orders.view`, ou assinatura em somente leitura): estado, link, compartilhar e QR; campos travados, sem chaves e sem "Salvar".

**`menu/starter-items` — Monte seu cardápio** (`features/starterItems`; ADR-0064, 06 §6.5 "Itens prontos"; `catalog.manage`):

- **Entradas:** logo depois de criar a conta e o botão "Adicionar itens prontos" (`StarterItemsButton`) no cardápio da lanchonete e em "Pratos e bebidas". Depois do cadastro, o `useSignup` liga a marca em memória `useStarterPrompt` antes do `signIn`, e a entrada (`app/index.tsx`) abre a tela; com a marca, ela tem "Pular por agora". Sair por qualquer botão limpa a marca; fechar o app conta como pular.
- **Passo 1, escolher:** seções do servidor com um quadro por item (foto ou moldura; categoria não tem foto, só o nome), "Marcar todos" e o que já existe marcado como "No cardápio", sem toque. Só as sugestões do rótulo; "Ver itens de outros tipos" mostra o resto.
- **Passo 2, preços:** um campo por item, ou um por tamanho de bebida. Tamanho que já existe mostra o preço atual e não pergunta. Adicional tem "Grátis"; prato principal pode ficar em branco. Bebida nova no cardápio fixo pergunta uma vez "Vender as bebidas também no site". Só com categorias ou acompanhamentos, grava direto do passo 1.
- **Gravação:** [I], pelo `useCriticalMutation` (`critical.importStarterItems`); recarrega `['starterItems']`, `['fixedMenu']` e `['products']`. `422` em `items[i].price` volta para o campo. Grupo sem categoria (`unlinkedAddonGroups`): a tela avisa e leva ao cardápio.

**`menu/fixed-menu` — Cardápio da lanchonete** (`features/fixedMenu`; EP-003 fatia 2, ADR-0056, ADR-0057, 06 §6.5 "Cardápio fixo"; tela de gestão, §8.14 "Escritas de gestão"):

- **Uma leitura:** `GET /fixed-menu?includeInactive=true` (`['fixedMenu', true]`) alimenta a lista e os formulários. A disponibilidade (`isSellable`) é **sempre** a do servidor; o app só escolhe o texto que a explica. A cada `CatalogUpdated` ou entrada de feed de uma raiz do cardápio fixo (`DISH_CATEGORY`, `DISH`, `BEVERAGE_TYPE`, `COMBO`, `ADDON_GROUP`), o cardápio inteiro recarrega; toda escrita bem-sucedida também (troca a raiz devolvida no cache e invalida `['fixedMenu']`).
- **Abas** (`SegmentedControl`) **Pratos · Bebidas · Combos** (ADR-0056 item 3); "Mostrar inativos" só para quem tem `catalog.manage`.
  - **Pratos:** agrupados por categoria (na ordem das categorias), com o preço ("R$ 22,00" ou "P R$ 12,00 · G R$ 18,00"), "Site: R$ 23,90" / "Não vende no site", "Adicionais: …" (grupos da categoria ∪ do prato, ativos) e a situação ("Pausado", "Indisponível: todos os tamanhos pausados"). Prato com tamanho mostra cada tamanho numa linha, com a sua chave de pausa. "Novo prato" e "Categorias" (`catalog.manage`; sem categoria ativa, "Novo prato" fica desabilitado com a orientação). No fim, **Grupos de adicionais** (cadastrados a partir de Pratos, item 3): onde estão ligados, as opções com o preço ("+ R$ 4,00" / "grátis") e a pausa de cada opção.
  - **Bebidas:** tipo → tamanhos (preço, site, "sem escolha de sabor" quando não há sabor, "Indisponível: todos os sabores pausados") → sabores (acréscimo "+ R$ 0,50"), cada tamanho e sabor com a sua pausa.
  - **Combos:** preço e site, os componentes ("1× Batata frita P"; bebida com "(sabor no pedido)") e a situação: pausado pelo próprio combo → "Pausado"; fora de venda por derivação → **"Indisponível: Batata frita P pausado"** (os `name` dos componentes com `isSellable: false`, ADR-0056 item 23). A chave de pausa do combo só mexe no `isPaused` dele.
- **Permissões:** `catalog.manage` toca o card e abre o formulário; **só `catalog.availability`** (atendente e cozinha, Q-306) vê a mesma lista com as chaves de pausa, sem botões de cadastro e com a faixa "Você pode pausar e reativar o que acabou…"; sem nenhuma das duas (caixa), só leitura, com o texto "Pausado"/"Disponível". O modo somente leitura da assinatura esconde as chaves (`useCanWrite`).
- **Pausa** (chave no estilo da disponibilidade, ligada = disponível; `usePauseAction`): uma rota por raiz com o `If-Match` da raiz — prato `{ isPaused }` ou `{ sizes: [{ id, isPaused }] }`, tipo de bebida `{ sizes }`/`{ flavors }`, combo `{ isPaused }`, grupo `{ options }`. Sem confirmação (é o "acabou" do balcão); toast "Batata frita P pausado/reativado". `409` de versão → o cardápio já recarregou e o toast pede para tocar de novo; nada é reenviado.
- **Formulários** (`dish`, `beverage`, `combo`, `addon-group`, com `?id=` na edição; estado local + validação de `fixedMenu.ts`; a do servidor continua valendo):
  - **Prato:** categoria (chips), nome, descrição, "Vai para a cozinha?", **"Tamanho?"**: ligado, lista de tamanhos (nome, preço, `SiteSaleField` em cada um, subir/descer/remover) e pelo menos um para salvar; desligado, preço único + `SiteSaleField`. Desligar num prato com tamanhos salvos pede confirmação (os tamanhos ficam inativos); remover um tamanho salvo também ("ao salvar, fica inativo"). Ordem na categoria; os adicionais que valem para o prato (só leitura: o vínculo é do grupo). `PATCH`: com tamanho, só `sizes` (a lista substitui; o que ficou de fora é inativado), sem `price`/`sellsOnSite`/`sitePrice` do prato; sem tamanho, o preço único e **sem** `sizes`.
  - **Bebida:** tipo, ordem e tamanhos (nome, preço, `SiteSaleField`) com os **sabores do tamanho** (Q-305: nome e acréscimo, `"0.00"` padrão). **"Copiar sabores de outro tamanho"** escolhe a origem em chips e **acrescenta** os sabores que o destino ainda não tem (pelo nome), como sabores novos com o mesmo acréscimo; não apaga nada.
  - **Combo:** nome, descrição, preço fechado, `SiteSaleField` do próprio combo (os componentes não precisam vender no site), ordem; "Adicionar prato" (prato em chips → tamanho obrigatório se o prato tem tamanho) e "Adicionar bebida" (tipo → tamanho; o sabor é do pedido), quantidade de 1 a 10 (`QuantityStepper`), até 10 componentes. `components` troca a lista inteira.
  - **Grupo de adicionais:** nome, ordem, opções (nome e preço, pode ser grátis) e "Vale para": chips de categorias e de pratos (`dishCategoryIds`/`dishIds`).
  - **Categorias** (`categories`): criar, renomear, **subir/descer** (renumera 1…n e manda, em série, um `PATCH` só para quem mudou de `sortOrder`) e inativar (`confirmAction`; com prato ativo o servidor devolve `422`); inativas com "Reativar".
  - **Foto** de prato, combo e tipo de bebida (`PhotoCard`), sabor e opção de adicional (`PhotoRow`, na própria linha), depois de salvar: `…/image-upload` → `PUT` no R2 → `PATCH` da raiz (`imageStorageKey`, `flavorImages` ou `optionImages`; `useFixedMenuPhoto`). "Remover foto" manda `null`. A foto é gravada na hora, fora do "Salvar", e vem do cache, não do formulário.
  - **Excluir = inativar** (`confirmAction`), nunca apagar; inativo mostra "Reativar".
- **"Vende no site"** (`components/SiteSaleField.tsx` + `lib/sitePrice.ts`, também nos tamanhos de marmita e na bebida do restaurante): chave com a aparência da disponibilidade; ligada, mostra "Preço no site", **preenchido com o de balcão quando vazio** (ADR-0057 item 2); vazio vai `sitePrice: null` (o servidor grava o de balcão); desligada, o valor digitado vai igual e fica guardado no servidor.
- **Versão do formulário:** o `If-Match` é a versão em que o formulário abriu (`baseVersion`), não a do cache: se um evento recarregar o cardápio no meio da edição, a gravação recebe `409` em vez de sobrescrever a alteração do outro aparelho. As gravações da própria tela que não fecham o formulário (foto, remover foto, reativar) avançam a base.
- **Erros:** as mutações ficam no componente da rota, fora do formulário. `409 VersionConflict` → o `current` entra no cache, o cardápio é recarregado **antes** do aviso, o formulário remonta com o que está salvo e a faixa diz "Outra pessoa alterou este item enquanto você editava. Nada foi gravado…"; nunca reenvia. `409 UsedInActiveCombos` (inativar prato, tamanho, tipo ou tamanho de bebida usado por combo ativo) → "Este item é usado nos combos ativos “Batata + refri” e “X-Burguer + batata + refri”. Ajuste ou inative esses combos antes." `422` no campo pela chave do servidor (`name`, `sizes[1].name`, `sizes[0].flavors[2].name`, `components[0].dishSizeId`, `options[1].name`…), além da faixa. `403 ModuleNotEnabled` → "Cardápio fixo não está habilitado neste estabelecimento." (e o `me` recarrega).

---

## 8.11 Design system (`src/components/ui`)

| Componente | Regra |
|---|---|
| `Button` | Altura ≥ 48 dp; variantes primária/secundária/perigo; estado `loading` bloqueia toque duplo |
| `ConfirmDialog` | Título com o verbo da ação, lista "o que vai acontecer" e valores; botão de confirmar com o verbo ("Receber R$ 35,00"), nunca "OK" |
| `MoneyText` | Recebe `MoneyString`, formata `R$ 1.234,56` (`Intl.NumberFormat('pt-BR')`) |
| `MoneyInput` | Teclado numérico; digitação da direita para a esquerda em centavos ("3550" → R$ 35,50); devolve `MoneyString` |
| `WeightInput` | kg com 3 casas → `weightGrams` inteiro; limite 50 kg |
| `QuantityStepper` | − / número / +, alvos de 48 dp |
| `ProductionBadge` | Forma de **pílula** com ícone: Aberto (relógio, cinza), Em produção (panela, âmbar), Concluído (check, verde) |
| `PaymentBadge` | Forma **quadrada** com ícone: A pagar (vermelho), Parcial ("R$ 20 de R$ 55", azul), Pago (cifrão, verde). Distinto do de produção mesmo para daltônicos (RNF-001) |
| `SyncStatePill` | Rascunho / Enviando / Pendente de confirmação / Confirmado (RN-014.5) |
| `AlertDot` | Ponto laranja com número; `accessibilityLabel` "1 alteração não vista" |
| `SiteSaleField` (`components/SiteSaleField.tsx`) | "Vende no site" + preço de site (ADR-0057), com a aparência da chave de disponibilidade; ligada, preenche o preço de site com o de balcão quando vazio. `allowZero` (bebida do restaurante): `0,00` vale e ligar não troca o valor |
| `ChangeBelowTotalAlert` (`features/orders/deliveryComponents.tsx`) | Alerta "O troco para R$ X não cobre o total R$ Y — confirme com o cliente" (`changeForBelowTotal`, I2) no card e no detalhe, com o atalho "Editar troco" |
| `SiteSalesLines` (`features/closing/components.tsx`) | "Vendido pelo site" e "Taxa de entrega do site" (M1) no resumo, no fechamento e no mensal |
| `SiteBadge` | Etiqueta (raio 8, sem borda) "Site" com globo, em `primaryBg`: pedido com `origin = WEB` (ADR-0046 item 21) |
| `FulfillmentBadge` | **Pílula com contorno tracejado**, a terceira forma (produção = pílula, financeiro = quadrado): "Pronto para retirar" (derivado), "Saiu para entrega", "Entregue", "Retirado". Pendente não tem selo: a marcação é opcional |
| `ConnectivityBar`, `SubscriptionBanner`, `ConflictSheet`, `EmptyState`, `ErrorState`, `Skeleton`, `BottomSheet`, `Chip`, `SegmentedControl`, `PermissionGate` | `PermissionGate permission="payments.register"` esconde o filho; com `fallback="disabled"`, mostra desabilitado com explicação |

**Tema:** tokens de cor com modo claro e escuro; contraste AA. O modo segue o sistema (ou o navegador) até alguém tocar no botão de sol/lua do cabeçalho, ao lado do perfil: a escolha (`themeMode`: `system`/`light`/`dark`) fica nas preferências do aparelho e vale para quem usar o aparelho ou o navegador. `useColorMode()` decide o modo, `useColors()` devolve a paleta, e o `ThemeProvider` da raiz pinta o fundo das abas e das telas com a mesma paleta; fonte do sistema escalável (respeita a acessibilidade do Android), com limite de escala nos cards da cozinha. Todo ícone de ação tem `accessibilityLabel`.

**Tokens (`theme.ts`, desde 2026-10-28, `docs/10-ux.md` §10.4):** primária `#B23C0B` com `primaryBg` para seleção; fonte 14/16/18/22/28 e `display` 36 (saldo e nº do pedido na cozinha), números tabulares em `title`/`big`/`display`; espaçamento 4/8/12/16/24/32; raio 8/12/20; `TOUCH` 48 em botão, chip, segmentado e item de menu, e `TOUCH_LARGE` 56 no botão principal do rodapé. Chip selecionado = fundo `primaryBg`, borda 2 e ícone de check.

### Mensagens por `errorCode` (`lib/strings.ts`)

| errorCode | Mensagem / comportamento |
|---|---|
| `BusinessDayRequired` | "Abra o expediente para registrar pedidos e pagamentos." + atalho |
| `OrderAlreadyPaid` | "Este pedido já foi quitado. Para corrigir, estorne um pagamento." |
| `OrderHasPayments` | "Estorne os pagamentos antes de cancelar." |
| `PaymentExceedsBalance` | "O valor passa do saldo (R$ {balance})." + corrige o campo |
| `TotalBelowPaidAmount` | "O total ficaria menor que o já pago." |
| `ProductUnavailable` | O `detail` do servidor ("Costela não está disponível no cardápio de hoje.", "X-Burguer + batata + refri está indisponível. Pausado: Batata frita P."); sem `detail`, "Um produto não está disponível hoje." Na criação e na inclusão de itens, recarrega `['fixedMenu']`, `['menus']` e `['products']` |
| `KiloPriceNotConfigured` | "Configure o preço do quilo." + atalho |
| `PermissionDenied` | "Você não tem permissão para isso. Peça a um gerente." |
| `SubscriptionInactive` | Ativa o modo somente leitura e o banner |
| `ValidationFailed` | Mensagens de `errors` nos campos correspondentes |
| `VersionConflict` | `ConflictSheet` (§8.5); no aceite/recusa do pedido do site, toast com o `current` ("Já aceito por Bruno.") |
| `OrderNotAccepted` | "Este pedido do site ainda não foi aceito." |
| `OrderNotAwaitingAcceptance` | Pela extensão `acceptanceStatus`: "Este pedido do site já foi aceito." / "…já foi recusado." / "O cliente desistiu deste pedido." / "O prazo acabou, o pedido expirou." |
| `WebOrderExpired` | "O prazo acabou, o pedido expirou." |
| `TabNumberInUse` | O `detail`: "A comanda 2 já está em uso no pedido #12." |
| `DeliveryCodeRequired` / `DeliveryCodeLocked` | "Este pedido pede o código de entrega. Peça ao cliente os 6 números." / "Muitas tentativas com o código errado. Só o gerente ou o proprietário pode concluir esta entrega." |
| `DeliveryCodeInvalid` | "Código incorreto. Restam 4 tentativas." |
| `OrderAlreadyDispatched` | "Este pedido já saiu (ou foi retirado). Para incluir itens, crie outro pedido." |
| `ProductionNotCompleted` | "A cozinha ainda não concluiu este pedido. Use "Concluir e marcar" ou espere a conclusão." |
| `TooManyRequests` | "Muitas tentativas. Aguarde {Retry-After} s." |
| `UsedInActiveCombos` | Pela extensão `combos`: "Este item é usado no combo ativo “X”. Ajuste ou inative esse combo antes." / "…nos combos ativos “A” e “B”. Ajuste ou inative esses combos antes." |
| `ModuleNotEnabled` | Pela extensão `module`: "{nome do módulo} não está habilitado neste estabelecimento." (Marmita, PF, Quilo, Cardápio do dia, Comandas à la carte, Delivery, Cardápio fixo); sem extensão, "Este recurso não está habilitado no estabelecimento." Também recarrega o `me` |
| outros / 5xx | "Algo deu errado. Código: {traceId curto}." (o `traceId` vai para o suporte) |

---

## 8.12 Utilitários de domínio (`src/lib`)

| Arquivo | Funções | Regra |
|---|---|---|
| `money.ts` | `toCents(MoneyString): number`, `fromCents(number): MoneyString`, `formatBRL`, `splitEvenly(totalCents, n)` | **Nunca** `parseFloat` em dinheiro: o parse é por string (`"35.50"` → `3550`). A divisão distribui o resto em centavos nas últimas parcelas |
| `weight.ts` | `kgInputToGrams("0,452") → 452`, `gramsToKgLabel(452) → "0,452 kg"`, `previewKiloAmountCents(grams, pricePerKg)` | Mesma regra do ADR-0030, só com inteiros: `Math.round(grams * pricePerKgCents / 1000)` (metade para cima, que para valores positivos equivale a `AwayFromZero`). É só prévia: o valor oficial vem da API |
| `dates.ts` | `formatBusinessDate`, `relativeTime`, `toLocal(instant, timeZone)` | Datas operacionais (`"2026-10-27"`) **não** passam por fuso. Instantes UTC usam o `tenant.timeZone` |
| `phone.ts` | `maskBR`, `toE164("(34) 99999-1234") → "+5534999991234"` | |
| `ids.ts` | `newKey()` = `Crypto.randomUUID()` | |

---

## 8.13 Testes

| Tipo | Escopo |
|---|---|
| Unitários (Jest) | `money.ts` (inclusive `splitEvenly` e a ausência de float), `weight.ts` (mesmos casos do teste de DDL: 452 g × 59,90 = 27,07; 250 g × 1,42 = 0,36), parsers de `ProblemDetails`, mapa entityType → chaves |
| Hooks (RNTL + fetch simulado) | `useCriticalMutation`: sucesso, 4xx, 409 com `current`, timeout → `UNKNOWN` → `/operations` `COMPLETED`/`NOT_FOUND`; `syncEngine` com `410`; refresh single-flight com 3 requisições paralelas recebendo `401` |
| Componentes (RNTL) | `ConfirmDialog` (cancelar não chama a API), `MoneyInput`, `PermissionGate`, `OrderCard` com os dois badges |
| Pedidos do site (ADR-0046) | `webOrders.test.ts`: botões de atendimento por tipo/status/permissão, "Concluir e marcar", `isDispatched`, contagem regressiva, texto do conflito pelo `current`, validação da recusa, título da aba, avisos do fechamento, mensagens dos `errorCode`s novos. `webOrderFlow.test.tsx` (fetch simulado, exemplos literais do 06): faixa com prazo, itens, endereço e "telefone não verificado"; cozinha sem botões; aceite com `If-Match` + `Idempotency-Key` + tempo estimado; `409` "Já aceito por Bruno"; `WebOrderExpired`; rede caindo → pendência `UNKNOWN` e nenhum reenvio; recusa com motivo, "Outro" obrigatório e sem `Idempotency-Key`; "Concluir e marcar saída" com `completeProduction`; `ProductionNotCompleted`; selos "Site"/atendimento no `OrderCard`; "Pronto para retirar"; fechamento com os pedidos do site |
| Página de pedidos (EP-002 F-210) | `storefront.test.tsx` (fetch simulado, exemplo do 06 §6.18): slug normalizado e formato; chave rápida com o objeto inteiro e só a chave trocada; corpo do formulário (E.164, UF, vazios → `null`, taxa intocada); textos do estado; QR com os padrões de posição; ativar sem endereço → `PUT` com `If-Match` e o motivo do `422` na tela; pausar → `isAcceptingOrders: false` e "Pausada"; `409` → aviso, formulário recarregado, sem reenvio; chaves travadas com edição pendente; modo leitura com compartilhar; `share.web.ts` (copiar sem `navigator.share`, fechar a folha não copia); `isVisibleOnPage` no `PATCH` da bebida; "Vai pagar…" e o aviso de `riskFlag`. Fatia 4: texto do `pageDelivery.missing` (e `MAPS_PROVIDER` à parte); raio e coordenadas digitados; link do Google Maps; texto de "Página ativa" depois de ativar (defeito corrigido); "Ver no mapa" e "Confirmar este ponto" (`location` confirmado no objeto inteiro, `If-Match`); correção à mão; salvar a regra da taxa sem `location` no corpo; taxa fixa sem o ponto; "Entrega · 4,5 km · taxa R$ 3,60". EP-003 fatia 5: `storefrontSections` pelos módulos (`A_LA_CARTE` só com `FIXED_MENU` + `DELIVERY`; `me` antigo = restaurante) e "Página de pedidos" no menu da lanchonete; o que conta como vendável no site por seção (pausa conta, inativo e só bebida não); avisos bloqueantes × informativos; tela da lanchonete com o aviso do cardápio fixo, o atalho "Abrir o Cardápio" (só com `catalog.manage`), sem ler `/marmita-sizes`; ativar com "o cardápio" na confirmação, `If-Match` e o `422` do servidor na tela; restaurante sem ler `/fixed-menu`; os dois comportamentos |
| Cardápio fixo e preço de site (EP-003 fatia 2) | `fixedMenu.test.tsx` (fetch simulado, exemplo literal do `GET /fixed-menu` do 06 §6.5): corpo do açaí com tamanhos (site vazio → `null`, ordem pela lista); "Tamanho?" sem tamanho e sem preço não salvam; `PATCH` com e sem tamanho; ligar "vende no site" preenche com o balcão e desligar guarda; copiar sabores sem repetir; combo "Indisponível: Batata frita P pausado"; reordenar categorias; `keysForEntity` das cinco raízes; mensagem do `UsedInActiveCombos`. Telas: lista com categorias, adicionais, site e o combo indisponível; atendente só pausa (sem botões de cadastro), reativar a batata P → `PATCH …/availability` com o `If-Match` da raiz, cardápio recarregado e combo de volta; pausa de sabor e de combo; caixa só lê; criar prato com tamanhos e site preenchido; criar bebida com sabores e "copiar"; criar combo com prato de tamanho fixo e bebida; combo sem o tamanho do prato não envia; `409 UsedInActiveCombos` com os combos; `409 VersionConflict` remonta com o salvo e não reenvia; recarga no meio da edição mantém o `If-Match` da abertura; `422` no campo do tamanho; `403 ModuleNotEnabled`; tamanhos de marmita com o aviso da página, site preenchido e `If-Match` |
| Itens prontos (ADR-0064) | `starterItems.test.tsx`: sugestões e "outros tipos"; um preço por tamanho; tamanho existente sem preço; item já cadastrado fora do corpo; preço obrigatório barra o envio; `Idempotency-Key`; aviso de grupo sem categoria; pular limpa a marca |
| Pedido à la carte (EP-003 fatia 3) | `aLaCarte.test.tsx` (fetch simulado; ids do exemplo literal do `Order` à la carte do 06 §6.9, preços do `GET /fixed-menu` do 06 §6.5): Açaí 500 ml + Granola = R$ 20,00 e o `FIXED_DISH` do contrato; tamanho obrigatório e um só tamanho à venda já escolhido; bebida com acréscimo e sabor obrigatório; 2 combos com bacon e Coca Zero = R$ 73,00 com só as partes com escolha em `parts`; corpo `A_LA_CARTE`/`DINE_IN` e mesa ou comanda obrigatória; motivo do combo fora de venda; alvos do adicional depois (prato e parte de prato) com o multiplicador. Telas: abrir comanda montando prato (tamanho + adicional + observação), bebida (sabor, pausado desabilitado) e combo (adicional e observação no prato, sabor na bebida, quantidade) → `POST /orders` com `Idempotency-Key` e o corpo inteiro; prato, tamanho e combo indisponíveis desabilitados com o motivo; `422 ProductUnavailable` com o `detail`, cardápio recarregado e sem pendência; `403 ModuleNotEnabled`; detalhe com a árvore (partes, adicionais, acréscimo, R$ 73,00), parte de bebida sem ação; "Remover combo" → `DELETE` do `COMBO` com `If-Match`; parte de prato só com observação; `GROUP_ADDON` numa parte de combo (R$ 8,00) com `If-Match` + `Idempotency-Key`; `409` com o `current` e sem reenvio; card da cozinha do exemplo do 06; fechamento com "À la carte" e "Vendido pelo site", e o restaurante sem a linha zerada |
| Comportamento e módulos (EP-003 fatia 1) | `establishment.test.tsx`: abas do restaurante, da lanchonete, dos dois e de quem só tem `production.view` ("Cozinha"/"Pedidos"); `me` antigo sem `modules`; sub-abas do Salão e o Salão da lanchonete com as comandas à la carte (`orderType=A_LA_CARTE`), sem sub-abas e com "Abrir comanda"; última aba que deixou de existir; menu sem os cadastros do restaurante e com "Cardápio" na lanchonete; lista fixa de rótulos e a validação; cadastro sem tipo, sem rótulo, só os rótulos do tipo, troca de tipo limpa, corpo com `behavior` e `labels`; "Dados do estabelecimento" com o tipo só leitura, troca de rótulos com `If-Match`, sem rótulo não salva, leitura sem `settings.manage`, `409` sem reenvio; `TenantModulesChanged` → `GET /auth/me` → abas novas; entrada `TENANT` no feed; mensagem do `ModuleNotEnabled` e o aviso do cliente |
| Push dos pedidos do site (EP-002 F-209) | `push.test.tsx` (`expo-notifications` e `expo-constants` simulados, exemplo literal do 06 §6.3): leitura do `data` (só `kind` conhecido e `orderId` UUID); decisão do toque (sem sessão espera, outro tenant descarta, toque velho descarta); corpo do `PUT` e resposta sem token; sem repetir com os mesmos dados e de novo com outro funcionário (PIN) ou token novo; sem permissão não registra e apaga o registro anterior; sem `projectId` não pede token, avisa uma vez e a tela diz o motivo; chave "Avisar pedidos do site" no `PUT`; `receivesWebOrders = false`; registro ao entrar e na troca de token; `DELETE` no "Encerrar sessão"; explicação antes do pedido do sistema, "Agora não", negada com atalho para as configurações, sem `orders.accept` não aparece; primeiro plano suprimido e canal `web-orders` com o som; toque abre o pedido, outro tenant ignorado, app fechado sem sessão abre depois do login, a mesma notificação uma vez só; `notifications.web.ts` no-op. **O push de verdade não foi testado** (exige `eas init`, credenciais FCM/APNs e o build novo) |
| Delivery por telefone (EP-003 fatia 4) | `delivery.test.tsx` (fetch simulado; exemplo "À la carte, entrega por telefone" do 06 §6.9, R$ 57,00 com troco para R$ 100,00): troco ≥ total (igual vale, só com dinheiro); forma obrigatória na entrega, opcional na retirada, dentro das habilitadas; "Levar troco para R$ 100,00 → troco R$ 43,00"; erro de campo do servidor; corpo do contrato (sem `customerId`/`saveCustomer`, endereço só no pedido) e da retirada; `qs` com `fulfillmentType` repetido e `fulfillmentStatus`; marmita: entrega exige telefone e forma, retirada não, corpo com forma e troco. Telas: telefone → `POST /customers/lookup` (telefone no corpo, sem `Idempotency-Key`/`If-Match`) preenche o nome; sem `orders.create` (cozinha, caixa) a busca não é chamada; "usar endereço do último pedido", taxa padrão → digitada, troco abaixo do total recusado e corrigido, Confirma, `POST` com `Idempotency-Key` e o corpo inteiro; nome digitado não é sobrescrito; sem telefone não confirma; telefone novo; retirada sem endereço; `422 PaymentMethodDisabled` recarrega as formas, sem pendência; `422` em `customerPhone` no campo; aba Delivery com selo "Site" só no do site, troco no card, "Novos do site" com o escopo da aba, filtros na query e FAB; marmita entrega (telefone, Pix, taxa digitada sem a permissão) e retirada (opcionais); detalhe com o troco e "Entrega (taxa digitada)"; edição: trocar entrega ↔ retirada só com o módulo do novo atendimento (sem `DELIVERY` no à la carte, a troca não aparece) e `403 ModuleNotEnabled` com a mensagem do módulo; edição sem `orders.delivery-fee.edit` (sem o campo e sem `deliveryFee` no `PATCH`, com `If-Match`) e com ela (`deliveryFee` e `403 PermissionDenied`); Receber com a forma prevista pré-selecionada, sem escrita. Decisões de 2026-11-23 (I1, I2): `changeForBelowTotal` → alerta e nenhum troco (nem negativo, nem zerado), comparação com o total só sem o campo; `changeFor − balance` sem `Math.max`; `expectedPaymentPatch` (só o que mudou, sair de dinheiro não manda `changeFor`, virar entrega leva a forma); `expectedPaymentEditIssues` e `editedTotalCents`; tela de edição: dinheiro → Pix (troco some, Confirma "Dinheiro → Pix", `PATCH` com `If-Match` e sem `changeFor`), troco editado abaixo do total não confirma e acima vai só o `changeFor`, retirada que vira entrega exige a forma, `422` em `changeFor` no campo, `422 PaymentMethodDisabled` recarrega as formas, `409 OrderAlreadyPaid` recarrega o pedido; alerta com "Editar troco" no detalhe, no card da aba Delivery e no da marmita (sem `orders.edit`, sem o atalho). Fatia 5 (pedido do site da lanchonete, exemplo do 06 §6.19, R$ 69,80): "Novos do site" na aba Delivery com a árvore do combo (partes, adicional, observação, sabor) e o aceite com `If-Match` e `Idempotency-Key`; "6 itens" (`itemCount`) sem o detalhe; recusa exige o motivo; detalhe com "Aguardando aceite", "Preços do site" e o combo a R$ 39,40 |
| Preço de site e taxa do site (2026-11-23) | `siteFeeAndPrice.test.tsx` (fetch simulado; exemplo do ADR-0057 M1 e o `GET /closing/monthly` literal do 06 §6.11): "Vendido pelo site" e "Taxa de entrega do site" no `ClosingSummaryView` (resumo e fechamento) e no mensal, sem as linhas numa resposta antiga; bebida com preço de site `0,00` no `PATCH` e no `POST`, sem mexer o campo não vai, esconder e mostrar mantém o `0,00`; tamanho de marmita novo sempre com `sellsOnSite` (`false` sem ligar; `true` com o preço de site) |
| E2E (Maestro, emulador Android de entrada) | 1) cadastro → abrir expediente → marmita com bebida → receber em dinheiro com troco → fechar com diferença e justificativa; 2) desligar a rede no meio do "Receber" → religar → app resolve sem duplicar; 3) PIN no aparelho compartilhado + inatividade |

Critério de pronto do mobile (`docs/02-padroes.md` §2.6): fluxos E2E 1 e 2 passando em homolog antes de cada release para as lojas.

---

## 8.14 Notas de implementação (aprendidas no código)

| Tema | Como ficou | Por quê |
|---|---|---|
| Versões | Expo SDK 58, React Native 0.88, React 19.3, TypeScript 6 (`types: ["jest","node"]` no `tsconfig`, porque o TS 6 não inclui mais `@types/*` sozinho). **Node ≥ 22.13** | Mínimo do SDK 58; o Node 21 não instala |
| Abas superiores | `TopTabs` de `expo-router/js-top-tabs` (já vem no Expo Router), filtradas com `TopTabs.Protected guard={permissão}` | Dispensa `@react-navigation/material-top-tabs` + `withLayoutContext`; aba sem permissão some do navegador |
| Rotas | Cada arquivo em `app/` só reexporta uma tela de `src/features/*/screens`; o ESLint proíbe `fetch` em `app/` | Regra de 8.2 garantida por ferramenta |
| Escritas [I] | `src/api/critical.ts` descreve cada uma como dado (`{method, path, body, ifMatch}`); a pendência guarda exatamente isso e o reenvio repete chave e corpo | Única fonte desses caminhos; reenvio idêntico ao envio original |
| Escritas só [M] do pedido | Status, alterar/remover item, remover pesagem, editar dados e cancelar usam `useCriticalMutation` com `idempotent: false`: sem `Idempotency-Key` e sem pendência. Falha de rede recarrega o pedido e pede conferência | Não há o que consultar em `/operations`; reenviar com a mesma versão dá `409`, nunca duplica |
| Escritas de gestão | Produto, tamanho, cardápio (inclusive o cardápio fixo e a pausa dele), cliente, funcionário, convite, configurações e estabelecimento usam mutação simples do TanStack Query; `409` aparece como erro e um `MutationCache` global recarrega as consultas ativas | Telas de cadastro, fora do caixa; nenhum ADR exige mais (o If-Match vai sempre). **Aceita** pelo usuário em 2026-10-27 como exceção registrada em 8.5 e em 02 §2.3 |
| `SENDING` antigo | No sync, pendência `SENDING` com mais de 30 s é tratada como `UNKNOWN` | É o app que morreu no meio do envio; a recente ainda pode estar em voo |
| `COMPLETED` com erro | `/operations` com `responseStatus` 4xx encerra a pendência e mantém o rascunho | A operação foi processada e recusada; reenviar daria a mesma recusa |
| Pendência > 72 h | Nunca reenviada pelo app (8.5 passo 5 reescrito); a pessoa confere o histórico e refaz | Não há como procurar o recurso de forma genérica, e uma chave nova poderia duplicar |
| Segunda confirmação | `runCritical` recusa (`blocked`) se houver pendência da mesma ação, em qualquer status; o `busy` do hook cobre `unknown`/`failed` | Revisão arquitetural: confirmar de novo depois de um timeout geraria outra chave |
| Pendências por funcionário | Migração 2 do SQLite: `pending_operations.employee_id` | `/operations/{key}` só vê as chaves do próprio usuário |
| Aparelho revogado | `AccessRevoked` com `DEVICE_REVOKED` apaga o `deviceSecret` e sai | 06 §6.14 |
| Primeiro sync | Sem `lastSeq` no aparelho, percorre o feed só para avançar o cursor, sem invalidar | O cache ainda está vazio |
| Cache persistido | `kv-store` do `expo-sqlite`, chave única, `buster` = `tenantId`; trocar de tenant ou sair chama `queryClient.clear()` + `removeClient()` | Escopo por tenant (RN-014.2) sem um persister por tenant |
| `me` offline | Guardado na tabela `meta` do SQLite; tokens continuam só no SecureStore | Abrir o app sem rede com permissões e nome do estabelecimento |
| Formulários | RHF + Zod; nos pedidos, `useWatch` (compatível com o React Compiler) e validação Zod no "Registrar" | O `watch()` do RHF desliga a compilação do componente |
| Divisão "por itens" | Unidades e frações por linha, sobre o `lineTotal` (com adicionais), limitada ao saldo; o que cada pagamento cobriu fica em `stores/itemPayments.ts` (`preferencesStorage`, só ids e frações, os 300 últimos) | A API não vincula pagamento a item (ADR-0021); outro aparelho vê só o saldo e o rótulo |
| Senha no perfil | "Trocar senha" pede senha atual, nova e confirmação e chama `PUT /auth/me/password` (mutação simples, não é [I] nem [M]). Senha atual errada volta como `422` no campo. Escondido em modo compartilhado (sessão por PIN) | Rota criada no 06 em 2026-10-28, a pedido do usuário; os outros aparelhos da pessoa saem no próximo refresh |
| Inatividade compartilhada | `sharedDeviceIdleSeconds` é editado em "Formas de pagamento" (mesmo `PATCH /tenant/settings`) | `menu/settings` é só local (8.10) |
| Som | `assets/sounds/new-order.wav` (bipe curto gerado) via `expo-audio`; `assets/sounds/web_order.wav` (dois toques sintetizados, 1,5 s) para o pedido do site, no app e no canal de push | ADR-0036, ADR-0049 item 7 |
| Push e build | `expo-notifications` entrou na fatia 5 do EP-002: muda o fingerprint (`runtimeVersion: fingerprint`), então **nenhum EAS Update chega aos builds antigos** e é preciso gerar e instalar um Dev Client/APK novo. O token só sai com `extra.eas.projectId` (`eas init`) e as credenciais FCM (Android) e APNs (iOS) no EAS | Sem isso o app funciona, só não registra o push (Configurações diz o motivo) |
| Testes sem saída do Jest | O `QueryClient` dos testes usa `gcTime: 0` também em `mutations` | O padrão (5 min) deixava um timer vivo, e o `establishment.test.tsx` levava ~5 min a mais para o Jest sair |
| Pedido à la carte | Lógica pura em `features/orders/aLaCarte.ts` (índice do cardápio, prévia, rótulos, corpo, alvos do adicional); `OrderItem.parts` e os campos do cardápio fixo são opcionais no tipo, porque um pedido guardado no cache por um app anterior vem sem eles | O cache persistido sobrevive à atualização do app (§8.3) |
| Abrir expediente sem `DAILY_MENU` | A tela "Expediente aberto" não fala de cardápio (06: `materializedMenus` vem `[]` na lanchonete) | Evita "Nenhum modelo semanal para hoje" numa lanchonete |
| E2E | Fluxos Maestro em `mobile/e2e/` escritos a partir de 8.13; **ainda não rodados** em emulador | Exigem homolog e Dev Client instalado |

---

## 8.15 Web desktop (ADR-0053)

O mesmo `mobile/` roda no navegador do computador do balcão (Chrome e Edge no Windows, RF-216, RNF-207), instalável como PWA. **Mesmas telas, permissões e regras.** As diferenças de plataforma ficam em arquivos `.web.ts(x)` ao lado do nativo, com a mesma interface; o Metro escolhe o `.web` no build web, e o Jest (preset nativo) e o `tsc` enxergam o arquivo nativo. As telas não testam `Platform.OS`; ele só aparece em estilo (largura máxima no desktop).

> **Armadilha:** dentro de `foo.web.ts`, `import … from './foo'` (ou `@/…/foo`) resolve para **ele mesmo** no bundle web (laço infinito). Nem `import type` é usado: os tipos da interface ficam em `foo.types.ts` e o código compartilhado num terceiro arquivo, ambos sem sufixo de plataforma (ex.: `secure.types.ts`, `sessionTransport.types.ts`, `tabTitleFormat.ts`, `configShared.ts`, `db/web/idb.ts`). O teste `webSelfImport.test.ts` falha se algum `.web.ts(x)` importar o próprio nome, por caminho relativo ou alias.

### Build e configuração

| Item | Como ficou |
|---|---|
| Dependências | `react-native-web`; `fake-indexeddb` (só testes) |
| `metro.config.js` | não existe (padrão do Expo). O `assetExts.push('wasm')` do spike saiu: o `expo-sqlite` não entra no bundle web |
| `app.json` → `web` | `output: "single"` (SPA), `bundler: "metro"`, `name`, `shortName`, `lang: pt-BR`, `themeColor` `#B23C0B`, `backgroundColor` `#F6F5F2`, `display: standalone` |
| `public/` | `index.html` (modelo do Expo + `<link rel="manifest">`, `robots noindex`, `:focus-visible`), `manifest.json`, `icons/icon-192.png` e `icon-512.png`, `favicon.png`. **Os ícones são o placeholder do Expo** até existir a marca |
| API | `config.web.ts`: `EXPO_PUBLIC_WEB_API_BASE_URL` antes de `EXPO_PUBLIC_API_BASE_URL`. O app web e a API precisam ser do mesmo *site* para o cookie `SameSite=Strict` (no desenvolvimento, `http://localhost:8082` → `http://localhost:5080`; o IP da máquina, usado pelo celular, não serve) |
| Exportar | `npx expo export --platform web` → `dist/` estático (hospedagem no `09-devops.md`) |

### Diferenças por arquivo

| Interface (nativo) | Web | O que muda |
|---|---|---|
| `config.ts` | `config.web.ts` | `APP_PLATFORM = 'WEB'` (`X-App-Platform` em toda requisição); `APP_VERSION` de `Constants.expoConfig.version` (o `version` do `app.json`, embutido no build). `TERMS_VERSION` e `REQUEST_TIMEOUT_MS` vêm de `configShared.ts` nos dois |
| `api/transport.ts` | `transport.web.ts` | `credentials: 'include'` em `/auth/*`, `POST /devices/shared` e `/invitations/{code}/accept` (rotas que leem ou emitem os cookies, 06 §6.3 "App no navegador"); hub com `&appPlatform=WEB` na query (o navegador não manda header no WebSocket, 06 §6.14) |
| `stores/secure.ts` | `secure.web.ts` | access token **só em memória**; o refresh nunca fica no cliente (é zerado mesmo se vier no corpo); `installationId` = `crypto.randomUUID()` no `localStorage`; aparelho compartilhado: só os dados não secretos no IndexedDB (`meta`), o `deviceSecret` fica no cookie `__Secure-deliverei-ds` |
| `stores/sessionTransport.ts` | `sessionTransport.web.ts` | **restaurar** (`restored` / `signedOut` / `retry`): celular lê o SecureStore (nunca `retry`); web chama `POST /auth/refresh` (cookie `__Secure-deliverei-rt`, corpo `{ installationId }`) e depois `GET /auth/me`. `401` (ou outro 4xx) → login. **429, 5xx e falha de rede → `retry`**, nunca login: a raiz fica no indicador com "Sem resposta do servidor. Reconectando…" (`session.reconnecting`) e tenta de novo após o `Retry-After` (ADR-0041) ou 2, 4, 8, 15 e 30 s (depois a cada 30 s). `GET /auth/me` falhando sem `me` em cache também é `retry`, e a nova tentativa reaproveita o token já obtido (o coordenador o devolve sem outro refresh). **Sair** (`endSession`): celular revoga só em "Sair" e só então limpa, como antes; web, em **todo** motivo (inclusive `expired`), usa o logout pendente (abaixo) |
| `features/auth/pendingLogout.ts` | (usado só pelo `sessionTransport.web.ts`) | **logout pendente.** Ordem ao sair: (1) marca `deliverei.pendingLogout` no `localStorage`, síncrona; (2) aviso `signedOut` às outras abas; (3) limpa a sessão local (a tela anterior some na hora, sem esperar a rede); (4) `POST /auth/logout` anônimo (sem token, sem corpo; o cookie vai sozinho), sob o mesmo Web Lock da renovação. Só `204` ou `401` apagam a marca; qualquer outra falha a mantém e agenda novas tentativas (2, 5, 15, 30, 60 s, depois a cada 60 s). **Com a marca presente, nenhuma aba restaura a sessão pelo cookie** (o `localStorage` é da origem): o `restore` vai direto para a entrada e tenta o logout em segundo plano. Antes de login, cadastro, convite ou PIN (`session.prepareSignIn`), o app espera um logout em andamento (nesta aba ou, pelo lock, em outra) e suspende as tentativas, porque a resposta do logout apagaria o cookie novo; entrar apaga a marca |
| `features/auth/tabCoordinator.ts` | (usado só pelo `sessionTransport.web.ts`) | **várias abas:** renovação sob Web Lock `deliverei.auth.refresh` (uma por vez entre todas as abas, senão o servidor revoga a família, ADR-0027); `BroadcastChannel` `deliverei.session` repassa o access token novo (quem esperou o lock e recebeu um token válido não renova de novo), o logout (as outras abas saem) e a entrada/troca de estabelecimento (as outras abas recarregam). Sem Web Locks, só o single-flight da aba |
| `api/endpoints/sharedDeviceAuth.ts` | `sharedDeviceAuth.web.ts` | lista: `GET /auth/shared-device/employees?installationId=` + `X-Tenant-Id`; `pin-login` sem `X-Device-Secret`; "deixar de usar como compartilhado" (`setSharedDevice(null)`) chama `DELETE /auth/shared-device` |
| `db/migrations.ts`, `draftsRepo.ts`, `pendingOpsRepo.ts`, `metaRepo.ts` | `*.web.ts` + `db/web/idb.ts` | **IndexedDB** `deliverei` v1, um *object store* por tabela (`meta`, `drafts`, `pending_operations`, índice `tenantId`) e `kv`. Toda escrita resolve no `complete` da transação; `pendingOpsRepo.insert` usa `durability: 'strict'` e `add` (chave repetida falha como o `INSERT`). A pendência está gravada **antes** do envio: F5 no meio do "Receber" cai no `GET /operations/{key}`. `openLocalDb` pede `navigator.storage.persist()` uma vez |
| `db/kvStorage.ts` | `kvStorage.web.ts` | cache persistido do TanStack Query no IndexedDB (`kv`); preferências (`usePreferences`) no `localStorage` |
| `features/sync/appLifecycle.ts` | `appLifecycle.web.ts` | **o SignalR não desconecta com a aba oculta** (ADR-0053 §7.1). Reconecta e sincroniza em `visibilitychange` visível, `online`, `pageshow` (bfcache) e ao detectar que o computador dormiu (intervalo de 30 s atrasado > 90 s) |
| `lib/keepAwake.ts` | `keepAwake.web.ts` | Wake Lock próprio: o do `expo-keep-awake` web não readquire o lock ao voltar a aba e lança erro sem suporte |
| `features/production/orderSound.ts` | `orderSound.web.ts` | `HTMLAudioElement`; `needsUnlock` enquanto a página não teve ativação do usuário (`navigator.userActivation`). A aba Pedidos mostra a faixa "Som desativado neste navegador — Ativar som"; o clique toca o aviso uma vez. No celular `needsUnlock` é sempre `false` |
| `features/shell/tabTitle.ts` | `tabTitle.web.ts` | com a aba oculta, `document.title` = "(2) Novos do site · Deliverei": quantos pedidos do site **aguardam aceite agora** (a mesma consulta da faixa, `['orders', 'list', 'awaiting']`, mantida em dia pelos eventos com a aba oculta). Aceito em outro computador ou expirado, o número cai; volta ao título normal quando a aba vem para a frente (EP-002 fatia 1, 2026-11-20). O som do pedido do site é o `web_order.wav` (§8.6) |
| `features/update/upgradeHandler.ts` + `UpdateRequiredScreen.tsx` | `*.web.ts(x)` | `426`: grava os rascunhos no debounce (`flushAllDrafts`) e recarrega a página **uma vez** (marca `deliverei.reloadedFor426` na `sessionStorage`, vale 10 min); se persistir, "Estamos atualizando o Deliverei. Tente de novo em alguns minutos." com "Recarregar", sem link de loja |
| `lib/keyboard.ts` | `keyboard.web.ts` | `useKeyDown`: `Enter` confirma o `ConfirmDialog` (exceto com o foco num botão, que já trata a tecla); tecla segurada (`repeat`) é ignorada; PIN aceita dígitos, `Backspace` e `Enter`. `Esc` fecha diálogos e *sheets* pelo `onRequestClose` do `Modal` do react-native-web. O peso do quilo já é um `TextInput` |
| `lib/share.ts` | `share.web.ts` | "Compartilhar link" da página de pedidos: no celular, `Share.share`; na web, `navigator.share` quando existe (fechar a folha não copia), senão `navigator.clipboard.writeText` e o aviso "Link copiado". Tipos em `share.types.ts` |
| `features/storefront/printQr.ts` | `printQr.web.ts` | "Imprimir QR code" só na web (`canPrintQr`): janela com nome, QR em SVG e link + `window.print()`; janela bloqueada → aviso. No celular não há impressão (exigiria módulo nativo). Tipos em `printQr.types.ts`, QR em `qrMatrix.ts` |
| `features/push/notifications.ts` | `notifications.web.ts` | Push dos pedidos do site (§8.6): no celular, `expo-notifications`; na web, **no-op** (`supported: false`, nunca registra nem pede permissão; Web Push é P2). Tipos em `notifications.types.ts`; o código comum (canal, `data`, destino do toque, estado) em `pushShared.ts` |
| `lib/confirm.ts` | `confirm.web.ts` | `confirmAction`: pergunta de sim/não antes de ação destrutiva (encerrar sessão, descartar pendência). No celular, `Alert.alert`; na web, `window.confirm`, porque o `Alert` do react-native-web não faz nada. Uma regra de lint proíbe importar `Alert` de `react-native` fora de `lib/confirm.ts` |

### Sem arquivo `.web`

- **Abas superiores:** o `react-native-tab-view` usa `PanResponderAdapter` na web (`Pager.tsx`), sem `react-native-pager-view`; o `TopTabs` funciona como está (clique na aba).
- **Conectividade:** o `expo-network` web já usa `navigator.onLine` e os eventos `online`/`offline`.
- **Layout:** janelas ≥ 720 px usam o layout de tablet existente (cozinha em 3 colunas). No desktop, `Screen`, listas das abas, detalhe do pedido, rodapé de envio, aba Fechamento, `ConfirmDialog` (520 px) e `BottomSheet` (640 px) têm largura máxima centralizada (`WEB_CONTENT_MAX`, 760 px, via `Platform.select`, vazio no celular).
- **Assinatura:** ADR-0017 igual; nenhuma tela nova mostra preço ou compra.

### Renovação e limite de taxa (ADR-0041)

O `POST /auth/refresh` tem limite de 10/min por IP, e um balcão pode ter várias abas e computadores atrás do mesmo IP. Na web o sync roda a cada `visibilitychange`, então o passo 1 do sync (§8.6) **só renova se o access token vence em menos de 5 min** (`SYNC_REFRESH_MARGIN_MS`, pelo `accessTokenExpiresAt`). Vale para todas as plataformas: com o token válido, a sessão continua revalidada pelas próprias chamadas do sync (token revogado por troca de `security_stamp` dá `401` em até 30 s, ADR-0027, e cai no refresh do 401). O coordenador entre abas continua renovando de verdade quando recebe o próprio token como "velho": esse caminho é o do `401` e do `AccessRevoked`, que precisam de um token novo; a reutilização do token válido da própria aba fica no `refreshIfExpiring`, que sabe que a chamada é oportunista. Na restauração, `429`/`5xx`/rede nunca levam ao login (tabela acima).

**Token do hub (todas as plataformas).** O servidor pode fechar a conexão quando o access token vence. O `accessTokenFactory` do SignalR é assíncrono: antes de cada conexão ou reconexão chama `refreshIfExpiring(REALTIME_REFRESH_MARGIN_MS)` (1 min), pelo mesmo caminho único de renovação (single-flight; coordenador entre abas na web), e só então devolve o token. Se a reconexão automática desistir (`onclose` depois das tentativas), `RealtimeConnection` agenda um novo `start` com espera crescente (5, 15, 30, 60 s, depois a cada 60 s) enquanto não for parada; `stop()` cancela.

### Testes

- `webLocalDb.test.ts`: repositórios web contra `fake-indexeddb` (upsert do rascunho, `latest` com alvo nulo, `purgeOld`, pendência que sobrevive ao "F5", chave repetida, filtros e ordem).
- `tabCoordinator.test.ts`: duas abas renovando juntas → uma renovação só e nunca simultâneas; sem canal, renovações em série; single-flight na aba; token vencendo não é reaproveitado; logout e entrada chegam às outras abas.
- `pendingLogout.test.ts`: falha mantém a marca e tenta de novo até o `204`; `401` limpa, `403` não; a marca vale para outra aba; chamadas simultâneas viram um logout; o login espera o lock; entrar para as tentativas.
- `webSession.test.ts` (store real + `sessionTransport.web`/`secure.web`, `localStorage` falso): a marca existe e a tela já está limpa quando o logout sai; logout com `503` → F5 não chama o refresh e vai à entrada; `204` libera a próxima restauração; `expired` também chama o logout; o login espera o logout em andamento; abrir com `429` (`Retry-After`), `503` e queda de rede → "reconectando" e depois entra, sem passar pelo login; `/auth/me` falhando reaproveita o token.
- `refreshPolicy.test.ts`: o sync não renova com o token valendo mais de 5 min e renova quando vence antes, sem validade conhecida ou sem token.
- `criticalMutationLock.test.tsx`: dois `run` no mesmo tick → um envio só e o segundo `ignored`; dois `runCritical` concorrentes da mesma ação → um envia e o outro fica `blocked`. `webKeyboard.test.tsx`: `Enter` com `repeat` é ignorado.
- `webSelfImport.test.ts`: nenhum `.web.ts(x)` importa o próprio nome.
- `realtimeToken.test.ts`: o hub pede o token por uma função assíncrona que renova antes de conectar quando ele vence em menos de 1 min; depois de desistir, a conexão agenda nova tentativa com espera.
- Pendentes: E2E web (Playwright) dos critérios de aceite do RF-216.

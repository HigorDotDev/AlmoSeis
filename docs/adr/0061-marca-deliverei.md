# ADR-0061 — A plataforma passa a se chamar Deliverei: nome, marca e identificadores

- **Status:** Proposto (nome, logomarca e ícone já aprovados pelo usuário; os identificadores dos itens 5 a 9 aguardam a revisão dele)
- **Data:** 2026-12-17
- **Origem:** decisão do usuário em 2026-12-03 (nome) e 2026-12-17 (arte e "Opção A" da logomarca)
- **Relacionados:** ADR-0026 (papéis do banco), ADR-0042 (migrations SQL-first), ADR-0049 (push), ADR-0053 (app web e cookies), ADR-0060 (infra do piloto)

## Contexto

O nome AlmoSeis nasceu com o foco em marmita. Com a página de pedidos (EP-002), a lanchonete e o delivery (EP-003), ele deixou de descrever o produto. Não há clientes em produção, app nas lojas nem domínio contratado: é o momento mais barato para trocar também os identificadores técnicos. Depois do piloto, trocar o identificador do app ou os papéis do banco exigiria migração.

## Decisão

**Nome e marca**

1. O produto se chama **Deliverei** em todo texto de interface, e-mail e documento. Na logomarca, o nome é minúsculo ("deliverei").
2. A **logomarca** é o símbolo (balão em forma de "D", cloche e três traços de velocidade) seguido do nome. Há duas versões: traço `#111113` em fundo claro e branco em fundo escuro. Os traços de velocidade (degradê `#FF8A00` → `#FF4D00`) e o pingo do último "i" (`#FF5500`) não mudam.
3. O **ícone do app** é o símbolo branco e laranja sobre `#0B0B0C`. Até 48 px (favicon) usa-se a versão simplificada, sem o brilho e com a cloche em bloco único.
4. O laranja vivo é **só da marca**. Os botões continuam com o `primary` do tema (`#B23C0B` no claro), porque texto branco sobre `#FF5500` não atinge o contraste AA (RNF-207).

A arte em vetor fica em `docs/brand/`. Os PNGs do app (`mobile/assets`, `mobile/public/icons`) e o componente da página (`web/src/components/BrandLogo.tsx`) são derivados dela.

**Identificadores**

5. Código: *namespace* raiz `Deliverei.*`, solution `Deliverei.sln`, pacotes `deliverei-*`, imagens `deliverei-{api,migrator,web,postgres}` e label `app=deliverei`.
6. App: `app.deliverei` (iOS e Android) e *scheme* `deliverei://`. Para o aparelho é outro app: o antigo não é atualizado, precisa ser desinstalado. A tela de abertura passa a ser configurada pelo `expo-splash-screen`.
7. Banco: banco `deliverei` e papéis `deliverei_{migrator,app,platform}` e `*_login`. As migrations já escritas foram editadas, o que o ADR-0042 só aceita porque nenhum ambiente de produção existe. Banco criado antes da troca passa uma vez por `infra/db/rename-from-almoseis.sql`.
8. Contrato: `type` dos erros em `urn:deliverei:error:*`, emissor do JWT, cookies `__Secure-deliverei-*` e métricas `deliverei.*`. Os `errorCode` não mudam. Quem estava conectado precisa entrar de novo.
9. Infra: `/opt/deliverei`, variáveis `DELIVEREI_*`, volumes e buckets `deliverei-*`.

**O que mantém o nome antigo**

10. O repositório no GitHub e a pasta local (`AlmoSeis`), até o usuário decidir renomeá-los.
11. A VM de homologação, até o próximo deploy (`infra/README.md` §13). O bucket de fotos `almoseis-images-homolog` foi substituído por um novo, `deliverei-images-homolog` (o R2 não renomeia bucket).

## Alternativas consideradas

- **Trocar só os textos visíveis:** mais rápido, mas deixaria dois nomes no código e no banco para sempre, e o identificador do app não pode mudar depois da publicação.
- **Logomarca com o ícone quadrado:** some no tema escuro.

## Consequências

- O domínio escolhido é `deliverei.app.br`, livre em 2026-12-19 e usado nos exemplos, nos *links* do app e nas configurações. Antes do piloto é preciso contratá-lo.
- `deliverei.com.br` pertence a outra empresa (registrado em 2025-09-27), que oferece gestão de delivery de marmitas com o mesmo nome. O usuário decidiu manter a marca: vai consultar o INPI, pedir o registro e, se obtiver a marca, pedir a retirada do uso atual. Até lá há risco de a outra empresa ter direito de precedência (Lei 9.279/1996, art. 129 §1º); se o registro for negado, a marca precisa ser trocada antes de crescer a base de clientes.
- O próximo *build* nativo precisa de `npx expo prebuild --clean`, porque o identificador e o ícone mudaram.

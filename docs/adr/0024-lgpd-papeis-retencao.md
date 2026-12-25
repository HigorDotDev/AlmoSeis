# ADR-0024 — LGPD: papéis de tratamento, minimização e retenção

- **Status:** Aceito (recomendação aceita pelo usuário em 2026-10-27)
- **Data:** 2026-10-27
- **Origem:** Lacuna em RNF-003 ("práticas compatíveis com a LGPD"), RN-013.6
- **Relacionados:** ADR-0017, ADR-0021, ADR-0031

## Contexto

A plataforma trata dados de três grupos: proprietários e funcionários (usuários), consumidores finais (nome, telefone e endereço nos pedidos) e dados financeiros do estabelecimento. O épico só diz "compatível com LGPD".

## Decisão

1. **Papéis:**
   - Para os dados de **consumidores finais**, o estabelecimento é **controlador** e a Deliverei é **operadora**. Isso fica formalizado num contrato de tratamento de dados aceito no cadastro.
   - Para os dados de **usuários** (login, perfis, auditoria de ações), a Deliverei é controladora.
2. **Minimização:**
   - `Customer` guarda só nome, telefone, endereço e observação.
   - **Auditoria e logs não gravam telefone nem endereço.** Referenciam `CustomerId`.
   - Logs operacionais não gravam payloads de pedido nem tokens.
3. **Anonimização sob demanda:** o estabelecimento pode anonimizar um cliente (nome → "Cliente anonimizado", telefone e endereço apagados). Snapshots nos pedidos são anonimizados juntos. Valores financeiros são preservados.
4. **Retenção pós-cancelamento:**
   - Tenant `CANCELED` mantém os dados por **90 dias** (com exportação em CSV disponível).
   - Depois disso, os dados pessoais de consumidores e funcionários são anonimizados.
   - Registros financeiros agregados e a auditoria anonimizada são mantidos pelo prazo legal aplicável.
5. Os dados ficam no Brasil (ADR-0037).

## Consequências

- O texto dos Termos e do contrato de tratamento depende de revisão jurídica antes do piloto.
- É preciso um job agendado de retenção e um endpoint de exportação do tenant.

## Complemento: o que a retenção de 90 dias apaga (2026-12-25)

Detalha o item 4, na implementação do `TenantRetentionJob`. O job não tem volta: a exportação, se o estabelecimento pedir, é feita pelo suporte dentro dos 90 dias (o endpoint de exportação ainda não existe).

- **Consumidores:** cadastro (nome, telefone, notas, endereços) e o que os pedidos guardam (nome, telefone, endereço, observações do pedido e dos itens, motivo de cancelamento e mensagem de recusa), o rótulo dos pagamentos (o nome na divisão da conta), os tokens de acompanhamento e os hashes de IP.
- **Funcionários:** nome de exibição, PIN, sessões, aparelhos e tokens de push; todos ficam inativos. O **usuário** (nome, e-mail, celular, senha) só é anonimizado quando não tem vínculo com outro estabelecimento ainda não anonimizado; o e-mail e o celular ficam livres para um novo cadastro. Administrador da plataforma nunca é anonimizado.
- **Página:** sai do ar e perde o telefone e o endereço; os slugs entram na quarentena de 12 meses (ADR-0044 item 15).
- **Auditoria:** fica, sem os textos livres (observações, motivos, rótulos, descrições) e sem o conteúdo das entradas de cliente e de aparelho. É a única alteração permitida em `audit_logs`, e só ao papel de plataforma (exceção ao item 2 do ADR-0031).
- **Ficam:** valores, datas, itens e situações; o nome, o documento e a cidade do estabelecimento (registro do contrato); e os textos dos registros financeiros (motivo de estorno, descrição de suprimento e sangria, justificativa do fechamento), pelo prazo legal.

## Complementado por ADR-0059 (2026-11-22)

- **Cliente do delivery por telefone:** o pedido exige **nome e telefone**, e o `Customer` é vinculado ou criado pelo telefone, só com nome e telefone. O **endereço fica só no snapshot do pedido** e não é gravado no cadastro nesse fluxo (minimização, item 2).
- O estabelecimento continua **controlador** desses dados (item 1). Auditoria, log e eventos não levam telefone nem endereço. A anonimização sob demanda (item 3) e a retenção (item 4) valem igual.

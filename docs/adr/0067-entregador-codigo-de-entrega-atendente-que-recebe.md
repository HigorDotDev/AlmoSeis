# ADR-0067 — Entregador no app, código de entrega e atendente que recebe

- **Status:** Proposto
- **Data:** 2026-12-26
- **Origem:** Pedido do dono do produto depois dos testes, com as decisões dele no mesmo dia
- **Relacionados:** ADR-0028 (perfis, complementado), ADR-0046 (atendimento, complementado), ADR-0047 (acompanhamento), ADR-0024, ADR-0034

## Contexto

O entregador não tinha acesso ao app: alguém no balcão marcava "Entregue" por ele, sem saber se a entrega aconteceu. E muitos restaurantes têm atendente que recebe na mesa, o que só o Caixa podia fazer.

## Decisão

**Atendente que recebe**

1. Perfil novo `ATTENDANT_CASHIER` ("Atendente que recebe"): tudo o que o Atendente pode, mais `payments.register`. Não abre nem fecha o caixa, não vê o fechamento e não estorna. Quem precisa de mais acumula perfis, como já era possível (ADR-0028 item 3). O perfil Atendente não muda.

**Entregador**

2. Perfil novo `COURIER` ("Entregador") com uma permissão só, `deliveries.complete`. Ele **não** tem `orders.view`: não abre pedidos, clientes, cardápio, caixa nem pagamentos.
3. Rota própria `GET /deliveries`: as entregas do expediente aberto que já saíram e as prontas esperando sair, do telefone e do site. Traz só número, nome, telefone, endereço, observação, itens, quanto cobrar, forma prevista e troco.
4. A única escrita dele é `POST /deliveries/{id}/complete`: `OUT_FOR_DELIVERY` → `DELIVERED`. Marcar a saída e desfazer continuam com quem tem `orders.fulfillment.update`.
5. **Ele não registra pagamento.** Se recebeu em dinheiro, leva ao restaurante e o caixa confirma. O pedido entregue e não pago continua em aberto no fechamento.
6. Avisos em tempo real num grupo próprio (`deliveries`), sem valores: entrega pronta, saiu, mudou ou foi cancelada. Prato de salão não avisa o entregador.

**Código de entrega**

7. Todo pedido **do site com entrega** ganha um código aleatório de 6 números. Pedido por telefone não tem: o cliente não tem tela para ver o código.
8. O cliente vê o código em destaque no acompanhamento, do aceite até a entrega. Ele nunca vai para o app do restaurante, para a auditoria nem para os eventos: o app só sabe que o pedido **pede** código.
9. Marcar "Entregue" exige o código, para qualquer perfil. Errado → `422 DeliveryCodeInvalid` com as tentativas que faltam. Depois de **5 erros** o pedido trava (`409 DeliveryCodeLocked`).
10. **Gerente e proprietário concluem sem o código** (permissão `deliveries.skip-code`), com motivo obrigatório, que fica na auditoria. É a saída para o pedido travado e para o cliente sem celular na mão.
11. O gerente liga e desliga em Página de pedidos → Entrega. **Nasce ligado.** Vale na hora para os pedidos em andamento: desligado, o código some do acompanhamento e deixa de ser pedido; ligado de novo, volta. Pedido de antes desta versão não tem código e não pede.

## Alternativas consideradas

- **Dar `payments.register` a todo Atendente:** mais simples, mas tira do dono a escolha de quem mexe com dinheiro.
- **Entregador com `orders.view`:** reaproveitaria as telas, mas mostraria todos os pedidos, clientes e valores.
- **Guardar só o hash do código:** 6 números se descobrem por força bruta em segundos, e o acompanhamento precisa mostrar o código. A proteção é o limite de tentativas e não expor o código no app.
- **Código também no pedido por telefone, por SMS ou WhatsApp:** tem custo e depende da integração que ainda está desligada (ADR-0062).

## Consequências

- Dois valores novos em `tenant_employee_roles.role` e nos convites (migração 0021). O app instalado precisa da versão nova para mostrar o nome dos perfis.
- `orders` guarda o código e as tentativas; `storefront_settings` guarda a chave (migração 0022).
- Restaurante que marca "Entregue" no balcão, sem entregador no app, precisa pedir o código ao entregador ou desligar a opção.

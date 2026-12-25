# ADR-0065 — Pedido de expediente fechado é somente leitura

- **Status:** Aceito
- **Data:** 2026-12-25
- **Origem:** Decisão do dono do produto, a partir da revisão de código de 2026-12-25
- **Relacionados:** ADR-0007, ADR-0013, ADR-0014, ADR-0019, ADR-0021, ADR-0022

## Contexto

O fechamento finalizado é um snapshot imutável (ADR-0014), mas nada impedia mudar o pedido depois. Exemplo: pedido de R$ 40,00 no expediente de sexta, já fechado. No sábado alguém inclui uma bebida de R$ 20,00. O snapshot de sexta continua com R$ 40,00, o de sábado não conhece o pedido, e os R$ 20,00 não aparecem em nenhum "vendido". Cancelar o pedido depois do fechamento tem o efeito contrário: a venda continua no snapshot e some do pedido.

## Decisão

1. Quando o expediente do pedido (`Order.BusinessDayId`) está `CLOSED`, o pedido é **somente leitura**. São recusados com `409 BusinessDayClosed`: editar dados (inclusive observação, mesa e comanda), incluir, alterar e remover itens, incluir e remover pesagens, mudar o status da cozinha, mudar o atendimento (saiu, entregue, retirado) e cancelar.
2. **Continuam permitidos**, porque são operações novas do expediente **aberto** e não mudam o que foi vendido (ADR-0014, ADR-0019):
   - **receber** o saldo que ficou em aberto (fiado, ADR-0021);
   - **estornar** um pagamento (ADR-0022, item 3).
3. A anonimização do cliente (ADR-0024) também continua: é obrigação legal e não altera valores.
4. O servidor lê o expediente do pedido com `FOR SHARE` na mesma transação da escrita. A finalização o trava com `FOR UPDATE`, então ou a edição entra antes e está no snapshot, ou é recusada.
5. O `If-Match` é conferido antes: versão antiga continua respondendo `VersionConflict` com o `current`.
6. O app esconde as ações de edição nesses pedidos e explica: "O expediente deste pedido já foi fechado. Só é possível receber ou estornar." O servidor continua sendo quem decide.

## Alternativas consideradas

- **Permitir a edição e gerar um ajuste automático no expediente aberto:** mais flexível, mas cria valores que ninguém conferiu no caixa.
- **Bloquear só o que muda valor:** deixaria observação, cozinha e entrega editáveis. O dono do produto pediu que nada seja editado depois do fechamento.

## Consequências

- Entregas não marcadas como "Entregue" até o fechamento ficam assim no histórico; o resumo já avisa antes de finalizar (`unmarkedDeliveryCount`).
- Um pedido lançado errado e descoberto depois do fechamento não é mais cancelado: estorna-se o pagamento, se houver, e registra-se um ajuste (ADR-0014).

# ADR-0066 — Endereço pelo CEP

- **Status:** Proposto
- **Data:** 2026-12-26
- **Origem:** Pedido do dono do produto depois dos testes: CEP primeiro, obrigatório, preenche e trava o resto
- **Relacionados:** ADR-0044 (item 18, substituído na parte do CEP opcional), ADR-0048, ADR-0052, ADR-0059

## Contexto

O endereço era digitado campo a campo, com o CEP no fim e opcional. Rua ou bairro escritos errado viram entrega no lugar errado e taxa calculada para outro ponto.

## Decisão

1. **O CEP vem primeiro e é obrigatório** (8 dígitos) em todo endereço novo: pedido por telefone, marmita com entrega, edição do pedido, cadastro do cliente, página de pedidos e endereço do restaurante no app. A API recusa sem ele (`422` em `zipCode`), menos no endereço do restaurante, em que só o app exige.
2. **O CEP traz rua, bairro, cidade e UF, e esses campos ficam travados.** Quem preenche digita só número, complemento e, no endereço de cliente, ponto de referência.
3. **CEP único da cidade** (não tem rua nem bairro): cidade e UF travadas, rua e bairro abertos.
4. **CEP que não existe:** "CEP não encontrado. Confira o número.", e os outros campos continuam fechados.
5. **Consulta fora do ar ou aparelho sem internet:** tudo abre para digitar. A venda não para por causa de um serviço de terceiros.
6. **Quem consulta é a nossa API**, com ViaCEP e, só quando ele não responde, BrasilAPI: gratuitos, sem chave. "Não existe" do ViaCEP vale, porque a BrasilAPI devolve endereço para CEP que não existe (testado em 2026-12-26 com 99999999). O serviço oficial dos Correios exige contrato. Vai só o CEP, sem nome, telefone, número da casa nem o IP de quem digitou. A resposta fica 1 dia em memória ("não existe", 10 minutos).
7. O pedido e o endereço salvo passam a guardar `zipCode`, `city` e `state`. Endereços anteriores ficam sem eles: continuam valendo nos pedidos já feitos e quando escolhidos no cadastro do cliente, e pedem o CEP quando alguém os muda.
8. A cotação da taxa por distância usa a cidade e a UF do CEP; sem elas, as do restaurante.
9. A trava é da tela. A API não recusa rua diferente da do CEP, porque a base pode estar desatualizada e o item 5 permite digitar.

## Alternativas consideradas

- **O navegador consultar o ViaCEP direto:** menos código, mas expõe o IP do cliente a terceiros e obriga a liberar o domínio na política de segurança do app e da página.
- **Completar o endereço com o Google Places:** custa por consulta e não garante o CEP.

## Consequências

- Rua nova que ainda não está na base não pode ser cadastrada pelo CEP dela: usa-se o CEP único ou o da rua vizinha.
- Dois serviços externos novos na saída da API (`viacep.com.br`, `brasilapi.com.br`). Só o dado público do CEP sai.

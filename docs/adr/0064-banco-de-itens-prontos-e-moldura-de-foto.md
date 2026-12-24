# ADR-0064 — Banco de itens prontos para montar o cardápio e moldura de foto

- **Status:** Proposto (ideia do usuário em 2026-12-23; em 2026-12-24 ele mudou a regra da foto de bebida, item 10, e autorizou implementar o banco de itens, itens 1 a 11 e 15 a 20). Falta a revisão final dele e as fotos padrão
- **Data:** 2026-12-23
- **Origem:** pedido do usuário: um banco de ingredientes e bebidas com foto padrão, oferecido na escolha do tipo de estabelecimento e depois na edição do cardápio, em categorias já montadas; e uma moldura em todo item, para o layout não ficar estranho e incentivar as fotos
- **Relacionados:** ADR-0018 (cadastro), ADR-0020, ADR-0033 (idempotência), ADR-0034 (exceção no item 18), ADR-0054 (complementa o item 7), ADR-0056 (complementa os itens 9 e 17), ADR-0057, ADR-0061, ADR-0063

## Contexto

Quem termina o cadastro cai num cardápio vazio e digita tudo, inclusive o que é igual em todo lugar: refrigerante, água, bacon, granola. E um item sem foto não ocupava o espaço dela, então a lista ficava desalinhada quando só alguns tinham.

## Decisão

**Banco de itens prontos**

1. O banco é da **plataforma**, igual para todos, versionado no código como os rótulos do ADR-0054. Não é tabela de tenant e não tem tela de administração nesta fase.
2. Escolher um item cria uma **cópia** no cadastro do estabelecimento. Dali em diante o item é dele: nome, preço e foto mudam à vontade. Uma mudança no banco nunca altera cardápio existente.
3. Aparece em dois momentos, na mesma tela:
   - logo **depois de criar a conta** ("Monte seu cardápio"), com a opção de pular. Antes disso o tenant ainda não existe;
   - a qualquer hora, no botão **"Adicionar itens prontos"** do cardápio. O que já está cadastrado aparece marcado e não é criado de novo.
4. A pessoa toca nos itens, preenche os preços numa lista única e confirma. Exige `catalog.manage`; a confirmação grava tudo ou nada e aceita `Idempotency-Key` (ADR-0033).
5. **O preço é sempre digitado**, sem sugestão da plataforma: varia por cidade, e um valor errado poderia ir para a página. Acompanhamento e prato principal do restaurante podem ficar sem preço, como já é hoje.
6. **Complemento ao ADR-0054 item 7:** o rótulo continua sem mudar funcionamento, com uma exceção: ele **ordena e filtra as sugestões** do banco. Nada é bloqueado por rótulo, e a pessoa pode ver os itens de outros tipos do mesmo comportamento. Com mais de um rótulo, as listas se somam, sem repetir.
7. Destino de cada item:

   | No banco | Lanchonete (`FIXED_MENU`) | Restaurante |
   |---|---|---|
   | Bebida | tipo → tamanho → sabor (ADR-0056) | `Product` `BEVERAGE` |
   | Adicional ou complemento | opção de um `AddonGroup`, ligado à categoria correspondente | `Product` `ADDON` |
   | Categoria | `DishCategory`, vazia | não se aplica |
   | Prato e acompanhamento | não se aplica nesta fase | `Product` `MAIN_DISH` e `SIDE_DISH` |

8. **Pratos prontos de lanchonete** (X-Burguer, X-Salada) ficam **fora** desta fase: receita, tamanho e foto são de cada casa. Entram só as categorias.
9. **Bebidas e adicionais do cardápio fixo passam a ter foto** (tipo de bebida, sabor e opção de adicional). Hoje só prato e combo têm.
10. **Fotos padrão** (alterado em 2026-12-24): **foto do produto real**, com a marca, como em qualquer cardápio. O que precisa de direito é a **fotografia**: própria (tirada por nós) ou com licença de uso comercial, com a origem registrada no repositório. Não vale foto copiada da internet nem do site do fabricante sem autorização. Limites da marca:
    - aparece só no item do cardápio que vende aquele produto, para identificá-lo;
    - nunca na nossa divulgação (loja de aplicativos, anúncio, página inicial) de um jeito que sugira parceria.

    Os arquivos ficam no prefixo `bank/` do R2, compartilhado: trocar ou remover a foto de um item **nunca** apaga o arquivo do banco. Se um arquivo do banco for substituído (foto melhor, embalagem nova), quem ainda usa a foto padrão vê a nova; é a única mudança do banco que chega a um cardápio existente (exceção ao item 2). Sem o arquivo, o item entra com a moldura.
11. **Conteúdo inicial**, para revisão do usuário:

    | Tipo | Categorias | Adicionais e complementos |
    |---|---|---|
    | Hamburgueria, Lanchonete | Lanches, Porções | Bacon, Queijo cheddar, Queijo muçarela, Ovo, Hambúrguer extra, Presunto, Salsicha, Calabresa, Frango desfiado, Catupiry, Cebola caramelizada, Alface, Tomate, Milho, Batata palha, Maionese da casa |
    | Pastelaria | Pastéis salgados, Pastéis doces, Porções | Queijo extra, Catupiry, Cheddar, Bacon, Milho, Azeitona |
    | Açaiteria | Açaí, Cremes | Granola, Leite em pó, Leite condensado, Paçoca, Banana, Morango, Kiwi, Creme de avelã, Confete de chocolate, Gotas de chocolate, Mel |

    | Restaurante, Marmitaria, Self-service | Itens |
    |---|---|
    | Pratos principais | Frango grelhado, Frango à milanesa, Bife acebolado, Carne de panela, Linguiça, Peixe frito, Omelete |
    | Acompanhamentos | Arroz branco, Feijão, Macarrão, Farofa, Batata frita, Purê, Legumes cozidos, Salada verde, Vinagrete |
    | Adicionais | Ovo frito, Bife extra, Frango extra, Batata frita |

    **Bebidas, em todos os tipos:** Refrigerante (lata 350 ml, 600 ml, 2 L; Coca-Cola, Coca-Cola Zero, Guaraná, Fanta laranja, Sprite), Água (500 ml; sem gás, com gás), Suco (300 ml, 500 ml; Laranja, Limão, Maracujá, Abacaxi, Morango). Cerveja fica fora da lista inicial.

    Os outros rótulos (pizzaria, sorveteria, cafeteria, padaria, espetaria, sushi, doceria, outro) começam só com as bebidas.

**Regras da importação** (decididas na implementação, 2026-12-24)

15. **Bebida tem um preço por tamanho**, igual para todos os sabores escolhidos nele ("Refrigerante lata 350 ml": R$ 6,00). Na lanchonete, diferença de um sabor é o acréscimo, posto depois no cadastro. Se o tamanho já existe, vale o preço dele e a importação só acrescenta os sabores.
16. **Grupo de adicionais** é criado ou completado pelo nome e ligado à categoria correspondente, se ela existe ou está sendo criada junto. Sem categoria, o grupo fica sem vínculo e a tela avisa; uma importação seguinte liga o grupo que continuar sem vínculo nenhum. Vínculo escolhido pelo estabelecimento não é mexido.
17. **"Vende no site":** na lanchonete, a tela pergunta uma vez para as bebidas (desligado por padrão, como no cadastro); ligado, o preço de site nasce igual ao de balcão (ADR-0057 item 2). No restaurante, a bebida nasce visível, como no cadastro.
18. A importação **só acrescenta** e nunca muda nome, preço ou foto do que existe. Por isso **não pede `If-Match`** (exceção ao ADR-0034), mesmo quando completa um tipo de bebida ou um grupo. O que já existe com o mesmo nome é pulado, sem erro.
19. As fotos de tipo de bebida, sabor e opção mudam por campos próprios do `PATCH` da raiz, fora das listas de tamanhos e opções. Um app antigo que salva a lista não apaga a foto.
20. O código de cada item é contrato com o app: não é renomeado nem reaproveitado. Itens podem ser acrescentados ou retirados do banco a qualquer momento.

**Moldura de foto**

12. Todo item exibido com espaço de foto mostra, na falta dela, uma **moldura do mesmo tamanho** com um ícone do tipo do item.
13. **No app**, para quem tem `catalog.manage`, a moldura convida: câmera na miniatura da lista e, no cadastro, a área inteira vira o botão "Adicionar foto". Quem só consulta vê a moldura sem convite.
14. **Na página de pedidos**, a moldura é neutra e fica fora do leitor de tela. O cliente não vê aviso de foto faltando. A prévia do link (ADR-0063 item 7) não usa moldura.

## Alternativas consideradas

- **Item ligado ao banco, em vez de cópia:** uma correção chegaria a todos, mas mudaria o cardápio de alguém sem ele pedir.
- **Preço sugerido:** acelera o cadastro, com risco de vender pelo preço errado.
- **Escolher os itens dentro do cadastro, antes de criar a conta:** alonga o formulário e perde tudo se a pessoa desistir.
- **Foto genérica de bebida, sem logotipo** (texto original do item 10): mais restrita que o necessário. Identificar o produto que se vende é uso permitido da marca (Lei 9.279/1996, art. 132); confirmar com o advogado no registro da marca Deliverei.
- **Foto padrão em todo item, em vez de moldura:** numa comida feita na casa, a foto de outro prato engana o cliente.

## Consequências

- Migration `0016` (foto de tipo de bebida, sabor e opção), rotas `/starter-items` em `06-contratos-api.md` §6.5 e a tela "Monte seu cardápio".
- É preciso produzir ou licenciar as fotos padrão. Enquanto não existem, `StarterCatalog.Photos` fica vazio e o item entra com a moldura. Itens importados antes das fotos não as recebem sozinhos.
- O Catalog passa a ler os rótulos do estabelecimento pela porta `ITenantLabelsReader` (Identity), só para as sugestões.
- `ItemThumb` e `ItemPhotoFrame` (app) e `ItemPhoto` (página) são os únicos componentes de foto de item.

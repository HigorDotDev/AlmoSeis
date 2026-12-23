# ADR-0064 — Banco de itens prontos para montar o cardápio e moldura de foto

- **Status:** Proposto (ideia do usuário em 2026-12-23; a **moldura**, itens 12 a 14, já está implementada; o **banco de itens**, itens 1 a 11, aguarda a revisão dele antes do código)
- **Data:** 2026-12-23
- **Origem:** pedido do usuário: um banco de ingredientes e bebidas com foto padrão, oferecido na escolha do tipo de estabelecimento e depois na edição do cardápio, em categorias já montadas; e uma moldura em todo item, para o layout não ficar estranho e incentivar as fotos
- **Relacionados:** ADR-0018 (cadastro), ADR-0020, ADR-0033 (idempotência), ADR-0054 (complementa o item 7), ADR-0056 (complementa os itens 9 e 17), ADR-0057, ADR-0061, ADR-0063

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
10. **Fotos padrão:** próprias ou com licença de uso comercial, registrada no repositório. Nome de marca (Coca-Cola) pode aparecer como texto; a foto é **genérica** (lata, garrafa), sem logotipo. Os arquivos ficam num prefixo da plataforma no R2, compartilhado: trocar ou remover a foto de um item **nunca** apaga o arquivo do banco.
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

**Moldura de foto**

12. Todo item exibido com espaço de foto mostra, na falta dela, uma **moldura do mesmo tamanho** com um ícone do tipo do item.
13. **No app**, para quem tem `catalog.manage`, a moldura convida: câmera na miniatura da lista e, no cadastro, a área inteira vira o botão "Adicionar foto". Quem só consulta vê a moldura sem convite.
14. **Na página de pedidos**, a moldura é neutra e fica fora do leitor de tela. O cliente não vê aviso de foto faltando. A prévia do link (ADR-0063 item 7) não usa moldura.

## Alternativas consideradas

- **Item ligado ao banco, em vez de cópia:** uma correção chegaria a todos, mas mudaria o cardápio de alguém sem ele pedir.
- **Preço sugerido:** acelera o cadastro, com risco de vender pelo preço errado.
- **Escolher os itens dentro do cadastro, antes de criar a conta:** alonga o formulário e perde tudo se a pessoa desistir.
- **Foto padrão em todo item, em vez de moldura:** numa comida feita na casa, a foto de outro prato engana o cliente.

## Consequências

- Migration para a foto de bebida e adicional, contrato novo em `06-contratos-api.md` e telas novas. Tudo isso depende da revisão dos itens 1 a 11.
- É preciso produzir ou licenciar as fotos padrão antes de publicar. Sem elas, o item entra com a moldura.
- `ItemThumb` e `ItemPhotoFrame` (app) e `ItemPhoto` (página) são os únicos componentes de foto de item.

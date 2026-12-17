# ADR-0063 — Personalização do estabelecimento: banner, foto de perfil e logo

- **Status:** Proposto (banner, foto de perfil e logo no cabeçalho pedidos pelo usuário em 2026-12-17; tamanhos, recorte e permissão dos itens 3 a 5 aguardam a revisão dele)
- **Data:** 2026-12-17
- **Origem:** pedido do usuário: personalizar a página por estabelecimento, como no YouTube (só banner e foto de perfil), editável no próprio app, com a foto também no app e a logo no lugar do nome no cabeçalho
- **Relacionados:** ADR-0044 (perfil público, item 9 e Q-33), ADR-0051 (prévia do link), ADR-0037/0060 (R2), ADR-0031 (outbox), ADR-0054 (dados do estabelecimento)

## Contexto

O ADR-0044 previa logo e capa no perfil público, mas a Fase 1 ficou sem os campos (Q-33). Toda página tem a mesma cara, e a prévia do link no WhatsApp depende da foto de um prato.

## Decisão

1. São **três imagens**, todas opcionais, e nada além delas: sem cor, fonte ou tema por estabelecimento.

| Imagem | Onde aparece | Formato gravado |
|---|---|---|
| **Banner** | topo da página de pedidos e prévia do link | JPEG, 3 por 1, até 1800 px de largura |
| **Foto de perfil** | página, em círculo, ao lado do nome; app, no menu e no cabeçalho | JPEG, quadrada, até 512 px |
| **Logo** | só no app: cabeçalho, no lugar do nome e da foto | PNG, proporção original, até 600 px |

2. O **nome continua em texto** na página, mesmo com banner e foto: é o que leitor de tela e buscador leem.
3. O app corta no centro e reduz antes de enviar. Limite de 2 MB e JPEG, PNG ou WebP, como nas fotos de produto, conferidos pela API no arquivo já enviado.
4. Quem edita: `settings.manage`, na tela **Personalização**. Cada imagem é gravada na hora, com `If-Match`. O banner só é oferecido a quem tem página de pedidos.
5. As chaves ficam em `tenants` (módulo Identity), e não na configuração da página: a foto e a logo valem para o app inteiro, e o estabelecimento já sincroniza com os aparelhos. A página lê por `ITenantBrandingReader`. Chave no R2: `t/{tenant}/b/{tipo}-…`, aceita só para o próprio estabelecimento e o próprio uso.
6. Trocar ou remover apaga o arquivo anterior depois do commit, pelo outbox.
7. Prévia do link: banner → foto de um prato → foto de perfil.
8. No tema escuro a logo fica sobre uma placa clara, porque a arte costuma ser escura com fundo transparente.

## Alternativas consideradas

- **Usar a foto de perfil como logo:** a foto é quadrada e pequena; a logo com o nome costuma ser larga. Uma imagem só serviria mal aos dois usos.
- **Recorte manual no app:** o recorte nativo não existe na versão web e tem proporção fixa no iOS. O corte central resolve a maioria; recorte com ajuste fica para depois.

## Consequências

- Fecha a Q-33 (`docs/11-epico-ep002.md`).
- Conteúdo impróprio numa página é responsabilidade do estabelecimento; a plataforma não modera antes de publicar.
- Imagem enviada e nunca gravada fica no bucket, como já acontece com as de produto.

# ADR-0062 — E-mail e celular confirmados no autocadastro

- **Status:** Proposto (e-mail obrigatório com código e WhatsApp pronto e desligado decididos pelo usuário em 2026-12-17; limites e prazos dos itens 4 e 7 aguardam a revisão dele)
- **Data:** 2026-12-17
- **Origem:** pedido do usuário: o cadastro aceitava telefone como (00) 00000-0000, dizia que o e-mail era opcional e só acusava contato repetido no fim
- **Relacionados:** ADR-0018 (autocadastro), ADR-0024 (dados pessoais), ADR-0027 (identidade), ADR-0040 (e-mail), ADR-0041 (limites), ADR-0060 (infra do piloto)

## Contexto

O ADR-0040 deixou a confirmação de e-mail fora do MVP. Na prática, um e-mail errado tranca o proprietário fora da conta (é a única recuperação de senha), e o telefone falso permite repetir o teste grátis, que é controlado por documento e telefone (ADR-0017).

## Decisão

1. **E-mail obrigatório** para o proprietário, confirmado por **código de 6 números** antes de criar a conta.
2. O cadastro de conta nova passa a ter 4 passos: Você → Confirmação → Estabelecimento → Termos. Quem usa "Já tenho conta" não confirma nada.
3. **E-mail e celular repetidos** são acusados no primeiro passo, nos campos, os dois de uma vez. A rota revela que o contato tem conta, o que o cadastro já revelava; o limite por IP do ADR-0041 vale para ela.
4. **Código:** vale 15 minutos, 5 tentativas, reenvio depois de 60 s, até 5 envios por canal. A verificação inteira vale 1 hora e serve a um só cadastro, com os mesmos contatos que foram confirmados. Até 5 verificações por contato por hora.
5. **Celular:** DDD que existe, 9 na frente e dígitos que não sejam todos iguais. Vale também para quem entra por convite (onde e-mail e telefone continuam alternativos, sem código: ADR-0018 item 3).
6. **Código por WhatsApp** pronto e **desligado** (`WhatsApp:Provider = None`). Ligado (`Cloud`, API oficial da Meta, modelo da categoria autenticação), vira mais um código na mesma tela, enviado só depois do e-mail confirmado: a mensagem é paga.
7. O código fica cifrado pelo Data Protection, nunca em claro no banco nem no log. A exceção é Development sem provedor, em que ele sai no log. Verificações vencidas há mais de um dia são apagadas (ADR-0024).
8. Um ambiente que exige o código precisa ter como enviá-lo: em Staging, `SignupVerification:EmailEnabled = true` com `Email:Provider` `None`/`Fake` impede a API de subir. Em Production, o código por e-mail não pode ser desligado.

9. **CPF e CNPJ** conferidos pelos dígitos verificadores, no app e na API; sequências iguais não valem. O CNPJ aceita o formato **alfanumérico**, que a Receita emite desde julho de 2026 (letras nas 12 primeiras posições), gravado em maiúsculas. O documento bem formado não prova que é da pessoa: consultar a Receita fica para depois. *(Decidido pelo usuário em 2026-12-17.)*

## Alternativas consideradas

- **SMS:** caro para o Brasil (perto de US$ 0,06 por mensagem na Twilio, mais US$ 0,05 por confirmação no serviço pronto). Descartado pelo usuário em favor do WhatsApp.
- **Link no e-mail em vez de código:** troca de aplicativo no meio do cadastro, e os *links* ainda não têm domínio (ADR-0061).
- **Criar a conta e confirmar depois:** deixaria estabelecimentos com contato falso e teste grátis em andamento.

## Consequências

- Sem código por WhatsApp, um número **bem formado mas inventado** ainda passa. A duplicidade e o formato são barrados; a posse da linha, não.
- O cadastro em produção depende do e-mail transacional funcionando (SMTP com domínio verificado).
- O app anterior não envia `verificationId` e recebe `409 SignupNotVerified`: a versão mínima sobe junto (ADR-0035).
- Para ligar o WhatsApp, o usuário precisa de conta empresarial verificada na Meta, um número dedicado e o modelo aprovado.

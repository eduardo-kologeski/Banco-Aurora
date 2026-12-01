# Banco Aurora — Gestão de Maquininhas

Portal demonstrativo de um banco fictício. A aplicação usa exclusivamente dados fictícios e oferece duas sessões públicas de demonstração.

## Usar a demonstração

A URL será registrada após a primeira publicação verificada.

1. Entre como **Café Horizonte** ou **Papelaria Ipê**.
2. Confira **Líquido recebido** na visão geral e pergunte **Quanto recebi hoje?** no Assistente Aurora.
3. Selecione uma maquininha e repita a pergunta. O chat usa o filtro do painel e apresenta a data efetivamente consultada em São Paulo.

Na agenda, confira o saldo líquido pendente até o último dia do mês, com vencidos em separado. Pergunte **Quanto ainda tenho a receber até o fim do mês?** para comparar com o chat.

Na seção **Relatórios**, selecione o tipo e o período e baixe o CSV. No chat, use **Exporte um CSV do que recebi hoje** ou **Gere um CSV do que tenho a receber até o fim do mês**. O PDF está disponível no mesmo painel e no chat. Por exemplo, peça **Gere um PDF do que recebi hoje**. O PDF usa os mesmos filtros, registros e total do CSV. A geração usa [PDFsharp, licenciado sob MIT](https://github.com/empira/PDFsharp/blob/v6.2.4/LICENSE). O CSV de previsão cobre os repasses pendentes do período. A agenda apresenta os vencidos separadamente.

O portal usa um Single Agent simulado por padrão. A ferramenta tipada `consultarRecebimentos` chama o mesmo serviço usado pelo painel. A sessão determina o estabelecimento. A API valida cada filtro de maquininha. Os créditos usam a data efetiva, as vendas usam a data da transação e os valores monetários são calculados em decimal.

## Modos de agentes

Configure `Agent__Mode=single` para usar um Single Agent ou `Agent__Mode=multi` para usar o coordenador e os especialistas. Os dois modos usam o planejador simulado por padrão e podem usar Gemini para selecionar a ferramenta. Os filtros e os totais usam as mesmas ferramentas do BFA.

```mermaid
flowchart TD
    Pedido[Pedido do lojista] --> Plano[Planejador simulado ou Gemini]
    Plano --> Coordenador
    Coordenador --> Recebiveis[Especialista de recebíveis]
    Coordenador --> Relatorios[Especialista de relatórios]
    Recebiveis --> Creditos[consultarRecebimentos]
    Recebiveis --> Agenda[consultarAgendaRecebiveis]
    Relatorios --> Exportacao[gerarRelatorio]
    Creditos --> Resposta[Resposta ao lojista]
    Agenda --> Resposta
    Exportacao --> Resposta
```

## Gemini opcional

O Single Agent pode usar uma chamada de função do Gemini para interpretar variações e seguimentos como **E só na maquininha do balcão?**. A API executa a ferramenta do BFA, valida os filtros e monta a resposta com o resultado. O modo simulado atende as três ações do MVP quando o provedor falha, a cota acaba ou a integração está desligada.

Em um projeto verificado como Free Tier sem conta de cobrança vinculada, configure o secret `Agent__Gemini__ApiKey` e o identificador de um modelo gratuito com chamadas de função em `Agent__Gemini__Model`. Só então habilite `Agent__Gemini__Enabled=true`. O Gemini recebe a pergunta e os filtros de demonstração, incluindo os nomes fictícios das maquininhas, para interpretar a chamada. Totais e linhas financeiras são calculados e exibidos pela aplicação. Consulte a [documentação de cobrança](https://ai.google.dev/gemini-api/docs/billing).

## Publicação

O Dockerfile compila o Angular e o serve pela API .NET, no mesmo endereço. A configuração prevista usa [Render Free](https://render.com/docs/free) com HTTPS e subdomínio gratuito e [Neon Free](https://neon.com/blog/neon-free-plan-1-gb-per-project) como PostgreSQL persistente. O Render suspende o serviço após 15 minutos sem tráfego. A primeira solicitação depois da suspensão pode demorar cerca de um minuto. Sem meio de pagamento, o Render pode suspender o serviço ou os builds até a renovação das cotas. O Neon Free inclui 1 GB por projeto.

Configure o serviço Docker do Render para a branch `main`, com deploy automático do provedor desativado e health check em `/api/health`. Configure no Render `ConnectionStrings__Aurora` no formato Npgsql com TLS, e `Database__Migrate=true`. A API aplica as migrations versionadas no início, antes de aceitar tráfego. Os registros diários fictícios são inseridos de forma idempotente na primeira consulta do dia.

Configure `AURORA_URL` como variável de repositório no GitHub Actions e `RENDER_DEPLOY_HOOK` como secret. O job de publicação envia o SHA aprovado ao Render e verifica a versão e as duas sessões pela URL. Os PRs executam build, xUnit, build do contêiner, migrations e teste de integração com PostgreSQL.

Acompanhe as [issues das entregas](https://github.com/eduardo-kologeski/Banco-Aurora/issues).

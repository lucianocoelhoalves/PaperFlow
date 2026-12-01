# Execução dos testes PostgreSQL

Os testes de integração com PostgreSQL são marcados com o trait `Category=PostgreSQL` nas cinco classes que exigem um banco real:

- `PostgresItemPedidoIntegrationTests`
- `PostgresJobAgendadoIntegrationTests`
- `PostgresJobExecucaoIntegrationTests`
- `PostgresPedidoIntegrationTests`
- `QuartzAdoJobStoreIntegrationTests`

A configuração `tests/PaperFlow.Tests/Testes.runsettings` aplica exclusivamente o filtro `Category!=PostgreSQL`. A suíte padrão e a categoria PostgreSQL são conjuntos separados: o filtro não usa comparação por nome, de modo que nenhum teste fora da categoria é excluído.

## Suíte padrão

```bash
dotnet test PaperFlow.slnx -c Release
```

Esse comando não exige um PostgreSQL local e não cria nem remove bancos. Ele executa todos os testes que não possuem o trait `Category=PostgreSQL`.

## Execução explícita da categoria PostgreSQL

```bash
dotnet test tests/PaperFlow.Tests/PaperFlow.Tests.csproj -c Release -p:ExecutarTestesPostgreSQL=true --filter "Category=PostgreSQL"
```

A propriedade `ExecutarTestesPostgreSQL=true` remove o `RunSettingsFilePath` do filtro padrão, permitindo que `--filter "Category=PostgreSQL"` seja aplicado sozinho. Sem essa propriedade, o filtro da suíte padrão continuaria ativo e a seleção explícita seria combinada com ele.

A execução explícita não é ignorada quando a configuração está ausente: o helper `PostgresTestDatabase.CreateAsync()` lança uma exceção informando as variáveis necessárias. Falhas de conexão, migração ou asserção também não são mascaradas.

## Configuração

Defina uma das opções abaixo antes de executar a categoria:

- `ConnectionStrings__PaperFlowContext` com a connection string de um PostgreSQL acessível.
- `PAPERFLOW_TEST_POSTGRES_HOST`, `PAPERFLOW_TEST_POSTGRES_PORT`, `PAPERFLOW_TEST_POSTGRES_USER` e `PAPERFLOW_TEST_POSTGRES_PASSWORD`.

## Banco temporário

Cada classe de integração cria o próprio banco com prefixo `paperflow_it_` e um identificador único. O banco é removido no `DisposeAsync` da classe, após encerrar as conexões ativas com `pg_terminate_backend`. Nenhum teste usa um banco compartilhado e nenhum banco de produção é utilizado.

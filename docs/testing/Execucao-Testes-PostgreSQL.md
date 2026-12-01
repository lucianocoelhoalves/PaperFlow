# Execução dos testes PostgreSQL

Os testes de integração com PostgreSQL são marcados com o trait `Category=PostgreSQL` e não fazem parte da suíte padrão. A configuração `tests/PaperFlow.Tests/Testes.runsettings` aplica o filtro padrão `Category!=PostgreSQL`, além de excluir pelo nome os testes PostgreSQL que ainda não possuem o trait.

## Suíte padrão

```bash
dotnet test PaperFlow.slnx -c Release --no-build
```

Esse comando não exige um PostgreSQL local e não deve criar ou remover bancos.

## Execução explícita da categoria

```bash
dotnet test tests/PaperFlow.Tests/PaperFlow.Tests.csproj -c Release --no-build -p:ExecutarTestesPostgreSQL=true --filter "Category=PostgreSQL"
```

A propriedade `ExecutarTestesPostgreSQL=true` remove o filtro padrão para que o filtro explícito por categoria seja aplicado sem combinação com a exclusão da suíte padrão. A execução explícita não é ignorada quando a configuração está ausente: o helper `PostgresTestDatabase.CreateAsync()` lança uma exceção com a lista das variáveis necessárias. Falhas de conexão, migração ou asserção também não são mascaradas.

## Configuração

Defina uma das opções abaixo antes de executar a categoria:

- `ConnectionStrings__PaperFlowContext` com a connection string de um PostgreSQL acessível.
- `PAPERFLOW_TEST_POSTGRES_HOST`, `PAPERFLOW_TEST_POSTGRES_PORT`, `PAPERFLOW_TEST_POSTGRES_USER` e `PAPERFLOW_TEST_POSTGRES_PASSWORD`.

Os testes criam bancos temporários com prefixo `paperflow_it_` e os removem ao final. O banco de administração usado para criar e remover os bancos temporários é `postgres`.

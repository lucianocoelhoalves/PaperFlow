# Jobs Agendados — Documentação de Arquitetura (PaperFlow)

> Documento descritivo da implementação **real** existente no repositório em `G:\projeto\PaperFlow`.
> Convenção de precisão: **[C]** = comprovado por leitura direta de código/config/migração/teste; **[I]** = inferência decorrente da implementação ou de comportamento padrão de biblioteca externa, **não** declarada no repositório.
> Nenhum segredo (connection string, senha SMTP, tokens) é reproduzido neste documento. Apenas os nomes das chaves de configuração são documentados.

---

## 1. Introdução e objetivos

Este documento registra o levantamento técnico completo do recurso **Jobs Agendados** do PaperFlow, desde a interface Blazor/Radzen até a persistência em PostgreSQL e o envio de e-mail SMTP. Ele serve como referência para compreensão da arquitetura atual, produção posterior de diagramas/imagens, elaboração de especificação reutilizável e separação entre componentes genéricos e específicos do domínio PaperFlow.

Escopo de análise: código-fonte versionado em `src/` e `tests/`, configurações em `src/PaperFlow.Web/`, migrações EF Core e configuração de DI/host em `Program.cs`. Artefatos de build (`bin/`, `obj/`, `.vs/`) e arquivos ignorados pelo Git não foram tratados como fonte de verdade, exceto para confirmação de versões de pacotes restaurados.

Não houve alteração funcional na aplicação; a atividade foi exclusivamente de análise e documentação.

## 2. Escopo da solução

O recurso permite cadastrar agendamentos de um único tipo de trabalho — envio de relatório de movimentação de pedidos —, com três frequências (diária, por intervalo, semanal), ativação/desativação, execução imediata, consulta de estados, histórico de execuções e painel de indicadores.

**Comprovado:** não existe registro de outros tipos de job além de `JobAgendadoTipo.MovimentoPedidos = 1` (`src/PaperFlow.Application/Services/Enums/JobEnums.cs:3-6`), e a criação força esse tipo (`src/PaperFlow.Infrastructure/Services/JobAgendadoService.cs:121`). A edição não altera `Tipo` (`JobAgendadoService.cs:141-149`).

**Não identificado:** listeners customizados, `IJobFactory` próprio, scheduler clusterizado configurado, fila de jobs, API de pausa direta por trigger, reagendamento automático após falha de sincronização e interface para os registros de `JobExecucaoEmail`.

## 3. Visão geral da arquitetura

Fluxo principal validado no código:

```text
JobsAgendados.razor / JobFormDialog.razor / JobExecucoesDialog.razor
  → IApiClient (HTTP)
  → JobsAgendadosController (API REST)
  → IJobAgendadoService / IJobExecucaoService / IJobSchedulerService
  → Quartz IScheduler (JobDetail + Trigger)
  → MovimentoPedidosJob (IJob)
  → IRelatorioMovimentoService → IRelatorioMovimentoHtmlRenderer → IEmailService
  → PaperFlowContext (EF Core/Npgsql) e SMTP externo
```

Duas frentes de persistência coexistem e **não** compartilham transação:

1. **Dados de domínio PaperFlow** — `JobAgendado`, `JobExecucao`, `JobExecucaoEmail`, criados por migrations EF Core.
2. **Dados internos do Quartz** — tabelas do job store PostgreSQL, provisionadas em runtime por `ProvisionSchema()` (`src/PaperFlow.Web/Program.cs:79`). Nenhum DDL dessas tabelas está versionado no repositório.

O histórico de execuções pertence à aplicação, não ao Quartz. O Quartz mantém o estado operacional dos triggers (`Normal`, `Paused`, `Executing`, `Blocked`, `Awaiting`) e os próximos/últimos disparos; o PaperFlow mantém status de negócio, métricas, resultado, erro e trilha de e-mail.

## 4. Stack tecnológica e versões

### 4.1 SDK, framework e projetos

| Tecnologia | Versão | Finalidade | Onde é utilizada | Dependências | Obrigatoriedade / substituibilidade |
|---|---|---|---|---|---|
| SDK .NET | `10.0.404` | Compilação e ferramental | `global.json:3` | — | Obrigatória para reprodução exata; atualizável com ajuste de `global.json` |
| C# / .NET | `net10.0` (4 projetos) | Linguagem e runtime | todos os `.csproj` | SDK 10 | Obrigatória; portável para outra versão com ajustes de API |
| Solução `.slnx` | formato moderno | Agrupa 4 projetos | `PaperFlow.slnx:1-10` | — | Substituível por `.sln` |
| `PaperFlow.Application` | `net10.0`, `RootNamespace=PaperFlow`, `Nullable=disable` | Contratos, modelos, DTOs, validação | `src/PaperFlow.Application/PaperFlow.Application.csproj` | nenhum `PackageReference` | Obrigatória na arquitetura atual |
| `PaperFlow.Infrastructure` | `net10.0` | EF Core, serviços, Quartz, SMTP | `src/PaperFlow.Infrastructure/PaperFlow.Infrastructure.csproj` | referencia Application | Obrigatória |
| `PaperFlow.Web` | `net10.0`, `AssemblyName=PaperFlow`, `UserSecretsId` declarado | Blazor Server + API REST | `src/PaperFlow.Web/PaperFlow.Web.csproj` | referencia Application e Infrastructure | Obrigatória |
| `PaperFlow.Tests` | `net10.0`, `Nullable=enable` | Testes xUnit | `tests/PaperFlow.Tests/PaperFlow.Tests.csproj` | referencia os 3 projetos | Recomendada, não necessária em produção |

### 4.2 Pacotes NuGet relevantes

| Pacote | Versão | Finalidade no recurso | Onde é utilizado | Obrigatório / substituível |
|---|---|---|---|---|
| `Quartz` | `4.8.1` | Scheduler, `IJob`, triggers, job store persistente | `Infrastructure.csproj:18`, `Program.cs:14,73-83`, scheduler/job | Obrigatório na implementação atual; substituível por outro agendador com reescrita de `IJobSchedulerService` |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | `10.0.3` | Provider EF Core PostgreSQL | `Infrastructure.csproj:17`, `Program.cs:50-51` | Obrigatório para o schema atual; substituível com novo provider + migrations |
| `Microsoft.EntityFrameworkCore` / `.Relational` | `10.0.15` | ORM e mapeamento relacional | `Infrastructure.csproj:11,16` | Obrigatório |
| `Microsoft.EntityFrameworkCore.Design` | `10.0.15` | Ferramental de migrations | `Infrastructure.csproj:12-15`, `Web.csproj:14-17` | Necessário apenas em desenvolvimento |
| `MailKit` | `4.18.2` | Cliente SMTP (traz MimeKit transitivamente) | `Infrastructure.csproj:10`, `SmtpEmailService.cs` | Substituível por `System.Net.Mail` ou outro provider |
| `Radzen.Blazor` | `13.1.0` | DataGrid, DropDown, botões, diálogos, notificações | `Web.csproj:20`, páginas/diálogos | Substituível por outra biblioteca de UI |
| `Microsoft.AspNetCore.OpenApi` | `10.0.0` | Documentação OpenAPI em Development | `Web.csproj:13`, `Program.cs:45,105` | Opcional |
| `Microsoft.OpenApi` | `2.7.5` | Tipos OpenAPI | `Web.csproj:19` | Opcional |
| `Scalar.AspNetCore` | `3.0.1` | UI de documentação OpenAPI | `Web.csproj:21`, `Program.cs:106` | Opcional |
| `Microsoft.Extensions.Hosting.WindowsServices` | `10.0.15` | Execução como Windows Service | `Web.csproj:18`, `Program.cs:7,18-29` | Opcional; relevante em implantação Windows |
| xUnit / runner / Test SDK | `2.9.3` / `3.1.4` / `17.14.1` | Testes automatizados | `Tests.csproj:11-15` | Recomendada |
| `Microsoft.EntityFrameworkCore.Sqlite` | `10.0.15` | Banco em memória nos testes | `Tests.csproj:12`, `SqliteTestDatabase.cs` | Apenas testes |
| `coverlet.collector` | `6.0.4` | Coleta de cobertura | `Tests.csproj:11` | Apenas testes |

### 4.3 Componentes de interface e infraestrutura

- Blazor Server interativo: `AddRazorComponents().AddInteractiveServerComponents()` (`Program.cs:37`), render mode `InteractiveServer` (`App.razor:13`, `Program.cs:139`). SignalR é transporte implícito do render mode, não configurado explicitamente no repositório.
- Radzen: tema `material` (`App.razor:8`), `RadzenNotification` em `MainLayout.razor:64`, componentes nas três telas de jobs.
- Health checks ASP.NET Core: `DatabaseHealthCheck` com tag `ready`, timeout 5 s (`Program.cs:93-98`), endpoints `/health` (sem checks) e `/health/ready` (`Program.cs:124-136`).
- `Microsoft.Extensions.Logging` com níveis em `appsettings.json`/`appsettings.Production.json`. Não há Serilog/NLog.
- PostgreSQL como banco da aplicação e do job store; SMTP Gmail como destino configurado (host e porta em `appsettings.json`).
- `System.Text.Json` com `ReferenceHandler.IgnoreCycles` e `DefaultIgnoreCondition = WhenWritingNull` (`Program.cs:40-44`).

## 5. Inventário de artefatos

Todos os caminhos são relativos à raiz do repositório. "Não identificado" indica ausência comprovada no código versionado.

| # | Nome | Tipo | Localização | Namespace | Responsabilidade | Dependências | Consumidores | Relações |
|---:|---|---|---|---|---|---|---|---|
| 1 | `PaperFlow.slnx` | Solução | `PaperFlow.slnx` | n/a | Agrupa os 4 projetos | — | build | Raiz da compilação |
| 2 | `global.json` | Configuração de SDK | `global.json` | n/a | Fixa SDK `10.0.404` | — | build | Define ferramenta |
| 3 | `PaperFlow.Application.csproj` | Projeto | `src/PaperFlow.Application/PaperFlow.Application.csproj` | n/a | Contratos e modelos; sem pacotes NuGet | — | todos | Camada sem dependência externa |
| 4 | `PaperFlow.Infrastructure.csproj` | Projeto | `src/PaperFlow.Infrastructure/PaperFlow.Infrastructure.csproj` | n/a | Implementações, Quartz, EF, MailKit | Application | Web, Tests | Camada de infraestrutura |
| 5 | `PaperFlow.Web.csproj` | Projeto | `src/PaperFlow.Web/PaperFlow.Web.csproj` | n/a | Blazor, API, host | Application, Infrastructure | host | Camada de apresentação |
| 6 | `PaperFlow.Tests.csproj` | Projeto | `tests/PaperFlow.Tests/PaperFlow.Tests.csproj` | n/a | Testes xUnit | 3 projetos | CI/local | Valida comportamentos |
| 7 | `JobAgendadoModel` | Entidade EF | `src/PaperFlow.Application/Models/JobAgendadoModel.cs` | `PaperFlow.Models` | Configuração do agendamento; `[Table("JobAgendado")]`; `ObterDiasSemana()` (72-79) | enums, BCL | serviços, UI, EF, migration | Entidade raiz |
| 8 | `JobExecucaoModel` | Entidade EF | `src/PaperFlow.Application/Models/JobExecucaoModel.cs` | `PaperFlow.Models` | Registro de cada execução; `[Table("JobExecucao")]` | enums | `JobExecucaoService`, diálogo, EF | Filha de `JobAgendado` |
| 9 | `JobExecucaoEmailModel` | Entidade EF | `src/PaperFlow.Application/Models/JobExecucaoEmailModel.cs` | `PaperFlow.Models` | Trilha por destinatário; `[Table("JobExecucaoEmail")]` | enums | `JobExecucaoService`, EF | Filha de `JobExecucao` |
| 10 | `JobEnums` (`JobAgendadoTipo`, `JobAgendadoFrequencia`, `JobAgendadoOrigem`, `JobExecucaoStatus`, `JobEmailStatus`) | Enums | `src/PaperFlow.Application/Services/Enums/JobEnums.cs` | `PaperFlow.Services.Enums` | Vocabulário persistido como `integer` | — | modelos, validador, serviços, job, UI | Tipos do domínio |
| 11 | `JobConstants` | Classe estática | `src/PaperFlow.Application/Services/JobConstants.cs` | `PaperFlow.Services` | Grupos/nomes Quartz, chaves de `JobDataMap`, fuso | — | scheduler, job, testes | Vocabulário do scheduler |
| 12 | `JobAgendamentoInfo` | DTO | `src/PaperFlow.Application/Services/JobModels.cs:5-12` | `PaperFlow.Services` | Metadados do trigger | — | `IJobSchedulerService`, `JobAgendadoService` | Ponte Quartz → domínio |
| 13 | `JobsAgendadosListaModel` | DTO | `src/PaperFlow.Application/Services/JobModels.cs:14-18` | `PaperFlow.Services` | `Jobs` + `Painel` | `JobAgendadoModel`, `JobPainelModel` | controller, página | Payload da listagem |
| 14 | `JobAlternarRequest` | DTO | `src/PaperFlow.Application/Services/JobModels.cs:20-23` | `PaperFlow.Services` | `Ativo` | — | controller, página | Payload de ativação |
| 15 | `JobPainelModel` | DTO | `src/PaperFlow.Application/Services/JobModels.cs:25-31` | `PaperFlow.Services` | 4 indicadores do painel | — | `JobAgendadoService`, controller, página | Cards da UI |
| 16 | `JobExecucaoConclusao` | DTO | `src/PaperFlow.Application/Services/JobModels.cs:71-78` | `PaperFlow.Services` | Métricas ao concluir | — | `IJobExecucaoService`, job | Job → histórico |
| 17 | `RelatorioMovimentoResumo` | DTO | `src/PaperFlow.Application/Services/JobModels.cs:33-42` | `PaperFlow.Services` | KPIs do relatório | — | serviço de relatório, renderer | Conteúdo do e-mail |
| 18 | `RelatorioProdutoResumo` | DTO | `src/PaperFlow.Application/Services/JobModels.cs:44-49` | `PaperFlow.Services` | Totais por produto | — | relatório, renderer | Conteúdo do e-mail |
| 19 | `RelatorioClienteResumo` | DTO | `src/PaperFlow.Application/Services/JobModels.cs:51-58` | `PaperFlow.Services` | Totais por cliente | — | relatório, renderer | Conteúdo do e-mail |
| 20 | `RelatorioPedidoItem` | DTO | `src/PaperFlow.Application/Services/JobModels.cs:60-69` | `PaperFlow.Services` | Detalhe de pedido | — | relatório, renderer | Conteúdo do e-mail |
| 21 | `RelatorioMovimentoData` | DTO | `src/PaperFlow.Application/Services/JobModels.cs:80-89` | `PaperFlow.Services` | Contrato completo do relatório | DTOs 17-20 | relatório, renderer, job | Dados do e-mail |
| 22 | `ServiceResult` | Envelope de resultado | `src/PaperFlow.Application/Services/ServiceResult.cs:3-24` | `PaperFlow.Services` | `Success`, `Message`, `Errors` | — | todos os serviços/controllers | Convenção de retorno |
| 23 | `ServiceResult<T>` | Envelope genérico | `src/PaperFlow.Application/Services/ServiceResult.cs:26-46` | `PaperFlow.Services` | Resultado com `Value` | `ServiceResult` | serviços de jobs | Convenção de retorno |
| 24 | `PaperFlowTime` | Classe estática | `src/PaperFlow.Application/Services/ServiceResult.cs:48-53` | `PaperFlow.Services` | `Now`/`Normalize` com `Kind=Unspecified` | — | serviços de jobs, job, scheduler | Relógio da aplicação |
| 25 | `ApiResult` / `ApiResult<T>` | DTO de API | `src/PaperFlow.Application/Services/ApiResult.cs:3-13` | `PaperFlow.Services` | Contrato JSON HTTP | — | controllers, `ApiClient` | ServiceResult ↔ JSON |
| 26 | `ApiResultExtensions` | Classe estática | `src/PaperFlow.Application/Services/ApiResult.cs:15-37` | `PaperFlow.Services` | Conversões bidirecionais | `ApiResult`, `ServiceResult` | controllers, `ApiClient` | Ponte camada web/domínio |
| 27 | `IJobAgendadoService` | Interface | `src/PaperFlow.Application/Services/IJobAgendadoService.cs` | `PaperFlow.Services` | CRUD, estados e painel | modelos, DTOs | controller, job, DI | Contrato de aplicação |
| 28 | `IJobSchedulerService` | Interface | `src/PaperFlow.Application/Services/IJobSchedulerService.cs` | `PaperFlow.Services` | Sincronizar/remover/disparar/consultar | modelos, DTOs | `JobAgendadoService`, controller, startup, DI | Abstração do Quartz |
| 29 | `IJobExecucaoService` | Interface | `src/PaperFlow.Application/Services/IJobExecucaoService.cs` | `PaperFlow.Services` | Ciclo de vida do histórico | modelos, enums | job, controller, startup, DI | Contrato de auditoria |
| 30 | `IEmailService` | Interface | `src/PaperFlow.Application/Services/IEmailService.cs:3-6` | `PaperFlow.Services` | `EnviarAsync` | `ServiceResult` | job, DI | Abstração SMTP |
| 31 | `EmailOptions` | POCO de opções | `src/PaperFlow.Application/Services/IEmailService.cs:8-21` | `PaperFlow.Services` | `SectionName="Email"` + 9 propriedades | options binding | `SmtpEmailService`, `Program.cs:71` | Configuração SMTP |
| 32 | `IRelatorioMovimentoService` | Interface | `src/PaperFlow.Application/Services/IRelatorioMovimentoService.cs:3-6` | `PaperFlow.Services` | `GerarAsync` | `RelatorioMovimentoData` | job, DI | Geração dos dados |
| 33 | `IRelatorioMovimentoHtmlRenderer` | Interface | `src/PaperFlow.Application/Services/IRelatorioMovimentoService.cs:8-10` | `PaperFlow.Services` | `Renderizar` | `RelatorioMovimentoData` | job, DI | Renderização HTML |
| 34 | `JobAgendadoValidator` | Validador | `src/PaperFlow.Application/Validation/JobAgendadoValidator.cs` | `PaperFlow.Validators` | Regras de Nome/Email/Tipo/Frequência/Hora/Dias/Intervalo | `ValidatorBase`, enums | `JobAgendadoService`, DI | Validação de entrada |
| 35 | `ValidatorBase` | Classe abstrata | `src/PaperFlow.Application/Validation/ValidatorBase.cs:28-77` | `PaperFlow.Validators` | Helpers `Required`, `MaxLength`, `Matches`, etc. | — | todos os validators | Base de validação |
| 36 | `ValidationErrors` | Coleção | `src/PaperFlow.Application/Validation/ValidatorBase.cs:5-25` | `PaperFlow.Validators` | Acumula erros por campo, deduplica | — | validators, serviços | Erros → `ServiceResult` |
| 37 | `JobAgendadoService` | Serviço de aplicação | `src/PaperFlow.Infrastructure/Services/JobAgendadoService.cs` | `PaperFlow.Services` | CRUD, normalização, estados, painel | factory, validador, scheduler | controller, job, DI | Regras de agendamento |
| 38 | `QuartzJobSchedulerService` | Serviço de infraestrutura (Singleton) | `src/PaperFlow.Infrastructure/Services/QuartzJobSchedulerService.cs` | `PaperFlow.Services` | Triggers recorrentes/manuais e consulta ao scheduler | `IScheduler`, factory, constantes | `JobAgendadoService`, controller, startup, DI | Adaptador Quartz |
| 39 | `JobExecucaoService` | Serviço de aplicação | `src/PaperFlow.Infrastructure/Services/JobExecucaoService.cs` | `PaperFlow.Services` | Iniciar/concluir/falhar/registrar e-mail/listar/recuperar | factory, enums | job, controller, startup, DI | Histórico e deduplicação |
| 40 | `MovimentoPedidosJob` | Job Quartz | `src/PaperFlow.Infrastructure/Services/MovimentoPedidosJob.cs` | `PaperFlow.Services` | `Execute` com `[DisallowConcurrentExecution]` | 4 serviços + Quartz | `Program.cs:75`, `JobBuilder` | Ponto de execução |
| 41 | `RelatorioMovimentoService` | Serviço de aplicação | `src/PaperFlow.Infrastructure/Services/RelatorioMovimentoService.cs` | `PaperFlow.Services` | Consulta pedidos e monta relatório | factory, DTOs | job, DI, testes | Dados do relatório |
| 42 | `RelatorioMovimentoHtmlRenderer` | Serviço de aplicação | `src/PaperFlow.Infrastructure/Services/RelatorioMovimentoHtmlRenderer.cs` | `PaperFlow.Services` | HTML pt-BR com escape | DTOs, `WebUtility` | job, DI, testes | Corpo do e-mail |
| 43 | `SmtpEmailService` | Serviço de infraestrutura | `src/PaperFlow.Infrastructure/Services/SmtpEmailService.cs` | `PaperFlow.Services` | Envio SMTP via MailKit | `IOptions<EmailOptions>`, MailKit | job via `IEmailService`, DI | Integração externa |
| 44 | `JobAgendadoStartupHostedService` | `IHostedService` | `src/PaperFlow.Infrastructure/Services/JobAgendadoStartupHostedService.cs` | `PaperFlow.Services` | Sincroniza jobs e recupera execuções no boot | `IServiceScopeFactory` | `Program.cs:83` | Inicialização |
| 45 | `PaperFlowContext` | DbContext | `src/PaperFlow.Infrastructure/Persistence/PaperFlowContext.cs` | `PaperFlow.Models` | 8 DbSets, índices, FKs, tipos de data | EF Core/Npgsql | todos os serviços, migrations | Persistência |
| 46 | `AdicionarJobsAgendados` | Migration | `src/PaperFlow.Infrastructure/Migrations/20261123123631_AdicionarJobsAgendados.cs` | `PaperFlow.Migrations` | Cria 3 tabelas e índices | EF Core | `database update` | DDL de domínio |
| 47 | `AdicionarDiasSemanaJobAgendado` | Migration | `src/PaperFlow.Infrastructure/Migrations/20261123132818_AdicionarDiasSemanaJobAgendado.cs` | `PaperFlow.Migrations` | Adiciona `DiasSemana` | EF Core | `database update` | Evolução do schema |
| 48 | Designers das migrations de jobs | Código gerado | `src/PaperFlow.Infrastructure/Migrations/20261123123631_AdicionarJobsAgendados.Designer.cs`; `20261123132818_AdicionarDiasSemanaJobAgendado.Designer.cs` | `PaperFlow.Migrations` | Snapshots das versões | EF Core | EF | Rastreabilidade |
| 49 | `PaperFlowContextModelSnapshot` | Código gerado | `src/PaperFlow.Infrastructure/Migrations/PaperFlowContextModelSnapshot.cs` | `PaperFlow.Migrations` | Estado final do modelo | EF Core | EF | Origem do `GenerateCreateScript` |
| 50 | `JobsAgendados.razor` | Página Razor | `src/PaperFlow.Web/Components/Pages/JobsAgendados.razor` | `PaperFlow.Components.Pages` | Rota `/jobs-agendados`, KPIs, grid, ações, polling | `IApiClient`, Radzen, serviços web | roteador Blazor | Tela principal |
| 51 | `JobFormDialog.razor` | Modal Razor | `src/PaperFlow.Web/Components/Dialogs/JobFormDialog.razor` | `PaperFlow.Components.Dialogs` | Cadastro/edição e validação local de hora | `IApiClient`, Radzen | `JobsAgendados.razor` | Formulário |
| 52 | `JobExecucoesDialog.razor` | Modal Razor | `src/PaperFlow.Web/Components/Dialogs/JobExecucoesDialog.razor` | `PaperFlow.Components.Dialogs` | Histórico em DataGrid | `IApiClient`, Radzen | `JobsAgendados.razor` | Consulta de histórico |
| 53 | `PageHeader.razor` | Componente compartilhado | `src/PaperFlow.Web/Components/Shared/PageHeader.razor` | `PaperFlow.Components.Shared` | Cabeçalho padrão com `Acoes` | RenderFragment | 8 páginas | Consistência visual |
| 54 | `PaginacaoPadrao` | Classe estática | `src/PaperFlow.Web/Components/Shared/PaginacaoPadrao.cs` | `PaperFlow.Components.Shared` | `TamanhoPagina=10`, opções `[10,20,50]`, `PrimeiraPagina` | Radzen | grids da feature e outras | Paginação |
| 55 | `FieldError.razor` | Componente compartilhado | `src/PaperFlow.Web/Components/Shared/FieldError.razor` | `PaperFlow.Components.Shared` | Exibe `Erros` por campo | — | `JobFormDialog` e outros | Mensagens de validação |
| 56 | `MainLayout.razor` | Layout | `src/PaperFlow.Web/Components/MainLayout.razor` | `PaperFlow.Components` | Menu "Jobs agendados", `RadzenNotification` | Radzen | `Routes.razor` | Shell da aplicação |
| 57 | `Routes.razor` | Componente de roteamento | `src/PaperFlow.Web/Components/Routes.razor` | `PaperFlow.Components` | Router e layout padrão | Blazor | `App.razor` | Roteamento |
| 58 | `App.razor` | Componente raiz | `src/PaperFlow.Web/Components/App.razor` | `PaperFlow.Components` | Tema Radzen, CSS, `InteractiveServer` | Radzen, Blazor | host | Render mode |
| 59 | `_Imports.razor` | Imports globais | `src/PaperFlow.Web/Components/_Imports.razor` | n/a | Namespaces comuns às Razor | — | todos os componentes | Conventions |
| 60 | `JobsAgendadosController` | Controller API | `src/PaperFlow.Web/Controllers/Api/JobsAgendadosController.cs` | `PaperFlow.Controllers.Api` | 9 endpoints REST | 3 interfaces de serviço | `ApiClient` | Fronteira HTTP |
| 61 | `IApiClient` / `ApiClient` | Serviço Web | `src/PaperFlow.Web/Services/ApiClient.cs` | `PaperFlow.Services` | HTTP `api/<rota>` e conversão de resultados | `IHttpClientFactory`, `NavigationManager` | 3 componentes | Cliente da API |
| 62 | `IAppNotificationService` / `AppNotificationService` | Serviço Web | `src/PaperFlow.Web/Services/AppNotificationService.cs` | `PaperFlow.Services` | Toasts Radzen (5 s) | `NotificationService` | 3 componentes | Feedback ao usuário |
| 63 | `IConfirmService` / `ConfirmService` | Serviço Web | `src/PaperFlow.Web/Services/ConfirmService.cs` | `PaperFlow.Services` | Confirmação de exclusão | `DialogService` | `JobsAgendados.razor` | Feedback ao usuário |
| 64 | `Program.cs` | Rotina de inicialização | `src/PaperFlow.Web/Program.cs` | n/a | DI, Quartz, health, pipeline, Windows Service | todos | host | Composição raiz |
| 65 | `GlobalExceptionHandler` | `IExceptionHandler` | `src/PaperFlow.Web/Exceptions/GlobalExceptionHandler.cs` | `PaperFlow.Exceptions` | 500 `problem+json` sem vazar mensagem | `ILogger` | pipeline HTTP | Tratamento global |
| 66 | `DatabaseHealthCheck` | `IHealthCheck` | `src/PaperFlow.Web/HealthChecks/DatabaseHealthCheck.cs` | `PaperFlow.HealthChecks` | `CanConnectAsync` com timeout 5 s | `IDbContextFactory` | `/health/ready` | Observabilidade |
| 67 | `appsettings.json` | Configuração | `src/PaperFlow.Web/appsettings.json` | n/a | Logging, `ViaCep`, `Email` | — | host, `EmailOptions` | Configuração base |
| 68 | `appsettings.Development.json` | Configuração | `src/PaperFlow.Web/appsettings.Development.json` | n/a | `DetailedErrors`, logging | — | host | Config por ambiente |
| 69 | `appsettings.Production.json` | Configuração | `src/PaperFlow.Web/appsettings.Production.json` | n/a | `AllowedHosts`, Kestrel HTTPS, logging | — | host | Config por ambiente |
| 70 | `paperflow.css` | Estilos | `src/PaperFlow.Web/wwwroot/css/paperflow.css` | n/a | KPIs, grid, badges, formulário, erro rolável | — | `App.razor` | Apresentação |
| 71 | `JobAgendadoServiceTests` | Testes xUnit | `tests/PaperFlow.Tests/JobAgendadoServiceTests.cs` | `PaperFlow.Tests` | Normalização, duplicidade, estados, exclusão | serviço real + `SchedulerFalso` | suíte | Validação |
| 72 | `JobExecucaoServiceTests` | Testes xUnit | `tests/PaperFlow.Tests/JobExecucaoServiceTests.cs` | `PaperFlow.Tests` | Deduplicação, conclusão, e-mail, recuperação | serviço real + SQLite | suíte | Validação |
| 73 | `QuartzJobSchedulerServiceTests` | Testes xUnit | `tests/PaperFlow.Tests/QuartzJobSchedulerServiceTests.cs` | `PaperFlow.Tests` | Cron, fuso, triggers manuais | Quartz `RAMJobStore` | suíte | Validação |
| 74 | `RelatorioMovimentoServiceTests` | Testes xUnit | `tests/PaperFlow.Tests/RelatorioMovimentoServiceTests.cs` | `PaperFlow.Tests` | Janelas e agrupamentos | serviço real + SQLite | suíte | Validação |
| 75 | `RelatorioMovimentoHtmlRendererTests` | Testes xUnit | `tests/PaperFlow.Tests/RelatorioMovimentoHtmlRendererTests.cs` | `PaperFlow.Tests` | HTML, moeda, escape | renderer | suíte | Validação |
| 76 | `SqliteTestDatabase` | Infra de teste | `tests/PaperFlow.Tests/SqliteTestDatabase.cs` | `PaperFlow.Tests` | SQLite `:memory:` via `GenerateCreateScript()` | EF Core Sqlite | testes de serviço | Isolamento |

**Total: 76 artefatos inventariados.**

### 5.1 Artefatos inexistentes (registro explícito)

| Elemento solicitado | Situação |
|---|---|
| Listeners Quartz (`ITriggerListener`, `IJobListener`, `ISchedulerListener`) | Não identificado |
| `IJobFactory` / factory de jobs customizada | Não identificado; DI padrão do pacote Quartz |
| Factories de trigger além dos métodos privados em `QuartzJobSchedulerService` | Não identificado |
| Tabelas Quartz no EF/`DbSet` | Não identificado; provisionamento externo ao EF |
| Scripts `.sql` versionados | Não identificado |
| `JobExecucaoValidator`, `JobExecucaoEmailValidator` | Não identificado |
| Router de API separado (minimal APIs para jobs) | Não identificado; controller attribute-routed |
| Scheduler cluster / `threadCount` configurado | Não identificado |
| Persistência explícita de "estado de ativação" no Quartz | `Ativo` é coluna do domínio; no Quartz ele vira `Paused` na trigger |
| Testes de `MovimentoPedidosJob`, `SmtpEmailService`, controller, DI e `JobAgendadoStartupHostedService` | Não identificado |

## 6. Arquitetura em camadas

| Camada | Responsabilidades | Artefatos (# do inventário) | Dependências | Direção das dependências | Regras implementadas |
|---|---|---|---|---|---|
| Apresentação | Rota, KPIs, grid, filtros/sorting/paging locais, diálogos, notificações, polling pós-disparo | 50-63, 70 | `IApiClient`, Radzen | Web → Application (contratos/DTOs) | Formato HH:mm local, dias 0-6, seleção de frequências |
| Aplicação (contratos) | Definir operações e envelopes sem dependência de infra | 3, 7-36 | Somente BCL | Nenhuma dependência para fora | `ServiceResult`, `PaperFlowTime`, validação manual |
| Aplicação (implementação em Infrastructure) | CRUD, agendamento, histórico, relatório, envio | 37-43 | Application + EF + Quartz + MailKit | Infra → Application; nunca Application → Infra | normalização, unicidade, deduplicação, janela do relatório |
| Infraestrutura técnica | DI/host, persistência, SMTP, health, exceções | 44-49, 64-69 | EF, Quartz, MailKit, ASP.NET | Host compõe todas | `ProvisionSchema()`, `WaitForJobsToComplete`, startup sync |
| Domínio | Entidades e enums residem fisicamente em Application (não há projeto de domínio separado) | 7-11 | n/a | — | Não há padrão Domain-Driven Design explícito |
| Serviços externos | PostgreSQL (domínio + Quartz) e servidor SMTP | 31, 43 | configuração | Via adapter (`IEmailService`) | — |

**Exceções ao padrão:** `QuartzJobSchedulerService` é `Singleton` e usa `IDbContextFactory` (correto para evitar `DbContext` compartilhado) (`Program.cs:70`, `QuartzJobSchedulerService.cs:10-17`); `MovimentoPedidosJob` recebe serviços `Scoped` via DI do Quartz — a criação do scope é implícita ao `AddQuartz` + `AddJobType<T>()` **[I]**. `PaperFlowContext` está no namespace `PaperFlow.Models` apesar de localizado em `Infrastructure/Persistence` (`PaperFlowContext.cs:4`). A validação de negócio não usa ModelState: `SuppressModelStateInvalidFilter = true` (`Program.cs:48`).

## 7. Inicialização e configuração do Quartz

### 7.1 Registro no DI (comprovado, `Program.cs`)

| Linha | Registro | Tempo de vida |
|---:|---|---|
| 31-35 | `GetConnectionString("PaperFlowContext")`; falha rápida se ausente | — |
| 50-51 | `AddDbContextFactory<PaperFlowContext>` com `UseNpgsql` e `MigrationsAssembly` | factory singleton |
| 65-69 | `IJobAgendadoService`, `IJobExecucaoService`, `IRelatorioMovimentoService`, `IRelatorioMovimentoHtmlRenderer`, `IEmailService` | Scoped |
| 70 | `IJobSchedulerService → QuartzJobSchedulerService` | **Singleton** |
| 71 | `Configure<EmailOptions>(GetSection("Email"))` | Options |
| 73-81 | `AddQuartz`: `AddJobType<MovimentoPedidosJob>()` + `UsePersistentStore(store => { store.UsePostgres(connectionString); store.ProvisionSchema(); })` | hosted/scheduler |
| 82 | `AddQuartzHostedService(options => options.WaitForJobsToComplete = true)` | HostedService |
| 83 | `AddHostedService<JobAgendadoStartupHostedService>()` | HostedService |
| 91 | `AddScoped<JobAgendadoValidator>()` | Scoped |

### 7.2 JobStore e schema

- **[C]** O literal `AdoJobStore` **não aparece** em nenhum `.cs` versionado. O que existe é a API fluente `UsePersistentStore` + `UsePostgres(connectionString)` + `ProvisionSchema()` (`Program.cs:76-80`).
- **[I]** Essas chamadas correspondem ao job store ADO.NET do Quartz com PostgreSQL e à criação/provisão automática do schema. Essa semântica é inferida da API do pacote `Quartz 4.8.1`, não de texto no repositório.
- **[C]** Não há seção `Quartz:` em `appsettings*.json`, nem configuração programática de `threadCount`, `tablePrefix`, cluster, `misfireThreshold` ou `instanceName`.
- **[I]** O prefixo padrão de tabelas do Quartz é `QRTZ_` (convenção da biblioteca). **Não foi possível confirmar o valor efetivo a partir do repositório**: nenhum script DDL, nenhuma ocorrência de `QRTZ_` e nenhuma configuração de prefixo está versionada. Não se deve afirmar que as tabelas se chamam `QRTZ_*` com base apenas neste projeto.
- **[C]** Tabelas do domínio e do Quartz usam a **mesma connection string** (`Program.cs:31,51,78`), portanto o mesmo banco PostgreSQL.

### 7.3 Threads, concorrência e desligamento

- **[I]** `threadCount` não configurado → padrão do Quartz; paralelismo global não é controlado pelo projeto.
- **[C]** Concorrência por job é bloqueada em dois níveis: `[DisallowConcurrentExecution]` em `MovimentoPedidosJob.cs:6` e `.DisallowConcurrentExecution()` no `JobBuilder` (`QuartzJobSchedulerService.cs:130`).
- **[C]** `WaitForJobsToComplete = true` (`Program.cs:82`) faz o hosted service aguardar execuções em andamento no shutdown. `JobAgendadoStartupHostedService.StopAsync` é no-op (`...:22`).
- **[C]** `StartAsync` do hosted service customizado registra a exceção com tipo/SQLState e a relança; falha pode impedir o boot (`JobAgendadoStartupHostedService.cs:44-53`).

### 7.4 Recuperação após reinicialização

- **[C]** `JobAgendadoStartupHostedService.StartAsync` cria um escopo manual (`IServiceScopeFactory`), resolve `IJobSchedulerManutencao` e `IJobExecucaoRecuperacao` e executa, em ordem:
  1. `RepararAsync(cancellationToken)` — reconcilia banco e Quartz, cria/corrige jobs e triggers, remove recursos órfãos e aborta o boot se houver `ErrosConsultas` (`JobAgendadoStartupHostedService.cs:29-39`).
  2. `RecuperarExecucoesInterrompidasAsync()` — marca como `Falhou` execuções `Executando`/`Aguardando` com `IniciadoEm < agora.AddHours(-1)` (`JobExecucaoService.cs:177-202`).
- **[C]** `SincronizarAsync` usa `ScheduleJob(..., new ScheduleJobOptions { Replace = true, Paused = !job.Ativo })` e, se ativo, `ResumeTrigger` (`QuartzJobSchedulerService.cs:37-52`). Portanto agendamentos persistidos são reconstruídos no scheduler a cada boot.
- **[I]** A ordem de inicialização dos `IHostedService`s segue a ordem de registro (Quartz em `Program.cs:82` antes do customizado em `:83`); é convenção do host, não garantia explícita no código.

### 7.5 Configurações e origem

| Chave | Origem no repositório | Uso | Observação de segurança |
|---|---|---|---|
| `ConnectionStrings:PaperFlowContext` | **Não** está nos JSONs; `Program.cs:31` exige configuração externa | EF + Quartz `UsePostgres` | Fornecer por env var `ConnectionStrings__PaperFlowContext` ou user secret; valor não documentado |
| `Email:Host`, `Email:Port`, `Email:UseSsl`, `Email:UseStartTls`, `Email:TimeoutSegundos` | `appsettings.json:16-25` | `SmtpEmailService` | Não sensíveis |
| `Email:Usuario`, `Email:Senha`, `Email:Remetente`, `Email:NomeRemetente` | `appsettings.json:21-24` | autenticação e remetente | Valores **não reproduzidos**; `Email:Senha` deve vir de secret/env em produção |
| `Logging:LogLevel:*` | `appsettings.json`, `appsettings.Development.json`, `appsettings.Production.json` | host | — |
| `AllowedHosts`, `DetailedErrors`, `Kestrel:Endpoints:Https:*` | JSONs por ambiente | host | — |
| `ViaCep:BaseUrl` | `appsettings.json:13-15` | serviço externo não relacionado a jobs | — |
| `ASPNETCORE_ENVIRONMENT` | `launchSettings.json` (IIS Express = Development) | seleção de config | — |

## 8. Gerenciamento dos Jobs

### 8.1 Criação (`POST api/jobsagendados`)

1. **[C]** `JobFormDialog.Salvar` normaliza `DiasSemana` (filtro `0..6`, `Distinct`, `OrderBy`) e envia `POST` ou `PUT` (`JobFormDialog.razor:167-197`). O horário é convertido por `AplicarHora` com `TimeSpan.TryParseExact` nos formatos `hh\:mm` e `h\:mm` (`:149-165`).
2. **[C]** `JobsAgendadosController.Salvar` chama `_jobs.SalvarAsync(job, inclusao: true)` (`JobsAgendadosController.cs:53-57`).
3. **[C]** `JobAgendadoService.SalvarAsync` (`JobAgendadoService.cs:113-190`): valida com `JobAgendadoValidator`; trim de `Nome`/`Email`; rejeita nome duplicado com `ToLower()`; força `Tipo = MovimentoPedidos`; zera segundos de `HoraDiaria`; normaliza dias; anula `IntervaloMinutos` quando `Frequencia != Intervalo`; preenche `DataCriacao`/`DataAtualizacao`; salva; sincroniza com o Quartz.
4. **[C]** Mensagens: `"Job agendado criado com sucesso."` / `"Job agendado alterado com sucesso."`; se a sincronização falhar, retorna `Fail` com `"Os dados do job foram salvos, mas a sincronização do agendamento falhou. O agendamento pode não estar ativo até a próxima inicialização."` (`JobAgendadoService.cs:12-14,189`).

### 8.2 Edição

- **[C]** `PUT api/jobsagendados/{id}` força `job.IdJobAgendado = id` e chama `SalvarAsync(..., inclusao: false)` (`JobsAgendadosController.cs:59-68`).
- **[C]** O serviço atualiza `Nome`, `Email`, `Frequencia`, `HoraDiaria`, `DiasSemana`, `IntervaloMinutos`, `Ativo`, `EnviarSemMovimentacao` e `DataAtualizacao`. **`Tipo` não é atualizado** (`JobAgendadoService.cs:141-149`).
- **[C]** A sincronização posterior usa `Replace = true`, substituindo JobDetail e trigger recorrente.

### 8.3 Consulta

- **[C]** `ListarAsync` (`:24-79`) ordena por `Nome`, agrega última execução e `PodeExcluir`, identifica ids com execução ativa (`Executando`/`Aguardando`), consulta o scheduler e preenche `Estado`/`ProximaExecucao`.
- **[C]** `ObterAsync` (`:87-91`) retorna a entidade sem Tracking para o formulário.
- **[C]** `GET api/jobsagendados` devolve `JobsAgendadosListaModel { Jobs, Painel }`.

### 8.4 Ativação/desativação

- **[C]** `POST api/jobsagendados/{id}/alternar` com `JobAlternarRequest.Ativo` → `AlternarAtivoAsync` atualiza `Ativo`/`DataAtualizacao`, salva e chama a sincronização (`JobAgendadoService.cs:206-232`). No Quartz, `Ativo=false` resulta em `Paused = true` na criação da trigger (`QuartzJobSchedulerService.cs:45`).

### 8.5 Exclusão

- **[C]** `ExcluirAsync` (`:168-204`) bloqueia se existir qualquer `JobExecucao` vinculada; remove primeiro no Quartz (`RemoverAsync`: `UnscheduleJob` + `DeleteJob`) e depois no EF. Não há transação entre os dois sistemas **[I]**: falha no `SaveChangesAsync` após remoção no scheduler deixa o agendamento removido.

### 8.6 Frequência, cron e timezone

| Frequência | Trigger criada | `StartAt` | Misfire | Fuso |
|---|---|---|---|---|
| `Diaria = 1` | `CalendarIntervalScheduleBuilder` com `WithInterval(1, IntervalUnit.Day)` | `ProximoHorarioDiario(agora, HoraDiaria)` — se o horário de hoje já passou, usa amanhã | `DoNothing` | `StartAt` usa `PaperFlowTime.Agora`, com offset de `America/Sao_Paulo` |
| `Semanal = 3` | `CronExpressionBuilder.Create().AtTime(TimeOnly(HoraDiaria)).WithDaysOfWeek(ObterDiasSemana()).Build()` → `CronScheduleBuilder.Create(expressao)` | `PaperFlowTime.Agora` | `DoNothing` | **`InTimeZone(PaperFlowTime.FusoHorario)`**, isto é, `America/Sao_Paulo` |
| `Intervalo = 2` | `SimpleScheduleBuilder` com `WithInterval(IntervaloMinutos ?? 5)` e `RepeatForever()` | `PaperFlowTime.Agora.AddMinutes(IntervaloMinutos ?? 5)` | `NextWithExistingCount` | offset de `America/Sao_Paulo` |

**Configuração semanal segunda a sexta às 08h (caso citado no escopo):** **[C]** `DiasSemana="12345"`, `HoraDiaria=08:00` gera, via `CronExpressionBuilder`, uma expressão com `0 0 8` e `MON..FRI`, sem `SAT`/`SUN`, com timezone `America/Sao_Paulo`. Isso é comprovado por `tests/PaperFlow.Tests/QuartzJobSchedulerServiceTests.cs:151-175,216-254`. A string completa da expressão é produzida pela API do Quartz; **o projeto não monta a string cron manualmente**.

### 8.7 Validações

`JobAgendadoValidator.Validate` (`JobAgendadoValidator.cs:10-59`):

| Campo | Regra | Mensagem |
|---|---|---|
| `Nome` | obrigatório; ≤ 128 (trim) | "Informe o nome do job." / "O nome deve ter no máximo 128 caracteres." |
| `Email` | obrigatório; ≤ 128; regex `^[^@\s]+@[^@\s]+\.[^@\s]+$` | "Informe o e-mail de destino." / "O e-mail deve ter no máximo 128 caracteres." / "Informe um e-mail válido." |
| `Tipo` | `Enum.IsDefined` | "Tipo de job inválido." |
| `Frequencia` | `Enum.IsDefined`; retorno imediato se inválida | "Frequência inválida." |
| `HoraDiaria` | `[00:00, 24:00)` para Diária/Semanal | "Informe um horário válido." |
| `DiasSemana` | para Semanal: não vazio, sem duplicatas, somente `'0'`..`'6'` | "Selecione ao menos um dia da semana." |
| `IntervaloMinutos` | para Intervalo: 5 a 1440 | "Informe um intervalo entre 5 e 1440 minutos." |

**[C]** O parâmetro `inclusao` do validador é declarado mas não utilizado. **[C]** Unicidade de nome é verificada no serviço com `ToLower()` e no banco por índice único funcional `lower("Nome")`, criado pela migration `20261127115957_JobAgendadoNomeCaseInsensitiveUnico`; a regra passa a ser case-insensitive também no PostgreSQL.

## 9. Execução automática

1. **[C]** O Quartz avalia `NextFireTimeUtc` da trigger recorrente e dispara `MovimentoPedidosJob`. Misfire: `DoNothing` para diária/semanal, `NextWithExistingCount` para intervalo.
2. **[C]** Instanciação e DI: `quartz.AddJobType<MovimentoPedidosJob>()` (`Program.cs:75`) registra o tipo no container; o construtor recebe `IJobAgendadoService`, `IJobExecucaoService`, `IRelatorioMovimentoService`, `IRelatorioMovimentoHtmlRenderer` e `IEmailService` (`MovimentoPedidosJob.cs:15-27`). Não há factory customizada.
3. **[C]** `Execute(IJobExecutionContext context, CancellationToken cancellationToken)` (`:29`): lê `idJobAgendado` de `context.MergedJobDataMap.GetInt(...)`; `<= 0` → retorno silencioso.
4. **[C]** Origem: `MergedJobDataMap["origem"]` com fallback `Agendado` (`:114-118`). Referência (`:120-141`): manual → minuto atual; `ICronTrigger` → data no fuso da trigger; `ICalendarIntervalTrigger`/`IDailyTimeIntervalTrigger` → `agora.Date`; fallback → minuto atual.
5. **[C]** `JobTrigger` gravado = `context.Trigger?.Key?.ToString() ?? context.FireInstanceId` (`:39`).
6. **[C]** `IJobExecucaoService.IniciarAsync` cria o registro com `Status=Executando` e deduplica por `(IdJobAgendado, DataReferencia)` nos status `Executando`/`Concluido` (`:13-65`). Se falhar, o job retorna sem processar.
7. **[C]** O job valida existência e tipo; gera relatório com janela de 1 dia (diária/semanal) ou `IntervaloMinutos` (intervalo); respeita `EnviarSemMovimentacao`; envia e-mail; registra e-mail; conclui ou falha (`:49-111`).
8. **[C]** Exceções são capturadas e classificadas em `JobExecucaoResultado`; a mensagem segura é gravada em `Resultado` via `FalharAsync(id, resultado)`; **não são relançadas** (`:108-111`). **[I]** Para o Quartz, a execução termina sem exceção, portanto não há retry/misfire por falha de negócio.

**Concorrência e duplicidade:** `[DisallowConcurrentExecution]` + `.DisallowConcurrentExecution()` impedem execuções simultâneas do mesmo `JobKey` **[I]**; índices únicos parciais em `JobExecucao` (`Status=1` e `Status=2`) bloqueiam duplicidade lógica por referência ao minuto. Status `Falhou` não é coberto por índice único, então retries na mesma referência são permitidos.

**Diferenças conceituais (validadas no código):**

| Conceito | O que é no PaperFlow | Onde vive |
|---|---|---|
| Job | Classe `MovimentoPedidosJob : IJob`, código executável | `Infrastructure/Services/MovimentoPedidosJob.cs` |
| JobDetail | `IJobDetail` com chave `movimento-pedidos-{id}` no grupo `paperflow-jobs`, `idJobAgendado` no mapa, desabilitando concorrência | `QuartzJobSchedulerService.CriarJobDetail` |
| Trigger | Recorrência (`paperflow-triggers`) ou disparo único manual (`paperflow-triggers-manual`) | `QuartzJobSchedulerService.CriarTrigger` / `DispararAgoraAsync` |
| Scheduler | `IScheduler` injetado, configurado em `Program.cs:73-82` | Quartz + PostgreSQL |
| Execução | Uma linha em `JobExecucao` (`Status=Executando`) | `JobExecucaoService.IniciarAsync` |
| Histórico | Todas as linhas de `JobExecucao` + `JobExecucaoEmail` | `JobExecucaoService.ListarAsync` |
| Estado de agendamento | `TriggerState` mapeado para string ("Agendado", "Pausado", "Em execução", "Aguardando") | `QuartzJobSchedulerService.ObterAgendamentosAsync:112-120` |
| Estado de ativação | Coluna `JobAgendado.Ativo`; refletida como `Paused` na trigger e como "Inativo" na UI | `JobAgendadoService.ObterEstado:269-277` |

## 10. Execução imediata

**[C]** Fluxo completo:

1. `JobsAgendados.razor:183-194` → `Api.PostAsync("jobsagendados/{id}/executar", new { })`.
2. `JobsAgendadosController.Executar` (`:84-98`) chama `_agendamentos.DispararAgoraAsync(id)`; exceções são convertidas em `ApiResult` de falha com mensagem `"Não foi possível solicitar a execução: {ex.Message}"`.
3. `QuartzJobSchedulerService.DispararAgoraAsync` (`:61-90`):
   - carrega o job no banco; se ausente, lança `InvalidOperationException("Job agendado não encontrado.")`;
   - se `GetJobDetail(jobKey) == null`, chama `AddJob(..., new AddJobOptions { StoreNonDurableWhileAwaitingScheduling = true })`;
   - cria trigger **independente** com `TriggerBuilder.Create().WithIdentity(CriarTriggerKeyManual(id)).ForJob(jobKey).UsingJobData(idJobAgendado).UsingJobData(origem, "Manual").StartNow().Build()`;
   - agenda com `ScheduleJob(ITrigger, new ScheduleJobOptions())` — **sobrecarga diferente** da sincronização recorrente, sem `Replace` e sem `Paused`.
4. **Trigger manual confirmada por teste:** `ISimpleTrigger` com `RepeatCount = 0`, `origem = Manual`, `StartNow()` (`QuartzJobSchedulerServiceTests.cs:67-86`). Cada clique gera chave `movimento-pedidos-{id}-manual-{Guid:N}` no grupo `paperflow-triggers-manual` (`:198-199`).
5. **Não altera a recorrência:** testes comprovam que `StartTimeUtc`/`NextFireTimeUtc` do trigger recorrente e a origem `Agendado` permanecem inalterados, inclusive com cron semanal (`:88-122`, `:256-281`).
6. **Estado na UI:** após sucesso, a página marca localmente `item.Estado = "Em execução"` e inicia `MonitorarEstadoAsync` com `PeriodicTimer(1s)` e mínimo de 3 ticks enquanto algum job estiver "Em execução" (`JobsAgendados.razor:189-192,196-253`). O estado real volta do endpoint `GET api/jobsagendados/estados`.
7. **Erros:** falha ao agendar retorna notificação de erro; falhas dentro do job seguem o caminho de `FalharAsync` descrito na seção 9.

**[I]** A origem `Manual` prevalece sobre `Agendado` gravada no JobDetail porque `MovimentoPedidosJob` lê `MergedJobDataMap`, onde o valor da trigger sobrescreve o do job. **[I]** Duplo clique no mesmo minuto gera triggers distintas, mas a segunda é rejeitada pela deduplicação/índice único de `JobExecucao`.

## 11. Controle de estados

### 11.1 Estados de execução (`JobExecucaoStatus`)

`Aguardando=0`, `Executando=1`, `Concluido=2`, `Falhou=3`. **[C]** Na prática, `IniciarAsync` grava diretamente `Executando`; `Aguardando` aparece apenas como default da entidade e em filtros de consulta — nenhum método atribui esse status explicitamente. Transições: `Executando → Concluido` (`ConcluirAsync`), `Executando → Falhou` (`FalharAsync`), `Executando|Aguardando → Falhou` após 1 hora (`RecuperarExecucoesInterrompidasAsync`).

### 11.2 Estados de e-mail (`JobEmailStatus`)

`Pendente=0`, `Enviado=1`, `Falhou=2`. **[C]** `RegistrarEmailAsync` grava sempre `Enviado` ou `Falhou`; `Pendente` existe apenas como default do modelo.

### 11.3 Estados exibidos na interface

`JobAgendadoService.ObterEstado` (`:269-277`) aplica precedência:

1. `!Ativo` → `"Inativo"`;
2. id em execução no histórico (`Executando`/`Aguardando`) → `"Em execução"`;
3. senão, o estado do trigger do Quartz: `Normal → "Agendado"`, `Paused → "Pausado"`, `Executing`/`Blocked → "Em execução"`, `Awaiting → "Aguardando"`, outro → `TriggerState.ToString()`.

**[I]** Se o job está ativo e não há trigger, `ListarAsync` devolve `Estado == null`, enquanto `ObterEstadosAsync` (usado pelo polling) devolve `"Agendado"` — divergência visual pontual.

## 12. Histórico de execuções

- **[C]** Armazenamento: tabelas `JobExecucao` (referência, origem, início/fim, duração, status, contadores, valor, `EnviouEmail`, `Resultado` ≤ 1000, `ErroDetalhes` ≤ 4000, `JobTrigger` ≤ 128) e `JobExecucaoEmail` (destinatário ≤ 128, assunto ≤ 255, status, `EnviadoEm`, erro ≤ 2000). Limites aplicados em `PaperFlowContext.cs:102-130` e truncados em `JobExecucaoService.Limit` (`:204-205`).
- **[C]** Associação: `JobExecucao.IdJobAgendado` → `JobAgendado.IdJobAgendado` (cascade); `JobExecucaoEmail.IdJobExecucao` → `JobExecucao.IdJobExecucao` (cascade).
- **[C]** Consulta: `JobExecucaoService.ListarAsync` (`:165-175`) inclui `Emails`, filtra por id e ordena por `IniciadoEm DESC`, `IdJobExecucao DESC`.
- **[C]** API: `GET api/jobsagendados/{id}/execucoes`; UI: `JobExecucoesDialog.razor` carrega via `ApiClient` (`:76-91`).
- **[C]** Exibição: colunas Referência, Início, Origem (`OrigemDescricao`: "Manual"/"Agendada"), Status (`StatusDescricao`: "Aguardando"/"Executando"/"Concluído"/"Falhou"), Pedidos, Valor total (`C2` pt-BR), Resultado e Erro. Erros extensos usam `.pf-grid-texto-rolavel` (max-height 120 px, `overflow:auto`) — `paperflow.css:532-557`.
- **[C]** Paginação e ordenação são **locais no Radzen DataGrid**, com `PaginacaoPadrao` (`TamanhoPagina=10`, opções 10/20/50) e `Filter` voltando à primeira página. Filtros são os nativos do componente (`AllowFiltering`, `FilterMode.Simple`, case-insensitive). A ordenação inicial vem do servidor.
- **[C]** Dados do Quartz **não** são exibidos como histórico; apenas `ProximaExecucao`, `UltimaExecucao` e `Estado` na listagem, e `JobTrigger` (chave da trigger) em cada execução.

## 13. Interface administrativa

| Elemento | Artefato | Comportamento |
|---|---|---|
| Rota e menu | `JobsAgendados.razor:1`, `MainLayout.razor:34-36` | `/jobs-agendados`, grupo "OPERAÇÃO", ícone `schedule` |
| Cards | `JobsAgendados.razor:27-44` | Jobs ativos, Execuções (hoje), Falhas (7 dias), Próxima execução — de `JobPainelModel` |
| Listagem | `JobsAgendados.razor:46-104` | `RadzenDataGrid`, 6 colunas, compacto, filtro/ordenação/paginação/resize/responsive |
| Ações por linha | `JobsAgendados.razor:76-99` | Editar, Ativar/Desativar, Executar agora, Ver histórico, Excluir (desabilitado se `PodeExcluir=false`) |
| Modal de cadastro/edição | `JobFormDialog.razor` | 9 campos; frequência; intervalo; hora; dias; "Job ativo"; "Enviar e-mail mesmo sem movimentação" |
| Modal de histórico | `JobExecucoesDialog.razor` | `RadzenDataGrid` com 8 colunas e botão Fechar |
| Componentes compartilhados | `PageHeader`, `PaginacaoPadrao`, `FieldError` | padronização |
| Serviços consumidos | `IApiClient`, `IConfirmService`, `IAppNotificationService`, `DialogService` | chamadas HTTP, confirmação, toast, modais |
| Eventos/callbacks | `EventCallback AposSalvar` criado em `JobsAgendados.razor:158` e disparado em `JobFormDialog.razor:195` | recarrega a lista após salvar |
| Atualização automática | **`Não há` auto-refresh geral**; apenas botão "Atualizar" e `PeriodicTimer(1s)` pós-disparo manual (`JobsAgendados.razor:196-253`) | mínimo 3 ticks; para quando nenhum job está "Em execução" |
| Validações/mensagens | `AplicarHora` + `FieldError` + toast | erros por campo vindos do `ServiceResult.Errors` |

**Matriz HTTP (comprovada):**

| Gatilho | Chamada `IApiClient` | Rota efetiva |
|---|---|---|
| Carregar lista | `GetAsync<JobsAgendadosListaModel>` | `GET api/jobsagendados` |
| Abrir edição | `GetAsync<JobAgendadoModel>` | `GET api/jobsagendados/{id}` |
| Salvar | `PostAsync` / `PutAsync` | `POST api/jobsagendados` / `PUT api/jobsagendados/{id}` |
| Alternar | `PostAsync` | `POST api/jobsagendados/{id}/alternar` |
| Executar agora | `PostAsync` | `POST api/jobsagendados/{id}/executar` |
| Monitorar estado | `GetAsync<Dictionary<int,string>>` | `GET api/jobsagendados/estados` |
| Histórico | `GetAsync<List<JobExecucaoModel>>` | `GET api/jobsagendados/{id}/execucoes` |
| Excluir | `DeleteAsync` | `DELETE api/jobsagendados/{id}` |

## 14. Persistência e banco de dados

### 14.1 Tabelas de domínio (EF Core / Npgsql)

**`JobAgendado`** — `src/PaperFlow.Infrastructure/Migrations/20261123123631_AdicionarJobsAgendados.cs:15-35`, `20261123132818_AdicionarDiasSemanaJobAgendado.cs:13-19`, `PaperFlowContext.cs:67-79`:

| Coluna | Tipo PostgreSQL | PK/FK/índice | Observação |
|---|---|---|---|
| `IdJobAgendado` | `integer` | PK `PK_JobAgendado`, IdentityByDefault | chave primária |
| `Nome` | `character varying(128)` | `IX_JobAgendado_Nome` **único** | obrigatório |
| `Tipo` | `integer` | — | enum persistido como número |
| `Email` | `character varying(128)` | — | obrigatório |
| `Frequencia` | `integer` | — | enum |
| `HoraDiaria` | `time without time zone` | — | obrigatório |
| `DiasSemana` | `character varying(7)` | — | obrigatório, default `'12345'` |
| `IntervaloMinutos` | `integer` | — | anulável |
| `Ativo` | `boolean` | — | obrigatório |
| `EnviarSemMovimentacao` | `boolean` | — | obrigatório |
| `DataCriacao` | `timestamp without time zone` | — | anulável |
| `DataAtualizacao` | `timestamp without time zone` | — | anulável |

**`JobExecucao`** — migration `20261123123631:37-67`, `PaperFlowContext.cs:81-112`:

| Coluna | Tipo | PK/FK/índice |
|---|---|---|
| `IdJobExecucao` | `integer` | PK, IdentityByDefault |
| `IdJobAgendado` | `integer` | FK → `JobAgendado`, `ON DELETE CASCADE` |
| `DataReferencia` | `timestamp without time zone` | índices parciais (abaixo) |
| `Origem` | `integer` | enum |
| `IniciadoEm` | `timestamp without time zone` | índice `(IdJobAgendado, IniciadoEm)` |
| `FinalizadoEm` | `timestamp without time zone` | anulável |
| `DuracaoSegundos` | `integer` | anulável |
| `Status` | `integer` | enum; índices parciais |
| `QuantidadePedidos`, `Pacotes` | `integer` | — |
| `ValorTotal` | `double precision` | — |
| `EnviouEmail` | `boolean` | — |
| `Resultado` | `character varying(1000)` | truncado no serviço |
| `ErroDetalhes` | `character varying(4000)` | truncado no serviço |
| `JobTrigger` | `character varying(128)` | truncado no serviço |

Índices:
- `IX_JobExecucao_IdJobAgendado_DataReferencia_Status_Executando` — `UNIQUE (IdJobAgendado, DataReferencia, Status)` com `WHERE "Status" = 1`;
- `IX_JobExecucao_IdJobAgendado_DataReferencia_Concluido` — `UNIQUE (IdJobAgendado, DataReferencia)` com `WHERE "Status" = 2`;
- `IX_JobExecucao_IdJobAgendado_IniciadoEm` — não único.

**`JobExecucaoEmail`** — migration `20261123123631:69-91`, `PaperFlowContext.cs:114-130`:

| Coluna | Tipo | PK/FK/índice |
|---|---|---|
| `IdJobExecucaoEmail` | `integer` | PK, IdentityByDefault |
| `IdJobExecucao` | `integer` | FK → `JobExecucao`, `ON DELETE CASCADE`; índice `IX_JobExecucaoEmail_IdJobExecucao` |
| `Destinatario` | `character varying(128)` | — |
| `Assunto` | `character varying(255)` | — |
| `Status` | `integer` | enum |
| `EnviadoEm` | `timestamp without time zone` | anulável |
| `Erro` | `character varying(2000)` | — |

### 14.2 Estruturas do Quartz

- **[C]** Criadas em runtime por `store.ProvisionSchema()` (`Program.cs:79`), usando a mesma connection string.
- **[C]** Nomes, prefixo, índices e DDL **não estão no repositório**. Não há `.sql`, `QRTZ_` literal, `DbSet` ou migration para essas tabelas. **[I]** O padrão da biblioteca é prefixo `QRTZ_`, mas isso **não foi confirmado** no projeto — registrar como limitação.
- **[C]** Em testes, `QuartzJobSchedulerServiceTests` usa `RAMJobStore` (`tests/...:24`), portanto nenhuma tabela Quartz é criada na suíte.

### 14.3 Criação e manutenção do schema

- **[C]** Tabelas de domínio: migrations EF Core; `MigrationsAssembly` aponta para a própria assembly de Infrastructure (`Program.cs:50-51`). Não há chamada a `Database.Migrate()` no `Program.cs` — a aplicação **não aplica migrations automaticamente no boot**; a aplicação é externa (comando `dotnet ef database update` ou equivalente) **[I]**.
- **[C]** Testes: `SqliteTestDatabase` usa `Database.GenerateCreateScript()` em SQLite `:memory:` com substituição de `LOCALTIMESTAMP` por `CURRENT_TIMESTAMP` (`SqliteTestDatabase.cs:13-25`).
- **[C]** Regra global em `PaperFlowContext.OnModelCreating:132-141`: toda propriedade `DateTime` recebe coluna `timestamp without time zone`.

## 15. Integração com e-mail

| Item | Implementação |
|---|---|
| Job responsável | `MovimentoPedidosJob.Execute` (`MovimentoPedidosJob.cs:29-112`) |
| Serviço acionado | `IRelatorioMovimentoService.GerarAsync` e `IRelatorioMovimentoHtmlRenderer.Renderizar` |
| Serviço de e-mail | `IEmailService` → `SmtpEmailService` (`Program.cs:69`) |
| Biblioteca | MailKit 4.18.2 (`SmtpClient`, `MimeMessage`, `BodyBuilder`) |
| Configuração | `EmailOptions` (`SectionName="Email"`), `Configure<EmailOptions>` em `Program.cs:71`; chaves em `appsettings.json:16-26` |
| Segurança do socket | `UseSsl=true` → `SslOnConnect`; senão `UseStartTls=true` → `StartTls`; senão `None` (`SmtpEmailService.cs:39-41`) |
| Autenticação | Somente se `Usuario` não vazio (`SmtpEmailService.cs:47-50`); senha lida de `Email:Senha`, **não reproduzida aqui** |
| Timeout | `Math.Max(1, TimeoutSegundos) * 1000` ms (`:44`) |
| Remetente | `MailboxAddress(NomeRemetente, Remetente)` (`:34`); valores definidos em configuração, não reproduzidos |
| Destinatário | `job.Email` (por agendamento), validado como e-mail pelo `JobAgendadoValidator` |
| Assunto | `PaperFlow - Movimentação de pedidos - {dd/MM/yyyy}` (ou com `HH:mm` para intervalo) (`MovimentoPedidosJob.cs:79-82`) |
| Corpo | HTML pt-BR gerado por `RelatorioMovimentoHtmlRenderer` com KPIs, totais por cliente/produto e detalhes; escape `WebUtility.HtmlEncode` |
| Janela do relatório | diária/semanal: `[referência.Date - 1 dia, referência.Date)`; intervalo: `[referência - periodo, referência)` (`RelatorioMovimentoService.cs:18-35`) |
| Sem movimentação | se `EnviarSemMovimentacao=false`, conclui sem envio (`:70-77`); se `true`, envia relatório zerado |
| Tratamento de falhas | `SmtpEmailService` retorna `ServiceResult.Fail("Não foi possível enviar o e-mail: {ex.Message}")`; job registra `JobExecucaoEmail.Status=Falhou` e chama `FalharAsync` com `JobExecucaoResultado` da categoria `Email` |
| Registro do resultado | `RegistrarEmailAsync` grava destinatário/assunto/status/erro/`EnviadoEm` e marca `EnviouEmail=true` quando enviado |

**Separação de responsabilidades:** o job decide *quando*, *para quem* e *o que* enviar; `SmtpEmailService` apenas transporta a mensagem e devolve um `ServiceResult`. O renderer e o serviço de relatório não conhecem SMTP. **[I]** Retornos de `RegistrarEmailAsync` são ignorados no job; falha de gravação da trilha de e-mail é silenciosa.

## 16. Segurança e configurações

- **[C]** `ConnectionStrings:PaperFlowContext` não está versionada; `Program.cs:32-35` lança `InvalidOperationException` orientando env var `ConnectionStrings__PaperFlowContext` ou user secret. Fornecer fora do repositório.
- **[C]** `Email:Senha` é a chave do segredo SMTP (`appsettings.json:22`, `IEmailService.cs:17`, `SmtpEmailService.cs:49`). Valor não reproduzido; em produção deve vir de variável de ambiente (`Email__Senha`) ou cofre/user secret.
- **[C]** `Email:Usuario`, `Email:Remetente`, `Email:NomeRemetente` também são configurações de conta; valores omitidos deste documento.
- **[C]** `GlobalExceptionHandler` registra apenas tipo da exceção, método e `TraceId`; resposta 500 não inclui mensagem nem stack (`GlobalExceptionHandler.cs:20-45`), comprovado por teste.
- **[C]** Respostas de health expõem somente `{"status":"Healthy"|"Unhealthy"}` (`Program.cs:143-150`).
- **[C]** `UseAntiforgery()` está ativo (`Program.cs:115`); `UseHsts()` fora de Development (`:111`).
- **[C]** Não há autenticação/autorização configurada nas rotas da API ou na página de jobs — nenhum `UseAuthentication`/`UseAuthorization`/`[Authorize]` foi identificado. **[I]** A exposição depende da infraestrutura (reverse proxy/rede); registrar como ponto de atenção.
- **[C]** O arquivo `credencialPostgreSQL.txt` existe na raiz, mas está fora do escopo documental e não foi lido; não é fonte confirmada de configuração.

## 17. Logs, monitoramento e tratamento de falhas

| Aspecto | Implementação real |
|---|---|
| Logs estruturados | `ILogger<GlobalExceptionHandler>`, `ILogger<JobAgendadoService>`, `ILogger<JobAgendadoStartupHostedService>` e `ILogger<MovimentoPedidosJob>` |
| Configuração de log | `Logging:LogLevel:*` em `appsettings*.json`; categorias de HealthChecks e EF Database.Command em `Warning` |
| Monitoramento de execução | histórico em `JobExecucao`/`JobExecucaoEmail`; cards do painel; endpoint `GET .../estados` com polling pós-disparo |
| Health | `/health` com `Predicate = _ => false` (sempre saudável); `/health/ready` com `DatabaseHealthCheck` (tag `ready`, 5 s) — `Program.cs:117-136` |
| Banco indisponível | Sem tratamento específico nos serviços de jobs; exceções propagam para API (`GlobalExceptionHandler`) ou impedem startup. `/health/ready` fica `Unhealthy` → 503 **[C/I]** |
| SMTP indisponível | `ServiceResult.Fail`, `JobExecucaoEmail.Status=Falhou`, `JobExecucao.Status=Falhou`; job não relança **[C]** |
| Exceções no job | `catch (Exception ex)` → `FalharAsync` com `JobExecucaoResultado` classificado; sem telemetria estruturada **[C]** |
| Sincronização Quartz falha | `ServiceResult.Fail` em `SalvarAsync`/`AlternarAtivoAsync`, com aviso; repetição apenas no próximo boot **[C]** |
| `RegistrarEmailAsync` falha | retorno ignorado pelo job **[C]** |
| Recuperação de órfãs | `RecuperarExecucoesInterrompidasAsync` no startup, limiar 1 hora **[C]** |
| Estratégia de concorrência | `[DisallowConcurrentExecution]` + `JobKey` por agendamento + índices únicos parciais **[C]** |

## 18. Relacionamento entre componentes

| Origem | Destino | Tipo | Responsabilidade da comunicação | Dados transmitidos | Momento |
|---|---|---|---|---|---|
| `JobsAgendados.razor` | `IApiClient` | chamada HTTP indireta | carregar lista/estados, disparar ações | rota `api/...`, DTOs JSON | init, botões, polling |
| `JobFormDialog.razor` | `IApiClient` | POST/PUT | persistir configuração | `JobAgendadoModel` | submit |
| `JobExecucoesDialog.razor` | `IApiClient` | GET | consultar histórico | id do job | abertura do modal |
| `IApiClient` | `JobsAgendadosController` | HTTP | fronteira rede | JSON `ApiResult` | durante ações da UI |
| Controller | `IJobAgendadoService` | injeção | CRUD/estados/painel | modelo + `inclusao` | chamadas de API |
| Controller | `IJobSchedulerService` | injeção | somente disparo manual | id do job | `POST .../executar` |
| Controller | `IJobExecucaoService` | injeção | histórico | id do job | `GET .../execucoes` |
| `JobAgendadoService` | `JobAgendadoValidator` | injeção | validar payload | `JobAgendadoModel` | antes de salvar |
| `JobAgendadoService` | `PaperFlowContext` | factory | gravar/consultar entidades | entidades | CRUD |
| `JobAgendadoService` | `IJobSchedulerService` | injeção | sincronizar/remover/consultar | `JobAgendadoModel`, ids | após salvar/alternar/excluir e na listagem |
| `QuartzJobSchedulerService` | `IScheduler` | injeção | agendar triggers | `IJobDetail`, `ITrigger`, chaves | sincronização, disparo, consulta |
| `AddQuartz` | Quartz DI | configuração | registrar job e job store | job type, connection string | boot |
| `JobAgendadoStartupHostedService` | `IJobSchedulerService` + `IJobExecucaoService` | escopo manual | recuperar estado pós-restart | — | startup |
| `IScheduler` | `MovimentoPedidosJob` | execução | disparar `Execute` | `IJobExecutionContext` (chaves e origem) | horário da trigger |
| `MovimentoPedidosJob` | `IJobExecucaoService` | injeção | abrir/fechar histórico | id, referência, origem, trigger, métricas | início/fim |
| `MovimentoPedidosJob` | `IRelatorioMovimentoService` | injeção | gerar dados | referência, período | durante execução |
| `IRelatorioMovimentoHtmlRenderer` | `IEmailService` | chamada indireta via job | corpo HTML | HTML | envio |
| `SmtpEmailService` | servidor SMTP | rede | envio efetivo | `MimeMessage` | durante execução |
| Serviços | `PaperFlowContext` | factory | persistência | entidades | todas as operações |
| Serviços | `PaperFlowTime` | estático | padronizar `DateTime` | `DateTime` | gravações e cálculos |

## 19. Fluxos operacionais

### 19.1 Inicialização da aplicação e do Quartz
`Program.cs:18-35` (Windows Service + connection string) → `Program.cs:37-71` (DI) → `AddQuartz`/`ProvisionSchema` (`:73-81`) → `AddQuartzHostedService` (`:82`) → `JobAgendadoStartupHostedService` (`:83`) → `SincronizarTodosAsync` → `RecuperarExecucoesInterrompidasAsync` → pipeline HTTP (`:100-141`).

### 19.2 Cadastro de um Job
Página → "Novo job" → `JobFormDialog` → `AplicarHora` + dias → `POST api/jobsagendados` → controller → `SalvarAsync` → validador → duplicidade → normalização → EF `SaveChanges` → `SincronizarAsync` → `ScheduleJob(Replace=true, Paused=!Ativo)` → `ApiResult` → toast → callback `AposSalvar` → `CarregarAsync`.

### 19.3 Alteração de um agendamento
"Editar" → `GET .../id` → formulário preenchido → `PUT .../id` → `SalvarAsync(inclusao:false)` → atualização de campos (exceto `Tipo`) → `SaveChanges` → `ScheduleJob(Replace=true)`.

### 19.4 Ativação e desativação
Botão pause/play → `POST .../alternar` com `JobAlternarRequest` → `AlternarAtivoAsync` → `Ativo` + `DataAtualizacao` → `SaveChanges` → sincronização → `Paused` na trigger → toast → recarregar lista.

### 19.5 Execução automática por recorrência
Scheduler avalia trigger → `MovimentoPedidosJob.Execute` → ler `MergedJobDataMap` → determinar origem/referência → `IniciarAsync` (deduplicação) → `ObterAsync` → `GerarAsync` → checar `EnviarSemMovimentacao` → `Renderizar` → `EnviarAsync` → `RegistrarEmailAsync` → `ConcluirAsync` ou `FalharAsync`.

### 19.6 Execução imediata pelo usuário
Botão "Executar agora" → `POST .../executar` → `DispararAgoraAsync` → `AddJob` condicional → trigger manual `StartNow()` no grupo manual → `ScheduleJob(ITrigger, options padrão)` → resposta → UI marca "Em execução" → `MonitorarEstadoAsync` (1 s) → estados reais via `GET .../estados`. Recorrência intacta.

### 19.7 Execução concluída com sucesso
`ConcluirAsync`: `Status=Concluido`, `FinalizadoEm`, `DuracaoSegundos`, contadores, valor, `EnviouEmail`, `Resultado` (até 1000), `ErroDetalhes=null` → histórico mostra badge "Concluído".

### 19.8 Execução com falha
`FalharAsync`: `Status=Falhou`, `FinalizadoEm`, `DuracaoSegundos`, `ErroDetalhes` (até 4000), `Resultado="A execução falhou."`; falhas de SMTP também geram linha em `JobExecucaoEmail` com `Status=Falhou`. Exceções inesperadas no job são classificadas em `JobExecucaoResultado`.

### 19.9 Consulta do histórico
"Ver histórico" → `JobExecucoesDialog` → `GET .../execucoes` → `ListarAsync` (com `Emails`, ordenado) → DataGrid com filtro/ordenação/paginação locais e erro rolável.

### 19.10 Reinicialização com Jobs previamente cadastrados
Host inicia Quartz → `SincronizarTodosAsync` lê o banco, recria/replace JobDetails e triggers, remove órfãos do grupo recorrente → app pronta; jobs continuam agendados.

### 19.11 Recuperação de agendamentos persistidos
`ScheduleJob(Replace=true)` reconstrói chaves, `JobDataMap`, frequência, fuso e `Paused`; `NextFireTimeUtc` volta a ser calculado pelo Quartz. Execuções órfãs (>1 h) marcadas como Falhou.

### 19.12 Envio do relatório por e-mail
Janela calculada → consulta de `Pedidos` com `Cliente` e `ItensPedido.Produto` → resumo/agrupamentos → HTML pt-BR → `SmtpEmailService.EnviarAsync` (conectar, autenticar se configurado, enviar, desconectar) → `JobExecucaoEmail` + `ConcluirAsync`/`FalharAsync`.

## 20. Diagramas Mermaid

### 20.1 Contexto da solução

```mermaid
flowchart LR
    U["Usuario da operacao"] --> UI["JobsAgendados.razor<br/>Blazor Server + Radzen"]
    UI --> API["JobsAgendadosController<br/>API REST"]
    API --> SVC["Servicos de aplicacao<br/>JobAgendado / JobExecucao"]
    SVC --> QTZ["Quartz IScheduler<br/>job store persistente"]
    QTZ --> JOB["MovimentoPedidosJob"]
    JOB --> REL["RelatorioMovimentoService<br/>HtmlRenderer"]
    REL --> MAIL["SmtpEmailService<br/>MailKit"]
    MAIL --> SMTP["Servidor SMTP"]
    SVC --> DB[("PostgreSQL<br/>PaperFlowContext")]
    QTZ --> DB
    JOB --> DB
    ADMIN["Administrador / operacao"] --> DB
```

### 20.2 Arquitetura em camadas

```mermaid
flowchart TD
    subgraph Apresentacao
        P1["JobsAgendados.razor"]
        P2["JobFormDialog.razor"]
        P3["JobExecucoesDialog.razor"]
        P4["ApiClient / Notificacoes / Confirm"]
    end
    subgraph WebAPI
        C1["JobsAgendadosController"]
        C2["Program.cs - DI, Quartz, Health"]
    end
    subgraph AplicacaoContratos
        A1["IJobAgendadoService / IJobSchedulerService / IJobExecucaoService"]
        A2["Models, Enums, DTOs, Validators"]
        A3["ServiceResult / ApiResult / PaperFlowTime"]
    end
    subgraph Infraestrutura
        I1["JobAgendadoService"]
        I2["QuartzJobSchedulerService"]
        I3["JobExecucaoService"]
        I4["MovimentoPedidosJob"]
        I5["RelatorioMovimentoService + Renderer"]
        I6["SmtpEmailService"]
        I7["PaperFlowContext + Migrations"]
        I8["JobAgendadoStartupHostedService"]
    end
    subgraph Externos
        E1[("PostgreSQL dominio")]
        E2[("PostgreSQL Quartz store")]
        E3["SMTP"]
    end
    P1 --> P4 --> C1
    P2 --> P4
    P3 --> P4
    C2 --> C1
    C1 --> A1
    A1 --> A2
    A1 --> A3
    A1 --> I1
    A1 --> I2
    A1 --> I3
    I4 --> A1
    I4 --> I5
    I4 --> I6
    I4 --> I3
    I2 --> E2
    I1 --> I7
    I3 --> I7
    I5 --> I7
    I7 --> E1
    I6 --> E3
    I8 --> I2
    I8 --> I3
```

### 20.3 Componentes e dependências

```mermaid
flowchart TD
    RAZOR["JobsAgendados.razor"] --> API["IApiClient"]
    FORM["JobFormDialog.razor"] --> API
    HIST["JobExecucoesDialog.razor"] --> API
    API --> CTRL["JobsAgendadosController"]
    CTRL --> JAS["IJobAgendadoService"]
    CTRL --> JES["IJobExecucaoService"]
    CTRL --> JSS["IJobSchedulerService"]
    JAS --> VAL["JobAgendadoValidator"]
    JAS --> CTX["IDbContextFactory PaperFlowContext"]
    JAS --> JSS
    JSS --> SCHED["Quartz IScheduler"]
    JSS --> CONST["JobConstants"]
    START["JobAgendadoStartupHostedService"] --> JSS
    START --> JES
    SCHED --> JOB["MovimentoPedidosJob"]
    JOB --> JAS
    JOB --> JES
    JOB --> REL["IRelatorioMovimentoService"]
    JOB --> REN["IRelatorioMovimentoHtmlRenderer"]
    JOB --> EMAIL["IEmailService"]
    REL --> CTX
    EMAIL --> SMTP["MailKit SmtpClient"]
    CTX --> DB[("PostgreSQL")]
    SCHED --> STORE[("Quartz AdoJobStore")]
    STORE --> DB
    JSON["ApiResult / ServiceResult"] -.usado por.- API
    JSON -.usado por.- CTRL
```

### 20.4 Classes e artefatos principais

```mermaid
classDiagram
    class JobAgendadoModel {
        +int IdJobAgendado
        +string Nome
        +JobAgendadoTipo Tipo
        +string Email
        +JobAgendadoFrequencia Frequencia
        +TimeSpan HoraDiaria
        +string DiasSemana
        +int IntervaloMinutos
        +bool Ativo
        +bool EnviarSemMovimentacao
        +ObterDiasSemana()
    }
    class JobExecucaoModel {
        +int IdJobExecucao
        +int IdJobAgendado
        +DateTime DataReferencia
        +JobAgendadoOrigem Origem
        +DateTime IniciadoEm
        +JobExecucaoStatus Status
        +string Resultado
        +string ErroDetalhes
    }
    class JobExecucaoEmailModel {
        +int IdJobExecucaoEmail
        +int IdJobExecucao
        +string Destinatario
        +JobEmailStatus Status
        +string Erro
    }
    class IJobAgendadoService {
        <<interface>>
        +ListarAsync()
        +ObterAsync()
        +SalvarAsync()
        +ExcluirAsync()
        +AlternarAtivoAsync()
        +ObterPainelAsync()
    }
    class IJobSchedulerService {
        <<interface>>
        +SincronizarTodosAsync()
        +SincronizarAsync()
        +RemoverAsync()
        +DispararAgoraAsync()
        +ObterAgendamentosAsync()
    }
    class IJobExecucaoService {
        <<interface>>
        +IniciarAsync()
        +ConcluirAsync()
        +FalharAsync(resultado)
        +RegistrarEmailAsync()
    }
    class QuartzJobSchedulerService {
        -IScheduler scheduler
        +CriarJobDetail()
        +CriarTrigger()
        +CriarTriggerKeyManual()
        +ParseJobId()
    }
    class MovimentoPedidosJob {
        <<IJob>>
        +Execute()
        +ObterOrigem()
        +ObterReferencia()
    }
    class JobAgendadoService {
        -JobAgendadoValidator validator
        -IJobSchedulerService scheduler
        +SincronizarAsync()
        +ObterEstado()
        +NormalizarDiasSemana()
    }
    class JobExecucaoService {
        +Limit()
    }
    class SmtpEmailService {
        -EmailOptions options
        +EnviarAsync()
    }
    class RelatorioMovimentoService {
        +GerarAsync()
    }
    class RelatorioMovimentoHtmlRenderer {
        +Renderizar()
    }
    IJobAgendadoService <|.. JobAgendadoService
    IJobSchedulerService <|.. QuartzJobSchedulerService
    IJobExecucaoService <|.. JobExecucaoService
    JobAgendadoModel "1" o-- "0..*" JobExecucaoModel
    JobExecucaoModel "1" o-- "0..*" JobExecucaoEmailModel
    JobAgendadoService --> IJobSchedulerService
    MovimentoPedidosJob --> IJobAgendadoService
    MovimentoPedidosJob --> IJobExecucaoService
    MovimentoPedidosJob --> RelatorioMovimentoService
    MovimentoPedidosJob --> RelatorioMovimentoHtmlRenderer
    MovimentoPedidosJob --> SmtpEmailService
    QuartzJobSchedulerService ..> MovimentoPedidosJob : cria JobDetail
```

### 20.5 Sequência — cadastro de um Job

```mermaid
sequenceDiagram
    participant UI as JobFormDialog.razor
    participant API as ApiClient
    participant CTRL as JobsAgendadosController
    participant SVC as JobAgendadoService
    participant VAL as JobAgendadoValidator
    participant DB as PaperFlowContext
    participant SCH as QuartzJobSchedulerService
    participant Q as IScheduler
    UI->>UI: AplicarHora e DiasSemana
    UI->>API: POST api/jobsagendados
    API->>CTRL: JobAgendadoModel
    CTRL->>SVC: SalvarAsync(job, inclusao=true)
    SVC->>VAL: Validate(job, inclusao)
    VAL-->>SVC: ValidationErrors
    SVC->>DB: checar nome duplicado
    SVC->>DB: Add e SaveChangesAsync
    DB-->>SVC: entidade persistida
    SVC->>SCH: SincronizarAsync(job)
    SCH->>Q: ScheduleJob JobDetail e trigger Replace=true
    Q-->>SCH: ok
    SCH-->>SVC: ok
    SVC-->>CTRL: ServiceResult com mensagem
    CTRL-->>API: ApiResult JSON
    API-->>UI: resultado
    UI->>UI: AposSalvar e DialogService.Close
```

### 20.6 Sequência — execução automática

```mermaid
sequenceDiagram
    participant Q as Quartz IScheduler
    participant JOB as MovimentoPedidosJob
    participant EXE as JobExecucaoService
    participant JAS as JobAgendadoService
    participant REL as RelatorioMovimentoService
    participant REN as RelatorioMovimentoHtmlRenderer
    participant MAIL as SmtpEmailService
    participant DB as PostgreSQL
    Q->>JOB: Execute context e cancellationToken
    JOB->>JOB: ler idJobAgendado e origem
    JOB->>JOB: calcular referencia pela trigger
    JOB->>EXE: IniciarAsync(id, referencia, origem, trigger)
    EXE->>DB: verificar duplicidade e inserir JobExecucao
    EXE-->>JOB: JobExecucao com Status Executando
    JOB->>JAS: ObterAsync(id)
    JAS-->>JOB: JobAgendadoModel
    JOB->>REL: GerarAsync(referencia, periodo)
    REL->>DB: consultar Pedidos e relacionamentos
    REL-->>JOB: RelatorioMovimentoData
    JOB->>REN: Renderizar(relatorio)
    REN-->>JOB: HTML
    JOB->>MAIL: EnviarAsync(email, assunto, HTML)
    MAIL-->>JOB: ServiceResult
    JOB->>EXE: RegistrarEmailAsync
    alt envio com sucesso
        JOB->>EXE: ConcluirAsync metricas e resultado
    else envio falhou ou excecao
        JOB->>EXE: FalharAsync resultado
    end
    EXE->>DB: SaveChangesAsync
```

### 20.7 Sequência — execução imediata

```mermaid
sequenceDiagram
    participant UI as JobsAgendados.razor
    participant API as ApiClient
    participant CTRL as JobsAgendadosController
    participant SCH as QuartzJobSchedulerService
    participant DB as PaperFlowContext
    participant Q as IScheduler
    participant JOB as MovimentoPedidosJob
    UI->>API: POST api/jobsagendados/id/executar
    API->>CTRL: id
    CTRL->>SCH: DispararAgoraAsync(id)
    SCH->>DB: consultar JobAgendado
    DB-->>SCH: job ou nulo
    SCH->>Q: GetJobDetail(chave)
    alt JobDetail ausente
        SCH->>Q: AddJob StoreNonDurableWhileAwaitingScheduling
    end
    SCH->>SCH: criar trigger manual com Guid e StartNow
    SCH->>Q: ScheduleJob trigger com options padrao
    Q-->>SCH: trigger agendada sem Replace
    SCH-->>CTRL: concluido
    CTRL-->>UI: ApiResult de sucesso
    UI->>UI: Estado local Em execucao
    Q->>JOB: disparo manual com origem Manual
    loop PeriodicTimer 1 segundo
        UI->>CTRL: GET api/jobsagendados/estados
        CTRL-->>UI: dicionario id e estado
        UI->>UI: atualizar badge e StateHasChanged
    end
```

### 20.8 Sequência — envio de e-mail

```mermaid
sequenceDiagram
    participant JOB as MovimentoPedidosJob
    participant REL as RelatorioMovimentoService
    participant REN as RelatorioMovimentoHtmlRenderer
    participant MAIL as SmtpEmailService
    participant EXE as JobExecucaoService
    participant SMTP as Servidor SMTP
    JOB->>JOB: definir janela pela frequencia
    JOB->>REL: GerarAsync(referencia, periodo)
    REL-->>JOB: resumo, por cliente, por produto, pedidos
    JOB->>REN: Renderizar(relatorio)
    REN-->>JOB: HTML pt-BR com escape
    JOB->>MAIL: EnviarAsync(destinatario, assunto, HTML, token)
    MAIL->>MAIL: validar Host, Remetente e destinatario
    MAIL->>SMTP: ConnectAsync com SSL ou STARTTLS
    opt Usuario configurado
        MAIL->>SMTP: AuthenticateAsync
    end
    MAIL->>SMTP: SendAsync MimeMessage
    MAIL->>SMTP: DisconnectAsync
    MAIL-->>JOB: ServiceResult sucesso ou falha
    JOB->>EXE: RegistrarEmailAsync status Enviado ou Falhou
    alt sucesso
        JOB->>EXE: ConcluirAsync
    else falha
        JOB->>EXE: FalharAsync com resultado classificado
    end
```

### 20.9 Ciclo de vida e estados de um Job

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Criado : SalvarAsync inclusao
    Criado --> Agendado : ScheduleJob Replace
    Agendado --> Pausado : AlternarAtivoAsync false
    Pausado --> Agendado : AlternarAtivoAsync true
    Agendado --> EmExecucao : trigger recorrente dispara
    Agendado --> EmExecucao : DispararAgoraAsync trigger manual
    EmExecucao --> Concluido : ConcluirAsync
    EmExecucao --> Falhou : FalharAsync
    EmExecucao --> Falhou : recuperacao apos 1 hora
    Falhou --> Agendado : proximo disparo da trigger recorrente
    Concluido --> Agendado : proximo disparo da trigger recorrente
    Pausado --> Excluido : ExcluirAsync sem historico
    Agendado --> Excluido : ExcluirAsync sem historico
    Excluido --> [*]
    state "Em execucao" as EmExecucao
    note right of Pausado
        Ativo=false no dominio
        Paused=true na trigger
    end note
```

### 20.10 Persistência e relacionamentos

```mermaid
erDiagram
    JobAgendado ||--o{ JobExecucao : possui
    JobExecucao ||--o{ JobExecucaoEmail : registra
    JobAgendado {
        int IdJobAgendado PK
        varchar Nome UK
        int Tipo
        varchar Email
        int Frequencia
        time HoraDiaria
        varchar DiasSemana
        int IntervaloMinutos
        bool Ativo
        bool EnviarSemMovimentacao
        timestamp DataCriacao
        timestamp DataAtualizacao
    }
    JobExecucao {
        int IdJobExecucao PK
        int IdJobAgendado FK
        timestamp DataReferencia
        int Origem
        timestamp IniciadoEm
        timestamp FinalizadoEm
        int DuracaoSegundos
        int Status
        int QuantidadePedidos
        int Pacotes
        double ValorTotal
        bool EnviouEmail
        varchar Resultado
        varchar ErroDetalhes
        varchar JobTrigger
    }
    JobExecucaoEmail {
        int IdJobExecucaoEmail PK
        int IdJobExecucao FK
        varchar Destinatario
        varchar Assunto
        int Status
        timestamp EnviadoEm
        varchar Erro
    }
```

Índices relevantes (não representáveis no ER diagrama): `IX_JobExecucao_IdJobAgendado_DataReferencia_Status_Executando` (único, `Status=1`), `IX_JobExecucao_IdJobAgendado_DataReferencia_Concluido` (único, `Status=2`), `IX_JobExecucao_IdJobAgendado_IniciadoEm`, `IX_JobExecucaoEmail_IdJobExecucao`.

### 20.11 Implantação e infraestrutura

```mermaid
flowchart TB
    subgraph Host["Host .NET 10 (IIS Express / Kestrel / Windows Service)"]
        APP["PaperFlow.Web"]
        BLZ["Blazor Server interativo + Radzen"]
        API["Controllers API"]
        QTZ["Quartz HostedService + JobAgendadoStartupHostedService"]
        JOB["MovimentoPedidosJob"]
        APP --> BLZ
        APP --> API
        APP --> QTZ
        QTZ --> JOB
    end
    subgraph Dados["PostgreSQL"]
        DOM[("Tabelas de dominio<br/>JobAgendado, JobExecucao, JobExecucaoEmail<br/>via EF migrations")]
        QDB[("Tabelas do job store Quartz<br/>provisionadas por ProvisionSchema<br/>DDL nao versionado")]
    end
    subgraph Rede
        SMTP["SMTP smtp.gmail.com:587<br/>STARTTLS"]
        PROXY["Reverse proxy ou rede restrita<br/>nao configurado no repositorio"]
    end
    CLI["Operador / navegador"] --> PROXY --> APP
    API --> DOM
    JOB --> DOM
    QTZ --> QDB
    JOB --> SMTP
    CONFIG["ConnectionStrings__PaperFlowContext<br/>Email__Senha e demais Email__ chaves<br/>variaveis de ambiente ou user secrets"] --> APP
    HC["/health e /health/ready"] --- APP
```

## 21. Requisitos de infraestrutura e implantação

1. SDK .NET `10.0.404` (ou compatível) e runtime .NET 10.
2. PostgreSQL acessível com um database único para domínio e job store; connection string externa em `ConnectionStrings:PaperFlowContext`.
3. Aplicação das migrations EF Core antes do primeiro boot (não há `Database.Migrate()` automático no `Program.cs`) **[I]**: `AdicionarJobsAgendados`, `AdicionarDiasSemanaJobAgendado` e `JobAgendadoNomeCaseInsensitiveUnico` inclusive.
4. Permissões de DDL para `ProvisionSchema()` criar/validar o schema do Quartz no boot **[I]** — requisito operacional crítico.
5. Acesso de saída ao servidor SMTP (porta 587/STARTTLS na configuração versionada) e segredo SMTP fornecido por secret manager/env.
6. Fuso unificado em `PaperFlowTime`/`JobConstants`: `America/Sao_Paulo` para diária, semanal, intervalo e exibições; não é necessário alinhar o fuso local do host.
7. `ASPNETCORE_ENVIRONMENT` definido; em produção, HTTPS/Kestrel e `AllowedHosts=paperflow` (`appsettings.Production.json`).
8. Se executado como Windows Service, `UseWindowsService()` e `ContentRootPath=AppContext.BaseDirectory` (`Program.cs:18-29`).
9. Não há autenticação/autorização na aplicação — proteger por infraestrutura **[I]**.
10. Endpoint `/health/ready` (503 quando o banco falha) para sondagem; `/health` não executa checks.

## 22. Guia de reprodução em outros projetos

A sequência abaixo usa apenas os componentes independentes (item 23.1). Critérios de conclusão são verificáveis.

| Etapa | Artefatos necessários | Responsabilidade | Critério de conclusão |
|---:|---|---|---|
| 1. Definir arquitetura | Contratos de aplicação, modelo de agendamento, modelo de execução | Separar apresentação, aplicação, infra e persistência | Nenhum projeto de contratos referencia infraestrutura |
| 2. Instalar dependências | arquivos de projeto | SDK, agendador, ORM, UI, SMTP | `restore` sem erros; versões fixadas |
| 3. Configurar Quartz | `AddQuartz`, `AddJobType<T>`, job store persistente, hosted service | Registrar job, store e shutdown graceful | Scheduler sobe e `IJob` é resolvido via DI |
| 4. Configurar persistência | DbContext, migrations, tabelas do job store | Criar esquema de domínio e do agendador | Tabelas existem; schema do agendador provisionado |
| 5. Artefatos fundamentais | `IJob`, `JobDetail`, constantes de chaves/grupos | Representar unidade de trabalho e identidade | Chaves estáveis por id de agendamento |
| 6. Integrar DI | singleton para adaptador do scheduler; scoped para serviços | Evitar `DbContext` compartilhado | Adaptador injeta `IScheduler` + factory |
| 7. Gerenciamento de jobs | serviço de agendamentos, validador, CRUD | Normalizar e persistir configuração | Criar/editar/excluir com regras equivalentes |
| 8. Triggers e recorrências | construtores de trigger por frequência, timezone | Traduzir configuração em schedule | Testes de cron/intervalo aprovados |
| 9. Execução imediata | trigger one-shot em grupo separado | Disparo sem alterar recorrência | Teste comprova `NextFireTime` inalterado |
| 10. Histórico | entidades de execução, índices únicos parciais, serviço de ciclo de vida | Auditar e deduplicar | Segunda execução na mesma referência rejeitada |
| 11. Interface administrativa | página, formulário, modal de histórico, cliente HTTP | Operar agendamentos | Fluxos de tela completos com mensagens |
| 12. Monitoramento | card de indicadores, endpoint de estados, polling | Acompanhar execução | Estados atualizados após disparo manual |
| 13. Logs e falhas | handler global, health check, tratamento de exceções | Evitar vazamento ecaught failures | Resposta 500 sem detalhes sensíveis |
| 14. Produção | env vars/secrets, HTTPS, Windows Service opcional | Proteger configuração | Nenhum segredo versionado |
| 15. Testes e validação | testes de serviço, scheduler em memória, renderer | Verificar comportamento | Suíte verde; revisão de paths e versões |

**Substituições possíveis:** Quartz por Hangfire/BackgroundService (reescrever `IJobSchedulerService` e o job); PostgreSQL por outro SGBD (trocar provider e migrations, além do job store); Radzen por outra biblioteca (reescrever Razor mantendo DTOs); MailKit por outro cliente SMTP (implementar `IEmailService`); Blazor Server por SPA/API (reaproveitar o controller e os contratos).

## 23. Componentes reutilizáveis e específicos do PaperFlow

### 23.1 Independentes do projeto (reutilizáveis)

- Padrão de abstração `IJobSchedulerService` com `SincronizarTodosAsync`, `SincronizarAsync`, `RemoverAsync`, `DispararAgoraAsync`, `ObterAgendamentosAsync`.
- Estratégia de JobDetail por id + `DisallowConcurrentExecution` + `JobDataMap` com id e origem.
- Triggers recorrentes por frequência e trigger manual one-shot em grupo separado.
- Modelo de histórico com referência normalizada ao minuto, índices únicos parciais por status e recuperação de execuções interrompidas.
- Envelope `ServiceResult`/`ApiResult` e validação manual com erros por campo.
- Padrão de `IHostedService` para sincronização no boot com escopo manual.
- Cards/painel de indicadores, listagem com estados e polling pós-disparo.
- Frontend desacoplado por `IApiClient` e DTOs.
- Health check de banco e handler global sem vazamento de detalhes.
- Configuração de e-mail por `Options` + interface `IEmailService`.

### 23.2 Específicos do PaperFlow

- `JobAgendadoTipo.MovimentoPedidos` (único tipo suportado) e regras de `RelatorioMovimentoService` sobre `Pedido`, `Cliente`, `ItemPedido`, `Produto` (incluindo `DataPedido`, `DataEntrega`, `DataCriacao`, `ValorTotal`).
- `RelatorioMovimentoHtmlRenderer` (HTML pt-BR, títulos e textos do domínio).
- Assunto e texto do e-mail, `EnviarSemMovimentacao`.
- Valores de constantes de grupo/nome do Quartz (`paperflow-jobs`, `movimento-pedidos-`), fuso `America/Sao_Paulo`.
- Domínio PaperFlow: entidades `Pedido`/`Produto`/`Cliente` e regras de negócio do relatório.
- Configurações `ConnectionStrings:PaperFlowContext`, `Email:*`, `ViaCep:BaseUrl`, `AllowedHosts=paperflow`, certificado `paperflow`.
- Dependentes indiretos: `ViaCepService`, `DashboardService`, demais serviços de catálogo/pedidos (presentes no mesmo DbContext e no mesmo host).

## 24. Limitações, riscos e pontos de atenção

1. **[C]** Serviços/job usam `ILogger`, mas o diagnóstico de UI ainda depende do histórico e de toasts.
2. **[C]** Exceções no job são engolidas (`FalharAsync` sem rethrow); Quartz não registra falha de execução.
3. **[C]** Falha de sincronização Quartz em `SalvarAsync`/`AlternarAtivoAsync` retorna `Fail` com aviso; os dados já salvos persistem e não há retry automático até o próximo boot.
4. **[C]** Sem transação entre Quartz e banco na exclusão; ordem Quartz → EF pode deixar estado inconsistente.
5. **[C]** `RegistrarEmailAsync` tem retorno ignorado; trilha de e-mail pode falhar silenciosamente.
6. **[C]** Fuso: `PaperFlowTime` centraliza `America/Sao_Paulo` para `Now`, diária, intervalo, semanal e `Próxima execução`; não depende mais do fuso local do host.
7. **[C/I]** Rótulo de período do HTML usa `FimExclusivo.AddDays(-1)` também para relatórios intervalados — pode exibir intervalo incoerente.
8. **[I]** `ObterEstado` pode devolver `null` na listagem quando não há trigger, enquanto o polling mostra "Agendado".
9. **[C]** `Tipo` não é atualizado na edição, embora seja validado no payload.
10. **[C]** Parâmetro `inclusao` do validador não é usado.
11. **[C]** Duplicidade de nome: checagem `ToLower()` na aplicação e índice único funcional `lower("Nome")` no PostgreSQL.
12. **[C]** Status `Falhou` não tem índice único: retries na mesma referência são permitidos.
13. **[C]** Limpeza global (`SincronizarTodosAsync`) não remove triggers manuais órfãs nem JobDetails sem trigger.
14. **[C]** `/health` não executa nenhum check; apenas `/health/ready` verifica o banco.
15. **[C]** Sem autenticação/autorização na API/página — depende de proteção externa.
16. **[C/I]** `ProvisionSchema()` exige permissões de DDL em produção; efeito exato e prefixo das tabelas **não confirmados** no repositório.
17. **[C]** `JobAgendadoStartupHostedService.StartAsync` registra a exceção com tipo/SQLState e a relança; ainda pode impedir o boot.
18. **[I]** Ordem dos hosted services baseada em convenção do host, não declarada explicitamente.
19. **[C]** UI usa `_ = MonitorarEstadoAsync(...)` (fire-and-forget); não há auto-refresh geral.
20. **[C]** Não há testes para job real, SMTP, controller, DI e startup; testes do scheduler usam `RAMJobStore`, não o job store persistente.
21. **[C]** Divergência observada entre DDL antigo de `EnderecoEntrega_*` na `InitialCreate` e snapshot atual — fora do escopo de jobs, mas indica divergência de schema a verificar na implantação.

## 25. Referências aos arquivos do código-fonte

### 25.1 Configuração e inicialização
- `global.json`; `PaperFlow.slnx`
- `src/PaperFlow.Web/Program.cs`
- `src/PaperFlow.Web/appsettings.json`, `appsettings.Development.json`, `appsettings.Production.json`, `Properties/launchSettings.json`
- `src/PaperFlow.Web/Exceptions/GlobalExceptionHandler.cs`, `src/PaperFlow.Web/HealthChecks/DatabaseHealthCheck.cs`

### 25.2 Application
- `src/PaperFlow.Application/PaperFlow.Application.csproj`
- `src/PaperFlow.Application/Models/JobAgendadoModel.cs`, `JobExecucaoModel.cs`, `JobExecucaoEmailModel.cs`
- `src/PaperFlow.Application/Services/IJobAgendadoService.cs`, `IJobSchedulerService.cs`, `IJobExecucaoService.cs`, `IEmailService.cs`, `IRelatorioMovimentoService.cs`, `JobConstants.cs`, `JobModels.cs`, `ServiceResult.cs`, `ApiResult.cs`
- `src/PaperFlow.Application/Services/Enums/JobEnums.cs`
- `src/PaperFlow.Application/Validation/JobAgendadoValidator.cs`, `ValidatorBase.cs`

### 25.3 Infrastructure
- `src/PaperFlow.Infrastructure/PaperFlow.Infrastructure.csproj`
- `src/PaperFlow.Infrastructure/Persistence/PaperFlowContext.cs`
- `src/PaperFlow.Infrastructure/Services/JobAgendadoService.cs`, `QuartzJobSchedulerService.cs`, `JobExecucaoService.cs`, `MovimentoPedidosJob.cs`, `RelatorioMovimentoService.cs`, `RelatorioMovimentoHtmlRenderer.cs`, `SmtpEmailService.cs`, `JobAgendadoStartupHostedService.cs`
- `src/PaperFlow.Infrastructure/Migrations/20261123123631_AdicionarJobsAgendados.cs`, `20261123132818_AdicionarDiasSemanaJobAgendado.cs` (e respectivos `.Designer.cs`), `PaperFlowContextModelSnapshot.cs`

### 25.4 Web
- `src/PaperFlow.Web/PaperFlow.Web.csproj`
- `src/PaperFlow.Web/Components/Pages/JobsAgendados.razor`
- `src/PaperFlow.Web/Components/Dialogs/JobFormDialog.razor`, `JobExecucoesDialog.razor`
- `src/PaperFlow.Web/Components/Shared/PageHeader.razor`, `PaginacaoPadrao.cs`, `FieldError.razor`
- `src/PaperFlow.Web/Components/App.razor`, `Routes.razor`, `MainLayout.razor`, `_Imports.razor`
- `src/PaperFlow.Web/Controllers/Api/JobsAgendadosController.cs`
- `src/PaperFlow.Web/Services/ApiClient.cs`, `AppNotificationService.cs`, `ConfirmService.cs`
- `src/PaperFlow.Web/wwwroot/css/paperflow.css`

### 25.5 Testes
- `tests/PaperFlow.Tests/JobAgendadoServiceTests.cs`, `JobExecucaoServiceTests.cs`, `QuartzJobSchedulerServiceTests.cs`, `RelatorioMovimentoServiceTests.cs`, `RelatorioMovimentoHtmlRendererTests.cs`, `SqliteTestDatabase.cs`, `PaperFlow.Tests.csproj`

---

## Validação final deste documento

- Todos os fluxos solicitados foram rastreados até implementação ou registrados como não identificados.
- Versões conferidas diretamente nos `.csproj` e `global.json`.
- Caminhos e nomes de classes/métodos/propriedades conferidos por leitura dos arquivos e por relatórios de análise independentes.
- Diagramas escritos em sintaxe Mermaid (contexto, camadas, componentes, classes, 4 sequências, estados, ER e implantação).
- Nenhuma senha, connection string ou token foi reproduzido.
- Informações não confirmadas (schema/prefixo das tabelas Quartz, efeito exato de `ProvisionSchema()`, ordem dos hosted services, origem da connection string em produção) estão marcadas como inferência/limitação.
- Nenhum código funcional foi alterado; apenas este documento foi criado.

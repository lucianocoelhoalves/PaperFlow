using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PaperFlow.Migrations
{
    /// <inheritdoc />
    public partial class AdicionarJobsAgendados : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JobAgendado",
                columns: table => new
                {
                    IdJobAgendado = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Nome = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Tipo = table.Column<int>(type: "integer", nullable: false),
                    Email = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Frequencia = table.Column<int>(type: "integer", nullable: false),
                    HoraDiaria = table.Column<TimeSpan>(type: "time without time zone", nullable: false),
                    IntervaloMinutos = table.Column<int>(type: "integer", nullable: true),
                    Ativo = table.Column<bool>(type: "boolean", nullable: false),
                    EnviarSemMovimentacao = table.Column<bool>(type: "boolean", nullable: false),
                    DataCriacao = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DataAtualizacao = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobAgendado", x => x.IdJobAgendado);
                });

            migrationBuilder.CreateTable(
                name: "JobExecucao",
                columns: table => new
                {
                    IdJobExecucao = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    IdJobAgendado = table.Column<int>(type: "integer", nullable: false),
                    DataReferencia = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Origem = table.Column<int>(type: "integer", nullable: false),
                    IniciadoEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FinalizadoEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DuracaoSegundos = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    QuantidadePedidos = table.Column<int>(type: "integer", nullable: false),
                    Pacotes = table.Column<int>(type: "integer", nullable: false),
                    ValorTotal = table.Column<double>(type: "double precision", nullable: false),
                    EnviouEmail = table.Column<bool>(type: "boolean", nullable: false),
                    Resultado = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ErroDetalhes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    JobTrigger = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobExecucao", x => x.IdJobExecucao);
                    table.ForeignKey(
                        name: "FK_JobExecucao_JobAgendado_IdJobAgendado",
                        column: x => x.IdJobAgendado,
                        principalTable: "JobAgendado",
                        principalColumn: "IdJobAgendado",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JobExecucaoEmail",
                columns: table => new
                {
                    IdJobExecucaoEmail = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    IdJobExecucao = table.Column<int>(type: "integer", nullable: false),
                    Destinatario = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Assunto = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    EnviadoEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Erro = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobExecucaoEmail", x => x.IdJobExecucaoEmail);
                    table.ForeignKey(
                        name: "FK_JobExecucaoEmail_JobExecucao_IdJobExecucao",
                        column: x => x.IdJobExecucao,
                        principalTable: "JobExecucao",
                        principalColumn: "IdJobExecucao",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobAgendado_Nome",
                table: "JobAgendado",
                column: "Nome",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobExecucao_IdJobAgendado_DataReferencia_Concluido",
                table: "JobExecucao",
                columns: new[] { "IdJobAgendado", "DataReferencia" },
                unique: true,
                filter: "\"Status\" = 2");

            migrationBuilder.CreateIndex(
                name: "IX_JobExecucao_IdJobAgendado_DataReferencia_Status_Executando",
                table: "JobExecucao",
                columns: new[] { "IdJobAgendado", "DataReferencia", "Status" },
                unique: true,
                filter: "\"Status\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_JobExecucao_IdJobAgendado_IniciadoEm",
                table: "JobExecucao",
                columns: new[] { "IdJobAgendado", "IniciadoEm" });

            migrationBuilder.CreateIndex(
                name: "IX_JobExecucaoEmail_IdJobExecucao",
                table: "JobExecucaoEmail",
                column: "IdJobExecucao");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobExecucaoEmail");

            migrationBuilder.DropTable(
                name: "JobExecucao");

            migrationBuilder.DropTable(
                name: "JobAgendado");
        }
    }
}

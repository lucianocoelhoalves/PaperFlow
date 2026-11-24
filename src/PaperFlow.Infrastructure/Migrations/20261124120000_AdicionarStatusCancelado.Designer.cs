using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using PaperFlow.Models;

#nullable disable

namespace PaperFlow.Migrations
{
    [DbContext(typeof(PaperFlowContext))]
    [Migration("20261124120000_AdicionarStatusCancelado")]
    partial class AdicionarStatusCancelado
    {
        protected override void BuildTargetModel(ModelBuilder modelBuilder)
        {
#pragma warning disable 612, 618
            modelBuilder
                .HasAnnotation("ProductVersion", "10.0.15")
                .HasAnnotation("Relational:MaxIdentifierLength", 63);

            NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

            modelBuilder.Entity("PaperFlow.Models.CategoriaModel", b =>
                {
                    b.Property<int>("IdCategoria")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("integer");

                    NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(b.Property<int>("IdCategoria"));

                    b.Property<string>("Nome")
                        .IsRequired()
                        .HasMaxLength(128)
                        .HasColumnType("character varying(128)");

                    b.HasKey("IdCategoria");

                    b.ToTable("Categoria", (string)null);
                });

            modelBuilder.Entity("PaperFlow.Models.ItemPedidoModel", b =>
                {
                    b.Property<int>("IdPedido")
                        .HasColumnType("integer");

                    b.Property<int>("IdProduto")
                        .HasColumnType("integer");

                    b.Property<int>("Quantidade")
                        .HasColumnType("integer");

                    b.Property<double>("ValorUnitario")
                        .HasColumnType("double precision");

                    b.HasKey("IdPedido", "IdProduto");

                    b.HasIndex("IdProduto");

                    b.ToTable("ItemPedido");
                });

            modelBuilder.Entity("PaperFlow.Models.JobAgendadoModel", b =>
                {
                    b.Property<int>("IdJobAgendado")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("integer");

                    NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(b.Property<int>("IdJobAgendado"));

                    b.Property<bool>("Ativo")
                        .HasColumnType("boolean");

                    b.Property<DateTime?>("DataAtualizacao")
                        .HasColumnType("timestamp without time zone");

                    b.Property<DateTime?>("DataCriacao")
                        .HasColumnType("timestamp without time zone");

                    b.Property<string>("DiasSemana")
                        .IsRequired()
                        .ValueGeneratedOnAdd()
                        .HasMaxLength(7)
                        .HasColumnType("character varying(7)")
                        .HasDefaultValue("12345");

                    b.Property<string>("Email")
                        .IsRequired()
                        .HasMaxLength(128)
                        .HasColumnType("character varying(128)");

                    b.Property<bool>("EnviarSemMovimentacao")
                        .HasColumnType("boolean");

                    b.Property<int>("Frequencia")
                        .HasColumnType("integer");

                    b.Property<TimeSpan>("HoraDiaria")
                        .HasColumnType("time without time zone");

                    b.Property<int?>("IntervaloMinutos")
                        .HasColumnType("integer");

                    b.Property<string>("Nome")
                        .IsRequired()
                        .HasMaxLength(128)
                        .HasColumnType("character varying(128)");

                    b.Property<int>("Tipo")
                        .HasColumnType("integer");

                    b.HasKey("IdJobAgendado");

                    b.HasIndex("Nome")
                        .IsUnique();

                    b.ToTable("JobAgendado");
                });

            modelBuilder.Entity("PaperFlow.Models.JobExecucaoEmailModel", b =>
                {
                    b.Property<int>("IdJobExecucaoEmail")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("integer");

                    NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(b.Property<int>("IdJobExecucaoEmail"));

                    b.Property<string>("Assunto")
                        .HasMaxLength(255)
                        .HasColumnType("character varying(255)");

                    b.Property<string>("Destinatario")
                        .HasMaxLength(128)
                        .HasColumnType("character varying(128)");

                    b.Property<DateTime?>("EnviadoEm")
                        .HasColumnType("timestamp without time zone");

                    b.Property<string>("Erro")
                        .HasMaxLength(2000)
                        .HasColumnType("character varying(2000)");

                    b.Property<int>("IdJobExecucao")
                        .HasColumnType("integer");

                    b.Property<int>("Status")
                        .HasColumnType("integer");

                    b.HasKey("IdJobExecucaoEmail");

                    b.HasIndex("IdJobExecucao");

                    b.ToTable("JobExecucaoEmail");
                });

            modelBuilder.Entity("PaperFlow.Models.JobExecucaoModel", b =>
                {
                    b.Property<int>("IdJobExecucao")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("integer");

                    NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(b.Property<int>("IdJobExecucao"));

                    b.Property<DateTime>("DataReferencia")
                        .HasColumnType("timestamp without time zone");

                    b.Property<int?>("DuracaoSegundos")
                        .HasColumnType("integer");

                    b.Property<bool>("EnviouEmail")
                        .HasColumnType("boolean");

                    b.Property<string>("ErroDetalhes")
                        .HasMaxLength(4000)
                        .HasColumnType("character varying(4000)");

                    b.Property<DateTime?>("FinalizadoEm")
                        .HasColumnType("timestamp without time zone");

                    b.Property<int>("IdJobAgendado")
                        .HasColumnType("integer");

                    b.Property<DateTime>("IniciadoEm")
                        .HasColumnType("timestamp without time zone");

                    b.Property<string>("JobTrigger")
                        .HasMaxLength(128)
                        .HasColumnType("character varying(128)");

                    b.Property<int>("Origem")
                        .HasColumnType("integer");

                    b.Property<int>("Pacotes")
                        .HasColumnType("integer");

                    b.Property<int>("QuantidadePedidos")
                        .HasColumnType("integer");

                    b.Property<string>("Resultado")
                        .HasMaxLength(1000)
                        .HasColumnType("character varying(1000)");

                    b.Property<int>("Status")
                        .HasColumnType("integer");

                    b.Property<double>("ValorTotal")
                        .HasColumnType("double precision");

                    b.HasKey("IdJobExecucao");

                    b.HasIndex("IdJobAgendado", "DataReferencia")
                        .IsUnique()
                        .HasDatabaseName("IX_JobExecucao_IdJobAgendado_DataReferencia_Concluido")
                        .HasFilter("\"Status\" = 2");

                    b.HasIndex("IdJobAgendado", "IniciadoEm");

                    b.HasIndex("IdJobAgendado", "DataReferencia", "Status")
                        .IsUnique()
                        .HasDatabaseName("IX_JobExecucao_IdJobAgendado_DataReferencia_Status_Executando")
                        .HasFilter("\"Status\" = 1");

                    b.ToTable("JobExecucao");
                });

            modelBuilder.Entity("PaperFlow.Models.PedidoModel", b =>
                {
                    b.Property<int>("IdPedido")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("integer");

                    NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(b.Property<int>("IdPedido"));

                    b.Property<DateTime?>("DataCriacao")
                        .HasColumnType("timestamp without time zone");

                    b.Property<DateTime?>("DataEntrega")
                        .HasColumnType("timestamp without time zone");

                    b.Property<DateTime?>("DataPedido")
                        .HasColumnType("timestamp without time zone");

                    b.Property<DateTime?>("DataPrevisaoEntrega")
                        .HasColumnType("timestamp without time zone");

                    b.Property<DateTime?>("DataReabertura")
                        .HasColumnType("timestamp without time zone");

                    b.Property<int>("IdCliente")
                        .HasColumnType("integer");

                    b.Property<string>("MotivoReabertura")
                        .HasColumnType("text");

                    b.Property<double?>("ValorTotal")
                        .HasColumnType("double precision");

                    b.HasKey("IdPedido");

                    b.HasIndex("IdCliente");

                    b.ToTable("Pedido");
                });

            modelBuilder.Entity("PaperFlow.Models.ProdutoModel", b =>
                {
                    b.Property<int>("IdProduto")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("integer");

                    NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(b.Property<int>("IdProduto"));

                    b.Property<int>("Estoque")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("integer")
                        .HasDefaultValue(0);

                    b.Property<int>("IdCategoria")
                        .HasColumnType("integer");

                    b.Property<string>("Nome")
                        .IsRequired()
                        .HasMaxLength(128)
                        .HasColumnType("character varying(128)");

                    b.Property<double>("Preco")
                        .HasColumnType("double precision");

                    b.HasKey("IdProduto");

                    b.HasIndex("IdCategoria");

                    b.ToTable("Produto", (string)null);
                });

            modelBuilder.Entity("PaperFlow.Models.UsuarioModel", b =>
                {
                    b.Property<int>("IdUsuario")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("integer");

                    NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(b.Property<int>("IdUsuario"));

                    b.Property<DateTime?>("DataCadastro")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("timestamp without time zone")
                        .HasDefaultValueSql("LOCALTIMESTAMP");

                    b.Property<string>("Email")
                        .IsRequired()
                        .HasMaxLength(128)
                        .HasColumnType("character varying(128)");

                    b.Property<string>("Nome")
                        .IsRequired()
                        .HasMaxLength(255)
                        .HasColumnType("character varying(255)");

                    b.Property<string>("Senha")
                        .HasMaxLength(128)
                        .HasColumnType("character varying(128)");

                    b.HasKey("IdUsuario");

                    b.ToTable("Usuario", (string)null);

                    b.UseTptMappingStrategy();
                });

            modelBuilder.Entity("PaperFlow.Models.ClienteModel", b =>
                {
                    b.HasBaseType("PaperFlow.Models.UsuarioModel");

                    b.Property<string>("CPF")
                        .IsRequired()
                        .HasColumnType("char(14)");

                    b.Property<DateTime>("DataNascimento")
                        .HasColumnType("timestamp without time zone");

                    b.ToTable("Cliente");
                });

            modelBuilder.Entity("PaperFlow.Models.ItemPedidoModel", b =>
                {
                    b.HasOne("PaperFlow.Models.PedidoModel", "Pedido")
                        .WithMany("ItensPedido")
                        .HasForeignKey("IdPedido")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.HasOne("PaperFlow.Models.ProdutoModel", "Produto")
                        .WithMany("ItensPedido")
                        .HasForeignKey("IdProduto")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("Pedido");

                    b.Navigation("Produto");
                });

            modelBuilder.Entity("PaperFlow.Models.JobExecucaoEmailModel", b =>
                {
                    b.HasOne("PaperFlow.Models.JobExecucaoModel", "Execucao")
                        .WithMany("Emails")
                        .HasForeignKey("IdJobExecucao")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("Execucao");
                });

            modelBuilder.Entity("PaperFlow.Models.JobExecucaoModel", b =>
                {
                    b.HasOne("PaperFlow.Models.JobAgendadoModel", "JobAgendado")
                        .WithMany("Execucoes")
                        .HasForeignKey("IdJobAgendado")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("JobAgendado");
                });

            modelBuilder.Entity("PaperFlow.Models.PedidoModel", b =>
                {
                    b.HasOne("PaperFlow.Models.ClienteModel", "Cliente")
                        .WithMany("Pedidos")
                        .HasForeignKey("IdCliente")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.OwnsOne("PaperFlow.Models.EnderecoModel", "EnderecoEntrega", b1 =>
                        {
                            b1.Property<int>("PedidoModelIdPedido")
                                .HasColumnType("integer");

                            b1.Property<string>("Bairro")
                                .IsRequired()
                                .HasColumnType("text");

                            b1.Property<string>("CEP")
                                .IsRequired()
                                .HasColumnType("char(9)");

                            b1.Property<string>("Cidade")
                                .IsRequired()
                                .HasColumnType("text");

                            b1.Property<string>("Complemento")
                                .HasColumnType("text");

                            b1.Property<string>("Estado")
                                .IsRequired()
                                .HasColumnType("char(2)");

                            b1.Property<string>("Logradouro")
                                .IsRequired()
                                .HasColumnType("text");

                            b1.Property<string>("Numero")
                                .IsRequired()
                                .HasColumnType("text");

                            b1.Property<string>("Referencia")
                                .HasColumnType("text");

                            b1.HasKey("PedidoModelIdPedido");

                            b1.ToTable("Pedido", (string)null);

                            b1.WithOwner()
                                .HasForeignKey("PedidoModelIdPedido");
                        });

                    b.Navigation("Cliente");

                    b.Navigation("EnderecoEntrega");
                });

            modelBuilder.Entity("PaperFlow.Models.ProdutoModel", b =>
                {
                    b.HasOne("PaperFlow.Models.CategoriaModel", "Categoria")
                        .WithMany("Produtos")
                        .HasForeignKey("IdCategoria")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("Categoria");
                });

            modelBuilder.Entity("PaperFlow.Models.ClienteModel", b =>
                {
                    b.HasOne("PaperFlow.Models.UsuarioModel", null)
                        .WithOne()
                        .HasForeignKey("PaperFlow.Models.ClienteModel", "IdUsuario")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.OwnsMany("PaperFlow.Models.EnderecoModel", "Enderecos", b1 =>
                        {
                            b1.Property<int>("IdUsuario")
                                .HasColumnType("integer");

                            b1.Property<int>("IdEndereco")
                                .ValueGeneratedOnAdd()
                                .HasColumnType("integer");

                            NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(b1.Property<int>("IdEndereco"));

                            b1.Property<string>("Bairro")
                                .IsRequired()
                                .HasColumnType("text");

                            b1.Property<string>("CEP")
                                .IsRequired()
                                .HasColumnType("char(9)");

                            b1.Property<string>("Cidade")
                                .IsRequired()
                                .HasColumnType("text");

                            b1.Property<string>("Complemento")
                                .HasColumnType("text");

                            b1.Property<string>("Estado")
                                .IsRequired()
                                .HasColumnType("char(2)");

                            b1.Property<string>("Logradouro")
                                .IsRequired()
                                .HasColumnType("text");

                            b1.Property<string>("Numero")
                                .IsRequired()
                                .HasColumnType("text");

                            b1.Property<string>("Referencia")
                                .HasColumnType("text");

                            b1.Property<bool>("Selecionado")
                                .HasColumnType("boolean");

                            b1.HasKey("IdUsuario", "IdEndereco");

                            b1.ToTable("Endereco");

                            b1.WithOwner()
                                .HasForeignKey("IdUsuario");
                        });

                    b.Navigation("Enderecos");
                });

            modelBuilder.Entity("PaperFlow.Models.CategoriaModel", b =>
                {
                    b.Navigation("Produtos");
                });

            modelBuilder.Entity("PaperFlow.Models.JobAgendadoModel", b =>
                {
                    b.Navigation("Execucoes");
                });

            modelBuilder.Entity("PaperFlow.Models.JobExecucaoModel", b =>
                {
                    b.Navigation("Emails");
                });

            modelBuilder.Entity("PaperFlow.Models.PedidoModel", b =>
                {
                    b.Navigation("ItensPedido");
                });

            modelBuilder.Entity("PaperFlow.Models.ProdutoModel", b =>
                {
                    b.Navigation("ItensPedido");
                });

            modelBuilder.Entity("PaperFlow.Models.ClienteModel", b =>
                {
                    b.Navigation("Pedidos");
                });
#pragma warning restore 612, 618
        }
    }
}

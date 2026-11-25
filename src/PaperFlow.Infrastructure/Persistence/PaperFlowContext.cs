using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace PaperFlow.Models;

public class PaperFlowContext : DbContext
{
    public PaperFlowContext(DbContextOptions<PaperFlowContext> options) : base(options)
    {
    }

    public DbSet<CategoriaModel> Categorias { get; set; }
    public DbSet<ProdutoModel> Produtos { get; set; }
    public DbSet<ClienteModel> Clientes { get; set; }
    public DbSet<PedidoModel> Pedidos { get; set; }
    public DbSet<ItemPedidoModel> ItensPedidos { get; set; }
    public DbSet<JobAgendadoModel> JobsAgendados { get; set; }
    public DbSet<JobExecucaoModel> JobExecucoes { get; set; }
    public DbSet<JobExecucaoEmailModel> JobExecucaoEmails { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Owned<EnderecoModel>();

        modelBuilder.Entity<CategoriaModel>().HasKey(item => item.IdCategoria);
        modelBuilder.Entity<ProdutoModel>().HasKey(item => item.IdProduto);
        modelBuilder.Entity<PedidoModel>().HasKey(item => item.IdPedido);
        modelBuilder.Entity<ItemPedidoModel>().HasKey(item => new { item.IdPedido, item.IdProduto });
        modelBuilder.Entity<JobAgendadoModel>().HasKey(item => item.IdJobAgendado);
        modelBuilder.Entity<JobExecucaoModel>().HasKey(item => item.IdJobExecucao);
        modelBuilder.Entity<JobExecucaoEmailModel>().HasKey(item => item.IdJobExecucaoEmail);

        modelBuilder.Entity<UsuarioModel>().ToTable("Usuario");
        modelBuilder.Entity<CategoriaModel>().ToTable("Categoria");
        modelBuilder.Entity<ProdutoModel>().ToTable("Produto");

        modelBuilder.Entity<UsuarioModel>()
            .Property(u => u.DataCadastro)
            .HasDefaultValueSql("LOCALTIMESTAMP")
            .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);

        modelBuilder.Entity<ProdutoModel>()
            .Property(p => p.Estoque)
            .HasDefaultValue(0);

        modelBuilder.Entity<ClienteModel>()
            .Property(c => c.CPF)
            .IsRequired();

        modelBuilder.Entity<ClienteModel>()
            .OwnsMany(c => c.Enderecos, endereco =>
            {
                endereco.WithOwner().HasForeignKey("IdUsuario");
                endereco.HasKey("IdUsuario", "IdEndereco");
            });

        modelBuilder.Entity<PedidoModel>()
            .OwnsOne(p => p.EnderecoEntrega, endereco =>
            {
                endereco.Ignore(e => e.IdEndereco);
                endereco.Ignore(e => e.Selecionado);
                endereco.ToTable("Pedido");
            });

        modelBuilder.Entity<PedidoModel>()
            .HasIndex(pedido => pedido.IdCliente, "IX_Pedido_IdCliente")
            .HasDatabaseName("IX_Pedido_IdCliente");

        modelBuilder.Entity<PedidoModel>()
            .HasIndex(pedido => pedido.IdCliente, "IX_Pedido_IdCliente_DataPedido_EmAberto")
            .IsUnique()
            .HasDatabaseName("IX_Pedido_IdCliente_DataPedido_EmAberto")
            .HasFilter("\"DataPedido\" IS NULL");

        modelBuilder.Entity<JobAgendadoModel>()
            .Property(job => job.HoraDiaria)
            .HasColumnType("time without time zone");

        modelBuilder.Entity<JobAgendadoModel>()
            .Property(job => job.DiasSemana)
            .IsRequired()
            .HasMaxLength(7)
            .HasDefaultValue("12345");

        modelBuilder.Entity<JobAgendadoModel>()
            .HasIndex(job => job.Nome)
            .IsUnique();

        modelBuilder.Entity<JobExecucaoModel>()
            .HasOne(execucao => execucao.JobAgendado)
            .WithMany(job => job.Execucoes)
            .HasForeignKey(execucao => execucao.IdJobAgendado)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<JobExecucaoModel>()
            .HasIndex(execucao => new { execucao.IdJobAgendado, execucao.DataReferencia, execucao.Status })
            .IsUnique()
            .HasDatabaseName("IX_JobExecucao_IdJobAgendado_DataReferencia_Status_Executando")
            .HasFilter("\"Status\" = 1");

        modelBuilder.Entity<JobExecucaoModel>()
            .HasIndex(execucao => new { execucao.IdJobAgendado, execucao.DataReferencia })
            .IsUnique()
            .HasDatabaseName("IX_JobExecucao_IdJobAgendado_DataReferencia_Concluido")
            .HasFilter("\"Status\" = 2");

        modelBuilder.Entity<JobExecucaoModel>()
            .HasIndex(execucao => new { execucao.IdJobAgendado, execucao.IniciadoEm });

        modelBuilder.Entity<JobExecucaoModel>()
            .Property(execucao => execucao.Resultado)
            .HasMaxLength(1000);

        modelBuilder.Entity<JobExecucaoModel>()
            .Property(execucao => execucao.ErroDetalhes)
            .HasMaxLength(4000);

        modelBuilder.Entity<JobExecucaoModel>()
            .Property(execucao => execucao.JobTrigger)
            .HasMaxLength(128);

        modelBuilder.Entity<JobExecucaoEmailModel>()
            .HasOne(email => email.Execucao)
            .WithMany(execucao => execucao.Emails)
            .HasForeignKey(email => email.IdJobExecucao)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<JobExecucaoEmailModel>()
            .Property(email => email.Destinatario)
            .HasMaxLength(128);

        modelBuilder.Entity<JobExecucaoEmailModel>()
            .Property(email => email.Assunto)
            .HasMaxLength(255);

        modelBuilder.Entity<JobExecucaoEmailModel>()
            .Property(email => email.Erro)
            .HasMaxLength(2000);

        foreach (var property in modelBuilder.Model
                     .GetEntityTypes()
                     .SelectMany(entityType => entityType.GetProperties()))
        {
            var tipo = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
            if (tipo == typeof(DateTime))
            {
                property.SetColumnType("timestamp without time zone");
            }
        }
    }
}

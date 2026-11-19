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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Owned<EnderecoModel>();

        modelBuilder.Entity<CategoriaModel>().HasKey(item => item.IdCategoria);
        modelBuilder.Entity<ProdutoModel>().HasKey(item => item.IdProduto);
        modelBuilder.Entity<PedidoModel>().HasKey(item => item.IdPedido);
        modelBuilder.Entity<ItemPedidoModel>().HasKey(item => new { item.IdPedido, item.IdProduto });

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

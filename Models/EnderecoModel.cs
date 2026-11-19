using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace PaperFlow.Models;

[Owned]
[Table("Endereco")]
public class EnderecoModel
{
    public int IdEndereco { get; set; }

    [Required(ErrorMessage = "Informe o logradouro.")]
    public string Logradouro { get; set; }

    [Required(ErrorMessage = "Informe o número.")]
    public string Numero { get; set; }

    public string Complemento { get; set; }

    [Required(ErrorMessage = "Informe o bairro.")]
    public string Bairro { get; set; }

    [Required(ErrorMessage = "Informe a cidade.")]
    public string Cidade { get; set; }

    [Required(ErrorMessage = "Informe o estado.")]
    [Column(TypeName = "char(2)")]
    public string Estado { get; set; }

    [Required(ErrorMessage = "Informe o CEP.")]
    [Column(TypeName = "char(9)")]
    public string CEP { get; set; }

    public string Referencia { get; set; }

    public bool Selecionado { get; set; }

    [NotMapped]
    public string EnderecoCompleto => $"{Logradouro}, {Numero} {Complemento}, {Bairro}, {Cidade}, {Estado}, CEP {CEP}";
}

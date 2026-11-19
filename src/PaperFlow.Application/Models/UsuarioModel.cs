using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace PaperFlow.Models;

[Table("Usuario")]
public class UsuarioModel
{
    [Key]
    public int IdUsuario { get; set; }

    [Required(ErrorMessage = "Informe o nome.")]
    [MaxLength(255, ErrorMessage = "O nome deve ter no máximo 255 caracteres.")]
    public string Nome { get; set; }

    [Required]
    [MaxLength(128, ErrorMessage = "O e-mail deve ter no máximo 128 caracteres.")]
    public string Email { get; set; }

    [JsonIgnore]
    [MaxLength(128, ErrorMessage = "A senha deve ter no máximo 128 caracteres.")]
    public string Senha { get; set; }

    [ReadOnly(true)]
    public DateTime? DataCadastro { get; }
}

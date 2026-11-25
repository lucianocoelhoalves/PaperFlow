using PaperFlow.Models;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class JobAgendadoValidatorTests
{
    private readonly JobAgendadoValidator _validator = new();

    private static JobAgendadoModel CriarJob()
    {
        return new JobAgendadoModel
        {
            Nome = "Job Teste",
            Email = "job@teste.com",
            Tipo = JobAgendadoTipo.MovimentoPedidos,
            Frequencia = JobAgendadoFrequencia.Diaria,
            HoraDiaria = new TimeSpan(8, 0, 0),
            DiasSemana = "12345",
            IntervaloMinutos = null,
            Ativo = true,
            EnviarSemMovimentacao = true
        };
    }

    [Fact]
    public void Validate_JobValido_NaoDeveRetornarErros()
    {
        var erros = _validator.Validate(CriarJob(), inclusao: true);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Validate_NomeAusente_DeveUsarMensagemCanonica(string? nome)
    {
        var job = CriarJob();
        job.Nome = nome!;

        var erros = _validator.Validate(job, inclusao: true);

        Assert.Equal(new[] { "Informe o nome do job." }, erros[nameof(JobAgendadoModel.Nome)]);
    }

    [Fact]
    public void Validate_NomeCom128CaracteresAposTrim_NaoDeveRetornarErros()
    {
        var job = CriarJob();
        job.Nome = $" {new string('A', 128)} ";

        var erros = _validator.Validate(job, inclusao: true);

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void Validate_NomeCom129CaracteresAposTrim_DeveUsarMensagemCanonica()
    {
        var job = CriarJob();
        job.Nome = $" {new string('A', 129)} ";

        var erros = _validator.Validate(job, inclusao: true);

        Assert.Equal(
            new[] { "O nome deve ter no máximo 128 caracteres." },
            erros[nameof(JobAgendadoModel.Nome)]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Validate_EmailAusente_DeveUsarMensagemCanonica(string? email)
    {
        var job = CriarJob();
        job.Email = email!;

        var erros = _validator.Validate(job, inclusao: true);

        Assert.Equal(new[] { "Informe o e-mail de destino." }, erros[nameof(JobAgendadoModel.Email)]);
    }

    [Theory]
    [InlineData("destino@teste")]
    [InlineData("destino teste@teste.com")]
    [InlineData("@teste.com")]
    public void Validate_EmailComFormatoInvalido_DeveUsarMensagemCanonica(string email)
    {
        var job = CriarJob();
        job.Email = email;

        var erros = _validator.Validate(job, inclusao: true);

        Assert.Equal(new[] { "Informe um e-mail válido." }, erros[nameof(JobAgendadoModel.Email)]);
    }

    [Fact]
    public void Validate_EmailCom129Caracteres_DeveUsarMensagemCanonica()
    {
        var job = CriarJob();
        job.Email = new string('A', 129);

        var erros = _validator.Validate(job, inclusao: true);

        Assert.Equal(
            new[]
            {
                "O e-mail deve ter no máximo 128 caracteres.",
                "Informe um e-mail válido."
            },
            erros[nameof(JobAgendadoModel.Email)]);
    }

    [Fact]
    public void Validate_TipoInvalido_DeveUsarMensagemCanonica()
    {
        var job = CriarJob();
        job.Tipo = (JobAgendadoTipo)999;

        var erros = _validator.Validate(job, inclusao: true);

        Assert.Equal(new[] { "Tipo de job inválido." }, erros[nameof(JobAgendadoModel.Tipo)]);
    }

    [Fact]
    public void Validate_FrequenciaInvalida_DeveRetornarAntesDasValidacoesCondicionais()
    {
        var job = CriarJob();
        job.Nome = " ";
        job.Email = "invalido";
        job.Frequencia = (JobAgendadoFrequencia)999;
        job.HoraDiaria = TimeSpan.FromHours(25);
        job.DiasSemana = "9";
        job.IntervaloMinutos = 0;

        var erros = _validator.Validate(job, inclusao: true);

        Assert.Equal(3, erros.Count);
        Assert.Equal(new[] { "Frequência inválida." }, erros[nameof(JobAgendadoModel.Frequencia)]);
        Assert.DoesNotContain(nameof(JobAgendadoModel.HoraDiaria), erros.Keys);
        Assert.DoesNotContain(nameof(JobAgendadoModel.DiasSemana), erros.Keys);
        Assert.DoesNotContain(nameof(JobAgendadoModel.IntervaloMinutos), erros.Keys);
    }

    [Fact]
    public void Validate_HoraDiariaForaDoIntervalo_DeveUsarMensagemCanonica()
    {
        var jobNegativo = CriarJob();
        jobNegativo.HoraDiaria = TimeSpan.FromHours(-1);

        var jobAcimaDe24Horas = CriarJob();
        jobAcimaDe24Horas.HoraDiaria = TimeSpan.FromDays(1);

        var errosNegativos = _validator.Validate(jobNegativo, inclusao: true);
        var errosAcima = _validator.Validate(jobAcimaDe24Horas, inclusao: true);

        Assert.Equal(
            new[] { "Informe um horário válido." },
            errosNegativos[nameof(JobAgendadoModel.HoraDiaria)]);
        Assert.Equal(
            new[] { "Informe um horário válido." },
            errosAcima[nameof(JobAgendadoModel.HoraDiaria)]);
    }

    [Fact]
    public void Validate_FrequenciaIntervalo_DeveIgnorarHoraEDiasSemana()
    {
        var job = CriarJob();
        job.Frequencia = JobAgendadoFrequencia.Intervalo;
        job.HoraDiaria = TimeSpan.FromHours(25);
        job.DiasSemana = "9";
        job.IntervaloMinutos = 5;

        var erros = _validator.Validate(job, inclusao: true);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("11")]
    [InlineData("7")]
    [InlineData("A")]
    [InlineData("1A")]
    public void Validate_DiasSemanaInvalidos_DeveUsarMensagemCanonica(string dias)
    {
        var job = CriarJob();
        job.Frequencia = JobAgendadoFrequencia.Semanal;
        job.DiasSemana = dias;

        var erros = _validator.Validate(job, inclusao: true);

        Assert.Equal(
            new[] { "Selecione ao menos um dia da semana." },
            erros[nameof(JobAgendadoModel.DiasSemana)]);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(1440, false)]
    [InlineData(1441, true)]
    public void Validate_IntervaloMinutos_DeveAceitarSomenteDeCincoA1440(int? intervalo, bool deveFalhar)
    {
        var job = CriarJob();
        job.Frequencia = JobAgendadoFrequencia.Intervalo;
        job.IntervaloMinutos = intervalo;

        var erros = _validator.Validate(job, inclusao: true);

        Assert.Equal(deveFalhar, erros.HasErrors);
        if (deveFalhar)
        {
            Assert.Equal(
                new[] { "Informe um intervalo entre 5 e 1440 minutos." },
                erros[nameof(JobAgendadoModel.IntervaloMinutos)]);
        }
    }

    [Fact]
    public void Validate_FrequenciaDiaria_DeveIgnorarIntervaloMinutos()
    {
        var job = CriarJob();
        job.IntervaloMinutos = 0;

        var erros = _validator.Validate(job, inclusao: true);

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void Validate_InclusaoFalse_DeveIgnorarParametroEUsarMesmasRegras()
    {
        var job = CriarJob();
        job.Nome = " ";

        var errosInclusao = _validator.Validate(job, inclusao: true);
        var errosAlteracao = _validator.Validate(job, inclusao: false);

        Assert.Equal(errosInclusao.ToDictionary(), errosAlteracao.ToDictionary());
    }
}

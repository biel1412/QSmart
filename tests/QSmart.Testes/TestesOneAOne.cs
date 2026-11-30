using QSmart.Core.Coordenacao;
namespace QSmart.Testes;

/// <summary>Ciclos e faixas do One a One.</summary>
public static class TestesOneAOne
{
    static DateOnly D(int a, int m, int d) => new(a, m, d);
    static PessoaOO P(string tipo, DateOnly? entrada, params DateOnly[] registros)
    {
        var p = new PessoaOO { Nome = "Beltrano", Tipo = tipo, Entrada = entrada };
        foreach (var r in registros) p.Registros.Add(new RegistroOO { Data = r });
        return p;
    }

    [Teste("Novo tem 1:1 a cada 30 dias; antigo a cada 90")]
    public static void Ciclos()
    {
        var hoje = D(2026, 11, 30);
        Confere.Igual(30, OneAOne.Ciclo(P("Novo", D(2026, 11, 1)), hoje), "ciclo do novo");
        Confere.Igual(90, OneAOne.Ciclo(P("Antigo", null), hoje), "ciclo do antigo");
    }

    [Teste("Novo vira antigo 90 dias depois de entrar")]
    public static void NovoViraAntigo()
    {
        var p = P("Novo", D(2026, 1, 1));
        Confere.Verdade(OneAOne.EhNovo(p, D(2026, 3, 31)), "ainda deveria ser novo no dia 89");
        Confere.Verdade(!OneAOne.EhNovo(p, D(2026, 4, 1)), "deveria virar antigo no dia 90");
    }

    [Teste("Novo com último 1:1 há 35 dias: atrasado")]
    public static void Atrasado()
    {
        var hoje = D(2026, 11, 30);
        var p = P("Novo", D(2026, 10, 1), hoje.AddDays(-35));
        Confere.Igual(FaixaOO.Atrasado, OneAOne.Faixa(p, hoje), "faixa");
        Confere.Igual<int?>(-5, OneAOne.Faltam(p, hoje), "dias");
    }

    [Teste("Faltando 14 dias ou menos: chegando; mais que isso: em dia")]
    public static void ChegandoEmDia()
    {
        var hoje = D(2026, 11, 30);
        Confere.Igual(FaixaOO.Chegando, OneAOne.Faixa(P("Antigo", null, hoje.AddDays(-80)), hoje), "faltando 10 dias");
        Confere.Igual(FaixaOO.EmDia, OneAOne.Faixa(P("Antigo", null, hoje.AddDays(-30)), hoje), "faltando 60 dias");
    }

    [Teste("Sem nenhum 1:1 registrado nem entrada: atrasado")]
    public static void NuncaTeve()
    {
        Confere.Igual(FaixaOO.Atrasado, OneAOne.Faixa(P("Antigo", null), D(2026, 11, 30)), "faixa");
    }

    [Teste("Mudou de liderança: pede 1:1 em até 30 dias")]
    public static void MudancaDeLideranca()
    {
        var hoje = D(2026, 11, 30);
        var p = P("Antigo", null, hoje.AddDays(-10));
        p.MudouEm = hoje.AddDays(-2);
        Confere.Igual<DateOnly?>(hoje.AddDays(28), OneAOne.Proximo(p, hoje), "próximo 1:1");
    }
}

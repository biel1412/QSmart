using QSmart.Core.Coordenacao;
namespace QSmart.Testes;

/// <summary>Regras de férias da CLT (art. 130, 134 e 143).</summary>
public static class TestesFerias
{
    static ColabFer Pessoa(DateOnly adm, params (DateOnly ini, int dias, bool vende)[] ps)
    {
        var c = new ColabFer { Nome = "Fulana de Tal", Admissao = adm };
        foreach (var (ini, dias, vende) in ps) c.F.Periodos.Add(new PeriodoFer { Inicio = ini, Pedido = ini, Dias = dias, Vende = vende });
        return c;
    }
    static DateOnly D(int a, int m, int d) => new(a, m, d);

    [Teste("Ciclo: 12 meses para adquirir e mais 12 para tirar")]
    public static void Ciclo()
    {
        var c = FeriasClt.CicloN(D(2025, 3, 10), 0);
        Confere.Igual(D(2025, 3, 10), c.AquisIni, "início do período aquisitivo");
        Confere.Igual(D(2026, 3, 9), c.AquisFim, "fim do período aquisitivo");
        Confere.Igual(D(2026, 3, 10), c.Libera, "férias liberadas");
        Confere.Igual(D(2027, 3, 9), c.Limite, "limite para tirar");
    }

    [Teste("Antes de 12 meses de empresa, as férias ainda não estão liberadas")]
    public static void AntesDeLiberar()
    {
        Confere.Igual<Ciclo?>(null, FeriasClt.CicloDe(D(2025, 3, 10), D(2026, 2, 1)), "ciclo de quem pede antes de liberar");
        var av = FeriasClt.Validar(Pessoa(D(2025, 3, 10), (D(2026, 2, 2), 30, false)), D(2026, 1, 5));
        Confere.Verdade(av.Any(a => a.Erro && a.Texto.Contains("antes de liberar")), "deveria avisar que começa antes de liberar");
    }

    [Teste("Sem férias marcadas e a 30 dias do prazo: situação urgente")]
    public static void Urgente()
    {
        var s = FeriasClt.Situacao(Pessoa(D(2024, 3, 10)), D(2026, 1, 10));
        Confere.Igual(NivelFer.Urgente, s.Nivel, "nível");
        Confere.Igual(30, s.Faltam, "dias que faltam marcar");
    }

    [Teste("Prazo para começar já passou: férias estouradas")]
    public static void Estourado()
    {
        var s = FeriasClt.Situacao(Pessoa(D(2024, 3, 10)), D(2026, 3, 1));
        Confere.Igual(NivelFer.Estourado, s.Nivel, "nível");
    }

    [Teste("30 dias marcados dentro do ciclo: completo e sem erros")]
    public static void Completo()
    {
        var p = Pessoa(D(2024, 3, 10), (D(2025, 6, 2), 30, false));
        Confere.Igual(NivelFer.Completo, FeriasClt.Situacao(p, D(2025, 5, 1)).Nivel, "nível");
        Confere.Verdade(!FeriasClt.Validar(p, D(2025, 5, 1)).Any(a => a.Erro), "não deveria ter erro");
    }

    [Teste("Venda de 10 dias conta para fechar os 30")]
    public static void Venda()
    {
        var p = Pessoa(D(2024, 3, 10), (D(2025, 6, 2), 20, true));
        var s = FeriasClt.Situacao(p, D(2025, 5, 1));
        Confere.Igual(10, s.Vendidos, "dias vendidos");
        Confere.Igual(NivelFer.Completo, s.Nivel, "nível");
    }

    [Teste("Dividindo, um período precisa ter 14 dias ou mais")]
    public static void Divisao14()
    {
        var p = Pessoa(D(2024, 3, 10), (D(2025, 6, 2), 10, false), (D(2025, 9, 1), 10, false), (D(2025, 11, 3), 10, false));
        Confere.Verdade(FeriasClt.Validar(p, D(2025, 5, 1)).Any(a => a.Erro && a.Texto.Contains("14 dias")), "deveria exigir um período de 14+");
    }

    [Teste("Nenhum período pode ter menos de 5 dias")]
    public static void Minimo5()
    {
        var p = Pessoa(D(2024, 3, 10), (D(2025, 6, 2), 26, false), (D(2025, 9, 1), 4, false));
        Confere.Verdade(FeriasClt.Validar(p, D(2025, 5, 1)).Any(a => a.Erro && a.Texto.Contains("mínimo 5")), "deveria barrar período de 4 dias");
    }

    [Teste("No máximo 3 períodos por ciclo")]
    public static void Max3()
    {
        var p = Pessoa(D(2024, 3, 10), (D(2025, 4, 1), 14, false), (D(2025, 6, 2), 5, false), (D(2025, 8, 4), 5, false), (D(2025, 10, 6), 6, false));
        Confere.Verdade(FeriasClt.Validar(p, D(2025, 3, 20)).Any(a => a.Erro && a.Texto.Contains("no máximo 3")), "deveria barrar o 4º período");
    }

    [Teste("Períodos sobrepostos são recusados")]
    public static void Sobreposicao()
    {
        var p = Pessoa(D(2024, 3, 10), (D(2025, 6, 2), 15, false), (D(2025, 6, 10), 15, false));
        Confere.Verdade(FeriasClt.Validar(p, D(2025, 5, 1)).Any(a => a.Erro && a.Texto.Contains("sobrepõem")), "deveria acusar sobreposição");
    }

    [Teste("Começar na sexta, sábado ou domingo gera aviso (art. 134 §3º)")]
    public static void InicioAntesDoDescanso()
    {
        var p = Pessoa(D(2024, 3, 10), (D(2025, 6, 6), 30, false)); // 06/06/2025 é sexta-feira
        Confere.Verdade(FeriasClt.Validar(p, D(2025, 5, 1)).Any(a => !a.Erro && a.Texto.Contains("descanso semanal")), "deveria avisar sobre a sexta-feira");
    }

    [Teste("Terminar depois do limite: aviso de férias pagas em dobro")]
    public static void DepoisDoLimite()
    {
        var p = Pessoa(D(2024, 3, 10), (D(2026, 3, 1), 30, false));
        Confere.Verdade(FeriasClt.Validar(p, D(2026, 1, 5)).Any(a => a.Erro && a.Texto.Contains("dobro")), "deveria avisar sobre pagamento em dobro");
    }
}

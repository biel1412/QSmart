using QSmart.Core;
using QSmart.Core.Planilhas;
namespace QSmart.Testes;

/// <summary>Leitura da planilha de inspeção e cálculos da Evolução.</summary>
public static class TestesEvolucao
{
    static readonly string[] Cols = { "INSPETOR", "INTERNO OU EXTERNO", "TIPO DE AUTORIZACAO", "TIPO DE ERRO" };

    // aba de um inspetor: (origem, tipo, erro) por linha; "Sem erro" = avaliação sem desvio
    static Folha Aba(string nome, params (string origem, string aut, string erro)[] linhas) => new()
    {
        Nome = nome,
        Colunas = Cols.ToList(),
        Linhas = linhas.Select(l => new[] { Celula.DeTexto(nome), Celula.DeTexto(l.origem), Celula.DeTexto(l.aut), Celula.DeTexto(l.erro) }).ToList(),
    };

    static ResultadoInspecao Exemplo()
    {
        var ana = Aba("ana.silva",
            ("Interno", "FONTE DE RENDA", "Valor divergente"), ("Interno", "FONTE DE RENDA", "Documento ilegível"),
            ("Externo", "PESSOA", "Sem assinatura"), ("Interno", "FONTE DE RENDA", "Sem erro"),
            ("Interno", "PESSOA", "Sem erro"), ("Chamados", "BEM NOVO", "Nota ausente"));
        var bia = Aba("bia.souza",
            ("Interno", "PESSOA", "Sem erro"), ("Interno", "PESSOA", "Sem erro"), ("Interno", "FONTE DE RENDA", "Sem erro"),
            ("Externo", "FONTE DE RENDA", "Valor divergente"));
        var copia = Aba("ana.silva (2)",
            ("Interno", "FONTE DE RENDA", "Valor divergente"), ("Interno", "FONTE DE RENDA", "Documento ilegível"),
            ("Externo", "PESSOA", "Sem assinatura"), ("Interno", "FONTE DE RENDA", "Sem erro"),
            ("Interno", "PESSOA", "Sem erro"), ("Chamados", "BEM NOVO", "Nota ausente"));
        copia.Linhas = copia.Linhas.Select(l => new[] { Celula.DeTexto("ana.silva"), l[1], l[2], l[3] }).ToArray().ToList();
        ana.Linhas = ana.Linhas.Select(l => new[] { Celula.DeTexto("ana.silva"), l[1], l[2], l[3] }).ToList();
        return Inspecao.AnalisarEvolucao(new List<Folha> { ana, bia, copia }, "teste.xlsx");
    }

    [Teste("Conta avaliações e desvios (\"Sem erro\" não é desvio)")]
    public static void Totais()
    {
        var r = Exemplo();
        Confere.Igual(10L, r.Avaliacoes, "avaliações");
        Confere.Igual(5L, r.Desvios, "desvios");
    }

    [Teste("Aba copiada não conta em dobro")]
    public static void CopiaIgnorada()
    {
        var r = Exemplo();
        Confere.Igual(2, r.Abas.Count, "abas válidas");
        Confere.Verdade(r.Ignoradas.Any(x => x.dup == "ana.silva (2)"), "a cópia deveria ser ignorada");
    }

    [Teste("Separa os desvios por origem")]
    public static void PorOrigem()
    {
        var r = Exemplo();
        Confere.Igual(2L, r.Q("Interno"), "internos");
        Confere.Igual(2L, r.Q("Externo"), "externos");
        Confere.Igual(1L, r.Q("Chamados"), "chamados");
    }

    [Teste("Central de análise: taxa por inspetor e tipo crítico")]
    public static void Central()
    {
        var a = EvolucaoAnalise.Montar(Exemplo(), null);
        var ana = a.Inspetores.First(i => i.Nome == "ana.silva");
        Confere.Perto(66.67, ana.Taxa, 0.01, "taxa da ana (4 de 6)");
        Confere.Igual("Fonte de Renda", a.TipoCritico?.nome, "tipo crítico");
        Confere.Igual(3L, a.TipoCritico?.n ?? 0, "desvios do tipo crítico");
        Confere.Perto(50.0, a.TaxaTime, 0.01, "taxa geral (5 de 10)");
    }

    [Teste("Filtro por origem recalcula tudo")]
    public static void FiltroOrigem()
    {
        var a = EvolucaoAnalise.Montar(Exemplo(), "Externo");
        Confere.Igual(2L, a.Desvios, "desvios externos");
        Confere.Igual(1L, a.Inspetores.First(i => i.Nome == "bia.souza").Desv, "externos da bia");
    }

    [Teste("Faixas da taxa: até 3% ok, até 10% atenção, acima crítico")]
    public static void Faixas()
    {
        Confere.Igual("ok", EvolucaoAnalise.Nivel(3.0), "3,0%");
        Confere.Igual("atencao", EvolucaoAnalise.Nivel(10.0), "10,0%");
        Confere.Igual("critico", EvolucaoAnalise.Nivel(10.1), "10,1%");
    }

    [Teste("Diagnóstico trata o inspetor como quem reforça com os times")]
    public static void Diagnostico()
    {
        var a = EvolucaoAnalise.Montar(Exemplo(), null);
        var d = a.Diagnostico(a.Inspetores.First(i => i.Nome == "ana.silva"), a.Tipos);
        Confere.Verdade(d.Contains("Nas avaliações de ana.silva"), "deveria falar das avaliações do inspetor");
        Confere.Verdade(d.Contains("reforçar com os times"), "a sugestão deveria ser reforçar com os times");
    }
}

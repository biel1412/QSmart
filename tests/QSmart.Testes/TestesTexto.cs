using QSmart.Core;
namespace QSmart.Testes;

/// <summary>Exclusões identificadas e formatação de números.</summary>
public static class TestesTexto
{
    static HashSet<string> Termos(params string[] t) => t.Select(Exclusoes.NormTermo).ToHashSet();

    [Teste("Exclusão: acha a palavra inteira, com ou sem acento")]
    public static void ExclusaoPalavraInteira()
    {
        var termos = Termos("exclusão", "exc");
        Confere.Verdade(Exclusoes.TemExclusao(Exclusoes.NormTermo("Exclusao: cliente pediu") + " ", termos) ||
                        Exclusoes.TemExclusao(Texto.SemAcento("EXCLUSÃO: cliente pediu").ToUpperInvariant(), termos), "deveria achar EXCLUSÃO");
        Confere.Verdade(Exclusoes.TemExclusao("ITEM EXC. NA FILA", termos), "deveria achar EXC.");
    }

    [Teste("Exclusão: não confunde com palavras parecidas")]
    public static void ExclusaoSemFalsoPositivo()
    {
        var termos = Termos("exc");
        Confere.Verdade(!Exclusoes.TemExclusao("EXCEPTION NO SISTEMA", termos), "EXCEPTION não é exclusão");
        Confere.Verdade(!Exclusoes.TemExclusao("VALOR EXCEDE O LIMITE", termos), "EXCEDE não é exclusão");
    }

    [Teste("Números: milhar com ponto e decimal com vírgula")]
    public static void Numeros()
    {
        Confere.Igual("6.002", Texto.Fmt(6002), "milhar");
        Confere.Igual("3,0", Texto.Fv(3.0), "decimal");
    }

    [Teste("Nome dos tipos de autorização fica legível")]
    public static void NomeSegmento()
    {
        Confere.Igual("Fonte de Renda", Texto.NomeSegmento("FONTE DE RENDA"), "segmento");
    }
}

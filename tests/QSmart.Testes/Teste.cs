namespace QSmart.Testes;

/// <summary>Mini-executor de testes, sem dependências: cada teste é um método estático marcado com [Teste].</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TesteAttribute(string descricao) : Attribute
{
    public string Descricao { get; } = descricao;
}

public sealed class FalhaTeste(string msg) : Exception(msg);

public static class Confere
{
    public static void Igual<T>(T esperado, T obtido, string oque = "")
    {
        if (!EqualityComparer<T>.Default.Equals(esperado, obtido))
            throw new FalhaTeste($"{(oque == "" ? "" : oque + ": ")}esperado «{esperado}», veio «{obtido}»");
    }
    public static void Verdade(bool cond, string oque)
    {
        if (!cond) throw new FalhaTeste(oque);
    }
    public static void Perto(double esperado, double obtido, double tol, string oque = "")
    {
        if (Math.Abs(esperado - obtido) > tol)
            throw new FalhaTeste($"{(oque == "" ? "" : oque + ": ")}esperado ≈{esperado}, veio {obtido}");
    }
}

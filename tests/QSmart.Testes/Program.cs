using System.Reflection;
using QSmart.Testes;

// Procura todos os métodos [Teste] deste projeto, roda um por um e mostra o resultado.
var testes = typeof(Confere).Assembly.GetTypes()
    .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
    .Select(m => (m, a: m.GetCustomAttribute<TesteAttribute>()))
    .Where(x => x.a != null)
    .OrderBy(x => x.m.DeclaringType!.Name).ThenBy(x => x.m.MetadataToken)
    .ToList();

int ok = 0, falhas = 0;
string? grupo = null;
foreach (var (m, a) in testes)
{
    if (grupo != m.DeclaringType!.Name) { grupo = m.DeclaringType.Name; Console.WriteLine($"\n{grupo}"); }
    try
    {
        var r = m.Invoke(null, null);
        if (r is Task t) t.GetAwaiter().GetResult();
        ok++;
        Console.WriteLine($"  ✔ {a!.Descricao}");
    }
    catch (Exception e)
    {
        falhas++;
        var erro = e is TargetInvocationException { InnerException: { } i } ? i : e;
        Console.WriteLine($"  ✘ {a!.Descricao}\n      {erro.Message}");
    }
}
Console.WriteLine($"\n{ok} passaram, {falhas} falharam, {testes.Count} no total.");
return falhas == 0 ? 0 : 1;

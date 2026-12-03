using System.Globalization;
using System.Text.Json.Nodes;

namespace QSmart.UI.Servicos;

/// <summary>Um arquivo do Pacote Smart guardado na conta (lista "Meus arquivos").</summary>
public sealed record ArquivoConta(string Id, string Nome, long Bytes, DateTime AtualizadoEm, DateTime ExpiraEm)
{
    public int DiasRestantes => Math.Max(0, (int)Math.Ceiling((ExpiraEm - DateTime.UtcNow).TotalDays));
}

/// <summary>
/// Liga um editor do Pacote Smart (Write, Math, Screen) à conta: salva sozinho um instante depois de cada edição,
/// lembra qual arquivo está aberto e mostra o status. O arquivo fica 30 dias depois da última edição.
/// </summary>
public sealed class ArquivoNaConta
{
    public const int Dias = 30;
    readonly Estado _e;
    readonly string _app, _chaveLocal;
    readonly Func<Task<string>> _conteudo;
    readonly Func<string> _nome;
    readonly Func<Task> _mudou;
    CancellationTokenSource? _espera;
    bool _pendente;

    public ArquivoNaConta(Estado e, string app, Func<Task<string>> conteudo, Func<string> nome, Func<Task> mudou)
    {
        _e = e; _app = app; _conteudo = conteudo; _nome = nome; _mudou = mudou;
        _chaveLocal = $"qsmart_{app}_conta";
    }

    public string? Id { get; private set; }
    public bool Salvando { get; private set; }
    public DateTime? SalvoEm { get; private set; }
    public string Erro { get; private set; } = "";
    /// <summary>Tem edição que ainda não chegou à conta.</summary>
    public bool Pendente => _pendente || Salvando || Erro != "";

    public string Status =>
        _e.Conta.Visao ? "modo visualização · nada é salvo"
        : Salvando ? "salvando na sua conta…"
        : Erro != "" ? "não foi salvo na conta: " + Erro
        : SalvoEm is { } s ? $"salvo na sua conta às {s.ToLocalTime():HH:mm} · fica {Dias} dias depois da última edição"
        : "";

    /// <summary>Arquivo novo (em branco ou aberto do computador): o próximo salvamento cria outro na conta.</summary>
    public async Task Novo()
    {
        _espera?.Cancel(); _pendente = false;
        Id = null; SalvoEm = null; Erro = "";
        await _e.Nav.LsDel(_chaveLocal);
    }

    /// <summary>Passa a trabalhar num arquivo que já está na conta.</summary>
    public async Task Usar(string id, DateTime? salvoEm = null)
    {
        _espera?.Cancel(); _pendente = false;
        Id = id; SalvoEm = salvoEm; Erro = "";
        await _e.Nav.LsSet(_chaveLocal, id);
    }

    /// <summary>Id guardado no navegador (para "Recuperar" continuar no mesmo arquivo da conta).</summary>
    public async Task<string?> Lembrado() { var v = await _e.Nav.LsGet(_chaveLocal); return string.IsNullOrEmpty(v) ? null : v; }

    /// <summary>Chamado a cada edição: salva 2,5 s depois da última.</summary>
    public void Agendar()
    {
        if (_e.Conta.Visao || !_e.Conta.Logado) return;
        _pendente = true;
        _espera?.Cancel();
        var cts = _espera = new CancellationTokenSource();
        _ = Task.Delay(2500, cts.Token).ContinueWith(async t => { if (!t.IsCanceled) await Salvar(); }, TaskScheduler.Default).Unwrap();
    }

    public async Task Salvar()
    {
        if (_e.Conta.Visao || !_e.Conta.Logado || Salvando) return;
        _espera?.Cancel();
        _pendente = false; Salvando = true; await _mudou();
        try
        {
            var corpo = new JsonObject { ["app"] = _app, ["nome"] = _nome(), ["conteudo"] = await _conteudo() };
            if (Id != null) corpo["id"] = Id;
            var r = await _e.Conta.Chamar("POST", "pk/arquivo", corpo);
            if (r.Ok && r.Json?["id"]?.GetValue<string>() is { } id)
            {
                if (id != Id) { Id = id; await _e.Nav.LsSet(_chaveLocal, id); }
                SalvoEm = DateTime.UtcNow; Erro = "";
            }
            else Erro = r.Erro == "" ? "sem conexão com o servidor" : r.Erro;
        }
        catch (Exception ex) { Erro = ex.Message; }
        finally { Salvando = false; await _mudou(); }
    }

    /// <summary>Ao sair da tela: manda o que ainda estava esperando.</summary>
    public async Task SalvarSePendente() { if (_pendente) await Salvar(); }

    // ---------- lista "Meus arquivos" ----------

    static DateTime Data(JsonNode? n) => DateTime.TryParse(n?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.UtcNow;

    public static async Task<(List<ArquivoConta> lista, string erro)> Lista(Estado e, string app)
    {
        var r = await e.Conta.Chamar("GET", "pk/arquivos?app=" + app);
        if (!r.Ok) return (new(), r.Erro == "" ? "Não consegui abrir a lista." : r.Erro);
        var l = new List<ArquivoConta>();
        foreach (var x in r.Json?["arquivos"]?.AsArray() ?? new JsonArray())
            l.Add(new(x!["id"]!.GetValue<string>(), x["nome"]?.GetValue<string>() ?? "", x["bytes"]?.GetValue<long>() ?? 0, Data(x["atualizadoEm"]), Data(x["expiraEm"])));
        return (l, "");
    }

    public static async Task<(string nome, string conteudo, DateTime atualizado)?> Abrir(Estado e, string id)
    {
        var r = await e.Conta.Chamar("GET", "pk/arquivo?id=" + Uri.EscapeDataString(id));
        if (!r.Ok || r.Json is null) return null;
        return (r.Json["nome"]?.GetValue<string>() ?? "", r.Json["conteudo"]?.GetValue<string>() ?? "", Data(r.Json["atualizadoEm"]));
    }

    public static Task<RespostaApi> Apagar(Estado e, string id) => e.Conta.Chamar("DELETE", "pk/arquivo?id=" + Uri.EscapeDataString(id));

    /// <summary>?arquivo=… no endereço (vem do aviso do sininho).</summary>
    public static string? IdDoEndereco(string uri)
    {
        var q = new Uri(uri).Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).FirstOrDefault(p => p[0] == "arquivo");
        return q is { Length: 2 } ? Uri.UnescapeDataString(q[1]) : null;
    }
}

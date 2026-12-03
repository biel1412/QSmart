using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.JSInterop;
using QSmart.UI.Servicos;

namespace QSmart.UI.Talent;

/// <summary>
/// Onde o Smart Talent guarda as coisas.
/// Dados (colaboradores, abas, painéis, slides, fluxogramas e imagens) ficam no servidor do QSmart, cifrados e só do dono.
/// Preferências de tela (cor, fundo, movimento, aba e modelo abertos) ficam no navegador, porque não são dados pessoais.
/// As gravações esperam um instante (agrupam várias edições seguidas) antes de ir ao servidor.
/// </summary>
public sealed class ArmazenamentoService(IJSRuntime js, Estado e) : IAsyncDisposable
{
    private const string ChaveColaboradores = "insimatch.colaboradores";
    private const int EsperaMs = 700;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    /// <summary>JSON legível para exportar/importar a configuração de um cliente.</summary>
    public static readonly JsonSerializerOptions JsonExportacao = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private Dictionary<string, string>? _docs;
    private Task? _carga;
    private readonly Dictionary<string, string> _pendentes = new();
    private CancellationTokenSource? _espera;

    /// <summary>Avisa a tela quando uma gravação falha (sem internet, sessão vencida, item grande demais…).</summary>
    public event Action<string>? FalhaAoSalvar;
    /// <summary>Muda quando começa ou termina uma gravação (para a tela mostrar "salvando…").</summary>
    public event Action? EstadoMudou;
    public bool Salvando => _pendentes.Count > 0;

    // ---------- leitura (uma vez só, tudo de uma vez) ----------

    private Task Garantir() => _carga ??= Carregar();

    private async Task Carregar()
    {
        var r = await e.Conta.Chamar("GET", "talent");
        if (!r.Ok)
        {
            _carga = null;
            throw new InvalidOperationException(r.Erro == "" ? "Não foi possível abrir os seus dados do Smart Talent." : r.Erro);
        }
        var docs = new Dictionary<string, string>();
        if (r.Json?["docs"] is JsonObject o)
            foreach (var (k, v) in o)
                if (v is not null) docs[k] = v.GetValue<string>();
        _docs = docs;
    }

    /// <summary>Recarrega do servidor (por exemplo, depois de trocar de conta).</summary>
    public void Esquecer() { _docs = null; _carga = null; }

    public async Task<List<Colaborador>> CarregarColaboradoresAsync() => await CarregarAsync<List<Colaborador>>(ChaveColaboradores) ?? new();

    public Task SalvarColaboradoresAsync(List<Colaborador> lista) => SalvarAsync(ChaveColaboradores, lista);

    public async Task<T?> CarregarAsync<T>(string chave)
    {
        await Garantir();
        if (_docs is null || !_docs.TryGetValue(chave, out var txt) || string.IsNullOrWhiteSpace(txt)) return default;
        try { return JsonSerializer.Deserialize<T>(txt, Json); }
        catch { return default; }
    }

    // ---------- gravação ----------

    public Task SalvarAsync<T>(string chave, T valor)
    {
        var txt = JsonSerializer.Serialize(valor, Json);
        if (_docs is not null) _docs[chave] = txt;
        _pendentes[chave] = txt;
        EstadoMudou?.Invoke();
        _espera?.Cancel();
        _espera = new CancellationTokenSource();
        var tk = _espera.Token;
        _ = Task.Delay(EsperaMs, tk).ContinueWith(t => { if (!t.IsCanceled) _ = Enviar(); }, TaskScheduler.Default);
        return Task.CompletedTask;
    }

    /// <summary>Manda já o que está esperando (ao sair da tela, por exemplo).</summary>
    public async Task Enviar()
    {
        if (_pendentes.Count == 0) return;
        var lote = _pendentes.ToList();
        _pendentes.Clear();
        foreach (var (k, v) in lote)
        {
            var r = await e.Conta.Chamar("POST", "talent", new JsonObject { ["chave"] = k, ["dados"] = v });
            if (!r.Ok)
            {
                if (r.Status != 403) _pendentes.TryAdd(k, v);   // 403 = modo "ver como": nada é salvo
                FalhaAoSalvar?.Invoke(r.Erro == "" ? "Não foi possível salvar agora." : r.Erro);
                break;
            }
        }
        EstadoMudou?.Invoke();
    }

    public async Task RemoverAsync(string chave)
    {
        _docs?.Remove(chave);
        _pendentes.Remove(chave);
        await e.Conta.Chamar("DELETE", "talent?chave=" + Uri.EscapeDataString(chave));
    }

    // ---------- imagens dos slides ----------

    public async Task ImgSalvar(string id, string dataUrl)
    {
        // imagem grande demais (PNG de tela inteira, por exemplo): vira JPEG menor só para guardar
        for (var max = 1600; dataUrl.Length > 1_100_000 && max >= 800; max -= 400)
        {
            try { dataUrl = await js.InvokeAsync<string>("insimatch.reduzir", dataUrl, max); } catch { break; }
        }
        var r = await e.Conta.Chamar("POST", "talent/img", new JsonObject { ["id"] = id, ["dados"] = dataUrl });
        if (!r.Ok) FalhaAoSalvar?.Invoke(r.Erro == "" ? "Não foi possível salvar a imagem." : r.Erro);
    }

    public async Task<Dictionary<string, string>> ImgLer(IEnumerable<string> ids)
    {
        var saida = new Dictionary<string, string>();
        foreach (var bloco in ids.Distinct().Chunk(20))
        {
            var r = await e.Conta.Chamar("GET", "talent/img?ids=" + string.Join(",", bloco.Select(Uri.EscapeDataString)));
            if (r.Ok && r.Json?["imgs"] is JsonObject o)
                foreach (var (k, v) in o) if (v is not null) saida[k] = v.GetValue<string>();
        }
        return saida;
    }

    public Task ImgRemover(string id) => e.Conta.Chamar("DELETE", "talent/img?id=" + Uri.EscapeDataString(id));

    // ---------- prazo, cópia completa e restauração ----------

    /// <summary>Quando os painéis serão apagados se ninguém editar (30 dias depois da última edição).</summary>
    public async Task<(DateTime? expira, int dias)> Prazo()
    {
        var r = await e.Conta.Chamar("GET", "talent/prazo");
        var dias = r.Json?["dias"]?.GetValue<int>() ?? 30;
        return (DateTime.TryParse(r.Json?["expiraEm"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d) ? d : null, dias);
    }

    /// <summary>Tudo do Smart Talent (painéis, slides, fluxogramas e imagens) num JSON para guardar no computador.</summary>
    public async Task<string> ExportarTudo()
    {
        await Enviar();
        var r = await e.Conta.Chamar("GET", "talent/tudo");
        if (!r.Ok || r.Json is null) throw new InvalidOperationException(r.Erro == "" ? "Não consegui gerar a cópia." : r.Erro);
        return r.Json.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Volta uma cópia baixada antes (substitui o que tiver o mesmo nome; o resto continua).</summary>
    public async Task<int> RestaurarTudo(string json)
    {
        var j = JsonNode.Parse(json) as JsonObject;
        if (j?["app"]?.GetValue<string>() != "smart-talent" || j["docs"] is not JsonObject docs)
            throw new InvalidOperationException("Este arquivo não é uma cópia do Smart Talent.");
        var n = 0;
        foreach (var (k, v) in docs)
        {
            if (v is null) continue;
            var r = await e.Conta.Chamar("POST", "talent", new JsonObject { ["chave"] = k, ["dados"] = v.GetValue<string>() });
            if (!r.Ok) throw new InvalidOperationException(r.Erro == "" ? "Não consegui restaurar." : r.Erro);
            n++;
        }
        if (j["imgs"] is JsonObject imgs)
            foreach (var (k, v) in imgs)
                if (v is not null) await ImgSalvar(k, v.GetValue<string>());
        Esquecer();
        return n;
    }

    // ---------- chave da IA (Gemini): só neste navegador, no cofre cifrado do QSmart, separada por pessoa ----------

    string ChaveIA => "talent.gemini." + (e.Conta.Perfil?.Usuario ?? "");

    public async Task<ConfigIA> ConfigIA()
    {
        try
        {
            var b = await e.Nav.CofreLer(ChaveIA);
            if (b is { Length: > 0 }) return JsonSerializer.Deserialize<ConfigIA>(Encoding.UTF8.GetString(b), Json) ?? new ConfigIA();
        }
        catch { }
        return new ConfigIA();
    }

    public async Task SalvarConfigIA(ConfigIA c)
    {
        if (string.IsNullOrWhiteSpace(c.Chave)) { await e.Nav.CofreApagar(ChaveIA); return; }
        await e.Nav.CofreGravar(ChaveIA, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c, Json)));
    }

    // ---------- preferências de tela (navegador) ----------

    public async Task<string?> LerTextoAsync(string chave) => await js.InvokeAsync<string?>("insimatch.ler", chave);

    public Task GravarTextoAsync(string chave, string valor) => js.InvokeVoidAsync("insimatch.gravar", chave, valor).AsTask();

    public Task RemoverTextoAsync(string chave) => js.InvokeVoidAsync("insimatch.remover", chave).AsTask();

    public async ValueTask DisposeAsync() { try { await Enviar(); } catch { } }

    // ---------- CSV (separador ";" para abrir direto no Excel em pt-BR) ----------

    private static readonly string[] Cabecalho =
        { "Nome", "Equipe", "Mes", "Volume", "MetaPro", "MetaPremium", "MetaQualidade", "DiasConsiderados", "DesviosInternos", "DesviosExternos", "Parecer" };

    public static string GerarCsv(IEnumerable<Colaborador> lista)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', Cabecalho));
        foreach (var c in lista)
        {
            sb.AppendLine(string.Join(';', new[]
            {
                Esc(c.Nome), Esc(c.Equipe), c.Mes, c.Volume.ToString(), c.MetaPro.ToString("0.##", Cultura.Br), c.MetaPremium.ToString("0.##", Cultura.Br),
                c.MetaQualidade.ToString("0.00##", Cultura.Br), c.DiasConsiderados.ToString(),
                c.DesviosInternos.ToString(), c.DesviosExternos.ToString(), Esc(c.Parecer)
            }));
        }
        return sb.ToString();
    }

    public static string ModeloCsv() =>
        string.Join(';', Cabecalho) + "\n" +
        "Maria Souza;Atendimento;2026-10;3410;150;180;22;1;0;\n" +
        "João Lima;Atendimento;2026-10;4400;220;250;21;2;1;\n";

    public static List<Colaborador> LerCsv(string conteudo)
    {
        var linhas = conteudo.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var resultado = new List<Colaborador>();
        if (linhas.Length == 0) return resultado;

        var sep = linhas[0].Count(ch => ch == ';') >= linhas[0].Count(ch => ch == ',') ? ';' : ',';
        var cab = Dividir(linhas[0].TrimStart('﻿'), sep).Select(Normalizar).ToList();
        int Idx(params string[] nomes) => cab.FindIndex(h => nomes.Contains(h));

        int iNome = Idx("nome", "colaborador"), iEquipe = Idx("equipe", "time", "setor"),
            iMes = Idx("mes", "mesreferencia", "referencia"), iVol = Idx("volume", "volumedomes", "volumerealizado"),
            iPro = Idx("metapro", "pro"), iPrem = Idx("metapremium", "premium"), iMq = Idx("metaqualidade", "metadequalidade"),
            iDias = Idx("diasconsiderados", "diastrabalhados", "dias"),
            iDi = Idx("desviosinternos", "internos"), iDe = Idx("desviosexternos", "externos"),
            iPar = Idx("parecer", "observacao");

        foreach (var linha in linhas.Skip(1))
        {
            var col = Dividir(linha, sep);
            string Get(int i) => i >= 0 && i < col.Count ? col[i].Trim() : "";
            var nome = Get(iNome);
            if (string.IsNullOrWhiteSpace(nome)) continue;

            resultado.Add(new Colaborador
            {
                Nome = nome,
                Equipe = Get(iEquipe),
                Mes = string.IsNullOrWhiteSpace(Get(iMes)) ? DateTime.Today.ToString("yyyy-MM") : Get(iMes),
                Volume = (int)Num(Get(iVol)),
                MetaPro = Num(Get(iPro)),
                MetaPremium = Num(Get(iPrem)),
                MetaQualidade = iMq >= 0 && Num(Get(iMq)) > 0 ? Num(Get(iMq)) : 99.94m,
                DiasConsiderados = (int)Num(Get(iDias)),
                DesviosInternos = (int)Num(Get(iDi)),
                DesviosExternos = (int)Num(Get(iDe)),
                Parecer = Get(iPar)
            });
        }
        return resultado;
    }

    private static string Normalizar(string s)
    {
        var semAcento = new string(s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
        return semAcento.Replace(" ", "").Replace("_", "").Replace("-", "");
    }

    private static decimal Num(string s)
    {
        s = s.Trim();
        if (s.Length == 0) return 0;
        // aceita "97,5", "97.5", "1.320" e "1,320.5"
        if (s.Contains(',') && s.Contains('.'))
            s = s.LastIndexOf(',') > s.LastIndexOf('.') ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        else if (s.Contains(','))
            s = s.Replace(',', '.');
        return decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static string Esc(string s) =>
        s.Contains(';') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    private static List<string> Dividir(string linha, char sep)
    {
        var campos = new List<string>();
        var atual = new StringBuilder();
        var aspas = false;
        for (var i = 0; i < linha.Length; i++)
        {
            var ch = linha[i];
            if (aspas)
            {
                if (ch == '"' && i + 1 < linha.Length && linha[i + 1] == '"') { atual.Append('"'); i++; }
                else if (ch == '"') aspas = false;
                else atual.Append(ch);
            }
            else if (ch == '"') aspas = true;
            else if (ch == sep) { campos.Add(atual.ToString()); atual.Clear(); }
            else atual.Append(ch);
        }
        campos.Add(atual.ToString());
        return campos;
    }
}

using System.Globalization;

namespace QSmart.UI.Talent;

/// <summary>
/// Formatação brasileira (1.234,5 · R$ · dezembro) para o Smart Talent.
/// O QSmart roda em modo "invariante" (sem dados de idiomas), então a cultura pt-BR é montada à mão
/// e só vale enquanto a tela do Smart Talent está aberta: ao sair, volta o padrão do resto do QSmart.
/// </summary>
public static class Cultura
{
    public static readonly CultureInfo Br = Montar();

    static CultureInfo Montar()
    {
        var c = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        var n = c.NumberFormat;
        n.NumberDecimalSeparator = ","; n.NumberGroupSeparator = ".";
        n.CurrencyDecimalSeparator = ","; n.CurrencyGroupSeparator = "."; n.CurrencySymbol = "R$";
        n.CurrencyPositivePattern = 2; n.CurrencyNegativePattern = 9;      // "R$ 1.234,56" e "-R$ 1.234,56"
        n.PercentDecimalSeparator = ","; n.PercentGroupSeparator = ".";
        n.PercentPositivePattern = 1; n.PercentNegativePattern = 1;        // "12,5%"
        var d = c.DateTimeFormat;
        string[] meses = { "janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro", "" };
        string[] curtos = { "jan", "fev", "mar", "abr", "mai", "jun", "jul", "ago", "set", "out", "nov", "dez", "" };
        d.MonthNames = meses; d.MonthGenitiveNames = meses;
        d.AbbreviatedMonthNames = curtos; d.AbbreviatedMonthGenitiveNames = curtos;
        d.DayNames = new[] { "domingo", "segunda-feira", "terça-feira", "quarta-feira", "quinta-feira", "sexta-feira", "sábado" };
        d.AbbreviatedDayNames = new[] { "dom", "seg", "ter", "qua", "qui", "sex", "sáb" };
        d.ShortestDayNames = new[] { "D", "S", "T", "Q", "Q", "S", "S" };
        d.ShortDatePattern = "dd/MM/yyyy"; d.LongDatePattern = "dddd, d 'de' MMMM 'de' yyyy";
        d.ShortTimePattern = "HH:mm"; d.LongTimePattern = "HH:mm:ss";
        d.MonthDayPattern = "d 'de' MMMM"; d.YearMonthPattern = "MMMM 'de' yyyy";
        d.FullDateTimePattern = "dddd, d 'de' MMMM 'de' yyyy HH:mm:ss";
        d.AMDesignator = ""; d.PMDesignator = ""; d.FirstDayOfWeek = DayOfWeek.Sunday;
        return CultureInfo.ReadOnly(c);
    }

    static CultureInfo? _antes, _antesPadrao;
    static int _dentro;

    /// <summary>Liga a formatação brasileira (chamado ao abrir a tela do Smart Talent).</summary>
    public static void Entrar()
    {
        if (_dentro++ > 0) return;
        _antes = CultureInfo.CurrentCulture;
        _antesPadrao = CultureInfo.DefaultThreadCurrentCulture;
        CultureInfo.DefaultThreadCurrentCulture = Br;
        CultureInfo.DefaultThreadCurrentUICulture = Br;
        CultureInfo.CurrentCulture = Br;
        CultureInfo.CurrentUICulture = Br;
    }

    /// <summary>Volta ao padrão do QSmart (ao sair da tela).</summary>
    public static void Sair()
    {
        if (_dentro == 0 || --_dentro > 0) return;
        CultureInfo.DefaultThreadCurrentCulture = _antesPadrao;
        CultureInfo.DefaultThreadCurrentUICulture = _antesPadrao;
        CultureInfo.CurrentCulture = _antes ?? CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = _antes ?? CultureInfo.InvariantCulture;
    }
}

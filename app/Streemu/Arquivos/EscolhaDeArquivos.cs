namespace Streemu.Arquivos;

/// <summary>Um caminho já olhado no disco: é pasta, ou um arquivo deste tamanho. Tamanho nulo (e não é pasta) = não existe ou não deu para ler.</summary>
public sealed record AchadoNoDisco(string Caminho, bool Pasta, long? Tamanho);

/// <summary>Um arquivo escolhido para enviar. O <paramref name="Caminho"/> fica no app; a tela recebe só o <paramref name="Id"/>, o nome e o tamanho.</summary>
public sealed record ArquivoEscolhido(string Id, string Caminho, long Tamanho)
{
    public string Nome => Path.GetFileName(Caminho);
}

/// <summary>O que aconteceu ao acrescentar: quantos entraram e por que os outros ficaram de fora.</summary>
public sealed record ResultadoDaEscolha(int Entraram, int Pastas, int Repetidos, int Excedentes, int Ilegiveis = 0)
{
    public const string FraseDePasta = "Pastas inteiras ainda não vão: compacte a pasta (.zip) e mande o arquivo.";

    /// <summary>Tudo o que ficou de fora, para a tela dizer; nulo se entrou tudo.</summary>
    public string? Aviso
    {
        get
        {
            var frases = new List<string>();
            if (Pastas > 0) frases.Add(FraseDePasta);
            if (Ilegiveis > 0) frases.Add(Ilegiveis == 1 ? "Um arquivo sumiu ou não deu para ler e ficou de fora. Confira se ele ainda existe." : $"{Ilegiveis} arquivos sumiram ou não deram para ler e ficaram de fora. Confira se eles ainda existem.");
            if (Excedentes > 0) frases.Add($"Vão no máximo {EscolhaDeArquivos.MaxArquivos} arquivos por vez: {Excedentes} {(Excedentes == 1 ? "ficou" : "ficaram")} de fora. Mande o resto em outro envio.");
            if (Repetidos > 0) frases.Add(Repetidos == 1 ? "Um arquivo já estava na lista." : $"{Repetidos} arquivos já estavam na lista.");
            return frases.Count == 0 ? null : string.Join(" ", frases);
        }
    }
}

/// <summary>
/// Os arquivos escolhidos para um envio e as regras da escolha (spec 020): no máximo <see cref="MaxArquivos"/>, sem repetir, sem pasta; o que falta para enviar e os textos de
/// tamanho. A tela WinForms (<c>Ui/EnviarArquivoView</c>) e a da casca web usam a mesma. Só o <see cref="Olhar"/> toca o disco.
/// Ex.: <c>var r = escolha.Adicionar(EscolhaDeArquivos.Olhar(caminhos));</c>
/// </summary>
public sealed class EscolhaDeArquivos
{
    public const int MaxArquivos = MensagemArquivo.MaxArquivos;
    readonly List<ArquivoEscolhido> _itens = new();
    int _serie;

    public IReadOnlyList<ArquivoEscolhido> Itens => _itens;

    public static IReadOnlyList<AchadoNoDisco> Olhar(IEnumerable<string> caminhos) => caminhos.Select(OlharUm).ToList();

    static AchadoNoDisco OlharUm(string caminho)
    {
        try
        {
            if (Directory.Exists(caminho)) return new(caminho, true, null);
            var arquivo = new FileInfo(caminho);
            return new(caminho, false, arquivo.Exists ? arquivo.Length : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return new(caminho, false, null); }
    }

    public ResultadoDaEscolha Adicionar(IEnumerable<AchadoNoDisco> achados)
    {
        int entraram = 0, pastas = 0, repetidos = 0, excedentes = 0, ilegiveis = 0;
        foreach (var a in achados)
        {
            if (a.Pasta) { pastas++; continue; }
            if (a.Tamanho is not long tamanho) { ilegiveis++; continue; }
            if (_itens.Any(i => string.Equals(i.Caminho, a.Caminho, StringComparison.OrdinalIgnoreCase))) { repetidos++; continue; }
            if (_itens.Count >= MaxArquivos) { excedentes++; continue; }
            _itens.Add(new($"a{++_serie}", a.Caminho, tamanho));
            entraram++;
        }
        return new(entraram, pastas, repetidos, excedentes, ilegiveis);
    }

    public bool Tirar(string id) => _itens.RemoveAll(i => i.Id == id) > 0;

    public void Limpar() => _itens.Clear();

    /// <summary>
    /// O que falta para o botão apagado funcionar; nulo quando já dá para enviar. Antes ele ficava cinza sem dizer por quê (achado de 2026-11-24).
    /// Ex.: sem amigo e sem arquivo, "Escolha um amigo e os arquivos".
    /// </summary>
    public static string? MotivoDeNaoEnviar(bool semAmigo, bool semArquivo)
    {
        if (semAmigo && semArquivo) return "Escolha um amigo e os arquivos";
        if (semAmigo) return "Escolha para quem enviar";
        return semArquivo ? "Escolha os arquivos" : null;
    }

    /// <summary>A linha ao lado do botão: o total escolhido e, se ainda não dá para enviar, o que falta. Ex.: "2 arquivos · 12,0 MB · Escolha para quem enviar".</summary>
    public string Rodape(bool semAmigo)
    {
        string total = _itens.Count > 0 ? $"{_itens.Count} arquivo{(_itens.Count > 1 ? "s" : "")} · {TextoDoTamanho(_itens.Sum(i => i.Tamanho))}" : "";
        string? falta = MotivoDeNaoEnviar(semAmigo, _itens.Count == 0);
        return falta == null ? total : total.Length > 0 ? $"{total} · {falta}" : falta;
    }

    /// <summary>MB e GB decimais, como o resto do app. Ex.: <c>TextoDoTamanho(1_200_000_000)</c> → "1,2 GB".</summary>
    public static string TextoDoTamanho(long bytes) => bytes >= 1_000_000_000 ? $"{bytes / 1e9:N1} GB" : bytes >= 1_000_000 ? $"{bytes / 1e6:N1} MB" : $"{Math.Max(1, bytes / 1000)} KB";
}

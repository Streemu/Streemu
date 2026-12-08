using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Streemu.Ui.Insignias;
using Streemu.Util;

// Tokens da interface web (spec 048, F4): o C# manda e o CSS segue. Sem janela, rede nem estado salvo; so le valores do app e o arquivo web/src/tokens.css.
//   dotnet run --project tests/WebTokens              confere: cada token do C# existe no CSS com o mesmo valor, nos dois temas (e o CSS nao tem token que o C# nao tem)
//   dotnet run --project tests/WebTokens -- --gerar   reescreve web/src/tokens.css a partir do C# (rode depois de mudar ThemePalette, Theme, UiMetrics, UiTypography ou as cores do nome)
// Cada caso imprime "OK    web-tokens-nome" ou "FALHA web-tokens-nome : motivo".

var inv = CultureInfo.InvariantCulture;

const string SelEscuro = ":root, :root[data-tema=\"escuro\"]";
const string SelClaro = ":root[data-tema=\"claro\"]";
const string SelAuto = "@media (prefers-color-scheme: light) | :root[data-tema=\"auto\"]";

string Kebab(string pascal) => Regex.Replace(pascal, "(?<=[a-z0-9])(?=[A-Z])", "-").ToLowerInvariant();
string Num(double v) => Math.Round(v, 2).ToString("0.##", inv);
string Cor(Color c) => c.A == 255
    ? $"#{c.R:X2}{c.G:X2}{c.B:X2}"
    : $"rgba({c.R}, {c.G}, {c.B}, {Math.Round(c.A / 255.0, 3).ToString("0.###", inv)})";

// ---------------------------------------------------------------- os tokens, na ordem em que vao para o arquivo

List<(string Nome, string Valor)> Paleta(ThemePalette p) => typeof(ThemePalette).GetProperties(BindingFlags.Public | BindingFlags.Instance)
    .Where(x => x.PropertyType == typeof(Color))
    .Select(x => ("--" + Kebab(x.Name), Cor((Color)x.GetValue(p)!)))
    .ToList();

// As cores do nome: o lilas e solido; os degrades horizontais (esquerda para a direita) e o cromo (vertical, topo para a base) usam as paradas do proprio catalogo.
List<(string Nome, string Valor)> CoresDoNome(bool claro)
{
    var lista = new List<(string, string)>();
    foreach (var id in CatalogoDeInsignias.CoresConhecidas)
    {
        string valor;
        if (CatalogoDeInsignias.ParadasDoCromo(id, claro) is { } cromo)
            valor = "linear-gradient(180deg, " + string.Join(", ", cromo.Select(p => $"{Cor(p.Cor)} {Num(p.Posicao * 100)}%")) + ")";
        else if (CatalogoDeInsignias.Degrade(id, claro) is { } d)
            valor = $"linear-gradient(90deg, {Cor(d.Esquerda)}, {Cor(d.Direita)})";
        else
            valor = Cor(CatalogoDeInsignias.CorDoNome(id, claro)!.Value);
        lista.Add(("--nome-" + id, valor));
    }
    return lista;
}

// O mesmo valor nos dois temas (palco preto, texto do palco, sucesso, texto sobre o destaque) e as medidas.
List<(string Nome, string Valor)> Fixos()
{
    var l = new List<(string, string)>
    {
        ("--accent-text", Cor(Theme.AccentText)), ("--video-margin", Cor(Theme.VideoMargin)),
        ("--stage-text", Cor(Theme.StageText)), ("--stage-text-muted", Cor(Theme.StageTextMuted)), ("--success-surface", Cor(Theme.SuccessSurface)),
    };
    foreach (var f in typeof(UiMetrics).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral))
        l.Add(("--ui-" + Kebab(f.Name), Convert.ToInt32(f.GetRawConstantValue()) + "px"));
    // tamanhos em pontos (o app mede em pt); na web, px CSS a 96 DPI: 10,5 pt = 14 px. Os "...Scale" sao fatores sem unidade.
    foreach (var f in typeof(UiTypography).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral && f.FieldType == typeof(float)))
    {
        double v = Convert.ToSingle(f.GetRawConstantValue());
        l.Add(("--tipo-" + Kebab(f.Name), f.Name.EndsWith("Scale") ? Num(v) : Num(v * 96.0 / 72.0) + "px"));
    }
    l.Add(("--font-ui", $"\"{UiTypography.Family}\", system-ui, sans-serif"));
    l.Add(("--font-semibold", $"\"{UiTypography.FamilySemibold}\", \"{UiTypography.Family}\", system-ui, sans-serif"));
    l.Add(("--font-mono", $"{UiTypography.Mono}, ui-monospace, monospace"));
    l.Add(("--font-handwriting", $"\"{UiTypography.Handwriting}\", cursive"));
    // medidas do nome com a insignia (NomeDePessoa.cs): arte de 28 e folga de 6
    l.Add(("--nome-arte", Streemu.Ui.NomeDePessoa.ArteDp + "px"));
    l.Add(("--nome-folga", Streemu.Ui.NomeDePessoa.FolgaDp + "px"));
    return l;
}

List<(string Nome, string Valor)> DoTema(bool claro) => [.. Paleta(claro ? ThemePalette.Light : ThemePalette.Dark), .. CoresDoNome(claro)];

string Bloco(string seletor, string esquema, IEnumerable<(string Nome, string Valor)> tokens, string recuo)
{
    var sb = new StringBuilder();
    sb.Append(recuo).Append(seletor).Append(" {\n").Append(recuo).Append("  color-scheme: ").Append(esquema).Append(";\n");
    foreach (var (n, v) in tokens) sb.Append(recuo).Append("  ").Append(n).Append(": ").Append(v).Append(";\n");
    sb.Append(recuo).Append("}\n");
    return sb.ToString();
}

string Gerar()
{
    var sb = new StringBuilder();
    sb.Append("/* GERADO por tests/WebTokens (dotnet run --project tests/WebTokens -- --gerar) a partir de ThemePalette.cs, Theme.cs, UiResources.cs, CatalogoDeInsignias.cs e NomeDePessoa.cs.\n");
    sb.Append("   NAO edite a mao: o teste web-tokens falha se um valor divergir do C#. Sem data-tema vale o escuro; data-tema=\"auto\" segue prefers-color-scheme. */\n");
    sb.Append(Bloco(SelEscuro, "dark", [.. DoTema(false), .. Fixos()], ""));
    sb.Append(Bloco(SelClaro, "light", DoTema(true), ""));
    sb.Append("@media (prefers-color-scheme: light) {\n");
    sb.Append(Bloco(":root[data-tema=\"auto\"]", "light", DoTema(true), "  "));
    sb.Append("}\n");
    return sb.ToString();
}

string AcharRaiz()
{
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "web", "package.json"))) return d.FullName;
    throw new Exception("nao achei web/package.json subindo a partir de " + AppContext.BaseDirectory);
}
string raiz = AcharRaiz();
string arquivo = Path.Combine(raiz, "web", "src", "tokens.css");

if (args.Contains("--gerar"))
{
    File.WriteAllText(arquivo, Gerar(), new UTF8Encoding(false));
    Console.WriteLine("gerado: web/src/tokens.css");
    return 0;
}

// ---------------------------------------------------------------- le o CSS: contexto (seletores aninhados) -> custom properties

Dictionary<string, Dictionary<string, string>> LerCss(string texto)
{
    texto = Regex.Replace(texto, @"/\*.*?\*/", "", RegexOptions.Singleline);
    var res = new Dictionary<string, Dictionary<string, string>>();
    var pilha = new List<string>();
    var buf = new StringBuilder();
    foreach (var c in texto)
    {
        if (c == '{') { pilha.Add(Regex.Replace(buf.ToString().Trim(), @"\s+", " ")); buf.Clear(); }
        else if (c == '}') { if (pilha.Count > 0) pilha.RemoveAt(pilha.Count - 1); buf.Clear(); }
        else if (c == ';')
        {
            var m = Regex.Match(buf.ToString().Trim(), @"^(--[a-z0-9-]+)\s*:\s*(.+)$", RegexOptions.Singleline);
            buf.Clear();
            if (!m.Success) continue;
            var chave = string.Join(" | ", pilha);
            if (!res.TryGetValue(chave, out var d)) res[chave] = d = new();
            d[m.Groups[1].Value] = Regex.Replace(m.Groups[2].Value.Trim(), @"\s+", " ");
        }
        else buf.Append(c);
    }
    return res;
}

int falhas = 0;
void Caso(string nome, Action f)
{
    try { f(); Console.WriteLine("OK    web-tokens-" + nome); }
    catch (Exception e) { falhas++; Console.WriteLine($"FALHA web-tokens-{nome} : {e.Message}"); }
}
void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

var css = LerCss(File.ReadAllText(arquivo, Encoding.UTF8));

void Confere(string contexto, IReadOnlyList<(string Nome, string Valor)> esperado)
{
    Exige(css.TryGetValue(contexto, out var tem), $"o tokens.css nao tem o bloco {contexto} (rode --gerar)");
    var erros = new List<string>();
    foreach (var (n, v) in esperado)
    {
        if (!tem!.TryGetValue(n, out var atual)) erros.Add($"falta {n} (C#: {v})");
        else if (!string.Equals(atual, v, StringComparison.OrdinalIgnoreCase)) erros.Add($"{n}: CSS {atual} x C# {v}");
    }
    var nomes = esperado.Select(e => e.Nome).ToHashSet();
    foreach (var n in tem!.Keys.Where(k => !nomes.Contains(k))) erros.Add($"{n} no CSS e fora do C#");
    Exige(erros.Count == 0, $"{contexto}: {erros.Count} divergencia(s): " + string.Join("; ", erros.Take(6)) + (erros.Count > 6 ? "; ..." : "") + "  (se o C# e que mudou: dotnet run --project tests/WebTokens -- --gerar)");
}

Caso("tema-escuro-igual-ao-csharp", () => Confere(SelEscuro, [.. DoTema(false), .. Fixos()]));
Caso("tema-claro-igual-ao-csharp", () => Confere(SelClaro, DoTema(true)));
Caso("tema-automatico-igual-ao-claro", () => Confere(SelAuto, DoTema(true)));

Caso("todo-token-da-paleta-existe", () =>
{
    // a lista e por reflexao: cor nova na ThemePalette entra sozinha; aqui so se confirma que os seis que faltavam no #553 estao la e que nenhuma cor ficou de fora
    var obrigatorios = new[] { "--surface-input", "--title-bar", "--backdrop", "--accent-muted", "--error", "--card-border" };
    var falta = obrigatorios.Where(n => !css[SelEscuro].ContainsKey(n) || !css[SelClaro].ContainsKey(n)).ToList();
    Exige(falta.Count == 0, "faltam: " + string.Join(", ", falta));
    int cores = typeof(ThemePalette).GetProperties().Count(p => p.PropertyType == typeof(Color));
    Exige(Paleta(ThemePalette.Dark).Count == cores && Paleta(ThemePalette.Light).Count == cores, "a reflexao perdeu cores da paleta");
});

Caso("cores-do-nome-cobrem-o-catalogo", () =>
{
    foreach (var id in CatalogoDeInsignias.CoresConhecidas)
        foreach (var ctx in new[] { SelEscuro, SelClaro })
            Exige(css[ctx].ContainsKey("--nome-" + id), $"{ctx} sem --nome-{id}");
});

Caso("css-nao-usa-variavel-indefinida", () =>
{
    var definidas = new HashSet<string>(css.Values.SelectMany(d => d.Keys));
    var pasta = Path.Combine(raiz, "web", "src");
    var arquivosCss = Directory.GetFiles(pasta, "*.css");
    foreach (var a in arquivosCss)
        foreach (Match m in Regex.Matches(File.ReadAllText(a, Encoding.UTF8), @"(--[a-z0-9-]+)\s*:"))
            definidas.Add(m.Groups[1].Value);
    var erros = new List<string>();
    foreach (var a in arquivosCss)
        foreach (Match m in Regex.Matches(File.ReadAllText(a, Encoding.UTF8), @"var\((--[a-z0-9-]+)"))
            if (!definidas.Contains(m.Groups[1].Value)) erros.Add($"{Path.GetFileName(a)} usa {m.Groups[1].Value}");
    Exige(erros.Count == 0, "variavel sem definicao: " + string.Join(", ", erros.Distinct()));
});

return falhas == 0 ? 0 : 1;

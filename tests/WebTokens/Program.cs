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

// Tokens SO DA WEB (a barra lateral; o app em WinForms nao os usa): a paleta medida da Mumu, escuro e claro. Cada um diz de que cor da Mumu veio; "derivada" e a mesma cor escurecida ou clareada
// para dar contraste AA com o texto (nao e cor nova). Tokens novos, nenhum valor de token existente muda.
List<(string Nome, string Valor)> CoresDaBarra(bool claro)
{
    // (nome, escuro, claro)
    (string, string, string)[] t =
    [
        ("--barra-fundo", "#2A1438", "#E5D6EF"),               // escuro: sombra do cabelo (topo); claro: punhos do pijama clareados 30% com branco
        ("--barra-fundo-hover", "#372146", "#DAC4E8"),         // escuro: cabelo (topo); claro: punhos do pijama
        ("--barra-ativo", "#4C255F", "#B697D2"),               // escuro: cabelo (meio); claro: pontas do cabelo
        ("--barra-realce", "#8F59BD", "#785890"),              // escuro: luz das pontas do cabelo; claro: sombra do cabelo
        ("--barra-texto", "#F7EDF8", "#1F0C31"),               // escuro: capuz do moletom; claro: contorno
        ("--barra-texto-suave", "#C09CD0", "#5B4170"),         // escuro: punhos do pijama; claro: sombra do cabelo escurecida (derivada)
        ("--barra-linha", "rgba(192, 156, 208, 0.2)", "rgba(31, 12, 49, 0.16)"), // as linhas finas: punhos e contorno com transparencia
        ("--barra-destaque", "#622B9C", "#785890"),            // Transmitir: pontas do cabelo (escuro); sombra do cabelo (claro)
        ("--barra-destaque-hover", "#8F59BD", "#664A7E"),      // escuro: luz das pontas; claro: sombra do cabelo escurecida (derivada)
        ("--barra-selo-fundo", "#EFA8AE", "#EFA8AE"),          // blush, igual nos dois temas
        ("--barra-selo-texto", "#26063F", "#26063F"),          // pupila
        ("--barra-chip-fundo", "#52385D", "#B4A0C6"),          // escuro: dobras do pijama; claro: cabelo
        ("--barra-chip-texto", "#F7EDF8", "#1F0C31"),
        ("--barra-vivo", "#C73A45", "#BD3544"),                // "ao vivo" (vermelho do --error, escurecido no escuro para o texto branco passar de 4,5:1)
        ("--barra-perigo", "#FF8C92", "#B02A3B"),              // texto de acao destrutiva sobre a barra (o --error nao passa de 4,5:1 sobre o fundo dela)
        ("--barra-foco", "#C09CD0", "#1F0C31"),                // anel de foco: punhos (escuro), contorno (claro)
        ("--barra-xp-trilho", "#40204B", "#B4A0C6"),           // pijama (escuro); cabelo (claro)
        ("--barra-xp-cheio", "#EFA8AE", "#5B4170"),            // blush (escuro); sombra do cabelo escurecida (claro)
        ("--barra-sombra", "rgba(8, 3, 16, 0.5)", "rgba(31, 12, 49, 0.2)"), // sombra da barra aberta por hover: contorno
    ];
    return t.Select(x => (x.Item1, claro ? x.Item3 : x.Item2)).ToList();
}

// Tokens SO DA WEB das telas (Inicio, Configuracoes, Novidades, Perfil...): a familia da barra ameixa sem ser ameixa. Mesma logica de papeis da Mumu (superficie, realce, texto, selo), mas as telas
// ficam num roxo-cinza quente e dessaturado: no escuro SEMPRE mais claras que o fundo da barra (a barra e a ancora mais escura); no claro, um creme-lilas mais claro que o fundo dela.
// O web/src/telas.css liga estes tokens aos nomes de sempre (--surface, --accent...) so na web; o ThemePalette (que o WinForms usa) nao muda. Contrastes (AA): ver web/LEIA-ME.md.
List<(string Nome, string Valor)> CoresDaTela(bool claro)
{
    // (nome, escuro, claro)
    (string, string, string)[] t =
    [
        ("--tela-fundo", Cor(FundoDasTelas.Escuro), Cor(FundoDasTelas.Claro)), // escuro: roxo-cinza do topo do cabelo dessaturado; claro: pele da Mumu bem diluida com branco. LE do app (Ui/Tema/FundoDasTelas.cs): o MainForm pinta o vao da troca de pagina com ele
        ("--tela-cartao", "#3E3249", "#F0E8EF"),               // cartoes e paineis (no escuro mais claros que o fundo, ao contrario do app antigo)
        ("--tela-campo", "#2B2135", "#FFFFFF"),                // campos de texto: o poco mais fundo da tela
        ("--tela-titulo", "#2E2438", "#EADFEA"),               // faixa de titulo e fundo de apoio
        ("--tela-borda", "#8F7C9B", "#8E7A99"),                // borda de campo (3:1 contra o campo)
        ("--tela-borda-suave", "#52425E", "#DDCFDD"),          // borda de cartao: decorativa
        ("--tela-texto", "#F6EEF4", "#2A1740"),                // escuro: capuz do moletom; claro: contorno suavizado
        ("--tela-texto-suave", "#CDBBD6", "#65506F"),          // escuro: punhos clareados; claro: sombra do cabelo escurecida (derivada)
        ("--tela-realce", "#7D47AE", "#785890"),               // botao principal (texto branco): escuro, pontas do cabelo entre base e luz; claro: sombra do cabelo
        ("--tela-realce-hover", "#8F59BD", "#664A7E"),         // escuro: luz das pontas; claro: sombra escurecida (derivada)
        ("--tela-realce-fosco", "#5E3A82", "#7F6197"),         // realce calado (avatar, botao suave; texto branco)
        ("--tela-realce-fosco-hover", "#6D4691", "#6F5287"),
        ("--tela-realce-suave", "#CBA9DA", "#664A7E"),         // rotulos, links e aneis de foco sobre o fundo: punhos clareados (escuro); sombra escurecida (claro)
        ("--tela-neutro", "#4A3C57", "#E6DAE6"),               // botao neutro
        ("--tela-neutro-hover", "#5A4A69", "#DBCADB"),
        ("--tela-neutro-texto", "#F6EEF4", "#3C2A4A"),
        ("--tela-selecionado", "#4B3558", "#E8DCEA"),          // linha e cartao escolhido
        ("--tela-selecionado-borda", "#A67BC8", "#9A7AB3"),
        ("--tela-selecao", "rgba(143, 89, 189, 0.35)", "#DFCFE6"),
        ("--tela-selecao-suave", "rgba(143, 89, 189, 0.18)", "#E9DEEC"),
        ("--tela-rolagem", "rgba(203, 169, 218, 0.55)", "rgba(120, 88, 144, 0.55)"),
        ("--tela-linha", "rgba(246, 238, 244, 0.14)", "rgba(42, 23, 64, 0.14)"),
        ("--tela-erro-texto", "#FF8C92", "#BD3544"),           // erro escrito sobre a tela (o preenchimento e o --tela-perigo)
        ("--tela-perigo", "#C73A45", "#BD3544"),               // preenchimento do perigo e do "ao vivo" (texto branco passa de 4,5:1)
        ("--tela-ok", "#3DDC6A", "#0F6E3E"),
        ("--tela-selo-fundo", "#EFA8AE", "#EFA8AE"),           // blush, o mesmo da barra
        ("--tela-selo-texto", "#26063F", "#26063F"),           // pupila
        ("--tela-trilho-a", "#43364E", "#EFE5F0"),             // interruptor: trilho, bolinha parada e ligada, foco
        ("--tela-trilho-b", "#2F2539", "#E4D7E6"),
        ("--tela-trilho-borda", "#6B5A78", "#CDB9D2"),
        ("--tela-ocioso", "#B9A5C6", "#8E7A99"),
        ("--tela-polegar-a", "#A06BCB", "#9A74B8"),
        ("--tela-polegar-b", "#7D47AE", "#785890"),
        ("--tela-foco", "#CBA9DA", "#664A7E"),
    ];
    return t.Select(x => (x.Item1, claro ? x.Item3 : x.Item2)).ToList();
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

List<(string Nome, string Valor)> DoTema(bool claro) => [.. Paleta(claro ? ThemePalette.Light : ThemePalette.Dark), .. CoresDoNome(claro), .. CoresDaBarra(claro), .. CoresDaTela(claro)];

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
    sb.Append("/* GERADO por tests/WebTokens (dotnet run --project tests/WebTokens -- --gerar) a partir de ThemePalette.cs, Theme.cs, UiResources.cs, CatalogoDeInsignias.cs e NomeDePessoa.cs; os --barra-* (paleta da Mumu, so da web) e os --tela-* (as telas, so da web) saem das listas CoresDaBarra e CoresDaTela do proprio gerador.\n");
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
    // variáveis que o TS define em tempo de execução (setProperty ou folha construída, ex.: --sx da capa em voo, --couro-grao do couro gerado); declará-las no CSS trocaria o fallback do var()
    foreach (var a in Directory.GetFiles(pasta, "*.ts"))
    {
        var ts = File.ReadAllText(a, Encoding.UTF8);
        foreach (Match m in Regex.Matches(ts, @"setProperty\(\s*[""'`](--[a-z0-9-]+)")) definidas.Add(m.Groups[1].Value);
        foreach (Match m in Regex.Matches(ts, @"(--[a-z0-9-]+)\s*:\s*url\(")) definidas.Add(m.Groups[1].Value);
        foreach (Match m in Regex.Matches(ts, @"[{,]\s*[""'](--[a-z0-9-]+)[""']\s*:")) definidas.Add(m.Groups[1].Value); // mapa { "--qw": ... } aplicado com setProperty em laço
    }
    var erros = new List<string>();
    foreach (var a in arquivosCss)
        foreach (Match m in Regex.Matches(File.ReadAllText(a, Encoding.UTF8), @"var\((--[a-z0-9-]+)"))
            if (!definidas.Contains(m.Groups[1].Value)) erros.Add($"{Path.GetFileName(a)} usa {m.Groups[1].Value}");
    Exige(erros.Count == 0, "variavel sem definicao: " + string.Join(", ", erros.Distinct()));
});

return falhas == 0 ? 0 : 1;

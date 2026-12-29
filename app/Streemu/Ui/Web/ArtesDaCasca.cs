using System.Text.RegularExpressions;
using Streemu.Ui.Insignias;

namespace Streemu.Ui.Web;

/// <summary>
/// As imagens e o motor das cartas que a casca web serve da memória, além do pacote da interface (<see cref="RecursosWeb"/>): o fichário de cartas (plano 048, F7b) pede as camadas de cada insígnia para
/// montar a miniatura estática (<c>/insignia/&lt;id&gt;/&lt;arquivo&gt;</c>) e, só ao abrir uma carta em ênfase, o motor Costura (<c>/motor/&lt;arquivo&gt;</c>). Nada vai a disco e nada sai pela rede.
/// O caminho vem da página (conteúdo web): o id tem que ser de uma insígnia que o app conhece e o arquivo, só letras minúsculas, números, ponto, hífen e sublinhado; o motor é uma lista fechada.
/// </summary>
internal static partial class ArtesDaCasca
{
    [GeneratedRegex(@"\Ainsignia/([a-z0-9][a-z0-9._-]{0,47})/([a-z0-9][a-z0-9._-]{0,63})\z")] private static partial Regex CaminhoDeCamada();

    /// <summary>Os arquivos do motor que a ênfase carrega: lista fechada (o resto de <c>motor/</c> é das páginas da insígnia interativa).</summary>
    static readonly HashSet<string> Motor = new(StringComparer.Ordinal)
    {
        "motor/motor-insignia.js", "motor/motor-insignia.css", "motor/motor-costura.js", "motor/motor-costura.css",
        "motor/revelacao-insignia.js", "motor/revelacao-insignia.css", "motor/revelacao-som.js", "motor/verso-mumu.png", // o verso da carta na abertura ("Rever a abertura")
        "motor/revelacao.html", "motor/revelacao.js", "motor/revelacao.css", "motor/revelacao-efeito.js", "motor/revelacao-efeito.css", // a revelação de insígnia nova, a mesma página da janela do WinForms, num iframe do fichário (spec 054, fatia 3)
    };

    /// <summary>A arte do app que a página pede por endereço, já no tamanho em que aparece (a Mumu do vazio, o logo da barra, o gato dos Arquivos e a Mumu da Entrada): lista fechada. Vai por endereço e não em base64 no pacote, que toda WebView2 carrega.</summary>
    static readonly Dictionary<string, string> ArteDoApp = ComEmotes(new(StringComparer.Ordinal)
    {
        ["arte/mumu-inicio.png"] = "Streemu.Arte.mumu-inicio.png",
        ["arte/mumu-inicio-claro.png"] = "Streemu.Arte.mumu-inicio-claro.png",
        ["arte/logo-barra.png"] = "Streemu.Arte.logo-barra.png",
        ["arte/logo-barra-claro.png"] = "Streemu.Arte.logo-barra-claro.png",
        ["arte/arquivos-gato.png"] = "Streemu.Arte.arquivos-gato.png",
        ["arte/entrada-mumu.png"] = "Streemu.Arte.entrada-mumu.png",
    });

    /// <summary>A página só pede os emotes pequenos (96 px), parados e em tira: o maior que ela mostra tem 40 px CSS.</summary>
    static Dictionary<string, string> ComEmotes(Dictionary<string, string> artes)
    {
        foreach (var id in Net.Reacoes.Emotes) artes[$"arte/emote-{id}-pequeno.png"] = $"Streemu.Arte.emote-{id}-pequeno.png";
        foreach (var id in Net.Reacoes.Animados.Keys) artes[$"arte/emote-{id}-anim-pequeno.png"] = $"Streemu.Arte.emote-{id}-anim-pequeno.png";
        return artes;
    }

    /// <summary>Os caminhos da arte do app que a página pode pedir.</summary>
    public static IEnumerable<string> CaminhosDaArte => ArteDoApp.Keys;

    /// <summary>Os caminhos do motor que a página pode pedir.</summary>
    public static IEnumerable<string> CaminhosDoMotor => Motor;

    /// <summary>
    /// Diz se a conta tem a insígnia (o app liga à fonte do Perfil). Uma insígnia secreta que a conta não tem não entrega camada: a página só a pede por um amigo que a tem e quem não a tem ainda não pode saber como ela é.
    /// Sem ligação nada é filtrado (testes e vitrine).
    /// </summary>
    public static Func<string, bool>? Possui { get; set; }

    /// <summary>O conteúdo do caminho ou nulo (não é nosso, insígnia desconhecida, arquivo que não existe). Nunca lança por causa do caminho.</summary>
    public static byte[]? Ler(string caminho)
    {
        if (Motor.Contains(caminho)) return InsigniasEmbutidas.LerRecurso(caminho);
        if (ArteDoApp.TryGetValue(caminho, out var nome)) return LerArte(nome);
        if (caminho.StartsWith(EmotesDaPonte.Rota, StringComparison.Ordinal)) return EmotesDaPonte.Recurso(caminho, ReacoesNaTela.ImagensDosEmotes.Servico);
        var m = CaminhoDeCamada().Match(caminho);
        if (!m.Success) return null;
        string id = m.Groups[1].Value, arquivo = m.Groups[2].Value;
        if (arquivo.Contains("..", StringComparison.Ordinal) || !CatalogoDeInsignias.Conhece(id)) return null;
        if (CatalogoDeInsignias.Secreta(id) && Possui is { } possui && !possui(id)) return null;
        try { return FonteDeInsignias.Atual.Arquivo(id, arquivo); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { return null; } // arquivo ruim do pacote: a carta fica sem essa camada, a tela não cai
    }

    static byte[]? LerArte(string nome)
    {
        using var fluxo = typeof(ArtesDaCasca).Assembly.GetManifestResourceStream(nome);
        if (fluxo == null) return null;
        var bytes = new byte[fluxo.Length];
        fluxo.ReadExactly(bytes);
        return bytes;
    }
}

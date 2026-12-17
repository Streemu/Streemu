using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// Uma insígnia do catálogo da fonte: id, o nome da dica, a frase do cartão (spec 042, 8.1) e a raridade da insígnia interativa. Raridade nula = a insígnia não tem insígnia grande
/// (nem manifesto): usa só o cartão em GDI.
/// <see cref="Dica"/> (como obter, só se o catálogo diz), <see cref="Secreta"/> (o fichário não a mostra a quem não a tem; padrão falso) e <see cref="RaridadeDoCatalogo"/> (a raridade que o catálogo
/// declara, mesmo sem pacote baixado e sem insígnia grande) e <see cref="Especial"/> (dada só em ocasiões especiais: quem não a tem a vê sem nome nem raridade) são opcionais: catálogo antigo e a reserva embutida não os trazem.
/// </summary>
internal sealed record InsigniaDoCatalogo(string Id, string Nome, string Frase, CatalogoDeInsignias.RaridadeDaInsignia? Raridade,
    string? Dica = null, bool Secreta = false, CatalogoDeInsignias.RaridadeDaInsignia? RaridadeDoCatalogo = null, bool Especial = false);

/// <summary>
/// De onde vêm as insígnias (spec 043, seção 9, passo 3): a lista, o nome, a frase, a raridade, o manifesto e os bytes de cada arquivo (camadas, máscaras, texturas, miniatura).
/// Quem lê (catálogo, fichário, revelação) só pergunta à fonte e nunca guarda lista, raridade ou texto próprios; o passo 2 da 043 troca só a fonte, sem mexer em quem lê.
/// O motor (HTML, JS e CSS) <b>não</b> passa por aqui: continua dentro do exe (<see cref="InsigniasEmbutidas"/>).
/// </summary>
internal interface IFonteDeInsignias
{
    /// <summary>As insígnias que esta fonte tem, na ordem do menu do Perfil.</summary>
    IReadOnlyList<InsigniaDoCatalogo> Catalogo();

    /// <summary>O manifesto (JSON) da insígnia interativa, ou nulo se ela não tem.</summary>
    string? Manifesto(string id);

    /// <summary>Os bytes de um arquivo da insígnia (<c>fundo.webp</c>, <c>miniatura.png</c>...), ou nulo se não existe. O chamador já conferiu que o id e o nome são só de letras minúsculas, números, ponto, hífen e sublinhado.</summary>
    byte[]? Arquivo(string id, string nome);
}

/// <summary>A fonte de agora das insígnias: a embutida, ou a dos pacotes baixados com a chave por conta da 0.7.0 (ou <c>STREEMU_TEST_FICHARIO=1</c>) (spec 043, passo 2; <see cref="Pacotes.PacotesDeInsignias"/>). O setter é interno para os testes trocarem por uma fonte falsa.</summary>
internal static class FonteDeInsignias
{
    static IFonteDeInsignias? _forcada;
    static readonly IFonteDeInsignias Embutida = new FonteEmbutidaDeInsignias();

    /// <summary>
    /// Perguntada a cada uso, não guardada: a chave por conta (<see cref="Insignias07"/>) só chega depois do login. Sem ela (e sem a variável de teste), é a embutida de sempre; com ela, a dos pacotes
    /// baixados, que cai na embutida por insígnia. Os testes fixam uma fonte falsa pelo setter.
    /// </summary>
    public static IFonteDeInsignias Atual
    {
        get => _forcada ?? (Pacotes.PacotesDeInsignias.Ligado ? Pacotes.PacotesDeInsignias.CriarFonteInicial() : Embutida);
        internal set => _forcada = value;
    }
}

/// <summary>
/// A RESERVA da spec 043: até os pacotes baixados do passo 2, a lista, a raridade e a arte embutidas no exe (<c>app/Streemu/Insignias/&lt;id&gt;/</c>) servem de fonte. Os textos
/// de nome e frase vêm do <see cref="UiBrand"/>. A miniatura de uma insígnia sem insígnia interativa (a Mumu convencida) é a arte pequena do rosto que o app já tem em <c>Arte/</c>;
/// a das que têm insígnia o fichário monta com as próprias camadas (não há arquivo de miniatura).
/// </summary>
internal sealed class FonteEmbutidaDeInsignias : IFonteDeInsignias
{
    public const string NomeDaMiniatura = "miniatura.png";
    const string PrefixoDaArte = "Streemu.Arte.";

    static readonly InsigniaDoCatalogo[] Lista =
    [
        new(CatalogoDeInsignias.MumuConvencida, UiBrand.NomeDaInsigniaMumuConvencida, UiBrand.FraseDaInsigniaMumuConvencida, CatalogoDeInsignias.RaridadeDaInsignia.Rara, Especial: true),
        new(CatalogoDeInsignias.MumuBrilhante, UiBrand.NomeDaInsigniaMumuBrilhante, UiBrand.FraseDaInsigniaMumuBrilhante, CatalogoDeInsignias.RaridadeDaInsignia.Unica, Especial: true), // as duas são especiais no catálogo assinado; sem ele, o padrão seguro é não entregar nome nem raridade
    ];

    readonly Dictionary<string, string?> _manifestos = new();

    public IReadOnlyList<InsigniaDoCatalogo> Catalogo() => Lista;

    /// <summary>O manifesto é lido uma vez do exe.</summary>
    public string? Manifesto(string id)
    {
        lock (_manifestos)
        {
            if (!_manifestos.TryGetValue(id, out var json))
                _manifestos[id] = json = InsigniasEmbutidas.LerRecurso($"{id}/manifest.json") is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes) : null;
            return json;
        }
    }

    public byte[]? Arquivo(string id, string nome)
    {
        if (InsigniasEmbutidas.LerRecurso($"{id}/{nome}") is { } bytes) return bytes;
        if (nome != NomeDaMiniatura || !Lista.Any(i => i.Id == id)) return null;
        using var fluxo = typeof(FonteEmbutidaDeInsignias).Assembly.GetManifestResourceStream($"{PrefixoDaArte}insignia-{id}-128.png");
        if (fluxo == null) return null;
        using var memoria = new MemoryStream();
        fluxo.CopyTo(memoria);
        return memoria.ToArray();
    }
}

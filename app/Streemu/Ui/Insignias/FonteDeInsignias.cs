using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// Uma insígnia do catálogo da fonte: id, o nome da dica, a frase do cartão (spec 042, 8.1) e a raridade da insígnia interativa. Raridade nula = a insígnia não tem insígnia grande
/// (nem manifesto): usa só o cartão em GDI.
/// </summary>
internal sealed record InsigniaDoCatalogo(string Id, string Nome, string Frase, CatalogoDeInsignias.RaridadeDaInsignia? Raridade);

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

/// <summary>A fonte de agora das insígnias; o passo 2 da spec 043 põe a dos pacotes aqui. O setter é interno para os testes trocarem por uma fonte falsa.</summary>
internal static class FonteDeInsignias
{
    public static IFonteDeInsignias Atual { get; internal set; } = new FonteEmbutidaDeInsignias();
}

/// <summary>
/// A RESERVA da spec 043: até os pacotes baixados do passo 2, a lista, a raridade e a arte embutidas no exe (<c>app/Streemu/Insignias/&lt;id&gt;/</c>) servem de fonte. Os textos
/// de nome e frase vêm do <see cref="UiBrand"/>.
/// </summary>
internal sealed class FonteEmbutidaDeInsignias : IFonteDeInsignias
{
    static readonly InsigniaDoCatalogo[] Lista =
    [
        new(CatalogoDeInsignias.MumuConvencida, UiBrand.NomeDaInsigniaMumuConvencida, UiBrand.FraseDaInsigniaMumuConvencida, CatalogoDeInsignias.RaridadeDaInsignia.Rara),
        new(CatalogoDeInsignias.MumuBrilhante, UiBrand.NomeDaInsigniaMumuBrilhante, UiBrand.FraseDaInsigniaMumuBrilhante, CatalogoDeInsignias.RaridadeDaInsignia.Unica),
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

    public byte[]? Arquivo(string id, string nome) => InsigniasEmbutidas.LerRecurso($"{id}/{nome}");
}

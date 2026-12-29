using Streemu.Net;
using Streemu.Ui.Avatars;
using Streemu.Ui.ReacoesNaTela;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O catálogo de emotes no app (spec 061): liga o <see cref="ServicoDeEmotes"/> ao servidor, avisa quando a pessoa entra em live (aí quase nada é baixado) e leva as novidades às telas.
/// Sem servidor (teste, ou <c>STREEMU_EMOTES_CENTRAL=0</c>) valem os emotes que vieram no app.
/// </summary>
public sealed partial class MainForm
{
    static ServicoDeEmotes Emotes => ImagensDosEmotes.Servico;

    string? PastaDosEmotes => TestConta ? Path.Combine(TestDir!, "emotes-" + TestRole)
        : Automated || !AppState.Persists ? null : Path.Combine(Path.GetDirectoryName(AvatarStore.DefaultDirectory)!, "emotes");

    /// <summary>Do <see cref="StartRoom"/>, quando se sabe qual é o servidor.</summary>
    void IniciarEmotes(string servidor)
    {
        if (Environment.GetEnvironmentVariable("STREEMU_EMOTES_CENTRAL") == "0") return;
        string http = servidor.StartsWith("ws", StringComparison.OrdinalIgnoreCase) ? "http" + servidor[2..] : servidor;
        var servico = new ServicoDeEmotes(http, PastaDosEmotes, ImagensDosEmotes.ArteDaReserva, registro: Log.Info) { AoVivo = FotoAoVivo };
        ImagensDosEmotes.Servico = servico;
        servico.Mudou += () => Ui(EmotesMudaram);
        FormClosed += (_, _) => servico.Dispose();
        _ = servico.IniciarAsync();
    }

    /// <summary>Do tique de 1 s: transmitir ou assistir segura os downloads; entrar em live relê o catálogo, e a cada hora de uso também.</summary>
    void TiqueDosEmotes()
    {
        bool aoVivo = FotoAoVivo, entrou = aoVivo && !Emotes.AoVivo;
        Emotes.AoVivo = aoVivo;
        if (entrou) { _ = Emotes.AtualizarAsync(); _ = _emotesDosGrupos?.LerTodosAsync(); }
        else { Emotes.Tique(); _emotesDosGrupos?.Tique(); }
    }

    /// <summary>Catálogo novo ou imagem que chegou. Os avisos são juntados por quem recebe (uma imagem por vez não vira uma enxurrada na página).</summary>
    void EmotesMudaram()
    {
        ImagensDosEmotes.Avisar();
        AvisarModulo(EmotesDaPonte.Modulo);
        AvisarModulo(EmotesDoGrupoDaPonte.Modulo); // as miniaturas do cartão e do painel
        AvisarModulo(ModuloReacoes); // a conversa redesenha as mensagens que ainda mostravam o código
        _janelaDePagina?.EmotesMudaram();
        PalcoDaCasca?.EmotesMudaram();
    }

    ModuloDaPonte ModuloDosEmotes() => EmotesDaPonte.Criar(() => Emotes);
}

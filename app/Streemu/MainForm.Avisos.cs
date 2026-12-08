using Streemu.Avisos;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// Avisos de "fulano começou uma live" e "fulano abriu um filme" (pedido de 11/11): só informar, sem encher a pessoa. Por isso:
/// (1) o que chega em 3 s vira UM aviso ("Bruno e Ana começaram uma live"), e entre um aviso e outro passam ao menos 20 s (o que chega no meio entra no próximo);
/// (2) o que já estava no ar quando a sala conectou não avisa, nem a mesma live de novo quando a sala cai e volta (~2 s, ver DESCOBERTAS) ou a pessoa reabre a lista;
/// (3) não avisa a sua própria live nem a de quem você já está assistindo, nem o filme em que você já está.
/// A fila, o que já foi visto e o texto do aviso ficam em Avisos/FilaDeAvisos.cs; aqui ficam a opção, o relógio e onde o aviso aparece.
/// Com a janela do Streemu em foco o aviso vai para a linha de status; fora de foco (jogando), para o balão da bandeja (o "Não perturbe" e o modo jogo do Windows
/// seguram o balão em tela cheia). Ajustes > Assistir desliga.
/// </summary>
public sealed partial class MainForm
{
    readonly CheckBox _avisos = new Ui.ToggleSwitch { Text = "Avisar quando um amigo começar uma live ou abrir um filme", AutoSize = true };
    FilaDeAvisos? _filaDeAvisos;
    System.Windows.Forms.Timer? _avisoTimer;
    AmigosSilenciados? _amigosSilenciados;

    /// <summary>Criada na primeira vez que é usada: lê a opção e o Automated na hora de enfileirar, como antes.</summary>
    FilaDeAvisos FilaAvisos => _filaDeAvisos ??= new FilaDeAvisos(() => _avisos.Checked, () => Automated);

    /// <summary>Quem o usuário calou pelo menu da foto; criado com o que o estado.json guardou. Só filtra live e filme, nunca convite (spec 013).</summary>
    AmigosSilenciados AmigosMudos => _amigosSilenciados ??= CriarAmigosMudos();

    AmigosSilenciados CriarAmigosMudos()
    {
        var mudos = new AmigosSilenciados(_state.AmigosSilenciados);
        mudos.Mudou += () =>
        {
            _state.AmigosSilenciados = mudos.Ids.ToList();
            if (!Automated) _state.Save();
        };
        return mudos;
    }

    /// <summary>A opção em Ajustes > Assistir.</summary>
    Control AvisosOpcao()
    {
        _avisos.Checked = !_state.AvisosDesligados;
        _avisos.CheckedChanged += (_, _) => AplicarAvisosDesligados(!_avisos.Checked);
        Disposed += (_, _) => _avisoTimer?.Dispose();
        return _avisos;
    }

    /// <summary>
    /// A regra única de ligar ou desligar os avisos de amigos: a tela WinForms (o interruptor) e a casca web (<c>config.definir</c>, MainForm.ConfigWeb.cs) chamam este método. Desligar esvazia a fila e para o
    /// relógio; o interruptor (de onde a fila lê se pode avisar) fica igual ao estado; a página é avisada (<c>config.mudou</c>). A guarda no começo corta o retorno do próprio <c>CheckedChanged</c>.
    /// </summary>
    void AplicarAvisosDesligados(bool desligados)
    {
        if (_state.AvisosDesligados == desligados && _avisos.Checked == !desligados) return;
        _state.AvisosDesligados = desligados;
        if (desligados) { FilaAvisos.Limpar(); _avisoTimer?.Stop(); }
        if (!Automated) _state.Save();
        if (_avisos.Checked == desligados) _avisos.Checked = !desligados;
        NotificarConfigWeb();
    }

    /// <summary>A cada mudança da sala (OnRoomChanged): lives que começaram agora.</summary>
    void AvisosDaSala()
    {
        if (_room is not { Connected: true } room) { FilaAvisos.SalaDesconectada(); return; }
        bool semente = FilaAvisos.MarcarSalaConectada();
        foreach (var m in room.Friends)
        {
            if (m.Live is not { } live || string.IsNullOrEmpty(live.StreamId)) continue;
            if (!FilaAvisos.Visto("live:" + live.StreamId) || semente) continue; // marcar como visto antes de filtrar: reativar o amigo depois não anuncia uma live antiga
            if (AmigosMudos.Contem(m.Id)) { Log.Info($"[silêncio] aviso de live de {NomeNaTela(m)} calado (amigo silenciado)."); continue; }
            // começou faz tempo (a pessoa voltou para a sala depois de cair por mais tempo que a folga da lista): não é novidade
            if (live.SinceUnixMs > 0 && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - live.SinceUnixMs > 120_000) continue;
            if (_links.Values.Any(l => !l.IAmSender && l.PeerId == m.Id) || AcompanharEntrouAgora(m.Id)) continue; // já assistindo (ou entrando sozinho, spec 038)
            string jogo = string.IsNullOrWhiteSpace(live.Game) ? "" : live.Game.Trim();
            Enfileirar(m.Id, NomeNaTela(m), "começou uma live", jogo.Length > 0 ? $"começou uma live: {jogo}" : "começou uma live");
        }
    }

    /// <summary>Um amigo abriu um filme (o filme_aberto da sala, a primeira vez que aparece). <paramref name="from"/> é o id dele na sala.</summary>
    void AvisoFilme(string from, string nick, string nome)
    {
        if (!FilaAvisos.Visto($"filme:{from}:{nome}")) return;
        if (AmigosMudos.Contem(from)) { Log.Info($"[silêncio] aviso de filme de {NomeNaTela(from, nick)} calado (amigo silenciado)."); return; }
        if (FilaAvisos.ForaDaSalaOuNaSemente()) return;
        if (_filmeForm?.Sessao != null) return; // já está num filme (o próprio ou o dele)
        Enfileirar(from, NomeNaTela(from, nick), "abriu um filme", $"abriu um filme: {nome}. Clique em Filme para assistir junto", "abriu um filme"); // o nome do filme fica na tela, não no log (spec 018)
    }

    /// <summary>Põe na fila (ver <see cref="FilaDeAvisos.Enfileirar"/>) e liga o relógio que a descarrega.</summary>
    void Enfileirar(string id, string nick, string curto, string longo, string? paraLog = null)
    {
        if (!FilaAvisos.Enfileirar(id, nick, curto, longo, paraLog)) return;
        if (_avisoTimer == null) { _avisoTimer = new System.Windows.Forms.Timer { Interval = 1000 }; _avisoTimer.Tick += (_, _) => DescarregarAvisos(); }
        _avisoTimer.Start();
    }

    void DescarregarAvisos()
    {
        string? texto = FilaAvisos.Descarregar();
        if (FilaAvisos.Vazia) _avisoTimer?.Stop();
        if (texto == null) return;
        // em foco: a linha de status basta; fora de foco (jogando, outra janela), o balão da bandeja (clicar abre o Streemu)
        _groupStatus.Text = texto;
        if (Form.ActiveForm == null) MostrarBalao(5000, UiBrand.Name, texto, ToolTipIcon.None);
    }
}

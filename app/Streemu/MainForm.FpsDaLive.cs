using Streemu.Media;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Util;
using System.Text.Json.Nodes;

namespace Streemu;

/// <summary>
/// O FPS da live segue a captura e quem assiste (<see cref="FpsDaLive"/>). Aqui ficam: a opção "Baixar o FPS sozinho quando o PC não acompanha" (Transmitir > Avançados e
/// Ajustes > Aparência > Avançados, a mesma gravação nos dois), a taxa do monitor que QUEM ASSISTE diz a quem transmite (<c>taxa_espectador</c>, ver <see cref="TaxaDoEspectador"/>),
/// o que quem transmite faz com ela, e o evento <c>fps_ajustado</c> da telemetria. A decisão e a troca da captura moram no <see cref="StreamSender"/>.
/// </summary>
public sealed partial class MainForm
{
    const string TextoFpsSegueCaptura = "Baixar o FPS sozinho quando o PC não acompanha";
    const string NotaFpsSegueCaptura = "Se, por cerca de um minuto, a captura entrega bem menos quadros novos que o FPS da live E o encoder também falha (jogo pesado, GPU no limite), a live desce um degrau (90 para 60, 120 para 90) e quem assiste vê alguns segundos parado uma vez. Jogo parado, cutscene ou menu a 30 quadros não contam. Desligado, o FPS só muda quando você muda. Nunca fica abaixo de 60 sozinho.";

    readonly CheckBox _fpsSegueCapturaOn = new ToggleSwitch { Text = TextoFpsSegueCaptura, AutoSize = true };
    ToggleSwitch? _fpsSegueCapturaTransmitir; // o mesmo interruptor dentro de Avançados na tela Transmitir (refeito junto com ela)
    bool _mudandoFpsSegueCaptura;

    // quem transmite: a taxa de monitor que cada espectador disse (por sessão); quem assiste: o que foi enviado a cada transmissor e quando
    readonly Dictionary<string, (int Hz, DateTime Quando)> _taxaDosEspectadores = new();
    readonly Dictionary<string, (int Hz, DateTime Quando)> _taxaEnviada = new();
    int _taxaTique;

    void LigarFpsDaLive()
    {
        _fpsSegueCapturaOn.Checked = !_state.FpsSegueCapturaDesligado;
        _sender.FpsSegueCaptura = !_state.FpsSegueCapturaDesligado;
        _fpsSegueCapturaOn.CheckedChanged += (_, _) => MudarFpsSegueCaptura(_fpsSegueCapturaOn.Checked, "aparencia");
        _sender.FpsMudouSozinho += e => Ui(() => AvisarFpsMudouSozinho(e));
    }

    /// <summary>
    /// Único caminho que liga ou desliga a opção (Aparência, Transmitir): grava, deixa os dois interruptores iguais (sem laço), avisa a transmissão em andamento
    /// e conta na telemetria de onde veio a mudança.
    /// </summary>
    void MudarFpsSegueCaptura(bool ligado, string origem)
    {
        if (_mudandoFpsSegueCaptura || _state.FpsSegueCapturaDesligado == !ligado) return;
        _mudandoFpsSegueCaptura = true;
        try
        {
            _state.FpsSegueCapturaDesligado = !ligado;
            if (!Automated) _state.Save();
            _sender.FpsSegueCaptura = ligado;
            _fpsSegueCapturaOn.Checked = ligado;
            if (_fpsSegueCapturaTransmitir is { IsDisposed: false } outro) outro.Checked = ligado;
            Log.Info($"[qualidade] a pessoa {(ligado ? "ligou" : "desligou")} o ajuste automático do FPS pela captura (origem: {origem}).");
            _teleSessao?.Evento("fps_ajustado", new JsonObject { ["acao"] = ligado ? "ligou" : "desligou", ["origem"] = origem });
            NotificarConfigWeb();
        }
        finally { _mudandoFpsSegueCaptura = false; }
    }

    /// <summary>O mesmo interruptor de Aparência, para a seção Avançados da tela Transmitir (cada preparação cria o seu).</summary>
    ToggleSwitch NovoInterruptorDoFpsSegueCaptura()
    {
        var interruptor = new ToggleSwitch { Text = TextoFpsSegueCaptura, AutoSize = true, Checked = !_state.FpsSegueCapturaDesligado };
        interruptor.CheckedChanged += (_, _) => MudarFpsSegueCaptura(interruptor.Checked, "transmitir");
        _fpsSegueCapturaTransmitir = interruptor;
        return interruptor;
    }

    /// <summary>O app trocou o FPS da live sozinho: a telemetria conta quanto, de quanto e por quê (só números e códigos), e quem transmite vê uma frase curta quando foi a captura.</summary>
    void AvisarFpsMudouSozinho(StreamSender.FpsAjustado e)
    {
        var dados = new JsonObject { ["acao"] = "trocou", ["fps_antes"] = e.Antes, ["fps_depois"] = e.Depois, ["motivo"] = e.Motivo };
        if (e.QuadrosNovosMediana is { } m) dados["quadros_novos_mediana"] = m;
        if (e.HzEspectador is { } hz) dados["monitor_espectador_hz"] = hz;
        _teleSessao?.Evento("fps_ajustado", dados);
        if (e.Motivo == "captura") Notify($"A captura não acompanha {e.Antes} FPS: a live desceu para {e.Depois} FPS. Para desligar: Transmitir > Avançados (ou Configurações > Aparência > Avançados).");
    }

    // ------------------------------------------------------------------ quem transmite: a taxa dos espectadores

    void OnTaxaDoEspectador(string sid, PeerLink link, JsonObject msg)
    {
        if (TaxaDoEspectador.Ler(msg) is not int hz) return;
        if (!_taxaDosEspectadores.TryGetValue(sid, out var antes) || antes.Hz != hz)
            Log.Info($"{link.PeerNick} assiste num monitor de {hz} Hz.");
        _taxaDosEspectadores[sid] = (hz, DateTime.Now);
        AtualizarLimiteDosEspectadores();
    }

    /// <summary>A taxa dita por um espectador vale por este tempo: ele renova a cada 30 s, então 75 s aguentam duas mensagens perdidas. Player fechado ou prévia param de renovar e deixam de limitar.</summary>
    static readonly TimeSpan ValidadeDaTaxa = TimeSpan.FromSeconds(75);

    /// <summary>O menor monitor entre as ligações de envio vivas que renovaram a taxa há pouco (o encode é um só). Quem saiu ou parou de renovar deixa de contar. Chamado a cada tique de 1 s.</summary>
    void AtualizarLimiteDosEspectadores()
    {
        var agora = DateTime.Now;
        _sender.DefinirTaxaDosEspectadores(FpsDaLive.MenorTaxa(_taxaDosEspectadores
            .Where(p => agora - p.Value.Quando <= ValidadeDaTaxa && _links.TryGetValue(p.Key, out var l) && l.IAmSender).Select(p => p.Value.Hz)));
    }

    void EsquecerTaxaDoEspectador(string sid)
    {
        _taxaEnviada.Remove(sid);
        if (_taxaDosEspectadores.Remove(sid)) AtualizarLimiteDosEspectadores();
    }

    // ------------------------------------------------------------------ quem assiste: diz a taxa do próprio monitor

    /// <summary>
    /// Para cada live que assisto, lê a taxa do monitor onde a janela do player está e a manda a quem transmite: a primeira vez no primeiro tique de 1 s com o player aberto
    /// (sem esperar o de 5 s, LIV-418) e depois, a cada ~5 s, se mudou ou se passaram 30 s (a mensagem pode se perder, e o transmissor esquece quem saiu). Não manda sem janela do player, sem taxa legível ou com a ligação fora do ar.
    /// Em teste automático não manda: não há monitor de pessoa nenhum.
    /// </summary>
    void EnviarTaxaDoEspectador()
    {
        if (_taxaDosEspectadores.Count > 0) AtualizarLimiteDosEspectadores(); // quem parou de renovar vence
        if (Automated) return;
        bool tiqueDeRenovar = ++_taxaTique % 5 == 0;
        foreach (var (sid, viewer) in _linkViewers.ToList())
        {
            // prévia da própria live e player fechado não assistem: não dizem taxa (o mesmo critério de GravarSincronia)
            if (!viewer.Running || viewer.IsPreview) continue;
            if (!_links.TryGetValue(sid, out var link) || link.IAmSender || !link.Connected) continue;
            // a primeira taxa de cada ligação sai no primeiro tique em que o player tem janela e Hz legível (LIV-418); as renovações seguem a cada 5 s
            bool jaEnviou = _taxaEnviada.TryGetValue(sid, out var ultima);
            if (!TaxaDoEspectador.LerAgora(jaEnviou, tiqueDeRenovar)) continue;
            try
            {
                var janela = viewer.Window.Handle;
                if (janela == IntPtr.Zero || Display.RefreshHz(Display.MonitorOf(janela)) is not int hz) continue;
                if (!TaxaDoEspectador.Enviar(jaEnviou ? ultima.Hz : null, (DateTime.Now - ultima.Quando).TotalSeconds, hz)) continue;
                // no log só o primeiro envio e a mudança de taxa (a renovação de 30 s não polui)
                if (!jaEnviou || ultima.Hz != hz) Log.Info($"[qualidade] disse a {link.PeerNick} que o meu monitor tem {hz} Hz (para a live não passar disso).");
                _taxaEnviada[sid] = (hz, DateTime.Now);
                _ = _room?.SendTo(link.PeerId, TaxaDoEspectador.Montar(sid, hz));
            }
            catch { /* a taxa é um favor ao transmissor: nunca derruba o tique do grupo */ }
        }
    }
}

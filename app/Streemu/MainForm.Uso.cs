using Streemu.Arquivos;
using Streemu.Net;
using Streemu.Telemetria;
using Streemu.Util;
using Streemu.Ui.Web;

namespace Streemu;

/// <summary>
/// Pulso de uso por conta (spec 042, 7.7; plano 043, fatia 5): a cada segundo o <see cref="GroupTick"/> diz ao <see cref="PulsoDeUso"/> o que está em uso e com quais contas do
/// outro lado, e ele devolve a mensagem da sala quando é hora (a cada 5 minutos e quando o último recurso para). Nada no laço além de olhar quatro coleções que já existem.
/// Só em memória, só com conta e sala conectada; sem sala, o bloco se perde (a spec manda assim). Falha de envio nunca vira janela de erro (regra 9 do AGENTS.md).
/// O aviso único (D39) mora aqui também: a faixa do diagnóstico, uma vez, com o texto do uso.
/// </summary>
public sealed partial class MainForm
{
    readonly PulsoDeUso _pulsoUso = new();

    /// <summary>
    /// Há conta logada com a sala de grupo da conta conectada (sala sem conta ou desconectada não tem a quem mandar). Vale para toda conta, liberada ou não: a prova do bloco
    /// (relay/uso.js) exige o pulso dos dois lados, e com o pulso preso à chave quem aceitou a interface nova não ganhava XP ao assistir a quem não aceitou (campo, 2026-12-19).
    /// Quem decide o crédito é o servidor: só conta liberada ganha XP e sorteio.
    /// </summary>
    bool PodeMandarUso => _salaDeConta && _room is { Connected: true };

    /// <summary>Chamado a cada segundo pelo <see cref="GroupTick"/>.</summary>
    void TickUso()
    {
        try
        {
            AtualizarAvisoDoUso();
            bool pronto = PodeMandarUso;
            var mensagem = _pulsoUso.Passo(DateTime.UtcNow, pronto, pronto ? UsoDeAgora() : default);
            if (mensagem != null && _room is { } sala) { _ = sala.EnviarUso(mensagem); AgendarReleituraDoXp(); } // o servidor credita o XP logo depois: a casca web relê a conta (MainForm.PerfilWeb.cs)
        }
        catch (Exception e) { if (!_usoFalhouNoLog) { _usoFalhouNoLog = true; Log.Info("[uso] o pulso de uso falhou: " + e.Message); } } // uma vez só: é por segundo
    }
    bool _usoFalhouNoLog;

    /// <summary>O app vai fechar: manda o que acumulou, antes de as ligações e a sala fecharem (<see cref="ShutdownGroup"/>). Espera pouco: o fechamento não pode travar.</summary>
    void EnviarUsoAoSair()
    {
        try
        {
            bool pronto = PodeMandarUso;
            var mensagem = _pulsoUso.Encerrar(DateTime.UtcNow, pronto, pronto ? UsoDeAgora() : default);
            if (mensagem != null && _room is { } sala) Task.Run(() => sala.EnviarUso(mensagem)).Wait(500); // fora da thread da tela: o await dentro voltaria para ela, que está parada aqui
        }
        catch { }
    }

    /// <summary>
    /// O que está em uso agora e com quem. Onde o app sabe de cada recurso: transmitir = o encoder rodando (<c>_sender</c>), com quem assiste na ligação de saída; assistir = o player
    /// aberto de uma ligação de entrada; filme = ligação do modo filme conectada (anfitrião ou espectador, <c>_filmeLinks</c>); arquivo = pedido em <see cref="FaseArquivo.Transferindo"/>
    /// (<c>_pedidosArquivo</c>). O id da ligação (<c>PeerId</c>) é o id da conta na sala. Filme e arquivo sem ninguém do outro lado não contam: é arquivo local, que a spec deixa de fora.
    /// </summary>
    UsoAgora UsoDeAgora()
    {
        List<string>? transmite = null, assiste = null, filme = null, arquivo = null;
        if (_sender.Running)
            transmite = _links.Values.Where(l => l.IAmSender && l.Connected).Select(l => l.PeerId)
                .Concat(_web.Values.Where(s => s.JaLigou).Select(s => s.PeerId)).Distinct().ToList(); // _web: quem assiste pelo navegador (MainForm.Navegador.cs); sem ele aqui, o servidor não prova o "assiste" dele
        if (_links.Count > 0)
            foreach (var l in _links.Values)
                if (!l.IAmSender && _linkViewers.TryGetValue(l.SessionId, out var v) && v.Running) (assiste ??= new()).Add(l.PeerId);
        foreach (var a in _assistindoWeb.Values)
            if (_linkViewers.TryGetValue(a.Sid, out var v) && v.Running) (assiste ??= new()).Add(a.PeerId);
        if (_filmeLinks.Count > 0)
            foreach (var l in _filmeLinks.Values)
                if (l.Connected) (filme ??= new()).Add(l.PeerId);
        if (_pedidosArquivo.Count > 0)
            foreach (var p in _pedidosArquivo.Values)
                if (!p.Terminado && p.Fase == FaseArquivo.Transferindo) (arquivo ??= new()).Add(p.AmigoId);
        return new UsoAgora(transmite, assiste, filme, arquivo);
    }

    // ------------------------------------------------------------------ aviso único (spec 018, D39, N28)

    /// <summary>Nulo até a primeira consulta (o estado já foi lido). Em teste automático não há aviso.</summary>
    bool? _avisoUsoPendente;
    /// <summary>A faixa que está na tela é a do uso (e não a do diagnóstico): o "Tudo certo" marca a flag certa.</summary>
    bool _faixaEhDoUso;

    /// <summary>
    /// A faixa do diagnóstico, uma vez, com o texto do tempo de uso por conta: na primeira abertura com o pulso, para todos, nos três estados. Espera a janela estar à vista e a pessoa
    /// num grupo (como a do diagnóstico) e a vez da faixa do diagnóstico, se ela também estiver pendente.
    /// </summary>
    void AtualizarAvisoDoUso()
    {
        _avisoUsoPendente ??= !Automated && !_state.UsoAvisoVisto;
        if (_avisoUsoPendente != true || _avisoDiagnosticoPendente || _faixaDiagnosticoAberta) return;
        if (!Visible || WindowState == FormWindowState.Minimized || !PodeMostrarFaixaDiagnostico) return;
        _avisoUsoPendente = false;
        MostrarFaixaDoUso();
    }

    void MostrarFaixaDoUso()
    {
        _faixaEhDoUso = true;
        _faixaDiagnosticoTexto.Text = TextoDiagnostico.FaixaDoUso;
        _faixaDiagnosticoDica.SetToolTip(_faixaDiagnosticoTexto, TextoDiagnostico.AvisoDoUso);
        _faixaDiagnosticoDesligar.Visible = false; // o uso por conta não tem interruptor (D39)
        _faixaDiagnosticoSaibaMais.Visible = false; // a página "Sobre o diagnóstico" é de outro assunto; o link da política cobre este
        _faixaDiagnosticoAberta = true;
        AplicarFaixas(); // MainForm.AvisosWeb.cs
        CorrigirOrdemDoEncaixe();
        AvisarModulo(AvisosDaPonte.Nome);
    }

    void MarcarAvisoDoUsoVisto()
    {
        _state.UsoAvisoVisto = true;
        _avisoUsoPendente = false;
        if (!Automated) _state.Save();
    }
}

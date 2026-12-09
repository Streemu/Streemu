using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Streemu.Telemetria;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O Diagnóstico das Configurações da casca web (spec 048, F9; <c>Ui/Web/Ponte.Diagnostico.cs</c>): de onde a ponte lê o modo, o resumo e o histórico, e por onde grava a escolha e abre as janelas. Cada gravação passa
/// pelo MESMO caminho da página WinForms (os interruptores <c>_teleEnviar</c> e <c>_teleAnonimo</c> e <c>TrocarModoDoDiagnostico</c>; <c>TelaDoHistoricoDeEnvios.AplicarSoQuandoMarcar</c>; as janelas dos botões): o
/// estado, o log e o aviso à página são os mesmos nas duas interfaces. Nada de texto livre, caminho, nome ou endereço vai à página: só listas fechadas e números (<c>DiagnosticoDaPonte</c>). Telemetria nova não há:
/// o que já sai (o evento <c>tela</c> com <c>pagina</c> "diagnostico") continua pelo <c>UiSinais</c>.
/// </summary>
public sealed partial class MainForm
{
    FonteDeDiagnostico FonteDeDiagnosticoDaCasca() => new(DiagnosticoParaAPaginaAgora, DefinirModoDoDiagnosticoDaCasca, AcaoDoDiagnosticoDaCasca);

    /// <summary>Assinatura do último estado que a página recebeu (por <c>diag.obter</c> ou <c>diag.mudou</c>): o aviso só sai quando algo que ela mostra mudou, sem rajada.</summary>
    string _diagWebAssinatura = "";
    int _diagWebTick;

    static string ModoParaAPagina(ModoEnvio modo) => modo switch { ModoEnvio.Completo => "ligado", ModoEnvio.Anonimo => "anonimo", _ => "desligado" };

    SituacaoEnvio SituacaoDoDiagnostico() => _tele?.Situacao() ?? _teleNaoLigou ?? new SituacaoEnvio(EstadoEnvio.Neutro, "Preparando diagnóstico", "Ligando o diagnóstico.");

    /// <summary>
    /// O resumo na lista fechada da ponte. Falhando é <c>erro</c> em qualquer modo; desligado vem antes do resto; verde (ou o anônimo em dia, que a tela WinForms não pinta de verde) é <c>ok</c>; sem serviço de envio
    /// nesta abertura (teste automático sem servidor) é <c>desligado</c>; o resto (esperando a faixa, a conta, o primeiro envio ou a próxima abertura) é <c>preparando</c>.
    /// </summary>
    static string EstadoParaAPagina(SituacaoEnvio s, ModoEnvio modo, bool semServico)
    {
        if (s.Estado == EstadoEnvio.Falha) return "erro";
        if (modo == ModoEnvio.Desligado) return "desligado";
        if (s.Estado == EstadoEnvio.Ok || s.EmDia) return "ok";
        return semServico ? "desligado" : "preparando";
    }

    /// <summary>O id que a página vê de um envio: opaco e curto (o id do pacote no servidor nunca sai).</summary>
    static string IdOpacoDoEnvio(string pacote) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pacote)))[..12].ToLowerInvariant();

    /// <summary>
    /// Monta o estado de agora. <paramref name="marcarVistos"/>: a pessoa está olhando o histórico (a aba Diagnóstico da web à vista), então o que subiu deixa de ser "novo" e o ponto do botão da tela WinForms some,
    /// como quando ela abre a categoria lá.
    /// </summary>
    DiagnosticoParaAPagina MontarDiagnosticoParaAPagina(bool marcarVistos)
    {
        var modo = Envio.ModoDosAjustes(_state);
        var situacao = SituacaoDoDiagnostico();
        var lista = HistoricoEnvios.Listar();
        if (marcarVistos && lista.Any(e => !e.Visto)) { HistoricoEnvios.MarcarVistos(); _settingsPage?.SetBadge("Diagnóstico", false); }
        var historico = lista.Take(DiagnosticoDaPonte.TetoDoHistorico).Select(e => new EnvioParaAPagina(
            IdOpacoDoEnvio(e.Pacote),
            DateTime.TryParse(e.Quando, null, System.Globalization.DateTimeStyles.RoundtripKind, out var q) ? q.ToUniversalTime() : DateTime.UnixEpoch,
            TelaDoHistoricoDeEnvios.MotivoParaAPagina(e.Motivo),
            e.Modo == nameof(ModoEnvio.Anonimo),
            e.Arquivos.Count,
            (int)Math.Min(int.MaxValue, (e.Bytes + 1023) / 1024))).ToList();
        return new DiagnosticoParaAPagina(
            ModoParaAPagina(modo),
            EstadoParaAPagina(situacao, modo, semServico: _tele == null && _teleNaoLigou != null),
            _tele?.UltimoOk?.ToUniversalTime(),
            _state.TelemetriaSoQuandoMarcar,
            AtalhoProblema.Nome,
            historico);
    }

    /// <summary>A hora do último contato conta só até o minuto: a página a mostra assim, e um envio a cada 5 s não vira uma rajada de <c>diag.mudou</c>.</summary>
    static string AssinaturaDoDiagnostico(DiagnosticoParaAPagina d) =>
        $"{d.Modo}|{d.Estado}|{d.UltimoOkUtc?.ToString("yyyyMMddHHmm")}|{d.SoQuandoMarcar}|{string.Join(",", d.Historico.Select(e => $"{e.Id}:{e.Arquivos}:{e.Kb}"))}";

    /// <summary>A aba Diagnóstico da web está à vista: quem a vê já leu o histórico, então o que subiu deixa de ser "novo".</summary>
    bool DiagnosticoAVista() => _telaNaCasca == "configuracoes" && _paginaNaCasca == "diagnostico";

    /// <summary>
    /// A página avisou que abriu a categoria Diagnóstico (<c>config.categoria</c>, MainForm.ConfigWeb.cs): o <c>diag.obter</c> dela chega antes desse aviso (com <c>_paginaNaCasca</c> ainda na categoria anterior) e não
    /// marcaria nada; aqui marca. Só toca o disco quando há algo não visto (<c>TemNovo</c>).
    /// </summary>
    void MarcarHistoricoVistoNaWeb()
    {
        if (!HistoricoEnvios.TemNovo()) return;
        HistoricoEnvios.MarcarVistos();
        _settingsPage?.SetBadge("Diagnóstico", false);
    }

    /// <summary>O que a ponte devolve em <c>diag.obter</c> e no evento: guarda a assinatura para o próximo aviso não repetir o que a página já tem.</summary>
    DiagnosticoParaAPagina DiagnosticoParaAPaginaAgora()
    {
        var d = MontarDiagnosticoParaAPagina(marcarVistos: DiagnosticoAVista());
        _diagWebAssinatura = AssinaturaDoDiagnostico(d);
        return d;
    }

    /// <summary>
    /// Algo do Diagnóstico mudou (o modo, o interruptor da série, o histórico, o resumo): avisa a página, mas só se o que ela mostra mudou de fato (coalesce por assinatura). Só com as Configurações à vista na casca e a
    /// página já de pé (ela lê ao abrir). Telemetria e envio não dependem disto: um erro aqui nunca chega à pessoa.
    /// </summary>
    void NotificarDiagnosticoWeb()
    {
        try
        {
            if (_cascaWeb is not { EmPe: true } casca || !_cascaPaginaPronta || _telaNaCasca != "configuracoes") return;
            var d = MontarDiagnosticoParaAPagina(marcarVistos: DiagnosticoAVista()); // monta (e lê o disco) uma vez só: o evento sai com este mesmo objeto
            var assinatura = AssinaturaDoDiagnostico(d);
            if (assinatura == _diagWebAssinatura) return;
            _diagWebAssinatura = assinatura;
            casca.EmitirDiagMudou(d);
        }
        catch { }
    }

    /// <summary>Roda a cada segundo (<c>TickTelemetria</c>): com a aba Diagnóstico à vista na casca, olha a cada 3 s se o resumo ou o histórico mudou (o histórico está no disco; não se lê todo segundo).</summary>
    void TickDiagnosticoWeb()
    {
        if (_telaNaCasca != "configuracoes" || _paginaNaCasca != "diagnostico" || _diagWebTick++ % 3 != 0) return;
        NotificarDiagnosticoWeb();
    }

    /// <summary>
    /// <c>diag.definirModo</c> (a ponte já validou o texto): faz o que a pessoa faria nos interruptores do WinForms. Os interruptores mudam sem disparar o próprio caminho e depois entra o MESMO método de quem clicaria
    /// (<c>MudarEnvioTelemetria</c> ou <c>MudarEnvioAnonimo</c>: grava, aplica na sessão, mostra ou esconde o do anônimo, escreve o log e avisa a página). Devolve o modo que ficou.
    /// </summary>
    string DefinirModoDoDiagnosticoDaCasca(string modo)
    {
        var novo = modo switch { "ligado" => ModoEnvio.Completo, "anonimo" => ModoEnvio.Anonimo, _ => ModoEnvio.Desligado };
        if (novo == Envio.ModoDosAjustes(_state)) return ModoParaAPagina(novo);
        _teleMudandoInterruptor = true;
        try { _teleEnviar.Checked = novo == ModoEnvio.Completo; _teleAnonimo.Checked = novo == ModoEnvio.Anonimo; }
        finally { _teleMudandoInterruptor = false; }
        if (novo == ModoEnvio.Anonimo) { MostrarOpcaoAnonima(true); MudarEnvioAnonimo(true); }
        else MudarEnvioTelemetria(novo == ModoEnvio.Completo);
        return ModoParaAPagina(Envio.ModoDosAjustes(_state));
    }

    /// <summary>
    /// <c>diag.acao</c> (a ponte já validou a ação): faz o mesmo que o botão do WinForms. Devolve se deu certo, e a ponte recusa se não. As que abrem janela ficam para depois da resposta, como o <c>config.abrirNoApp</c>
    /// (abrir janela dentro do tratamento da mensagem da página reentra no navegador); são descartadas (falso) se a página está fora da vista ou já há um pedido na fila (uma página em laço não pode empilhar
    /// janelas). Copiar o relatório não abre janela: roda aqui mesmo, e só devolve verdadeiro se a área de transferência aceitou.
    /// </summary>
    /// <summary>A ação do Diagnóstico que está na fila da janela agora (nula se o pedido na fila é outro ou não há).</summary>
    string? _diagAcaoNaFila;

    bool AcaoDoDiagnosticoDaCasca(string acao)
    {
        if (!IsHandleCreated || _telaNaCasca != "configuracoes") return false;
        // Os dois botões de Ferramentas fazem o que o MainForm.cs:191-192 faz (aquele arquivo roda toda a bateria; o corpo de duas linhas fica copiado aqui, com o mesmo texto de log)
        if (acao == "copiarRelatorio")
        {
            try { Clipboard.SetText(BuildReport()); Log.Info("Relatório copiado. Cole no Discord ou mande para análise."); return true; }
            catch (Exception e) { Log.Info($"Diagnóstico na interface web: a ação {acao} falhou ({e.GetType().Name})."); return false; } // nunca vira janela de erro
        }
        // clique duplo no mesmo botão: a janela já vai abrir, então o segundo não é erro para a pessoa (só não empilha outra)
        if (_pedidoDeTelaPendente) return _diagAcaoNaFila == acao;
        _pedidoDeTelaPendente = true;
        _diagAcaoNaFila = acao;
        BeginInvoke(() =>
        {
            _pedidoDeTelaPendente = false;
            _diagAcaoNaFila = null;
            if (IsDisposed) return;
            try
            {
                switch (acao)
                {
                    case "marcar": MarcarProblema(pedirNota: true); break; // o botão "Marcar problema" (MainForm.Telemetria.cs)
                    case "verEnviado": TelaDeEnvios.MostrarPrevia(); break; // "Ver o que é enviado" (MainForm.HistoricoDiagnostico.cs)
                    case "sobre": MostrarSobreDiagnostico(); break; // "Sobre o diagnóstico" (MainForm.SobreDiagnostico.cs)
                    case "abrirPastaLogs": Process.Start(new ProcessStartInfo("explorer.exe", Log.Folder) { UseShellExecute = true }); break;
                }
            }
            catch (Exception e) { Log.Info($"Diagnóstico na interface web: a ação {acao} falhou ({e.GetType().Name})."); } // nunca vira janela de erro
        });
        return true;
    }
}

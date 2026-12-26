using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Streemu.Telemetria;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O Diagnóstico das Configurações da casca web (spec 048, F9; <c>Ui/Web/Ponte.Diagnostico.cs</c>): de onde a ponte lê o modo, o resumo e o histórico, e por onde grava a escolha e abre as janelas. Cada gravação passa
/// pelo MESMO caminho da página WinForms (os interruptores <c>_teleEnviar</c> e <c>_teleAnonimo</c> e <c>TrocarModoDoDiagnostico</c>; <c>TelaDoHistoricoDeEnvios.AplicarSoQuandoMarcar</c>): o
/// estado, o log e o aviso à página são os mesmos nas duas interfaces. O estado do <c>diag</c> só leva listas fechadas e números (<c>DiagnosticoDaPonte</c>); o módulo <c>detalhes</c> leva os textos que a tela
/// WinForms mostrava (o que sobe, um envio, o sobre, o registro), com o registro filtrado (<c>DetalhesDaPonte.Linha</c>). Telemetria nova não há:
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
    /// <c>diag.acao</c> (a ponte já validou a ação): faz o mesmo que o botão do WinForms. Devolve se deu certo, e a ponte recusa se não. O que abre algo fica para depois da resposta, como o <c>config.abrirNoApp</c>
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
        // clique duplo no mesmo botão: já vai acontecer, então o segundo não é erro para a pessoa (só não empilha outro)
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
                    case "abrirPastaLogs": Process.Start(new ProcessStartInfo("explorer.exe", Log.Folder) { UseShellExecute = true }); break;
                }
            }
            catch (Exception e) { Log.Info($"Diagnóstico na interface web: a ação {acao} falhou ({e.GetType().Name})."); } // nunca vira janela de erro
        });
        return true;
    }

    // ---- as perguntas do "Marcar problema" pela casca (chamadas pelo MarcarProblema, MainForm.Telemetria.cs)

    async Task PedirNotaNaPaginaAsync(DateTime quando, string marca)
    {
        try
        {
            var nota = await Dialogos.PedirTextoAsync(new DialogoWeb("Problema marcado", $"Marcado às {quando:HH:mm:ss}; os logs já estão subindo. Quer dizer o que aconteceu? (opcional)",
                [new BotaoDoDialogo("enviar", "Enviar", TipoDeBotao.Primario), new BotaoDoDialogo("fechar", "Agora não")],
                Campo: new CampoDoDialogo(500, Rotulo: "Ex.: a live do amigo travou, áudio estourado")) { Opcional = true, ExpiraSemTexto = 60 }); // ninguém a pediu: some sozinha e nunca vira diálogo do Windows por cima da live
            if (nota != null && !IsDisposed) GravarNotaDoProblema(marca, nota);
        }
        catch (Exception e) { Log.Info($"Diagnóstico na interface web: a nota do problema falhou ({e.GetType().Name})."); }
    }

    readonly MarcacaoPendente _marcacaoPendente = new();
    DialogoWeb? _perguntaDaMarcacao;

    /// <summary>Interface só web: com a casca à vista pergunta na página; fora de vista avisa e guarda, sem abrir janela nem tomar o foco do jogo.</summary>
    void PerguntarOuGuardarMarcacao(DateTime quando)
    {
        if (CascaAVista) { _marcacaoPendente.Descartar(); _ = PerguntarEnvioDesligadoNaPaginaAsync(quando); return; }
        _marcacaoPendente.Guardar(quando);
        string aviso = $"Problema marcado às {quando:HH:mm}. O diagnóstico está desligado: abra o {UiBrand.Name} para decidir se envia.";
        ConfirmarMarcacao(aviso);
    }

    /// <summary>A confirmação de que o problema foi marcado. Interface só web: minimizado ou no palco o <see cref="Notify"/> não mostra nada legível, então vai balão (escondido, ele já põe).</summary>
    void ConfirmarMarcacao(string aviso)
    {
        Notify(aviso);
        if (InterfaceSoWeb && Visible && !CascaAVista) MostrarBalao(8000, UiBrand.Name, aviso, ToolTipIcon.Info);
    }

    /// <summary>A cada segundo: a janela voltou à vista (ou a casca caiu de vez e vale a janela de sempre) com uma marcação esperando.</summary>
    void TalvezPerguntarMarcacaoPendente()
    {
        if (!_marcacaoPendente.Tem) return;
        bool soWeb = InterfaceSoWeb;
        if (_marcacaoPendente.Tirar(!soWeb || CascaAVista, DateTime.Now) is not { } quando || _tele?.Modo != ModoEnvio.Desligado) return;
        if (soWeb) _ = PerguntarEnvioDesligadoNaPaginaAsync(quando); else PerguntarEnvioDesligado(quando);
    }

    /// <summary>Marcou com o diagnóstico Desligado: nada sai sem o "Enviar só isto" (spec 018, seção 6). O padrão é não enviar.</summary>
    async Task PerguntarEnvioDesligadoNaPaginaAsync(DateTime quando)
    {
        try
        {
            if (TelaDeEnvios.TextoDaMarcacaoDesligada(quando) is not { } marcacao) return;
            // interface só web: opcional, para nunca virar janela por cima do jogo; se a casca sair de vista antes da resposta, a marcação volta a esperar
            var pergunta = DiagnosticoDaPonte.PerguntaDaMarcacaoDesligada(marcacao.Texto, marcacao.TemItens) with { Opcional = InterfaceSoWeb };
            if (_perguntaDaMarcacao is { } antiga) Dialogos.Cancelar(antiga); // marcou de novo sem responder: vale a mais nova
            _perguntaDaMarcacao = pergunta;
            var (escolha, apareceu) = await Dialogos.PerguntarSeApareceuAsync(pergunta);
            if (!ReferenceEquals(_perguntaDaMarcacao, pergunta)) return;
            _perguntaDaMarcacao = null;
            // sem resposta porque a casca saiu de vista, ou porque a pergunta nem apareceu (página sem confirmar): não foi recusa, a marcação volta a esperar
            if (escolha == null && pergunta.Opcional && (!apareceu || !CascaAVista))
            {
                _marcacaoPendente.Guardar(quando, !apareceu && CascaAVista ? DateTime.Now + MarcacaoPendente.EsperaDeNovaTentativa : default);
                return;
            }
            // vale o id do botão, venha da página ou do diálogo do Windows (que tem os mesmos rótulos, ver DialogoNativo): minimizar entre a pergunta e o clique não descarta a escolha
            if (escolha != "enviar" || IsDisposed) return;
            var (_, mensagem) = await TelaDeEnvios.EnviarSoEsteAsync(paraAPagina: true);
            if (IsDisposed) return;
            Dialogos.Avisar(mensagem);
            NotificarDiagnosticoWeb();
        }
        catch (Exception e) { Log.Info($"Diagnóstico na interface web: o envio da marcação falhou ({e.GetType().Name})."); }
    }

    // ---- o módulo "detalhes": o que a tela WinForms do Diagnóstico abria em janelas (envios, sobre) e o "Detalhes técnicos" com o registro ao vivo

    readonly RegistroDaCasca _registroDaCasca = new();

    ModuloDaPonte ModuloDeDetalhesDaCasca() => new ModuloDaPonte("detalhes", () => DetalhesDaPonte.Estado(_registroDaCasca, _registroDaCasca.Aberto ? TextoDoStatusDoDiagnostico() : ""))
        .Acao("registro", d => { AbrirRegistroDaCasca(d.Booleano("aberto")); return null; })
        .Acao("sobre", _ => DetalhesDaPonte.Texto(TextoDiagnostico.TituloDoAviso, TextoDiagnostico.Completo))
        .Acao("saibaMais", _ => { DepoisDaResposta(() => Net.Conta.AbrirNavegador(TextoDiagnostico.UrlPolitica)); return null; })
        .Acao("abrirPasta", _ => { DepoisDaResposta(() => { Directory.CreateDirectory(Pasta.Raiz); Process.Start(new ProcessStartInfo("explorer.exe", Pasta.Raiz) { UseShellExecute = true }); }); return null; })
        .AcaoAsync("previa", async (_, _) =>
        {
            var tela = TelaDeEnvios;
            return DetalhesDaPonte.Texto("O que é enviado", await Task.Run(() => tela.TextoDaPrevia("nesta tela, em Séries da live enviadas")));
        })
        .Acao("envio", d => DetalhesDaPonte.Texto("O que foi enviado", TelaDoHistoricoDeEnvios.TextoDoEnvio(EnvioPeloIdOpaco(DetalhesDaPonte.Id(d)))))
        .AcaoAsync("apagar", async (d, _) => new JsonObject { ["apagado"] = await ApagarEnvioDaCascaAsync(DetalhesDaPonte.Id(d)) }, TimeSpan.FromMinutes(5));

    /// <summary>O envio que a página aponta pelo id opaco; some da lista = recusa (a tela se atualiza pelo <c>diag.mudou</c>).</summary>
    static EntradaEnvio EnvioPeloIdOpaco(string id) => HistoricoEnvios.Listar().FirstOrDefault(e => IdOpacoDoEnvio(e.Pacote) == id)
        ?? throw new RecusaDaPonte(Ponte.Motivo.Falhou, "Esse envio não está mais na lista. Saia e volte para esta tela.");

    async Task<bool> ApagarEnvioDaCascaAsync(string id)
    {
        var tela = TelaDeEnvios;
        EnvioPeloIdOpaco(id); // id que não existe nem chega a perguntar
        if (!tela.PodeApagar) throw new RecusaDaPonte(Ponte.Motivo.Falhou, TelaDoHistoricoDeEnvios.SemEnvioParaApagar);
        if (await Dialogos.PerguntarAsync(new DialogoWeb("Apagar envio", TelaDoHistoricoDeEnvios.PerguntaDeApagar,
                [new BotaoDoDialogo("apagar", "Apagar", TipoDeBotao.Perigo), new BotaoDoDialogo("cancelar", "Cancelar")])) != "apagar" || IsDisposed)
            return false;
        var (ok, mensagem) = await tela.ApagarNoServidorAsync(EnvioPeloIdOpaco(id), paraAPagina: true); // confere de novo depois da resposta: a lista pode ter mudado
        if (IsDisposed) return false;
        if (!ok) throw new RecusaDaPonte(Ponte.Motivo.Falhou, mensagem);
        Dialogos.Avisar(mensagem, TipoDeAviso.Sucesso);
        NotificarDiagnosticoWeb();
        if (tela.TomarPerguntaDaSerie())
        {
            // fora desta ação: ela já pode responder que apagou
            BeginInvoke(async () =>
            {
                try
                {
                    if (await Dialogos.PerguntarAsync(new DialogoWeb("Série da live", TelaDoHistoricoDeEnvios.PerguntaDaSerie,
                            [new BotaoDoDialogo("sim", "Só quando eu marcar", TipoDeBotao.Primario), new BotaoDoDialogo("nao", "Deixar como está")])) == "sim" && !IsDisposed)
                        tela.AplicarSoQuandoMarcar(true);
                }
                catch (Exception e) { Log.Info($"Diagnóstico na interface web: a pergunta da série falhou ({e.GetType().Name})."); }
            });
        }
        return true;
    }

    /// <summary>A casca saiu das Configurações, recarregou ou foi embora: quem fecha o registro ao vivo é o app. A página não tem como pedir (fora da tela a ponte recusa; caída, nem pede).</summary>
    void FecharRegistroDaCasca() => _registroDaCasca.Fechar();

    void AbrirRegistroDaCasca(bool aberto)
    {
        if (aberto) _registroDaCasca.Abrir(); else _registroDaCasca.Fechar();
        AvisarModulo("detalhes");
    }

    /// <summary>Abre algo fora do app (navegador, Explorador) depois de a resposta sair; falha nunca vira janela de erro.</summary>
    void DepoisDaResposta(Action acao) => BeginInvoke(() =>
    {
        try { if (!IsDisposed) acao(); }
        catch (Exception e) { Log.Info($"Diagnóstico na interface web: não deu para abrir ({e.GetType().Name})."); }
    });
}

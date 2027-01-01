using Streemu.Telemetria;
using Streemu.Ui;
using Streemu.Ui.Insignias;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A tela de Configurações da casca web (spec 048, F6; <c>Ui/Web/Ponte.Config.cs</c>): de onde a ponte lê os valores e por onde a página os grava. Cada gravação passa pelo MESMO caminho da tela WinForms (o método
/// próprio, ou o controle de lá, cujo evento faz o resto): o estado salvo, o efeito na hora (selo, escala, canal) e o aviso <c>config.mudou</c> são os mesmos nas duas interfaces.
/// </summary>
public sealed partial class MainForm
{
    /// <summary>O pedido do fichário (MainForm.FicharioWeb.cs) é uma forma de mostrar as Configurações: engrenagem, aba ou sair delas o desfaz antes de abrir a tela.</summary>
    void ZerarPedidoDoFichario() { _ficharioNaWeb = false; _ficharioDeQuem = null; _abaDoAteliePedida = null; }

    /// <summary>A aba da web que o app pede à página ao abrir as Configurações por um atalho (o sinal do diagnóstico): a página a lê no <c>config.obter</c> (<c>irPara</c>) até confirmar com <c>config.categoria</c>. Nulo = a página fica onde estava.</summary>
    string? _categoriaPedidaNaWeb;

    /// <summary>Ler não gasta o pedido: a resposta pode não chegar (prazo da página, suspensão, recarga), e gasto na leitura ele se perdia. Quem o dá por atendido é o <see cref="CategoriaDaWeb"/>.</summary>
    string? CategoriaPedidaNaWeb() => _categoriaPedidaNaWeb;

    /// <summary>A seção da tela WinForms que tem aba própria na web e que um atalho do app (não a engrenagem) abre direto nela: o Perfil (avatar da barra) e o Diagnóstico (sinal da barra).</summary>
    static string? AbaDaWebDaSecao(string section) => section switch { "Perfil" => "perfil", "Diagnóstico" => "diagnostico", _ => null };

    FonteDeConfig FonteDeConfigDaCasca() => new(ValoresDeConfig, BloqueadasDeConfig, DefinirConfigDaCasca, AbrirTelaDaCasca, CategoriaDaWeb, CategoriaPedidaNaWeb, ProcurarAtualizacaoDaCascaWeb);

    /// <summary>
    /// A página pediu "Procurar atualização" (<c>atualizacao.procurar</c>): o mesmo <see cref="CheckUpdateNowAsync"/> do botão do WinForms (MainForm.Atualizacao.cs), com os mesmos avisos. Adiado para
    /// depois da resposta da ponte porque o método pode abrir um diálogo; a guarda contra procura dupla é a dele (<c>_procurandoAtualizacao</c>).
    /// </summary>
    void ProcurarAtualizacaoDaCascaWeb()
    {
        if (!IsHandleCreated) return;
        BeginInvoke(async () =>
        {
            if (IsDisposed) return;
            try { await CheckUpdateNowAsync(); }
            catch (Exception e)
            {
                if (_closing.IsCancellationRequested) return;
                try { Log.Info($"Atualização: o botão da interface web falhou ({e.GetType().Name})."); } catch { }
            }
        });
    }

    /// <summary>
    /// A categoria das Configurações que a página web mostra, no vocabulário da telemetria (<c>UiSinais.NomeDaPaginaWeb</c>); vazio fora das Configurações na casca. Só a thread da interface mexe.
    /// O <c>NotificarTela</c> a usa no lugar da categoria do WinForms, que com a casca à vista estaria velha.
    /// </summary>
    string _paginaNaCasca = "";

    /// <summary>
    /// A página avisou a aba aberta (<c>config.categoria</c>, já validada e só com as Configurações à vista): grava a troca de página. O tempo (<c>ms</c>) só vem na troca de aba e só vira
    /// <c>abrir_pagina</c> com a casca à vista: janela minimizada ou escondida entre o clique e a pintura daria um tempo falso. Telemetria nunca derruba a interface.
    /// </summary>
    void CategoriaDaWeb(string aba, int? ms)
    {
        // a página mostra a aba pedida, ou a pessoa escolheu outra (só a troca de aba manda o tempo): o pedido acabou
        if (ms != null || aba == _categoriaPedidaNaWeb) _categoriaPedidaNaWeb = null;
        try
        {
            string pagina = UiSinais.NomeDaPaginaWeb(aba);
            _paginaNaCasca = pagina;
            if (aba == "diagnostico" && _telaNaCasca == "configuracoes") MarcarHistoricoVistoNaWeb(); // MainForm.DiagnosticoWeb.cs
            NotificarTela();
            if (ms is { } tempo && Visible && WindowState != FormWindowState.Minimized && _cascaHost.Visible)
                UiSinais.AbriuPagina(pagina, tempo, web: true);
        }
        catch { }
    }

    /// <summary>Os valores de agora, lidos da mesma fonte que a tela WinForms (o estado salvo e, onde o WinForms guarda no controle, o controle).</summary>
    IReadOnlyDictionary<string, object> ValoresDeConfig()
    {
        var v = ValoresDeConfigBase();
        var conta = ChaveInterfaceWeb.InterfaceNova; // spec 053: quando a opção "Interface antiga" existe, MainForm.ConviteInterface.cs
        if (TemMonitorLargo()) v["seloCentroNoUltrawide"] = _badgeCenterOnWide.Checked;
        if (ConviteInterfaceNova.OpcaoVisivel(conta, _state.NasceuNaInterfaceNova, NaInterfaceAntiga))
        {
            v["interfaceAntiga"] = ConviteInterfaceNova.AntigaLigada(conta, FalhasDaCasca.PcDesistiu);
            if (_erroInterfaceNova != null) v["interfaceAntigaErro"] = _erroInterfaceNova;
        }
        return v;
    }

    Dictionary<string, object> ValoresDeConfigBase() => new()
    {
        ["dicasDeUso"] = _state.DicasDeUso,
        ["animacoesLeves"] = _state.AnimacoesLeves,
        ["avisosDesligados"] = _state.AvisosDesligados,
        ["liveBadgeHidden"] = _state.LiveBadgeHidden,
        ["openMyLiveOnStart"] = _state.OpenMyLiveOnStart,
        ["somNaLiveDesligado"] = _state.SomNaLiveDesligado,
        ["ofertaFpsSobreOJogoDesligada"] = _state.OfertaFpsSobreOJogoDesligada,
        ["fpsSegueCapturaDesligado"] = _state.FpsSegueCapturaDesligado,
        ["decodificarNaPlaca"] = _hwDecode.Checked,
        ["canalAtualizacao"] = Updater.NormalizarCanal(_state.CanalAtualizacao), // "nightly" ou "stable", como a tela WinForms lê
        ["iniciarComWindows"] = _startWithWindows.Checked,
        ["soQuandoMarcarSerie"] = _state.TelemetriaSoQuandoMarcar, // F9: o interruptor "Só enviar a série da live quando eu marcar" (Diagnóstico)
        // o selo "AO VIVO" (MainForm.MinhaLive.cs): os controles de lá são a fonte, e a posição neles é a da lista fechada
        ["seloEstilo"] = Escolha("seloEstilo", _badgeStyle.Selected),
        ["seloTamanho"] = Escolha("seloTamanho", _badgeSize.Selected),
        ["seloOpacidade"] = _badgeOpacity.Value,
        ["seloPiscar"] = _badgeBlink.Checked,
        ["seloCanto"] = Escolha("seloCanto", _badgeCorner.SelectedIndex),
        ["seloEspectadores"] = _badgeViewersOn.Checked,
        ["seloModoFotos"] = Escolha("seloModoFotos", _badgeViewersMode.Selected),
        ["reacoesPermitidas"] = !_state.ReacoesDesligadas, // MainForm.Reacoes.cs
        ["reacoesNaMinhaTela"] = !_state.ReacoesForaDaMinhaTela,
        ["reacoesDosOutros"] = !_state.ReacoesDosOutrosEscondidas,
        ["reacoesCanto"] = Escolha("reacoesCanto", _state.ReacoesLugar),
        ["reacoesTamanho"] = Escolha("reacoesTamanho", _state.ReacoesTamanho),
        ["encoder"] = Escolha("encoder", _encoder.SelectedIndex),
        ["latencia"] = Escolha("latencia", _latency.SelectedIndex),
        ["escala"] = ConfigDaPonte.Opcoes["escala"].MinBy(e => Math.Abs(int.Parse(e) - UiScale.User * 100))!,
        ["tema"] = _state.TemaAutomatico ? "automatico" : Theme.IsLight ? "claro" : "escuro",
    };

    static string Escolha(string chave, int posicao) => ConfigDaPonte.Opcoes[chave][Math.Clamp(posicao, 0, ConfigDaPonte.Opcoes[chave].Count - 1)];
    static int Posicao(string chave, object valor) => ConfigDaPonte.Opcoes[chave].ToList().IndexOf((string)valor);

    /// <summary>"Em monitor largo, perto do centro" só existe com um monitor largo ligado (a tela WinForms esconde a linha).</summary>
    static bool TemMonitorLargo() => Screen.AllScreens.Any(s => LiveViewersLayout.IsWide(s.Bounds));

    /// <summary>"Animações leves" só existe para quem a chave por conta das insígnias liberou (a tela WinForms esconde o cartão); a página também não o mostra.</summary>
    IReadOnlyDictionary<string, string> BloqueadasDeConfig()
    {
        var b = new Dictionary<string, string>();
        if (!Insignias07.Ligado) b["animacoesLeves"] = "Disponível só para quem recebeu a liberação das insígnias.";
        if (Updater.MotivoDeNaoReiniciar(!Idle, _updating) != null) b["interfaceAntiga"] = ConviteInterfaceNova.Bloqueada; // spec 053, 4.6: a página mostra a opção desabilitada com o motivo
        if (!_encoder.Enabled) b["encoder"] = b["latencia"] = "Você está ao vivo. Pare a live para trocar: vale para a próxima."; // a tela WinForms desabilita os dois campos (SetTransmitInputs)
        if (Automated) b["iniciarComWindows"] = "Indisponível nesta instância de teste."; // não tem caminho ligado no teste (MainForm.Inicio.cs): não mexe no Windows de verdade
        return b;
    }

    /// <summary>
    /// Grava uma das opções editáveis (a ponte já validou chave, tipo e lista) e devolve o valor que ficou. Onde a tela WinForms guarda a escolha num controle, muda o controle: o evento dele grava e aplica,
    /// como num clique. Escala, tema e interface antiga mexem na janela inteira: saem depois da resposta.
    /// </summary>
    object DefinirConfigDaCasca(string chave, object valor)
    {
        switch (chave)
        {
            case "dicasDeUso": AplicarDicasDeUso((bool)valor); return _state.DicasDeUso;
            case "animacoesLeves": AplicarAnimacoesLeves((bool)valor); return _state.AnimacoesLeves;
            case "avisosDesligados": AplicarAvisosDesligados((bool)valor); return _state.AvisosDesligados;
            case "soQuandoMarcarSerie": return TelaDeEnvios.AplicarSoQuandoMarcar((bool)valor); // MainForm.HistoricoDiagnostico.cs: o mesmo caminho do interruptor do WinForms (que também avisa a página)
            case "liveBadgeHidden": _badgeOn.Checked = !(bool)valor; return _state.LiveBadgeHidden;
            case "openMyLiveOnStart": _openMyLive.Checked = (bool)valor; return _state.OpenMyLiveOnStart;
            case "somNaLiveDesligado": _somNaLiveOn.Checked = !(bool)valor; return _state.SomNaLiveDesligado;
            case "ofertaFpsSobreOJogoDesligada": _ofertaNoJogoOn.Checked = !(bool)valor; return _state.OfertaFpsSobreOJogoDesligada;
            case "fpsSegueCapturaDesligado": MudarFpsSegueCaptura(!(bool)valor, "aparencia"); return _state.FpsSegueCapturaDesligado; // MainForm.FpsDaLive.cs: vale na live em curso
            case "decodificarNaPlaca": _hwDecode.Checked = (bool)valor; return _hwDecode.Checked;
            case "iniciarComWindows": _startWithWindows.Checked = (bool)valor; return _startWithWindows.Checked; // MainForm.Inicio.cs: a falha avisa e desfaz a marca
            case "seloEstilo": _badgeStyle.Selected = Posicao(chave, valor); return valor;
            case "seloTamanho": _badgeSize.Selected = Posicao(chave, valor); return valor;
            case "seloOpacidade": MudarOpacidadeDoSelo((int)valor); return _badgeOpacity.Value;
            case "seloPiscar": _badgeBlink.Checked = (bool)valor; return _badgeBlink.Checked;
            case "seloCanto": _badgeCorner.SelectedIndex = Posicao(chave, valor); return valor;
            case "seloEspectadores": _badgeViewersOn.Checked = (bool)valor; return _badgeViewersOn.Checked;
            case "seloModoFotos": _badgeViewersMode.Selected = Posicao(chave, valor); return valor;
            case "seloCentroNoUltrawide": _badgeCenterOnWide.Checked = (bool)valor; return _badgeCenterOnWide.Checked;
            case "reacoesPermitidas": PermitirReacoes((bool)valor); return valor;
            case "reacoesNaMinhaTela": MostrarReacoesNaMinhaTela((bool)valor); return valor;
            case "reacoesDosOutros": MostrarReacoesDosOutros((bool)valor); return valor;
            case "reacoesCanto": _state.ReacoesLugar = Posicao(chave, valor); MudouAAparenciaDasReacoes(); return valor;
            case "reacoesTamanho": _state.ReacoesTamanho = Posicao(chave, valor); MudouAAparenciaDasReacoes(); return valor;
            case "canalAtualizacao": _canalAtualizacao.SelectedIndex = Posicao(chave, valor); return valor; // MainForm.Atualizacao.cs: grava e procura no canal novo
            case "encoder": _encoder.SelectedIndex = Posicao(chave, valor); return valor; // lidos ao entrar ao vivo; não são guardados
            case "latencia": _latency.SelectedIndex = Posicao(chave, valor); return valor;
            case "escala":
                BeginInvoke(() => { if (!IsDisposed) { ApplyUserScale(int.Parse((string)valor) / 100.0, save: true); NotificarConfigWeb(); } });
                return valor;
            case "tema":
                BeginInvoke(() => { if (!IsDisposed) { DefinirTema((string)valor); NotificarConfigWeb(); } }); // MainForm.Tema.cs
                return valor;
            case "interfaceAntiga": // spec 053: grava na conta e reinicia; fora da chamada da ponte (o reinício fecha a WebView2 que pediu). Erro volta por config.mudou (interfaceAntigaErro)
                BeginInvoke(async () =>
                {
                    try { if (!IsDisposed) await MudarInterfaceNova(!(bool)valor); }
                    catch (Exception e) { Log.Info($"Interface nova: a troca pela casca falhou ({e.GetType().Name})."); }
                });
                return valor;
            default: throw new ArgumentOutOfRangeException(nameof(chave)); // a ponte só chama com as chaves de ConfigDaPonte.Editaveis
        }
    }

    /// <summary>A página pediu outra tela da casca (Novidades e Apoiar, os botões de Sistema; o Apoiar é a tela da casca, MainForm.ApoiarWeb.cs). Adiado, como acima, e com o mesmo descarte: sem tela da casca à vista ou com um pedido de tela pendente, o pedido é ignorado.</summary>
    void AbrirTelaDaCasca(string tela)
    {
        if (!IsHandleCreated || tela is not ("novidades" or "apoiar") || _telaNaCasca == null || _pedidoDeTelaPendente) return;
        _pedidoDeTelaPendente = true;
        BeginInvoke(() => { _pedidoDeTelaPendente = false; if (IsDisposed) return; if (tela == "apoiar") MostrarApoiar(); else MostrarNovidades(); });
    }

    // ---- o módulo "ajustes" (Configurações): o que é ação, não valor. O Firewall, o selo de exemplo e "Em outros aparelhos".

    bool _firewallOcupado;

    ModuloDaPonte ModuloDeAjustesDaCasca() => new ModuloDaPonte("ajustes", () => AjustesDaPonte.Estado(_fw, _firewallOcupado))
        .Acao("verSelo", _ => { VerOSeloDaCasca(); return null; })
        .Acao("verReacoes", _ => { MostrarExemploDeReacoes(); return null; })
        .AcaoAsync("abrirNavegador", async (_, _) => { await AbrirOStreemuNoNavegadorAsync(); return null; })
        .Acao("copiarLinkAndroid", _ => { CopiarLinkDoAndroid(); return null; })
        .AcaoAsync("conferirFirewall", async (_, _) => { await ConferirFirewallAsync(); return null; })
        .AcaoAsync("firewall", async (_, _) => { await FirewallPelaPaginaAsync(); return null; }, TimeSpan.FromMinutes(5)); // a pessoa lê a pergunta e ainda responde ao administrador do Windows

    /// <summary>"Ver como fica": o mesmo exemplo de 5 s do botão do WinForms, no selo de verdade.</summary>
    void VerOSeloDaCasca()
    {
        if (_badge == null) throw new RecusaDaPonte(Ponte.Motivo.Falhou, "O sinal de exemplo não aparece nesta instância de teste.");
        _badge.ShowSample();
    }

    /// <summary>
    /// "Em outros aparelhos" (spec 063): o endereço é daqui, nunca da página. Fora da thread da tela porque abrir o navegador pode girar o laço de mensagens
    /// dentro da chamada da WebView2, e ainda assim a falha volta para a página dizer o que fazer.
    /// </summary>
    async Task AbrirOStreemuNoNavegadorAsync()
    {
        if (Automated) throw new RecusaDaPonte(Ponte.Motivo.Falhou, "Esta instância de teste não abre o navegador.");
        if (!await Task.Run(() => Net.Conta.AbrirNavegador(UiBrand.UrlNavegador)))
            throw new RecusaDaPonte(Ponte.Motivo.Falhou, "Não deu para abrir o navegador. Entre em www.streemu.com.br/app pelo navegador que você usa.");
    }

    /// <summary>"Copiar link" do QR: pelo app, como os outros "copiar" da casca (a WebView2 pode negar a área de transferência à página).</summary>
    void CopiarLinkDoAndroid()
    {
        if (Automated) throw new RecusaDaPonte(Ponte.Motivo.Falhou, "Esta instância de teste não mexe na área de transferência.");
        if (!CopiarEndereco(UiBrand.UrlBaixarAndroid))
            throw new RecusaDaPonte(Ponte.Motivo.Falhou, "Não deu para copiar. Feche o que estiver usando a área de transferência e tente de novo.");
    }

    async Task ConferirFirewallAsync()
    {
        var lido = await Task.Run(FirewallCheck.Inspect);
        if (IsDisposed) return;
        if (_fw?.Summary != lido.Summary) Log.Info("Firewall: " + lido.Summary);
        _fw = lido;
        AvisarModulo("ajustes");
    }

    /// <summary>O botão do Firewall pela casca: as mesmas perguntas do <c>OnFirewallButton</c>, na página, e o estado conferido de novo depois de cada resposta.</summary>
    async Task FirewallPelaPaginaAsync()
    {
        if (_firewallOcupado) throw new RecusaDaPonte(Ponte.Motivo.Falhou, "O Firewall já está sendo conferido. Espere terminar.");
        _firewallOcupado = true;
        AvisarModulo("ajustes");
        try
        {
            await ConferirFirewallAsync();
            if (IsDisposed) return;
            if (_fw!.AllowedNow && !_fw.BlockingNow)
            {
                if (await Dialogos.PerguntarAsync(new DialogoWeb("Firewall do Windows", "Está liberado: os amigos conseguem chegar até você.\n\nAbrir as configurações do Firewall mesmo assim?",
                        [new BotaoDoDialogo("abrir", "Abrir o Firewall", TipoDeBotao.Primario), new BotaoDoDialogo("fechar", "Fechar")])) == "abrir" && !IsDisposed)
                    FirewallCheck.OpenAllowedAppsSettings();
                return;
            }
            var escolha = await Dialogos.PerguntarAsync(new DialogoWeb("Firewall do Windows", $"Liberar o {UiBrand.Name} no Firewall agora? O Windows vai pedir permissão de administrador uma vez.",
                [new BotaoDoDialogo("liberar", "Liberar agora", TipoDeBotao.Primario), new BotaoDoDialogo("manual", "Fazer à mão"), new BotaoDoDialogo("cancelar", "Cancelar")]));
            if (IsDisposed) return;
            if (escolha == "manual") { await AbrirFirewallAMaoNaPaginaAsync(); return; }
            if (escolha != "liberar") return;
            await ConferirFirewallAsync(); // a pergunta pode ter ficado aberta: outro caminho (o aviso do próprio Windows) já pode ter liberado
            if (IsDisposed) return;
            if (_fw!.AllowedNow && !_fw.BlockingNow) { Dialogos.Avisar("O Firewall já está liberado: os amigos conseguem chegar até você.", TipoDeAviso.Sucesso); return; }
            await LiberarPelaPaginaAsync();
        }
        finally
        {
            _firewallOcupado = false;
            if (!IsDisposed) AvisarModulo("ajustes");
        }
    }

    async Task LiberarPelaPaginaAsync()
    {
        var motivo = await LiberarNoFirewallAsync(); // MainForm.Firewall.cs: deu certo, avisa sozinho
        if (IsDisposed || motivo == null) return;
        if (await Dialogos.PerguntarAsync(new DialogoWeb("Firewall do Windows", PerguntaDeLiberarAMao(FirewallCheck.MotivoParaAPagina(motivo)),
                [new BotaoDoDialogo("abrir", "Abrir o Firewall", TipoDeBotao.Primario), new BotaoDoDialogo("fechar", "Fechar")])) == "abrir" && !IsDisposed)
            await AbrirFirewallAMaoNaPaginaAsync();
    }

    async Task AbrirFirewallAMaoNaPaginaAsync()
    {
        if (await Dialogos.PerguntarAsync(new DialogoWeb("Firewall do Windows", ComoLiberarAMao,
                [new BotaoDoDialogo("abrir", "Abrir o Firewall", TipoDeBotao.Primario), new BotaoDoDialogo("cancelar", "Cancelar")])) == "abrir" && !IsDisposed)
            FirewallCheck.OpenAllowedAppsSettings();
    }

    /// <summary>A pergunta da abertura (bloqueio confirmado depois de 30 s), com a casca à vista.</summary>
    async Task PerguntarFirewallNaAberturaAsync()
    {
        try
        {
            await AjustesDaPonte.PerguntarNaAberturaAsync(Dialogos, LiberarPelaPaginaAsync, ShowFirewallBlocked, () => IsDisposed || _closing.IsCancellationRequested);
        }
        catch (Exception e) { Log.Info($"Firewall: a pergunta na interface web falhou ({e.GetType().Name})."); }
    }

    /// <summary>Há um <c>tela.abrir</c> ou <c>diag.acao</c> já na fila da janela (o pedido que chega com um pendente, ou com a página fora da vista, é descartado; não há contagem por tempo).</summary>
    bool _pedidoDeTelaPendente;

    /// <summary>O estado das opções mudou (pela página, pela tela WinForms ou por outra parte do app): a página acompanha. Sem casca de pé e com a página ainda carregando não manda nada (ela lê ao abrir).</summary>
    void NotificarConfigWeb()
    {
        if (_cascaWeb is { EmPe: true } casca && _cascaPaginaPronta) casca.EmitirConfigMudou();
    }

    /// <summary>
    /// As opções que moram num controle do WinForms podem mudar fora da página (o app mexe neles). Aqui se escuta o mesmo controle, depois do código de lá (chamado no fim do BuildShell), e se avisa a página:
    /// o aviso vai por <c>BeginInvoke</c>, para o estado já estar gravado quando ela ler (o canal da atualização grava depois do evento do combo). Não lê nem grava nada do app.
    /// </summary>
    void LigarAvisosDeConfigWeb()
    {
        void Avisar() { if (IsHandleCreated && !IsDisposed) BeginInvoke(NotificarConfigWeb); }
        _badgeOn.CheckedChanged += (_, _) => Avisar();
        _openMyLive.CheckedChanged += (_, _) => Avisar();
        _somNaLiveOn.CheckedChanged += (_, _) => Avisar();
        _ofertaNoJogoOn.CheckedChanged += (_, _) => Avisar(); // aviso de FPS por cima do jogo (MainForm.Sugestao30Fps.cs: todos os caminhos passam por este interruptor)
        _hwDecode.CheckedChanged += (_, _) => Avisar();
        _startWithWindows.CheckedChanged += (_, _) => Avisar();
        _canalAtualizacao.SelectedIndexChanged += (_, _) => Avisar();
        _badgeBlink.CheckedChanged += (_, _) => Avisar();
        _badgeViewersOn.CheckedChanged += (_, _) => Avisar();
        _badgeCenterOnWide.CheckedChanged += (_, _) => Avisar();
        _badgeStyle.SelectedChanged += _ => Avisar();
        _badgeSize.SelectedChanged += _ => Avisar();
        _badgeViewersMode.SelectedChanged += _ => Avisar();
        _badgeOpacity.ValueChanged += _ => Avisar();
        _badgeCorner.SelectedIndexChanged += (_, _) => Avisar();
        _encoder.SelectedIndexChanged += (_, _) => Avisar();
        _latency.SelectedIndexChanged += (_, _) => Avisar();
        _encoder.EnabledChanged += (_, _) => Avisar(); // começou ou parou a live: os dois campos bloqueiam ou liberam
        Action aoMudarEscala = Avisar; // eventos estáticos: saem junto com a janela
        Action aoMudarTema = Avisar;
        UiScale.Changed += aoMudarEscala;
        Theme.Changed += aoMudarTema;
        Disposed += (_, _) => { UiScale.Changed -= aoMudarEscala; Theme.Changed -= aoMudarTema; };
    }
}

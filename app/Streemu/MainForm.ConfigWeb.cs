using Streemu.Telemetria;
using Streemu.Ui;
using Streemu.Ui.Insignias;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A tela de Configurações da casca web (spec 048, F6; <c>Ui/Web/Ponte.Config.cs</c>): de onde a ponte lê os valores, por onde grava as três opções que a web já edita (<c>dicasDeUso</c>, <c>animacoesLeves</c>,
/// <c>avisosDesligados</c>) e como a página pede a tela de sempre. Cada gravação passa pelo MESMO método da tela WinForms (<c>AplicarDicasDeUso</c> em MainForm.DicasDeUso.cs, <c>AplicarAnimacoesLeves</c> em
/// MainForm.Revelacao.cs e <c>AplicarAvisosDesligados</c> em MainForm.Avisos.cs): o estado, o efeito colateral e o aviso <c>config.mudou</c> são os mesmos nas duas interfaces. O resto das opções aparece só
/// leitura na página até a fatia que o liberar (Live, Assistir, Sistema com rede e registro, Diagnóstico).
/// </summary>
public sealed partial class MainForm
{
    /// <summary>
    /// A pessoa pediu a tela WinForms de Configurações (<c>config.abrirNoApp</c>), ou entrou pelo Perfil, que a web ainda não tem: a casca fica escondida até sair das Configurações
    /// (<c>SincronizarCascaWeb</c> zera ao sair). Sem a chave da interface web nada disso muda: a tela de sempre é a única.
    /// </summary>
    bool _ajustesNoWinFormsValor;

    /// <summary>
    /// Atribuir (a qualquer valor) também zera o pedido do fichário web (<c>MainForm.FicharioWeb.cs</c>): ele é uma forma de mostrar as Configurações, e engrenagem, aba, "tela de sempre" ou sair das Configurações
    /// (o <c>SincronizarCascaWeb</c> zera ao sair) já atribuem aqui antes de abrir a tela, então nenhum deles precisa saber do fichário.
    /// </summary>
    bool _ajustesNoWinForms
    {
        get => _ajustesNoWinFormsValor;
        set { _ajustesNoWinFormsValor = value; _ficharioNaWeb = false; _ficharioDeQuem = null; }
    }

    /// <summary>Só o Perfil ainda tem a frase "chega na próxima fatia" na web (F7): quem chega por ele vai direto à tela de sempre, que tem tudo. O Diagnóstico chegou à web na F9 (MainForm.DiagnosticoWeb.cs).</summary>
    static bool SecaoSoDoWinForms(string section) => section is "Perfil";

    /// <summary>A aba da web que o app pede à página ao abrir as Configurações por um atalho (o sinal do diagnóstico), uma vez: a página a lê no <c>config.obter</c> (<c>irPara</c>). Nulo = a página fica onde estava.</summary>
    string? _categoriaPedidaNaWeb;

    string? TomarCategoriaPedidaNaWeb()
    {
        var aba = _categoriaPedidaNaWeb;
        _categoriaPedidaNaWeb = null;
        return aba;
    }

    /// <summary>A seção da tela WinForms que tem aba própria na web e que um atalho do app (não a engrenagem) abre direto nela. Hoje só o Diagnóstico.</summary>
    static string? AbaDaWebDaSecao(string section) => section == "Diagnóstico" ? "diagnostico" : null;

    /// <summary>A categoria da web (047, seção 4) no nome da página que a tela WinForms de hoje tem. Live ainda mora em Aparência e o Firewall, em Conexão.</summary>
    static string NomeDaCategoriaNoWinForms(string categoria) => categoria switch
    {
        "perfil" => "Perfil",
        "aparencia" or "live" => "Aparência",
        "assistir" => "Assistir",
        "avisos" => "Notificações",
        "firewall" => "Conexão",
        "diagnostico" => "Diagnóstico",
        _ => "Sistema",
    };

    FonteDeConfig FonteDeConfigDaCasca() => new(ValoresDeConfig, BloqueadasDeConfig, DefinirConfigDaCasca, AbrirAjustesNoApp, AbrirTelaDaCasca, CategoriaDaWeb, TomarCategoriaPedidaNaWeb, ProcurarAtualizacaoDaCascaWeb);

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
        var conta = ChaveInterfaceWeb.InterfaceNova; // spec 053: a opção só existe com WebView2 e conta convidada ou que aceitou (MainForm.ConviteInterface.cs)
        if (ConviteInterfaceNova.OpcaoVisivel(conta, AmbienteWeb.Disponivel()))
        {
            v["interfaceNova"] = ConviteInterfaceNova.OpcaoLigada(conta, FalhasDaCasca.PcDesistiu);
            if (_erroInterfaceNova != null) v["interfaceNovaErro"] = _erroInterfaceNova;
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
    };

    /// <summary>"Animações leves" só existe para quem a chave por conta das insígnias liberou (a tela WinForms esconde o cartão); a página também não o mostra.</summary>
    IReadOnlyDictionary<string, string> BloqueadasDeConfig()
    {
        var b = new Dictionary<string, string>();
        if (!Insignias07.Ligado) b["animacoesLeves"] = "Disponível só para quem recebeu a liberação das insígnias.";
        if (Updater.MotivoDeNaoReiniciar(!Idle, _updating) != null) b["interfaceNova"] = ConviteInterfaceNova.Bloqueada; // spec 053, 4.6: a página mostra a opção desabilitada com o motivo
        return b;
    }

    /// <summary>Grava uma das opções editáveis (a ponte já validou chave e tipo) pelo mesmo método da tela WinForms e devolve o valor que ficou.</summary>
    bool DefinirConfigDaCasca(string chave, bool valor)
    {
        switch (chave)
        {
            case "dicasDeUso": AplicarDicasDeUso(valor); return _state.DicasDeUso;
            case "animacoesLeves": AplicarAnimacoesLeves(valor); return _state.AnimacoesLeves;
            case "avisosDesligados": AplicarAvisosDesligados(valor); return _state.AvisosDesligados;
            case "soQuandoMarcarSerie": return TelaDeEnvios.AplicarSoQuandoMarcar(valor); // MainForm.HistoricoDiagnostico.cs: o mesmo caminho do interruptor do WinForms (que também avisa a página)
            case "interfaceNova": // spec 053: grava na conta e reinicia; fora da chamada da ponte (o reinício fecha a WebView2 que pediu). Erro volta por config.mudou (interfaceNovaErro)
                BeginInvoke(async () =>
                {
                    try { if (!IsDisposed) await MudarInterfaceNova(valor); }
                    catch (Exception e) { Log.Info($"Interface nova: a troca pela casca falhou ({e.GetType().Name})."); }
                });
                return valor;
            default: throw new ArgumentOutOfRangeException(nameof(chave)); // a ponte só chama com as chaves de ConfigDaPonte.Editaveis
        }
    }

    /// <summary>A página pediu a tela WinForms na categoria dada. Adiado para depois da resposta: trocar de tela esconde o navegador que acabou de pedir.</summary>
    void AbrirAjustesNoApp(string categoria)
    {
        if (!IsHandleCreated || _telaNaCasca == null || _pedidoDeTelaPendente) return; // página fora da vista, ou já há um pedido esperando a vez: descarta (uma página em laço não pode empilhar ApplyView durante uma live)
        _pedidoDeTelaPendente = true;
        BeginInvoke(() =>
        {
            _pedidoDeTelaPendente = false;
            if (IsDisposed) return;
            ShowSettingsAt(NomeDaCategoriaNoWinForms(categoria), noWinForms: true);
        });
    }

    /// <summary>A página pediu outra tela da casca (Novidades e Apoiar, os botões de Sistema; o Apoiar ainda é a tela WinForms). Adiado, como acima, e com o mesmo descarte: sem tela da casca à vista ou com um pedido de tela pendente, o pedido é ignorado.</summary>
    void AbrirTelaDaCasca(string tela)
    {
        if (!IsHandleCreated || tela is not ("novidades" or "apoiar") || _telaNaCasca == null || _pedidoDeTelaPendente) return;
        _pedidoDeTelaPendente = true;
        BeginInvoke(() => { _pedidoDeTelaPendente = false; if (IsDisposed) return; if (tela == "apoiar") MostrarApoiar(); else MostrarNovidades(); });
    }

    /// <summary>Há um <c>config.abrirNoApp</c>, <c>tela.abrir</c> ou <c>diag.acao</c> já na fila da janela (o pedido que chega com um pendente, ou com a página fora da vista, é descartado; não há contagem por tempo).</summary>
    bool _pedidoDeTelaPendente;

    /// <summary>O estado das opções mudou (pela página, pela tela WinForms ou por outra parte do app): a página acompanha. Sem casca de pé e com a página ainda carregando não manda nada (ela lê ao abrir).</summary>
    void NotificarConfigWeb()
    {
        if (_cascaWeb is { EmPe: true } casca && _cascaPaginaPronta) casca.EmitirConfigMudou();
    }

    /// <summary>
    /// As opções que o <c>config.obter</c> devolve e que NÃO passam por um método próprio nosso (as de Live, Assistir e Sistema) mudam nos interruptores do WinForms, em código de LIVE que não tocamos.
    /// Aqui só se escuta o mesmo interruptor, depois do código de lá (chamado no fim do BuildShell), e se avisa a página: o aviso vai por <c>BeginInvoke</c>, para o estado já estar gravado quando ela ler
    /// (o canal da atualização grava depois do evento do combo). Não lê nem grava nada do app.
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
    }
}

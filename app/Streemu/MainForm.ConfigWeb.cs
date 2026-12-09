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
    /// A pessoa pediu a tela WinForms de Configurações (<c>config.abrirNoApp</c>), ou entrou por Perfil ou Diagnóstico, que a web ainda não tem: a casca fica escondida até sair das Configurações
    /// (<c>SincronizarCascaWeb</c> zera ao sair). Sem a chave da interface web nada disso muda: a tela de sempre é a única.
    /// </summary>
    bool _ajustesNoWinForms;

    /// <summary>Perfil e Diagnóstico só têm a frase "chega na próxima fatia" na web (F7 e F9): quem chega por eles vai direto à tela de sempre, que tem tudo.</summary>
    static bool SecaoSoDoWinForms(string section) => section is "Perfil" or "Diagnóstico";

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

    FonteDeConfig FonteDeConfigDaCasca() => new(ValoresDeConfig, BloqueadasDeConfig, DefinirConfigDaCasca, AbrirAjustesNoApp, AbrirTelaDaCasca, CategoriaDaWeb);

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
            NotificarTela();
            if (ms is { } tempo && Visible && WindowState != FormWindowState.Minimized && _cascaHost.Visible)
                UiSinais.AbriuPagina(pagina, tempo, web: true);
        }
        catch { }
    }

    /// <summary>Os valores de agora, lidos da mesma fonte que a tela WinForms (o estado salvo e, onde o WinForms guarda no controle, o controle).</summary>
    IReadOnlyDictionary<string, object> ValoresDeConfig() => new Dictionary<string, object>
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
    };

    /// <summary>"Animações leves" só existe para quem a chave por conta das insígnias liberou (a tela WinForms esconde o cartão); a página também não o mostra.</summary>
    IReadOnlyDictionary<string, string> BloqueadasDeConfig() => Insignias07.Ligado
        ? new Dictionary<string, string>()
        : new Dictionary<string, string> { ["animacoesLeves"] = "Disponível só para quem recebeu a liberação das insígnias." };

    /// <summary>Grava uma das opções editáveis (a ponte já validou chave e tipo) pelo mesmo método da tela WinForms e devolve o valor que ficou.</summary>
    bool DefinirConfigDaCasca(string chave, bool valor)
    {
        switch (chave)
        {
            case "dicasDeUso": AplicarDicasDeUso(valor); return _state.DicasDeUso;
            case "animacoesLeves": AplicarAnimacoesLeves(valor); return _state.AnimacoesLeves;
            case "avisosDesligados": AplicarAvisosDesligados(valor); return _state.AvisosDesligados;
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

    /// <summary>A página pediu outra tela da casca (hoje só Novidades, o botão de Sistema). Adiado, como acima, e com o mesmo descarte: sem tela da casca à vista ou com um pedido de tela pendente, o pedido é ignorado.</summary>
    void AbrirTelaDaCasca(string tela)
    {
        if (!IsHandleCreated || tela != "novidades" || _telaNaCasca == null || _pedidoDeTelaPendente) return;
        _pedidoDeTelaPendente = true;
        BeginInvoke(() => { _pedidoDeTelaPendente = false; if (!IsDisposed) MostrarNovidades(); });
    }

    /// <summary>Há um <c>config.abrirNoApp</c> ou <c>tela.abrir</c> já na fila da janela (o pedido que chega com um pendente, ou com a página fora da vista, é descartado; não há contagem por tempo).</summary>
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

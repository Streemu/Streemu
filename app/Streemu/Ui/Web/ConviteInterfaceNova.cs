using Streemu.Net;
using Streemu.Telemetria;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>
/// O convite, o cartão que instala o WebView2 e a opção "Interface antiga" (spec 053, fatia 4 e 4.13), sem janela: quando o cartão aparece, quando a opção de Configurações aparece e o que cada escolha faz. A <c>MainForm</c>
/// (<c>MainForm.ConviteInterface.cs</c>) desenha; os testes conferem as regras aqui.
/// </summary>
internal static class ConviteInterfaceNova
{
    /// <summary>O cartão espera a tela inicial assentar antes de aparecer (4.4: não compete com ela).</summary>
    public static readonly TimeSpan Espera = TimeSpan.FromSeconds(4);

    // Textos da seção 5 da spec.
    public const string Titulo = "Interface nova";
    public const string Texto = "Visual novo, fichário de insígnias e nível. Dá para voltar quando quiser.";
    /// <summary>Para quem já tinha recusado ou desligado (4.11): diz o que mudou desde então.</summary>
    public const string TextoDeNovo = "Ela cresceu: assistir, cinema, arquivos e reações da Mumu, tudo na mesma janela. Dá para voltar quando quiser.";
    public const string Aceitar = "Quero testar", Recusar = "Agora não";
    /// <summary>4.13: a interface nova é o padrão; a opção de Sistema é voltar para a antiga (desligada por padrão).</summary>
    public const string Opcao = "Interface antiga", OpcaoDica = "Reinicia o app.", Bloqueada = "Disponível quando a live acabar.";
    public const string Reiniciando = "O app vai reiniciar...";

    // PC sem o WebView2 (4.10): o cartão que instala e a opção de Sistema. O texto diz só o que fazer: quem é novo não precisa saber que existe outra interface (4.13).
    public const string TituloSemRuntime = "Instalar o WebView2";
    public const string TextoSemRuntime = "O Streemu precisa do WebView2, um componente gratuito da Microsoft. Clique em Instalar e usar: o app instala e reinicia.";
    public const string InstalarEUsar = "Instalar e usar", Cancelar = "Cancelar", TentarDeNovo = "Tentar de novo", AbrirPagina = "Abrir página da Microsoft";
    // As etapas que o cartão mostra enquanto instala, e o que está rodando de verdade nas do pedido e da instalação.
    public const string EtapaBaixar = "Baixar da Microsoft", EtapaConferir = "Conferir a assinatura", EtapaPermissao = "Pedir permissão ao Windows",
        EtapaInstalar = "Instalar o WebView2", EtapaVerificar = "Conferir se funcionou";
    public const string CliqueEmSim = "Clique em Sim no pedido do Windows";
    public const string Comando = $"{InstaladorDoWebView2.NomeDoArquivo} {InstaladorDoWebView2.Argumentos}";
    public const string OpcaoDicaSemRuntime = "Desligar instala um componente da Microsoft e reinicia o app.", BloqueadaPorArquivo = "Disponível quando o envio de arquivo acabar.";
    /// <summary>4.13: conta liberada num PC sem o WebView2. O interruptor segue desligado (é a escolha da conta) e o botão instala.</summary>
    public const string OpcaoFaltaWebView2 = "Falta o WebView2 neste PC.", Instalar = "Instalar";
    public static readonly string AbreDepois = $"Há um arquivo em envio. Reabra o {UiBrand.Name} quando ele acabar.";
    public const string PaginaDaMicrosoft = "https://developer.microsoft.com/microsoft-edge/webview2/consumer/";

    // Arquivos do WebView2 sumidos e o registro dizendo que há runtime (4.14); e disco cheio.
    public const string TextoDoConserto = "Os arquivos do WebView2 sumiram deste PC. Clique em Consertar e depois em Sim.";
    public const string ConsertarEInstalar = "Consertar e instalar", LiberarEspaco = "Liberar espaço";
    /// <summary>A tela Armazenamento do Windows (existe no Windows 10 2004 em diante).</summary>
    public const string LimpezaDoWindows = "ms-settings:storagesense";

    public static string TextoDoConvite(InterfaceNovaDaConta conta) => conta.Escolheu ? TextoDeNovo : Texto;

    /// <summary>O motivo provável e a próxima ação de cada falha da instalação.</summary>
    public static string MotivoDaInstalacao(ResultadoDaInstalacao r, FaltaDeEspaco? falta = null) => r switch
    {
        ResultadoDaInstalacao.SemEspaco when falta != null =>
            $"Falta espaço em {falta.Unidade} (há {EspacoDoWebView2.Tamanho(falta.Livre)}, precisa de {EspacoDoWebView2.Tamanho(falta.Precisa)}). Libere espaço e tente de novo.",
        ResultadoDaInstalacao.SemEspaco => "Falta espaço em disco. Libere espaço e tente de novo.",
        ResultadoDaInstalacao.ConsertoFalhou => "O conserto não resolveu. Instale o WebView2 pela página da Microsoft.",
        ResultadoDaInstalacao.NaoAbriu => "O WebView2 está neste PC, mas não abriu. Reinicie o PC e tente de novo.",
        ResultadoDaInstalacao.SemConserto => "Não dá para consertar por aqui. Instale o WebView2 pela página da Microsoft.",
        ResultadoDaInstalacao.SemInternet => "Sem conexão com a Microsoft. Confira a internet e tente de novo.",
        ResultadoDaInstalacao.BaixarFalhou => "O download da Microsoft falhou. Tente de novo em instantes.",
        ResultadoDaInstalacao.Tempo => "Demorou demais. Espere alguns minutos e tente de novo.",
        ResultadoDaInstalacao.Assinatura => "O arquivo não veio da Microsoft e foi apagado. Tente em outra rede ou pela página oficial.",
        ResultadoDaInstalacao.Bloqueado => "O Windows ou o antivírus bloqueou a instalação. Tente pela página da Microsoft.",
        ResultadoDaInstalacao.UacCancelado => "O pedido do Windows foi cancelado. Tente de novo e escolha Sim.",
        ResultadoDaInstalacao.RuntimeAusente => $"Instalou, mas o Windows ainda não achou. Feche e abra o {UiBrand.Name}.",
        _ => "A instalação não terminou. Reinicie o PC e tente de novo.",
    };

    /// <summary>
    /// O cartão pode estar à vista agora (4.4)? PC que não desistiu (4.5), app parado (4.6) e sem <c>STREEMU_UI</c>. Dois casos:
    /// <para>Conta liberada (<c>aceita</c>) num PC sem o WebView2 (4.13): o cartão que instala, a não ser que a pessoa o tenha adiado neste PC (<paramref name="adiada"/>). Quem escolheu a antiga não tem <c>aceita</c>.
    /// A chave ligada (<paramref name="jaLigada"/>) não esconde: sem o runtime a casca não abre.</para>
    /// <para>Convite da conta (só com o padrão desligado: sem escolha, ou que recusou antes da rodada, 4.11), sem a interface nova já ligada por outro caminho. A falta do WebView2 não esconde o convite: só muda o cartão
    /// (4.10), e aí "parado" inclui nenhum arquivo transferindo.</para>
    /// Não olha a espera: se deixar de valer com o cartão aberto (a live começou), ele some sem escolher.
    /// </summary>
    public static bool PodeConvidar(InterfaceNovaDaConta conta, string? variavelUi, bool pcDesistiu, bool parado, bool jaLigada = false, bool semRuntime = false, bool adiada = false)
    {
        if (pcDesistiu || !parado || variavelUi?.Trim().ToLowerInvariant() is "winforms" or "web") return false;
        if (semRuntime && conta.Aceita) return !adiada;
        return conta.Convite && !conta.Aceita && !jaLigada;
    }

    /// <summary>Hora de abrir o cartão: <see cref="PodeConvidar"/>, a tela inicial à vista há <see cref="Espera"/> e a pessoa ainda não respondeu nesta sessão (a resposta pode estar a caminho do servidor).</summary>
    public static bool Deve(InterfaceNovaDaConta conta, string? variavelUi, bool pcDesistiu, bool parado, TimeSpan telaInicialHa, bool respondeuNaSessao, bool jaLigada = false, bool semRuntime = false, bool adiada = false) =>
        !respondeuNaSessao && telaInicialHa >= Espera && PodeConvidar(conta, variavelUi, pcDesistiu, parado, jaLigada, semRuntime, adiada);

    /// <summary>Quanto o "Agora não" do cartão que instala adia, para conta liberada (4.13): só neste PC, sem gravar nada na conta.</summary>
    public static readonly TimeSpan Adiamento = TimeSpan.FromDays(7);

    /// <summary>
    /// O cartão que instala está adiado agora? Com os arquivos sumidos (4.14), o adiamento é ignorado uma vez, para oferecer o conserto na próxima abertura; depois vale o de sempre.
    /// </summary>
    /// <param name="consertoNestaSessao">O cartão do conserto está sem resposta nesta sessão: não some sozinho.</param>
    /// <param name="consertoJaOferecido">A pessoa já respondeu a ele neste PC (<c>AppState.ConsertoWebView2Oferecido</c>).</param>
    /// <param name="registroOrfao">Só é perguntado quando importa (o diagnóstico lê o registro).</param>
    public static bool OfertaAdiada(DateTime agoraUtc, DateTime adiadaAte, bool consertoNestaSessao, bool consertoJaOferecido, Func<bool> registroOrfao) =>
        agoraUtc < adiadaAte && !consertoNestaSessao && (consertoJaOferecido || !registroOrfao());

    /// <summary>
    /// A memória da oferta do conserto (4.14). Só a RESPOSTA ("Agora não" ou X) gasta a vez: se o app fechar ou reiniciar com o cartão sem resposta, ele é oferecido de novo.
    /// </summary>
    internal sealed class OfertaDoConserto(AppState estado)
    {
        bool _nestaSessao;

        /// <summary>O cartão apareceu.</summary>
        /// <param name="ofereceuConserto">Com os arquivos sumidos, para conta liberada.</param>
        public void Mostrada(bool ofereceuConserto) => _nestaSessao |= ofereceuConserto;

        /// <summary>A pessoa recusou. Devolve se isso gastou a vez do conserto; quem chama grava o estado.</summary>
        public bool Respondida()
        {
            bool conserto = _nestaSessao;
            if (conserto) estado.ConsertoWebView2Oferecido = true;
            _nestaSessao = false;
            return conserto;
        }

        /// <summary>
        /// Cada ação do cartão. Aberto pelas Configurações, o "Agora não" não passa pelo recusar do fluxo (ali não há recusa na conta nem adiamento), mas também responde ao conserto.
        /// </summary>
        public void DoCartao(AcaoWebView2 acao, OrigemWebView2 origem, Action gravar)
        {
            if (acao == AcaoWebView2.Recusado && origem == OrigemWebView2.Sistema && Respondida()) gravar();
        }

        public bool Adiada(DateTime agoraUtc, Func<bool> registroOrfao) =>
            OfertaAdiada(agoraUtc, estado.OfertaWebView2AdiadaAte, _nestaSessao, estado.ConsertoWebView2Oferecido, registroOrfao);
    }

    /// <summary>
    /// A opção "Interface antiga" em Configurações. Só com uma conta que pode gravar a escolha (convidada, liberada ou que já escolheu). Quem é novo (<paramref name="nasceuNaNova"/>, o PC nasceu sem estado)
    /// e está na interface nova não a vê; vê quem já usava o app, quem já escolheu e quem está na antiga agora (<paramref name="naAntiga"/>: ali ela é o caminho de volta, inclusive com o PC desistido,
    /// sem o WebView2 ou com a casca em falha).
    /// </summary>
    public static bool OpcaoVisivel(InterfaceNovaDaConta conta, bool nasceuNaNova = false, bool naAntiga = false) =>
        (conta.Convite || conta.Aceita || conta.Escolheu) && (!nasceuNaNova || conta.Escolheu || naAntiga);

    /// <summary>Fechar o cartão conta como "Agora não" só quando a pessoa o fecha (X ou botão), não quando o app fecha ou a troca veio por outro caminho.</summary>
    public static bool FecharEhRecusa(CloseReason motivo, bool appSaindo, bool jaDecidido) => motivo == CloseReason.UserClosing && !appSaindo && !jaDecidido;

    /// <summary>
    /// Desde quando a tela inicial está à vista e parada (a espera de <see cref="Espera"/> recomeça a cada vez que a janela some ou que a live acaba). Devolve o novo marco.
    /// </summary>
    public static DateTime? MarcoDaTelaInicial(DateTime? atual, bool visivel, bool parado, DateTime agora) => !visivel || !parado ? null : atual ?? agora;

    /// <summary>
    /// "Interface antiga" reflete a escolha da conta e a desistência do PC: ligada se a conta não está liberada ou o PC desistiu. Desligar é pedir a nova (religa, ou instala).
    /// A falta do WebView2 e a casca que só falhou nesta sessão não a ligam (senão quem quer a antiga não teria como dizer isso): a nota diz o que houve.
    /// </summary>
    public static bool AntigaLigada(InterfaceNovaDaConta conta, bool pcDesistiu) => !conta.Aceita || pcDesistiu;

    /// <summary>A opção de Sistema mostra o botão "Instalar": a pessoa está na nova pela conta, e só falta o WebView2.</summary>
    public static bool PedeInstalar(InterfaceNovaDaConta conta, bool pcDesistiu, bool temRuntime) => !temRuntime && !AntigaLigada(conta, pcDesistiu);
}

/// <summary>
/// O que uma escolha faz, na ordem (spec 053, 4.7): grava na conta; deu certo, a cópia local do convite se atualiza (sem mexer na chave <c>interfaceWeb</c>, que a resposta do POST não traz), ligar zera as
/// falhas do PC e, se pedido, o app reinicia. Devolve o texto de erro para a pessoa, ou nulo.
/// </summary>
/// <param name="Gravar"><c>Conta.DefinirInterfaceNovaAsync</c>.</param>
/// <param name="Religar"><c>FalhasDaCasca.Religar</c>.</param>
/// <param name="Reiniciar">Pede o reinício; quem passa adia para a fila da janela (nunca dentro do evento da WebView2).</param>
/// <param name="Registrar">A telemetria da escolha (<c>nova</c>, <c>gravou</c>), antes do reinício.</param>
internal sealed record EscolhaDaInterface(Func<bool, Task<ResultadoVisual>> Gravar, Action Religar, Action Reiniciar, Action<bool, bool>? Registrar = null)
{
    public const string SemResposta = "O servidor não gravou a escolha. Tente de novo em instantes.";

    public async Task<string?> Escolher(bool nova, bool reiniciar)
    {
        ResultadoVisual r;
        try { r = await Gravar(nova); }
        catch { Anotar(nova, false); return SemResposta; }
        Anotar(nova, r.Ok && (nova || !r.InterfaceNova.Aceita)); // recusa que o servidor não gravou (já aceitou em outro PC, 4.11) não conta como quem negou
        if (!r.Ok) return string.IsNullOrWhiteSpace(r.Texto) ? SemResposta : r.Texto;
        ChaveInterfaceWeb.DefinirConvite(r.InterfaceNova); // a chave da casca segue a de antes até o reinício
        if (!nova && !r.InterfaceNova.Aceita) ChaveInterfaceWeb.Esquecer(); // aceita: o cartão ficou aberto aqui e a pessoa aceitou em outro PC (4.11)
        if (nova) Religar();
        if (reiniciar) Reiniciar();
        return null;
    }

    void Anotar(bool nova, bool gravou)
    {
        try { Registrar?.Invoke(nova, gravou); }
        catch { /* telemetria nunca muda o que a escolha faz */ }
    }
}

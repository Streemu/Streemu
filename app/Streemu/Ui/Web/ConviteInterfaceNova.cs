using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>
/// O convite e a opção da interface nova (spec 053, fatia 4), sem janela: quando o cartão aparece, quando a opção de Configurações aparece e o que cada escolha faz. A <c>MainForm</c>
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
    public const string Opcao = "Interface nova (beta)", OpcaoDica = "Reinicia o app.", Bloqueada = "Disponível quando a live acabar.";
    public const string Reiniciando = "O app vai reiniciar...";

    // PC sem o WebView2 (4.10): o cartão que instala e a opção de Sistema.
    public const string TextoSemRuntime = "Visual novo, fichário de insígnias e nível. Falta só um componente gratuito da Microsoft, o WebView2: o app instala e reinicia.";
    public const string InstalarEUsar = "Instalar e usar", Cancelar = "Cancelar", TentarDeNovo = "Tentar de novo", AbrirPagina = "Abrir página da Microsoft";
    public const string Baixando = "Baixando da Microsoft...", Conferindo = "Conferindo o arquivo...", Instalando = "Instalando... pode levar alguns minutos.";
    public const string OpcaoDicaSemRuntime = "Instala um componente da Microsoft e reinicia o app.", BloqueadaPorArquivo = "Disponível quando o envio de arquivo acabar.";
    public static readonly string AbreDepois = $"Há um arquivo em envio. A interface nova abre quando você reabrir o {UiBrand.Name}.";
    public const string PaginaDaMicrosoft = "https://developer.microsoft.com/microsoft-edge/webview2/consumer/";

    public static string TextoDoConvite(InterfaceNovaDaConta conta) => conta.Escolheu ? TextoDeNovo : Texto;

    /// <summary>O motivo provável e a próxima ação de cada falha da instalação.</summary>
    public static string MotivoDaInstalacao(ResultadoDaInstalacao r) => r switch
    {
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
    /// O cartão pode estar à vista agora (4.4)? Convite da conta (sem escolha, ou que recusou antes da rodada, 4.11), PC que não desistiu (4.5), sem <c>STREEMU_UI</c> e sem a interface nova já ligada por outro caminho
    /// (<paramref name="jaLigada"/>), e app parado (4.6). A falta do WebView2 não esconde o convite: só muda o cartão (4.10), e aí "parado" inclui nenhum arquivo transferindo. Não olha a espera:
    /// se deixar de valer com o cartão aberto (a live começou), ele some sem escolher.
    /// </summary>
    public static bool PodeConvidar(InterfaceNovaDaConta conta, string? variavelUi, bool pcDesistiu, bool parado, bool jaLigada = false) =>
        conta.Convite && !conta.Aceita && !pcDesistiu && parado && !jaLigada && variavelUi?.Trim().ToLowerInvariant() is not ("winforms" or "web");

    /// <summary>Hora de abrir o cartão: <see cref="PodeConvidar"/>, a tela inicial à vista há <see cref="Espera"/> e a pessoa ainda não respondeu nesta sessão (a resposta pode estar a caminho do servidor).</summary>
    public static bool Deve(InterfaceNovaDaConta conta, string? variavelUi, bool pcDesistiu, bool parado, TimeSpan telaInicialHa, bool respondeuNaSessao, bool jaLigada = false) =>
        !respondeuNaSessao && telaInicialHa >= Espera && PodeConvidar(conta, variavelUi, pcDesistiu, parado, jaLigada);

    /// <summary>
    /// A opção "Interface nova (beta)" em Configurações: para conta com convite, que aceitou ou que já escolheu. Aparece também com o PC desistido (religar é o caminho de volta) e sem o
    /// WebView2 (ali fica desligada e abre o cartão que instala, 4.10).
    /// </summary>
    public static bool OpcaoVisivel(InterfaceNovaDaConta conta) => conta.Convite || conta.Aceita || conta.Escolheu; // Escolheu: quem recusou ou desligou religa por aqui

    /// <summary>Fechar o cartão conta como "Agora não" só quando a pessoa o fecha (X ou botão), não quando o app fecha ou a troca veio por outro caminho.</summary>
    public static bool FecharEhRecusa(CloseReason motivo, bool appSaindo, bool jaDecidido) => motivo == CloseReason.UserClosing && !appSaindo && !jaDecidido;

    /// <summary>
    /// Desde quando a tela inicial está à vista e parada (a espera de <see cref="Espera"/> recomeça a cada vez que a janela some ou que a live acaba). Devolve o novo marco.
    /// </summary>
    public static DateTime? MarcoDaTelaInicial(DateTime? atual, bool visivel, bool parado, DateTime agora) => !visivel || !parado ? null : atual ?? agora;

    /// <summary>A opção aparece ligada quando a conta aceitou e este PC não desistiu (desistido, a pessoa está na WinForms: ligar de novo é o que ela quer fazer).</summary>
    public static bool OpcaoLigada(InterfaceNovaDaConta conta, bool pcDesistiu) => conta.Aceita && !pcDesistiu;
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

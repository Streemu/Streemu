using Streemu.Net;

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
    public const string Aceitar = "Quero testar", Recusar = "Agora não";
    public const string Opcao = "Interface nova (beta)", OpcaoDica = "Reinicia o app.", Bloqueada = "Disponível quando a live acabar.";
    public const string Reiniciando = "O app vai reiniciar...";

    /// <summary>
    /// O cartão pode estar à vista agora (4.4)? Convite da conta sem escolha, WebView2 neste PC, PC que não desistiu (4.5), sem <c>STREEMU_UI</c> e sem a interface nova já ligada por outro caminho
    /// (<paramref name="jaLigada"/>), e app parado (4.6). Não olha a espera:
    /// se deixar de valer com o cartão aberto (a live começou), ele some sem escolher.
    /// </summary>
    public static bool PodeConvidar(InterfaceNovaDaConta conta, string? variavelUi, bool webview2, bool pcDesistiu, bool parado, bool jaLigada = false) =>
        conta.Convite && !conta.Aceita && webview2 && !pcDesistiu && parado && !jaLigada && variavelUi?.Trim().ToLowerInvariant() is not ("winforms" or "web");

    /// <summary>Hora de abrir o cartão: <see cref="PodeConvidar"/>, a tela inicial à vista há <see cref="Espera"/> e a pessoa ainda não respondeu nesta sessão (a resposta pode estar a caminho do servidor).</summary>
    public static bool Deve(InterfaceNovaDaConta conta, string? variavelUi, bool webview2, bool pcDesistiu, bool parado, TimeSpan telaInicialHa, bool respondeuNaSessao, bool jaLigada = false) =>
        !respondeuNaSessao && telaInicialHa >= Espera && PodeConvidar(conta, variavelUi, webview2, pcDesistiu, parado, jaLigada);

    /// <summary>
    /// A opção "Interface nova (beta)" em Configurações: só em PC com WebView2 e para conta com convite ou que já aceitou. Aparece também com o PC desistido: religar é o caminho de volta.
    /// </summary>
    public static bool OpcaoVisivel(InterfaceNovaDaConta conta, bool webview2) => webview2 && (conta.Convite || conta.Aceita || conta.Escolheu); // Escolheu: quem recusou ou desligou religa por aqui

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
internal sealed record EscolhaDaInterface(Func<bool, Task<ResultadoVisual>> Gravar, Action Religar, Action Reiniciar)
{
    public const string SemResposta = "O servidor não gravou a escolha. Tente de novo em instantes.";

    public async Task<string?> Escolher(bool nova, bool reiniciar)
    {
        ResultadoVisual r;
        try { r = await Gravar(nova); }
        catch { return SemResposta; }
        if (!r.Ok) return string.IsNullOrWhiteSpace(r.Texto) ? SemResposta : r.Texto;
        ChaveInterfaceWeb.DefinirConvite(r.InterfaceNova); // a chave da casca segue a de antes até o reinício
        if (!nova) ChaveInterfaceWeb.Esquecer();
        if (nova) Religar();
        if (reiniciar) Reiniciar();
        return null;
    }
}

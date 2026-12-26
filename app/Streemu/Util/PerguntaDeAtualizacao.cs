namespace Streemu.Util;

internal enum FimDaPergunta { Atualizar, Recusada, JaAberta, OfertaMudou }

/// <summary>
/// A pergunta "atualizar agora?" (MainForm.Atualizacao.cs). Uma por vez. Ela não trava a janela, então o que valia ao perguntar pode ter mudado na resposta:
/// se o app ficou ocupado sem a pergunta ter avisado, pergunta de novo com o aviso, e a oferta é conferida no fim.
/// </summary>
internal sealed class PerguntaDeAtualizacao
{
    public bool Aberta { get; private set; }

    /// <param name="perguntar">Recebe se o texto deve avisar que a transmissão e os players param; devolve se a pessoa disse sim.</param>
    public async Task<FimDaPergunta> ConfirmarAsync(Func<bool> ocupado, Func<bool, Task<bool>> perguntar, Func<bool> ofertaDePe)
    {
        if (Aberta) return FimDaPergunta.JaAberta;
        Aberta = true;
        try
        {
            bool avisou = ocupado();
            if (!await perguntar(avisou)) return FimDaPergunta.Recusada;
            if (!avisou && ocupado() && !await perguntar(true)) return FimDaPergunta.Recusada;
            return ofertaDePe() ? FimDaPergunta.Atualizar : FimDaPergunta.OfertaMudou;
        }
        finally { Aberta = false; }
    }
}

internal static class EsperaDaAtualizacao
{
    /// <summary>
    /// Espera o app ficar parado. Falso = a <paramref name="janela"/> se foi ou o app está fechando. Quem diz se o app vive é a própria janela: a faixa de atualização
    /// não serve, porque com a interface nova ela nunca aparece e não ganha handle.
    /// </summary>
    public static async Task<bool> AteParadoAsync(Func<bool> parado, Control janela, TimeSpan passo, CancellationToken ct)
    {
        while (!parado())
        {
            try { await Task.Delay(passo, ct); } catch (OperationCanceledException) { return false; }
            if (janela.IsDisposed || !janela.IsHandleCreated) return false;
        }
        return true;
    }
}

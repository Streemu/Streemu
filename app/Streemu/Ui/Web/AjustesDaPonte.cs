using System.Text.Json.Nodes;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>O estado do módulo <c>ajustes</c> das Configurações (CONTRATO 3.8): o Firewall do Windows em palavras. Sem controle do WinForms, para o teste.</summary>
internal static class AjustesDaPonte
{
    /// <summary><c>verificando</c> (ainda não leu), <c>bloqueado</c>, <c>liberado</c>, <c>semRegra</c> ou <c>desconhecido</c> (o Windows não deixou ler), com a frase curta.</summary>
    public static (string Estado, string Frase) Firewall(FirewallCheck.Result? r) => r switch
    {
        null => ("verificando", "Conferindo o Firewall do Windows..."),
        { BlockingNow: true } => ("bloqueado", "O Windows está bloqueando: os amigos podem não chegar até você."),
        { AllowedNow: true } => ("liberado", "Liberado: os amigos conseguem chegar até você."),
        _ when r.Summary.StartsWith("Firewall ", StringComparison.Ordinal) => ("semRegra", "Ainda sem permissão nesta rede. Libere se os amigos não chegarem até você."),
        _ => ("desconhecido", "Não consegui ler o Firewall. Abra o Streemu de novo ou libere à mão."),
    };

    /// <summary>O resumo técnico (perfis e regras) fica no log e no relatório; à página vai só o estado.</summary>
    public static JsonObject Estado(FirewallCheck.Result? r, bool ocupado)
    {
        var (estado, frase) = Firewall(r);
        return new JsonObject { ["firewall"] = new JsonObject { ["estado"] = estado, ["frase"] = frase, ["ocupado"] = ocupado } };
    }

    /// <summary>A pergunta da abertura (bloqueio confirmado depois de 30 s). <see cref="DialogoWeb.Global"/>: é do app, não da tela. Cancelada na troca de tela, a oferta sumiria até a próxima abertura.</summary>
    public static DialogoWeb PerguntaDaAbertura() => new("Firewall do Windows",
        $"O Firewall do Windows está bloqueando o {UiBrand.Name} nesta rede, e os amigos podem não conseguir chegar até você.\n\nLiberar agora? O Windows vai pedir permissão de administrador uma vez.",
        [new BotaoDoDialogo("liberar", "Liberar agora", TipoDeBotao.Primario), new BotaoDoDialogo("depois", "Agora não")])
    { Global = true };

    /// <summary>Pergunta e age. Sem resposta (Esc, casca caída), o aviso de bloqueio de sempre fica no lugar da oferta.</summary>
    public static async Task PerguntarNaAberturaAsync(DialogosDaCasca dialogos, Func<Task> liberar, Action avisarBloqueio, Func<bool> fechando)
    {
        var escolha = await dialogos.PerguntarAsync(PerguntaDaAbertura());
        if (fechando()) return;
        if (escolha == "liberar") await liberar();
        else if (escolha == null) avisarBloqueio();
    }
}

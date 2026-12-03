using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// A chave por conta das insígnias da 0.7.0 (fichário, revelação, pacotes baixados, "Meus níveis", XP). Quem decide é o servidor (<c>insignias07: true</c> em
/// <c>GET /conta/insignia</c>, só para as contas da lista de testadores); em Debug ou teste a variável <c>STREEMU_TEST_INSIGNIAS07=1</c> liga sem o servidor.
/// Sem resposta, com erro, sem conta ou em conta trocada, fica desligado. Toda tela nova dessa versão pergunta aqui antes de aparecer e reage a <see cref="Mudou"/>.
/// No lançamento geral o servidor deixa de ter a chave e o app passa a ligar para todos; a decisão fica aqui, num ponto só.
/// </summary>
public static class Insignias07
{
    static volatile bool _doServidor;

    /// <summary>Verdadeiro se o servidor liberou a conta que está entrada, ou se o teste forçou (só Debug ou teste automático).</summary>
    public static bool Ligado => _doServidor || ForcadoPorTeste;

    static bool ForcadoPorTeste => Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIAS07") == "1";

    /// <summary>Dispara quando o valor de <see cref="Ligado"/> muda. Chamado na thread de quem leu a conta (a da janela, no app); a tela que ouve não deve assumir outra.</summary>
    public static event Action? Mudou;

    /// <summary>Guarda o que o servidor disse da conta entrada (<c>false</c> quando o campo não veio). Avisa <see cref="Mudou"/> só se o valor de <see cref="Ligado"/> mudou.</summary>
    public static void DefinirDoServidor(bool liberado)
    {
        bool antes = Ligado;
        _doServidor = liberado;
        if (Ligado != antes) Mudou?.Invoke();
    }

    /// <summary>Saiu da conta, trocou de conta ou a leitura falhou: desliga (menos o que o teste forçou).</summary>
    public static void Zerar() => DefinirDoServidor(false);
}

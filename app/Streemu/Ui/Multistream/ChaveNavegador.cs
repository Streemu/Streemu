namespace Streemu.Ui.Multistream;

/// <summary>
/// A chave de atender quem assiste pelo navegador (spec 045, B7): quem decide se o app trata <c>web_*</c> e anuncia <c>proto</c> à sala. <c>STREEMU_WEB=1</c> liga e
/// <c>STREEMU_WEB=0</c> força desligado (só para teste, em qualquer build); sem a variável vale a chave da conta (campo <c>navegador</c> de <c>GET /conta/insignia</c>, lido junto
/// com o <c>insignias07</c>; ausente = falso, e vem da lista <c>NAVEGADOR_TESTADORES</c> do relay). Padrão: desligada. Sem conta, com erro ou em conta trocada, a da conta volta a falso.
/// Mesma forma da <c>ChaveInterfaceWeb</c> (spec 048), mas lista e variável próprias: ligar uma não liga a outra.
/// </summary>
internal static class ChaveNavegador
{
    static volatile bool _daConta;
    static bool _ultima;
    static readonly object _trava = new();

    /// <summary>O que a variável e a chave da conta dizem juntas: <c>0</c> vence tudo, <c>1</c> liga, qualquer outro valor segue a conta.</summary>
    internal static bool Efetiva(string? variavel, bool daConta) => variavel?.Trim() switch
    {
        "0" => false,
        "1" => true,
        _ => daConta,
    };

    public static bool Ligada => Efetiva(Environment.GetEnvironmentVariable("STREEMU_WEB"), _daConta);

    /// <summary>Dispara quando o valor de <see cref="Ligada"/> muda. Chamado na thread de quem leu a conta: quem ouve passa para a thread da tela.</summary>
    public static event Action? Mudou;

    public static void DefinirDaConta(bool liberado)
    {
        _daConta = liberado;
        Avisar();
    }

    /// <summary>Saiu da conta, trocou de conta ou a leitura falhou: a chave da conta volta a desligada.</summary>
    public static void Zerar() => DefinirDaConta(false);

    static void Avisar()
    {
        lock (_trava) // duas leituras ao mesmo tempo não podem avisar duas vezes nem deixar de avisar
        {
            bool agora = Ligada;
            if (agora == _ultima) return;
            _ultima = agora;
        }
        Mudou?.Invoke();
    }
}

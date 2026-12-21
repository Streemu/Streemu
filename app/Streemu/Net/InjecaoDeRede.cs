namespace Streemu.Net;

/// <summary>
/// Corte de rede de UMA instância, só para o sandbox de dev (scripts/sandbox.ps1 rede &lt;nome&gt; off|on; docs/TESTES.md, "Sandbox de DEV"). Sem admin e sem firewall:
/// o app deixa de enviar e de entregar o que chega pelos sockets dele (UDP do túnel e WebSocket da sala), como um cabo desligado. O que já está dentro do PC
/// (ffmpeg e mpv falando com o LocalRelay em 127.0.0.1) continua igual.
/// <para>
/// INERTE no app de quem usa: <see cref="Cortada"/> só vira verdadeira depois de <see cref="Habilitar"/>, que só passa com STREEMU_TEST_SANDBOX=1, STREEMU_TEST_DIR e
/// STREEMU_NOSTATE=1 juntos (as mesmas travas da conta de teste). Fora disso o custo nos laços de envio e de recepção é uma leitura de campo estático.
/// </para>
/// </summary>
internal static class InjecaoDeRede
{
    /// <summary>Verdadeiro só no sandbox, depois de <see cref="Habilitar"/>; a sala usa para ligar a vigia do corte (fora dele nunca existe).</summary>
    public static volatile bool Habilitada;
    /// <summary>A rede desta instância está cortada agora. Nunca verdadeira sem <see cref="Habilitada"/>.</summary>
    public static volatile bool Cortada;

    /// <summary>
    /// O TURN local do sandbox (scripts/sandbox-turn.mjs, que limita banda, atraso e perda) no lugar do relay do grupo: STREEMU_TEST_TURN=127.0.0.1:porta|usuario|senha.
    /// Nulo fora do sandbox e com valor inválido (só loopback literal e porta 1..65535). A senha nunca vai para o log.
    /// </summary>
    public static RelayConfig.Credentials? TurnDeTeste { get; private set; }
    /// <summary>Esta instância só fala com o amigo pelo relay (sem UDP direto do túnel), para a rede ruim do TURN valer para todo o tráfego. Só com <see cref="TurnDeTeste"/>.</summary>
    public static volatile bool SoRelay;

    /// <summary>O endereço de relay é o do TURN local do sandbox (loopback): o único relay em loopback que o código do amigo e as permissões aceitam.</summary>
    public static bool RelayLocal(System.Net.IPAddress ip) => TurnDeTeste != null && System.Net.IPAddress.IsLoopback(ip);

    /// <summary>Liga a possibilidade de cortar. Recusa (false) sem as três variáveis do sandbox, para um ambiente herdado por engano não cortar a rede de ninguém.</summary>
    public static bool Habilitar()
    {
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_SANDBOX") != "1" || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STREEMU_TEST_DIR"))
            || Environment.GetEnvironmentVariable("STREEMU_NOSTATE") != "1") return false;
        Habilitada = true;
        LerTurnDeTeste();
        return true;
    }

    // Só depois das três travas: fora do sandbox estas variáveis nem são lidas.
    static void LerTurnDeTeste()
    {
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_TURN") is { Length: > 0 } turn)
        {
            var p = turn.Split('|');
            var hp = p.Length == 3 ? p[0].Split(':') : [];
            if (hp.Length == 2 && System.Net.IPAddress.TryParse(hp[0], out var ip) && System.Net.IPAddress.IsLoopback(ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                && int.TryParse(hp[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int porta) && porta is >= 1 and <= 65535
                && p[1].Length > 0 && p[2].Length > 0)
            {
                TurnDeTeste = new RelayConfig.Credentials(new System.Net.IPEndPoint(ip, porta), p[1], p[2]);
                Util.Log.Info($"Sandbox: TURN de teste em 127.0.0.1:{porta}.");
            }
            else Util.Log.Info("Sandbox: STREEMU_TEST_TURN ignorada (formato invalido ou nao e loopback).");
        }
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_SO_RELAY") == "1")
        {
            if (TurnDeTeste != null) { SoRelay = true; Util.Log.Info("Sandbox: so pelo relay (o UDP direto do tunel fica desligado)."); }
            else Util.Log.Info("Sandbox: STREEMU_TEST_SO_RELAY ignorada (sem TURN de teste valido).");
        }
    }

    /// <summary>Corta (true) ou religa (false). Sem <see cref="Habilitar"/> não faz nada e devolve false.</summary>
    public static bool Definir(bool cortar)
    {
        if (!Habilitada) return false;
        Cortada = cortar;
        return true;
    }
}

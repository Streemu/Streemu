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

    /// <summary>Liga a possibilidade de cortar. Recusa (false) sem as três variáveis do sandbox, para um ambiente herdado por engano não cortar a rede de ninguém.</summary>
    public static bool Habilitar()
    {
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_SANDBOX") != "1" || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STREEMU_TEST_DIR"))
            || Environment.GetEnvironmentVariable("STREEMU_NOSTATE") != "1") return false;
        Habilitada = true;
        return true;
    }

    /// <summary>Corta (true) ou religa (false). Sem <see cref="Habilitar"/> não faz nada e devolve false.</summary>
    public static bool Definir(bool cortar)
    {
        if (!Habilitada) return false;
        Cortada = cortar;
        return true;
    }
}

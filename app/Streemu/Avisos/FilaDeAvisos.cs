using Streemu.Util;

namespace Streemu.Avisos;

/// <summary>
/// A fila dos avisos de "fulano começou uma live" e "fulano abriu um filme" (pedido de 11/11), sem WinForms: o que já foi visto, o que espera para sair
/// e o texto do aviso. Quem mostra (linha de status ou balão da bandeja) e o relógio de 1 s ficam em MainForm.Avisos.cs.
/// (1) o que chega em 3 s vira UM aviso ("Bruno e Ana começaram uma live"), e entre um aviso e outro passam ao menos 20 s (o que chega no meio entra no próximo);
/// (2) o que já estava no ar quando a sala conectou não avisa, nem a mesma live de novo quando a sala cai e volta (~2 s, ver DESCOBERTAS) ou a pessoa reabre a lista.
/// Uso: <c>if (fila.Enfileirar(id, nick, curto, longo)) timer.Start();</c> e, a cada tique, <c>var texto = fila.Descarregar(); if (fila.Vazia) timer.Stop();</c>.
/// </summary>
public sealed class FilaDeAvisos
{
    /// <summary>Lives (StreamId) e filmes já vistos, com a última vez que apareceram: o que está aqui não avisa de novo.</summary>
    readonly Dictionary<string, DateTime> _avisoVisto = new();
    readonly List<(string Id, string Nick, string Curto, string Longo)> _avisoFila = new();
    DateTime _avisoFilaDesde, _avisoUltimo = DateTime.MinValue;
    DateTime? _avisoSalaDesde;
    /// <summary>A opção em Ajustes > Assistir está ligada.</summary>
    readonly Func<bool> _ligado;
    /// <summary>Instância de teste automático: registra no log, mas não avisa.</summary>
    readonly Func<bool> _automatizado;

    /// <summary>Juntar o que chega nesse tempo num aviso só (duas pessoas ligando a live juntas, no começo da noite).</summary>
    static readonly TimeSpan AvisoJuntar = TimeSpan.FromSeconds(3), AvisoIntervalo = TimeSpan.FromSeconds(20);
    /// <summary>Logo depois de a sala conectar chegam todas as lives e filmes que já estavam rolando (os filmes se repetem a cada 5 s): só guardam como vistos.</summary>
    static readonly TimeSpan AvisoSemente = TimeSpan.FromSeconds(8);

    public FilaDeAvisos(Func<bool> ligado, Func<bool> automatizado)
    {
        _ligado = ligado;
        _automatizado = automatizado;
    }

    /// <summary>Nada esperando para sair (quem tem o relógio pode pará-lo).</summary>
    public bool Vazia => _avisoFila.Count == 0;

    /// <summary>A opção foi desligada: o que esperava não sai mais.</summary>
    public void Limpar() => _avisoFila.Clear();

    /// <summary>A sala não está conectada: a próxima conexão recomeça a semente.</summary>
    public void SalaDesconectada() => _avisoSalaDesde = null;

    /// <summary>A sala está conectada: marca desde quando, na primeira vez (só o <c>AvisosDaSala</c> chama; o filme só consulta);
    /// verdadeiro enquanto ainda é a semente do começo da sala.</summary>
    public bool MarcarSalaConectada()
    {
        var agora = DateTime.Now;
        _avisoSalaDesde ??= agora;
        bool semente = agora - _avisoSalaDesde < AvisoSemente;
        return semente;
    }

    /// <summary>Verdadeiro se a sala não está conectada ou ainda está na semente (para o filme, que não marca o começo da sala).</summary>
    public bool ForaDaSalaOuNaSemente()
    {
        if (_avisoSalaDesde is not { } desde || DateTime.Now - desde < AvisoSemente) return true;
        return false;
    }

    /// <summary>Marca como visto; verdadeiro só na primeira vez (esquece o que sumiu há mais de 6 h).</summary>
    public bool Visto(string chave)
    {
        var agora = DateTime.Now;
        if (_avisoVisto.Count > 200) foreach (var k in _avisoVisto.Where(kv => agora - kv.Value > TimeSpan.FromHours(6)).Select(kv => kv.Key).ToList()) _avisoVisto.Remove(k);
        bool novo = !_avisoVisto.ContainsKey(chave);
        _avisoVisto[chave] = agora;
        return novo;
    }

    /// <summary>O nome é só o texto do aviso; quem é a pessoa é o id (dois amigos podem ter o mesmo nome e os dois entram no aviso).
    /// Verdadeiro se entrou na fila (quem tem o relógio o liga).</summary>
    /// <param name="paraLog">O que vai ao log no lugar do texto da tela, quando este tem algo que o log não pode ter (nome de arquivo).</param>
    public bool Enfileirar(string id, string nick, string curto, string longo, string? paraLog = null)
    {
        Log.Info($"[amigo] {nick} {paraLog ?? longo}."); // não é "[aviso]": isso é informação, e a telemetria conta toda linha "[aviso]" como falha
        if (!_ligado() || _automatizado()) return false;
        if (_avisoFila.Count == 0) _avisoFilaDesde = DateTime.Now;
        _avisoFila.RemoveAll(a => a.Id == id); // a mesma pessoa duas vezes no mesmo aviso: vale a última
        _avisoFila.Add((id, nick, curto, longo));
        return true;
    }

    /// <summary>A cada tique: o texto do aviso, se já é hora de sair; null se não há nada ou ainda é cedo. Depois, <see cref="Vazia"/> diz se o relógio pode parar.</summary>
    public string? Descarregar()
    {
        if (!_ligado() || _avisoFila.Count == 0) { _avisoFila.Clear(); return null; }
        var agora = DateTime.Now;
        if (_avisoFila.Count == 0 || agora - _avisoFilaDesde < AvisoJuntar || agora - _avisoUltimo < AvisoIntervalo) return null;
        var f = _avisoFila.ToList();
        _avisoFila.Clear();
        _avisoUltimo = agora;
        string texto = f.Count switch
        {
            1 => $"{f[0].Nick} {f[0].Longo}.",
            2 when f[0].Curto == f[1].Curto => $"{f[0].Nick} e {f[1].Nick} {(f[0].Curto == "começou uma live" ? "começaram uma live" : "abriram um filme")}.",
            2 => $"{f[0].Nick} {f[0].Curto} e {f[1].Nick} {f[1].Curto}.",
            _ => $"{f[0].Nick}, {f[1].Nick} e mais {f.Count - 2} começaram uma live ou abriram um filme.",
        };
        return texto;
    }
}

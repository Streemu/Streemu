using Streemu.Net;

namespace Streemu.Ui;

/// <summary>Uma foto da pilha neste instante: <see cref="Scale"/> de 0 a 1 (cresce ao entrar, encolhe ao sair) e se ainda tem o anel de "acabou de entrar".</summary>
public sealed record ShownViewer(BadgeViewer Viewer, double Scale, bool Ring);

/// <summary>O aviso "Bia entrou" / "Bia e mais 2 entraram". <see cref="Open"/> de 0 a 1 abre e fecha o texto.</summary>
public sealed record JoinAnnouncement(string Name, int Others, double Open);

/// <summary>
/// O tempo da pilha de fotos do selo (spec 040, 4.4), sem tela e com o relógio passado de fora para ser testado: quem entrou (anel e aviso), quem saiu
/// (a foto espera a mesma tolerância do som de saída para uma queda rápida não piscar) e há quanto tempo nada muda (modo "só quando alguém entra ou sai").
/// A primeira lista que chega depois de <see cref="Reset"/> é o ponto de partida: ninguém "entra" por já estar lá.
/// Uso: <c>timeline.Update(viewers, now); foreach (var shown in timeline.Shown(now)) ...; var text = timeline.Announcement(now);</c>
/// </summary>
public sealed class ViewersTimeline
{
    public static readonly TimeSpan GrowTime = TimeSpan.FromMilliseconds(180), RingTime = TimeSpan.FromSeconds(4), BurstWindow = TimeSpan.FromSeconds(4),
        TextHold = TimeSpan.FromSeconds(3.5), TextFade = TimeSpan.FromMilliseconds(200), LeaveFade = TimeSpan.FromMilliseconds(200), Calm = TimeSpan.FromSeconds(10);
    const double MinScale = 0.6;

    sealed class Entry
    {
        public required BadgeViewer Viewer { get; set; }
        public DateTime? JoinedAt { get; init; }
        public DateTime? LeftAt { get; set; }
    }

    readonly List<Entry> _entries = new();
    readonly List<string> _burst = new();
    bool _primed;
    DateTime _lastChange = DateTime.MinValue, _burstLast = DateTime.MinValue;

    /// <summary>Esquece tudo (live nova, ou o selo passou de exemplo para real).</summary>
    public void Reset() { _entries.Clear(); _burst.Clear(); _primed = false; _lastChange = _burstLast = DateTime.MinValue; }

    /// <summary>Recebe quem está conectado agora, o mais recente primeiro.</summary>
    public void Update(IReadOnlyList<BadgeViewer> current, DateTime now)
    {
        var ids = current.Select(v => v.Id).ToHashSet();
        foreach (var entry in _entries) entry.LeftAt = ids.Contains(entry.Viewer.Id) ? null : entry.LeftAt ?? now;
        DropExpired(now);
        for (int i = current.Count - 1; i >= 0; i--)
        {
            var entry = _entries.FirstOrDefault(e => e.Viewer.Id == current[i].Id);
            if (entry != null) { entry.Viewer = current[i]; continue; }
            _entries.Insert(0, new Entry { Viewer = current[i], JoinedAt = _primed ? now : null });
            if (_primed) RegisterJoin(current[i].Name, now);
        }
        _primed = true;
    }

    /// <summary>Quem saiu há mais que tolerância mais o encolher já foi embora; a mudança conta a partir de quando a foto começou a sumir, não da queda de conexão.</summary>
    void DropExpired(DateTime now)
    {
        foreach (var gone in _entries.Where(e => e.LeftAt is { } left && now - left >= SomNaLive.Tolerancia + LeaveFade).ToList())
        {
            _lastChange = Max(_lastChange, gone.LeftAt!.Value + SomNaLive.Tolerancia);
            _entries.Remove(gone);
        }
    }

    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    void RegisterJoin(string name, DateTime now)
    {
        _lastChange = now;
        if (now - _burstLast > BurstWindow) _burst.Clear(); // outra rodada de entradas: aviso novo
        _burst.Insert(0, name);
        _burstLast = now;
    }

    public IReadOnlyList<ShownViewer> Shown(DateTime now) => _entries.Select(e => new ShownViewer(e.Viewer, ScaleOf(e, now), HasRing(e, now))).ToList();

    static double ScaleOf(Entry e, DateTime now)
    {
        if (e.LeftAt is { } left && now - left >= SomNaLive.Tolerancia) return Math.Max(0, 1 - (now - left - SomNaLive.Tolerancia).TotalMilliseconds / LeaveFade.TotalMilliseconds);
        if (e.JoinedAt is not { } joined) return 1;
        return MinScale + (1 - MinScale) * Math.Clamp((now - joined).TotalMilliseconds / GrowTime.TotalMilliseconds, 0, 1);
    }

    static bool HasRing(Entry e, DateTime now) => e.JoinedAt is { } joined && now - joined < RingTime;

    /// <summary>O aviso de quem entrou, ou nulo se não há.</summary>
    public JoinAnnouncement? Announcement(DateTime now)
    {
        if (_burst.Count == 0) return null;
        var age = now - _burstLast;
        var total = TextFade + TextHold + TextFade;
        if (age >= total) return null;
        double open = age < TextFade ? age / TextFade : age > TextFade + TextHold ? (total - age) / TextFade : 1;
        return new JoinAnnouncement(_burst[0], _burst.Count - 1, Math.Clamp(open, 0, 1));
    }

    /// <summary>Algo ainda se mexe (foto crescendo, anel, texto ou foto saindo): o selo precisa repintar em ritmo de animação.</summary>
    public bool Animating(DateTime now) =>
        Announcement(now) != null || _entries.Any(e => HasRing(e, now) || ScaleOf(e, now) is > 0 and < 1 || (e.LeftAt is { } left && now - left < SomNaLive.Tolerancia + LeaveFade && now - left >= SomNaLive.Tolerancia));

    /// <summary>Houve entrada ou saída há menos de <see cref="Calm"/>: o selo fica mais visível e, no modo "só quando alguém entra ou sai", a pilha aparece.</summary>
    public bool RecentChange(DateTime now) => now - _lastChange < Calm || _entries.Any(e => e.LeftAt is { } left && now >= left + SomNaLive.Tolerancia);
}

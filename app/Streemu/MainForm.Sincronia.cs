using Streemu.Telemetria;
using Streemu.Net;
using Streemu.Util;
using System.Text.Json.Nodes;

namespace Streemu;

public sealed partial class MainForm
{
    SerieSincronia? _serieSincronia;
    SerieRede? _serieRede;
    SeriePlayer? _seriePlayer;
    long _ultimaSincronia;
    UsoGpu? _gpuSomenteAssistindo;

    void GravarSincronia()
    {
        if (_serieSincronia == null || Environment.TickCount64 - _ultimaSincronia < 1950) return; // 1950 e não 2000: o TickCount64 tem passo de ~15,6 ms e podia medir 1984 num intervalo real de 2 s, pulando a amostra para 3 s; assim a cadência de 2 s fica estável
        _ultimaSincronia = Environment.TickCount64;
        var sync = _sender.Running ? _sender.SyncSnapshot() : null;
        VigiarSomTravado(sync); // antes do Add (que adota o nó); roda também na pausa de privacidade, que segue com _sender.Running
        if (sync != null) _serieSincronia.Add(_streamId, "propria", "transmite", sync);
        bool assistindo = _linkViewers.Values.Any(v => v.Running && !v.IsPreview);
        var gpu = _teleGpu;
        if (!assistindo || gpu != null) PararAmostrasDoEspectador();
        if (!assistindo) { EsquecerContadoresAusentes(); return; }
        gpu ??= _gpuSomenteAssistindo ??= new UsoGpu(() => null);
        var uso = gpu.Agora;
        foreach (var (id, viewer) in _linkViewers)
        {
            if (!viewer.Running || viewer.IsPreview) continue;
            var amostra = viewer.PlaybackSnapshot();
            amostra["decodificador"] = viewer.Decoder;
            amostra["cpu_player_nucleo_pct"] = viewer.SampleCpuPerCore();
            amostra["gpu_pc_3d_pct"] = uso?.Total3d;
            amostra["gpu_pc_decoder_pct"] = uso?.Decoder;
            var carga = CargaRecente.Viewer; // as mesmas leituras da amostra (nulo = sem leitura); o buffer é do lado, não da ligação
            carga.Registrar("cpu_player_nucleo_pct", amostra["cpu_player_nucleo_pct"]?.GetValue<int>());
            carga.Registrar("gpu_pc_3d_pct", uso?.Total3d); carga.Registrar("gpu_pc_decoder_pct", uso?.Decoder);
            var resumo = ResumoLive.Viewer; // por ligação; só o que a amostra já traz (as recuperações não estão nela: ficam ausentes)
            resumo.Marcar(id);
            resumo.NaInterface(viewer.NaInterfaceWeb, id);
            resumo.Registrar("cpu_player_nucleo_pct", amostra["cpu_player_nucleo_pct"]?.GetValue<int>(), id);
            resumo.Registrar("gpu_pc_3d_pct", uso?.Total3d, id); resumo.Registrar("gpu_pc_decoder_pct", uso?.Decoder, id);
            resumo.Registrar(ResumoLive.AvMs, ResumoLive.Inteiro(amostra["audio_menos_video_ms"]), id);
            resumo.Registrar("quadros_mostrados_s", ResumoLive.Inteiro(amostra["quadros_mostrados_s"]), id); // mediana/máx por minuto; ausente (ffplay ou sem medida) = não registra
            resumo.Registrar("vf_fps", ResumoLive.Inteiro(amostra["vf_fps"]), id);
            // o que o player descartou DESDE A AMOSTRA ANTERIOR (o acumulado do mpv zera ao reabrir e também sem reabrir; regra em DescartesDoPlayer); o resumo soma por minuto
            if (!_descartesDoResumo.TryGetValue(id, out var contadores)) _descartesDoResumo[id] = contadores = new ContadoresDoResumo();
            contadores.AusenteDesde = -1;
            int zerouAntes = contadores.Exibicao.Zerou + contadores.Decodificador.Zerou;
            // mesma regra do SeriePlayer: o mpv traz a chave da exibição, o ffplay só quadros_descartados
            long? dExib = contadores.Exibicao.Delta(ResumoLive.Inteiro(amostra.ContainsKey("quadros_descartados_exibicao") ? amostra["quadros_descartados_exibicao"] : amostra["quadros_descartados"]));
            long? dDec = contadores.Decodificador.Delta(ResumoLive.Inteiro(amostra["quadros_descartados_decodificador"]));
            resumo.Registrar(ResumoLive.Descartes, dExib is { } dx ? (int)Math.Min(int.MaxValue, dx + (dDec ?? 0)) : null, id);
            if (contadores.Exibicao.Zerou + contadores.Decodificador.Zerou > zerouAntes) resumo.Registrar(ResumoLive.ZerouContador, 1, id); // uma queda por amostra, mesmo que exibição e decodificador caiam juntos // o contador do player caiu (reabriu ou o host reiniciou o fluxo): o minuto diz quantas vezes
            resumo.Registrar("hz_monitor", _seriePlayer?.HzDe(id), id); // em cache no SeriePlayer: aqui só se lê um número, nunca se chama o Windows
            _serieSincronia.Add(_teleLiveDaLigacao.GetValueOrDefault(id), id, "assiste", amostra);
        }
        EsquecerContadoresAusentes();
    }

    sealed class ContadoresDoResumo { public readonly DescartesDoPlayer Exibicao = new(), Decodificador = new(); public long AusenteDesde = -1; }

    /// <summary>Por ligação, os contadores de descartes do resumo por minuto (só a thread da tela: é a que chama <see cref="GravarSincronia"/>).</summary>
    readonly Dictionary<string, ContadoresDoResumo> _descartesDoResumo = new();

    /// <summary>
    /// Esquece o contador de quem sumiu há mais de <see cref="SeriePlayer.Carencia"/>: <c>Viewer.Reopen</c> deixa o player fora do ar por alguns segundos e a volta
    /// precisa contar como reinício do contador, não como player novo.
    /// </summary>
    void EsquecerContadoresAusentes()
    {
        long agora = Environment.TickCount64;
        foreach (var (k, c) in _descartesDoResumo.ToList())
        {
            if (_linkViewers.TryGetValue(k, out var v) && v.Running && !v.IsPreview) continue;
            if (c.AusenteDesde < 0) c.AusenteDesde = agora;
            if (agora - c.AusenteDesde >= SeriePlayer.Carencia.TotalMilliseconds) _descartesDoResumo.Remove(k);
        }
    }

    /// <summary>
    /// Entrega ao <see cref="SeriePlayer"/> as referências dos players de quem assiste (uma lista nova por segundo; copiar referências é tudo que a tela faz).
    /// A leitura de verdade, o cálculo e a gravação ficam no timer dele, fora da tela e fora do player.
    /// </summary>
    void PublicarFontesDoPlayer()
    {
        var serie = _seriePlayer;
        if (serie == null) return;
        var fontes = new List<FontePlayer>();
        foreach (var (id, viewer) in _linkViewers)
        {
            if (!viewer.Running || viewer.IsPreview) continue;
            var link = _links.Values.FirstOrDefault(l => l.SessionId == id);
            var v = viewer;
            var web = link == null && _assistindoWeb.TryGetValue(id, out var a) ? a : null; // live de navegador: sem ligação do app
            fontes.Add(new FontePlayer(id, link != null ? AmigoParaTelemetria(link) : web != null ? AmigoWebParaTelemetria(web) : null, _teleLiveDaLigacao.GetValueOrDefault(id), () => v.Running, v.PlaybackSnapshot,
                // PlayerWindow.Resolve agora também roda no timer do SeriePlayer (revalida com IsWindow/OwnerIs; ler o IntPtr sem lock é inofensivo)
                () => v.Window.Handle is var h && h != IntPtr.Zero ? Display.RefreshHz(Display.MonitorOf(h)) : null)); // janela ainda sem handle: nulo e tenta de novo (não grava o Hz do monitor principal)
        }
        serie.Fontes(fontes.ToArray(), fontes.Count == 0 ? null : _teleGpu ?? _gpuSomenteAssistindo);
    }

    void PararAmostrasDoEspectador()
    {
        _gpuSomenteAssistindo?.Dispose();
        _gpuSomenteAssistindo = null;
    }

    /// <summary>Rede de cada ligação (etapa 10 da spec 009): uma linha a cada 5 s por ligação conectada, só contadores que o túnel já mantém.</summary>
    void GravarRede()
    {
        _serieRede?.Amostrar(Environment.TickCount64, () => _links.Values.Select(l =>
        {

            string? live = l.IAmSender ? _streamId : _teleLiveDaLigacao.GetValueOrDefault(l.SessionId);
            return (l.SessionId, live ?? "", NomeParaTelemetria(l), l.IAmSender ? "transmite" : "assiste", LerRede(l));
        }).ToList());
    }

    /// <summary>O caminho confirmado da ligação, com o "direto pela operadora" separado do direto comum (decisão em <see cref="Tunnel.TargetIsCarrierAlt"/>).</summary>
    static string CaminhoDaLigacao(PeerLink l) => SerieRede.NomeDoCaminho(l.Tunnel.Target is { } c ? (int)c.Kind : null, l.Tunnel.TargetIsCarrierAlt);

    /// <summary>A latência SRT é a do envio (quem transmite) ou a do player desta ligação (quem assiste); o SRT usa a maior das duas na negociação.</summary>
    LeituraRede LerRede(PeerLink l)
    {
        int? latenciaSrtMs = l.IAmSender ? _sender.Current?.LatencyMs : _linkViewers.GetValueOrDefault(l.SessionId) is { LatencyMs: > 0 } vw ? vw.LatencyMs : null;
        var t = l.Tunnel;
        return new LeituraRede(t.State.ToString(), CaminhoDaLigacao(l), t.RttMs, t.TxBytes, t.RxBytes, t.RxViewer.Received, t.RxViewer.TotalLossPct, !l.IAmSender,
            t.RxSender.Received, t.RxSender.TotalLossPct, t.PathSwitches, t.RelayMs(), t.TargetValidated, latenciaSrtMs);
    }

    /// <summary>
    /// Conexão só de ida (ou a volta dela) vira evento: era só um aviso na tela e uma linha de log, e é a pista de campo para NAT, firewall e CGNAT.
    /// Só o tipo e quem é o amigo; o texto do aviso fica de fora.
    /// </summary>
    void TelemetriaAvisoLigacao(PeerLink l, bool soDeIda)
    {
        _teleSessao?.Evento("ligacao_aviso", new JsonObject
        {
            ["ligacao"] = l.SessionId, ["amigo"] = NomeParaTelemetria(l), ["papel"] = l.IAmSender ? "transmite" : "assiste", ["tipo"] = soDeIda ? "so_de_ida" : "voltou",
        });
    }

    /// <summary>Mudança de estado da ligação vira evento (rara; o caminho e o tempo para conectar explicam "demorou" ou "caiu para relay").</summary>
    void TelemetriaEstadoLigacao(PeerLink l, TunnelState s)
    {
        _teleSessao?.Evento("ligacao_estado", new JsonObject
        {
            ["ligacao"] = l.SessionId, ["amigo"] = NomeParaTelemetria(l), ["papel"] = l.IAmSender ? "transmite" : "assiste", ["estado"] = s.ToString(),
            ["caminho"] = CaminhoDaLigacao(l), ["tempo_para_conectar_ms"] = l.Tunnel.ConnectMs,
        });
    }
}

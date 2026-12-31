using Streemu.Media;

int falhas = 0, total = 0;
void Ok(bool cond, string nome) { total++; if (!cond) { falhas++; Console.WriteLine($"FALHOU: {nome}"); } }

static bool Espera(Func<bool> c, int segundos = 3) { var fim = DateTime.UtcNow.AddSeconds(segundos); while (DateTime.UtcNow < fim) { if (c()) return true; Thread.Sleep(10); } return c(); }
static PacoteRtp P(int seq, uint tempo, bool marca, params byte[] dados) => new(unchecked((ushort)seq), tempo, marca, dados);
static byte[] Nal(int tipo, int tamanho) { var b = new byte[tamanho]; b[0] = (byte)(0x60 | tipo); for (int i = 1; i < tamanho; i++) b[i] = (byte)(i % 251 + 1); return b; }
static byte[] StapA(params byte[][] nals)
{
    var s = new MemoryStream(); s.WriteByte(0x78);
    foreach (var n in nals) { s.WriteByte((byte)(n.Length >> 8)); s.WriteByte((byte)n.Length); s.Write(n); }
    return s.ToArray();
}
static byte[][] FuA(byte[] nal, int pedacos)
{
    int cada = (nal.Length - 1 + pedacos - 1) / pedacos;
    return Enumerable.Range(0, pedacos).Select(i =>
    {
        var parte = nal.Skip(1 + i * cada).Take(cada);
        byte cab = (byte)((i == 0 ? 0x80 : 0) | (i == pedacos - 1 ? 0x40 : 0) | (nal[0] & 0x1F));
        return new byte[] { (byte)((nal[0] & 0xE0) | 28), cab }.Concat(parte).ToArray();
    }).ToArray();
}
static byte[] Annexb(params byte[][] nals) => new byte[] { 0, 0, 0, 1, 9, 0xF0 }.Concat(nals.SelectMany(n => new byte[] { 0, 0, 0, 1 }.Concat(n))).ToArray();

var sps = Nal(7, 12); var pps = Nal(8, 6); var idr = Nal(5, 3000); var p1 = Nal(1, 900);

// --- desempacotador
{
    var d = new DesempacotadorH264();
    Ok(d.Receber(P(1, 100, true, Nal(1, 50)), false) == null && d.EsperandoChave, "quadro P antes do primeiro IDR não sai");
    Ok(d.Receber(P(2, 200, false, StapA(sps, pps)), false) == null, "STAP-A sem marca ainda não fecha o quadro");
    var f = FuA(idr, 3);
    Ok(d.Receber(P(3, 200, false, f[0]), false) == null && d.Receber(P(4, 200, false, f[1]), false) == null, "FU-A no meio não fecha");
    var q = d.Receber(P(5, 200, true, f[2]), false);
    Ok(q is { Chave: true, Tempo: 200 } && q.Value.AnnexB.SequenceEqual(Annexb(sps, pps, idr)), "STAP-A + FU-A viram um quadro-chave Annex B");
    var q2 = d.Receber(P(6, 300, true, p1), false);
    Ok(q2 is { Chave: false } && q2.Value.AnnexB.SequenceEqual(Annexb(p1)), "NAL sozinho vira quadro P");
    Ok(d.Receber(P(8, 400, true, p1), true) == null && d.EsperandoChave, "depois de uma perda nada sai até o próximo IDR");
    Ok(d.Receber(P(9, 500, true, p1), false) == null, "o quadro seguinte à perda também não sai");
    var q3 = d.Receber(P(10, 600, true, idr), false);
    Ok(q3 is { Chave: true } && q3.Value.AnnexB.SequenceEqual(Annexb(sps, pps, idr)), "IDR sem parâmetros recebe o SPS/PPS guardados");
    var fp = FuA(p1, 2);
    Ok(d.Receber(P(12, 700, true, fp[1]), true) == null && d.EsperandoChave, "FU-A sem o começo é descartado");
    Ok(d.Chaves == 2 && d.Descartados >= 3, "contadores do desempacotador");
    var d2 = new DesempacotadorH264();
    d2.Receber(P(1, 100, false, StapA(sps, pps)), false);
    Ok(d2.Receber(P(3, 100, true, FuA(idr, 2)[1]), true) == null && d2.EsperandoChave, "perda no meio do quadro-chave descarta o quadro inteiro");
    Ok(d2.Receber(P(4, 200, true, StapA(sps, pps, idr)), false) is { Chave: true }, "o quadro-chave seguinte destrava");
}

// --- reordenador
{
    var r = new ReordenadorRtp();
    var s = new List<EntregaRtp>(); var n = new List<ushort>();
    void R(int seq, long ms) { r.Receber(P(seq, 1, true, 1), ms, s, n); }
    R(65533, 0); R(65534, 1); R(65535, 2); R(0, 3); R(1, 4);
    Ok(s.Select(e => (int)e.Pacote.Sequencia).SequenceEqual(new[] { 65533, 65534, 65535, 0, 1 }) && n.Count == 0, "volta da sequência sem atraso nem pedido");
    s.Clear(); R(1, 5); R(65535, 6);
    Ok(s.Count == 0, "repetidos são ignorados");
    R(4, 10);
    Ok(s.Count == 0 && n.SequenceEqual(new ushort[] { 2, 3 }), "buraco pede reenvio e segura o que veio depois");
    n.Clear(); R(3, 20); R(2, 25);
    Ok(s.Select(e => (int)e.Pacote.Sequencia).SequenceEqual(new[] { 2, 3, 4 }) && s.All(e => !e.PerdeuAntes) && r.Recuperados == 2, "reenvio recupera em ordem, sem marcar perda");
    s.Clear(); R(7, 100);
    n.Clear(); r.Tique(130, s, n);
    Ok(n.Count == 0 && s.Count == 0, "não repete o pedido antes da hora");
    r.Tique(170, s, n);
    Ok(n.SequenceEqual(new ushort[] { 5, 6 }), "repete o pedido");
    R(5, 180); r.Tique(100 + ReordenadorRtp.EsperaMs, s, n);
    Ok(s.Select(e => (int)e.Pacote.Sequencia).SequenceEqual(new[] { 5, 7 }) && s[1].PerdeuAntes && !s[0].PerdeuAntes && r.Perdidos == 1, "vencido o prazo segue em frente e avisa a perda");
    s.Clear(); R(30000, 500);
    Ok(s.Count == 1 && s[0].PerdeuAntes, "salto grande de numeração recomeça sem pedir milhares");
}

// --- multiplexador TS, lido pelo demultiplexador que já existe
{
    var bytes = new MemoryStream();
    var mux = new MultiplexadorTs(b => bytes.Write(b));
    var v1 = Annexb(sps, pps, idr); var v2 = Annexb(p1); var v3 = Annexb(Nal(1, 20));
    var a1 = Enumerable.Range(0, 700).Select(i => (byte)(i % 200)).ToArray(); var a2 = MontadorDoNavegador.Silencio;
    mux.Video(90000, v1, true); mux.Audio(90000, a1); mux.Video(93000, v2, false); mux.Audio(91800, a2); mux.Video(96000, v3, false); mux.Video(99000, v3, false);
    var ts = bytes.ToArray();
    Ok(ts.Length % 188 == 0 && Enumerable.Range(0, ts.Length / 188).All(i => ts[i * 188] == 0x47), "só pacotes inteiros de 188 bytes");
    var contadores = new Dictionary<int, int>(); bool continuo = true;
    for (int i = 0; i < ts.Length; i += 188)
    {
        int pid = ((ts[i + 1] & 0x1F) << 8) | ts[i + 2], c = ts[i + 3] & 0x0F;
        if (contadores.TryGetValue(pid, out int antes) && c != ((antes + 1) & 0x0F)) continuo = false;
        contadores[pid] = c;
    }
    Ok(continuo && contadores.Count == 4, "PAT, PMT, vídeo e áudio com contadores contínuos");
    var saida = new List<PonteSaidaQuadro>();
    new PonteSaidaTs(saida.Add).Alimentar(ts);
    var videos = saida.Where(q => q.Midia == PonteSaidaMidia.Video).ToList(); var sons = saida.Where(q => q.Midia == PonteSaidaMidia.Audio).ToList();
    Ok(videos.Count == 3 && videos[0].Dados.SequenceEqual(v1) && videos[1].Dados.SequenceEqual(v2) && videos.Select(q => q.Pts90k).SequenceEqual(new long[] { 90000, 93000, 96000 }), "vídeo volta igual, com o mesmo PTS");
    Ok(sons.Count >= 1 && PonteSaidaTs.PacotesOpus(sons[0].Dados).Single().SequenceEqual(a1) && sons[0].Pts90k == 90000, "Opus (maior que 255 bytes) volta igual");
}

// --- linha do tempo e montagem
{
    var t = new LinhaDoTempoRtp(48000);
    Ok(t.Pts(uint.MaxValue - 479, 1000) == LinhaDoTempoRtp.Inicio + 90000, "o primeiro pacote entra pela hora de chegada");
    Ok(t.Pts(480, 1500) == LinhaDoTempoRtp.Inicio + 90000 + 1800, "o RTP dá a volta nos 32 bits sem pular");

    (List<(bool Som, long Pts)> quadros, MontadorDoNavegador m, MemoryStream ts) Novo()
    {
        var ms = new MemoryStream();
        return (new(), new MontadorDoNavegador(b => ms.Write(b)), ms);
    }
    static List<PonteSaidaQuadro> Ler(MemoryStream ms) { var l = new List<PonteSaidaQuadro>(); new PonteSaidaTs(l.Add).Alimentar(ms.ToArray()); return l; }
    var chave = new QuadroH264(Annexb(sps, pps, idr), 1000, true);

    var (_, mudo, tsMudo) = Novo();
    mudo.Tique(5000);
    Ok(tsMudo.Length == 0, "nada sai antes do primeiro quadro-chave");
    mudo.Video(chave, 0);
    for (int i = 1; i <= 60; i++) { mudo.Video(new QuadroH264(Annexb(p1), (uint)(1000 + i * 3000), false), i * 33); mudo.Tique(i * 33); }
    var somMudo = Ler(tsMudo).Where(q => q.Midia == PonteSaidaMidia.Audio).ToList();
    Ok(somMudo.Count > 60 && mudo.QuadrosDeSom == 0 && mudo.Silencios == somMudo.Count + 1, "live sem som ganha silêncio"); // o último PES só fecha quando vier outro
    Ok(somMudo.Zip(somMudo.Skip(1)).All(p => p.Second.Pts90k - p.First.Pts90k == 1800) && somMudo[0].Pts90k == LinhaDoTempoRtp.Inicio, "silêncio contínuo, de 20 em 20 ms, desde o primeiro quadro");

    var (_, com, tsCom) = Novo();
    com.Video(chave, 0);
    byte[] opus = [0x78, 1, 2, 3]; // CELT, 20 ms
    for (int i = 0; i < 100; i++) { com.Som((uint)(i * 960), opus, 5 + i * 20); com.Video(new QuadroH264(Annexb(p1), (uint)(1000 + (i + 1) * 1800), false), 5 + i * 20); com.Tique(5 + i * 20); }
    Ok(com.QuadrosDeSom == 100 && com.Silencios == 0, "com o som chegando, nenhum silêncio entra");
    Ok(MontadorDoNavegador.Duracao(opus) == 1800 && MontadorDoNavegador.Duracao([0xF8, 0xFF, 0xFE]) == 1800 && MontadorDoNavegador.Duracao([0x0B, 3]) == 2700 * 0 + 5400, "duração do pacote Opus pelo TOC");

    var (_, sr, tsSr) = Novo();
    sr.Video(chave, 0);
    sr.Som(0, opus, 100); // o som começou 100 ms "depois" pela chegada
    // os relatórios dizem que o RTP 0 do som e o RTP 1000 do vídeo foram capturados juntos
    ulong ntp = 3_900_000_000UL << 32;
    sr.Relatorio(false, ntp, 1000); sr.Relatorio(true, ntp, 0);
    Ok(sr.CorrecaoDoSomMs == -100, "o Sender Report acerta o som pelo relógio do navegador");
    sr.Relatorio(true, ntp + (1UL << 32), 48000);
    Ok(sr.CorrecaoDoSomMs == -100, "o acerto é feito uma vez");
}

// --- REMB e controle por perda
{
    var p = BandaDoNavegador.Remb(0x11223344, 0x55667788, 10_000_000);
    long mantissa = ((p[17] & 3) << 16) | (p[18] << 8) | p[19];
    Ok(p.Length == 24 && p[0] == 0x8F && p[1] == 206 && p[3] == 5 && p[12] == 'R' && p[15] == 'B' && p[16] == 1 && Math.Abs((mantissa << (p[17] >> 2)) - 10_000_000) < 100 && p[20] == 0x55, "pacote REMB");
    var b = new BandaDoNavegador();
    Ok(b.Medir(1000, 0) == BandaDoNavegador.Teto, "começa no teto e fica sem perda");
    long com = b.Medir(800, 200);
    Ok(com < BandaDoNavegador.Teto * 0.95, "perda de 20% corta a banda");
    Ok(b.Medir(950, 50) == com, "perda de 5% segura");
    Ok(b.Medir(1000, 0) > com, "sem perda volta a subir");
    for (int i = 0; i < 100; i++) b.Medir(100, 900);
    Ok(b.Bps == BandaDoNavegador.Piso, "nunca passa do piso");
}

// --- despacho das mensagens web_*
{
    var aberta = new SessaoAssistida("ana", Respondida: false, Cx: null, VideoLigado: false);
    var negociando = new SessaoAssistida("ana", true, "cx1", false);
    var ligada = new SessaoAssistida("ana", true, "cx1", true);
    DestinoWeb D(string tipo, string de, string? cx, SessaoAssistida? s) => DespachoDoNavegador.Decidir(tipo, de, cx, s);
    Ok(D("web_candidato", "bia", "c", null) == DestinoWeb.NaoEMinha && D("web_parar", "bia", "c", null) == DestinoWeb.NaoEMinha, "sessão que não assisto segue para quem atende os meus espectadores");
    Ok(D("web_oferta", "ana", "cx1", ligada) == DestinoWeb.NaoEMinha, "pedido para assistir a mim nunca é da live que assisto");
    Ok(D("web_resposta", "bia", "cx9", aberta) == DestinoWeb.NaoEMinha, "outro remetente com a minha sessão não mexe nela");
    Ok(D("web_resposta", "ana", "cx1", aberta) == DestinoWeb.Tratar && D("web_resposta", "ana", "cx2", negociando) == DestinoWeb.Ignorar, "vale a primeira resposta");
    Ok(D("web_candidato", "ana", "cx1", aberta) == DestinoWeb.Guardar, "candidato antes da resposta fica em fila");
    Ok(D("web_candidato", "ana", "cx1", negociando) == DestinoWeb.Tratar && D("web_candidato", "ana", "cx2", negociando) == DestinoWeb.Ignorar, "depois, só a conexão que respondeu");
    Ok(D("web_recusado", "ana", "cx1", aberta) == DestinoWeb.Tratar, "recusa no lugar da resposta");
    Ok(D("web_parar", "ana", "cx2", negociando) == DestinoWeb.Ignorar && D("web_parar", "ana", "cx2", ligada) == DestinoWeb.Tratar, "com o vídeo ligado, parar vale de qualquer conexão da conta");
    string Frase(string json) => DespachoDoNavegador.FraseDoParar("ana", System.Text.Json.Nodes.JsonNode.Parse(json)!["live_acabou"]);
    Ok(Frase("""{"live_acabou":true}""") == "ana parou de transmitir.", "com live_acabou, a live terminou");
    Ok(new[] { "{}", """{"live_acabou":false}""", """{"live_acabou":"true"}""", """{"live_acabou":1}""" }.All(m => Frase(m) == "A conexão com ana caiu. Clique em Assistir de novo."),
        "sem o campo, ou com tipo errado, só a minha ligação caiu");
}

// --- reenvio por RTX, e a oferta que o pede
{
    var original = ParDeEntradaSipSorcery.DoReenvio(new PacoteRtp(900, 4000, true, [0x12, 0x34, 7, 8]));
    Ok(original is { Sequencia: 0x1234, Tempo: 4000, Marca: true } && original.Value.Dados.SequenceEqual(new byte[] { 7, 8 }), "RTX devolve a sequência e o conteúdo originais");
    Ok(ParDeEntradaSipSorcery.DoReenvio(new PacoteRtp(901, 4000, false, [])) == null, "enchimento da sonda de banda é ignorado");
    // pacotes lidos pela biblioteca com o construtor que ela usa ao receber, depois de decifrar: é ela quem tira (ou não) o enchimento
    static byte[] Conteudo(bool comEnchimento, params byte[] corpo)
    {
        byte[] bruto = [(byte)(comEnchimento ? 0xA0 : 0x80), 104, 0, 1, 0, 0, 0, 1, 0, 0, 0, 9, .. corpo];
        return ParDeEntradaSipSorcery.SemEnchimento(new SIPSorcery.Net.RTPPacket(bruto));
    }
    Ok(Conteudo(true, 0, 0, 0, 0, 0, 0, 0, 8).Length == 0, "sonda só com enchimento fica vazia");
    Ok(Conteudo(true, 7, 9, 0, 0, 3).SequenceEqual(new byte[] { 7, 9 }), "o enchimento sai do fim, e o vídeo antes dele fica inteiro");
    Ok(Conteudo(true, 7, 9, 3, 0, 0, 3).SequenceEqual(new byte[] { 7, 9, 3 }), "vídeo do mesmo tamanho do enchimento fica inteiro");
    Ok(Conteudo(true, 1, 2, 3, 4, 5, 1).SequenceEqual(new byte[] { 1, 2, 3, 4, 5 }), "último byte do vídeo não é lido como contagem");
    Ok(Conteudo(false, 7, 9, 0, 0, 3).SequenceEqual(new byte[] { 7, 9, 0, 0, 3 }), "sem enchimento, nada sai");
    using var par = new ParDeEntradaSipSorcery([]);
    string oferta = par.Ofertar();
    Ok(oferta.Contains("a=rtpmap:103 rtx/90000") && oferta.Contains("a=fmtp:103 apt=102") && oferta.Contains("a=recvonly") && !oferta.Contains("a=sendrecv"), "oferta só recebe e pede RTX para o H.264");
    Ok(oferta.Contains("nack pli") && oferta.Contains("goog-remb") && oferta.Contains("packetization-mode=1") && oferta.Contains("opus/48000/2"), "oferta leva H.264 modo 1, Opus, NACK, PLI e REMB");
    string linhaDaExtensao = $"a=extmap:{RetornoDeTransporte.Extensao} {RetornoDeTransporte.Uri}";
    Ok(oferta.Split(linhaDaExtensao).Length == 3 && oferta.Contains("a=rtcp-fb:104 transport-cc") && oferta.Contains("a=rtcp-fb:111 transport-cc"),
        "oferta pede o número de transporte nas duas faixas");
}

// --- live longa: o índice do SRTCP da biblioteca dá a volta em 65.536 pacotes, e quem recebe passaria a recusar todos (ligação de verdade, no próprio PC)
{
    using var par = new ParDeEntradaSipSorcery([]);
    using var navegador = new SIPSorcery.Net.RTCPeerConnection(new SIPSorcery.Net.RTCConfiguration { X_UseRtpFeedbackProfile = true });
    navegador.addTrack(new SIPSorcery.Net.MediaStreamTrack(SIPSorcery.Net.SDPMediaTypesEnum.video, false,
        [new SIPSorcery.Net.SDPAudioVideoMediaFormat(SIPSorcery.Net.SDPMediaTypesEnum.video, 104, "H264/90000", "level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=420033")],
        SIPSorcery.Net.MediaStreamStatusEnum.SendOnly));
    long chegaram = 0; int videos = 0;
    navegador.OnReceiveReport += (_, _, r) => { if (r.Feedback != null) Interlocked.Increment(ref chegaram); };
    par.Recebeu += (_, _) => Interlocked.Increment(ref videos);
    par.CandidatoLocal += c => navegador.addIceCandidate(new SIPSorcery.Net.RTCIceCandidateInit { candidate = c.Candidato, sdpMid = c.SdpMid, sdpMLineIndex = (ushort)c.Linha });
    navegador.onicecandidate += c => par.AdicionarCandidato(new CandidatoDoPar("candidate:" + c.candidate.Replace("candidate:", ""), c.sdpMid, c.sdpMLineIndex));
    navegador.setRemoteDescription(new SIPSorcery.Net.RTCSessionDescriptionInit { type = SIPSorcery.Net.RTCSdpType.offer, sdp = par.Ofertar() });
    var resposta = navegador.createAnswer();
    navegador.setLocalDescription(resposta).GetAwaiter().GetResult();
    par.Responder(resposta.sdp);
    bool ligou = Espera(() => par.Ligado && navegador.connectionState == SIPSorcery.Net.RTCPeerConnectionState.connected, 15); // na bateria em paralelo o PC está ocupado
    Ok(ligou, "os dois lados ligam no próprio PC");
    if (ligou)
    {
        Ok(Espera(() => { navegador.SendVideo(3000, [0, 0, 0, 1, 0x65, 1, 2, 3]); return Volatile.Read(ref videos) > 0; }), "o vídeo de teste chega");
        const int Total = 70_000;
        for (int i = 1; i <= Total; i++)
        {
            par.PedirQuadroChave();
            if (i % 100 == 0) { var ate = System.Diagnostics.Stopwatch.StartNew(); while (Interlocked.Read(ref chegaram) < i && ate.ElapsedMilliseconds < 5) Thread.Yield(); }
        }
        long antes = Interlocked.Read(ref chegaram);
        for (int i = 0; i < 50; i++) { par.PedirQuadroChave(); Thread.Sleep(1); }
        Espera(() => Interlocked.Read(ref chegaram) >= antes + 45);
        Ok(Interlocked.Read(ref chegaram) >= antes + 45, $"depois de {Total} pacotes o navegador continua aceitando os pedidos ({Interlocked.Read(ref chegaram) - antes} de 50; antes, {antes})");
    }
}

// --- o retorno de transporte (transport-cc)
{
    static (ushort Base, List<long?> Chegadas, byte Contagem) Ler(byte[] p)
    {
        int quantos = p[14] << 8 | p[15];
        long quando = (long)(p[16] << 16 | p[17] << 8 | p[18]) * 64000;
        var estados = new List<int>();
        int pos = 20;
        for (; estados.Count < quantos; pos += 2)
            for (int k = 0; k < 7 && estados.Count < quantos; k++) estados.Add((p[pos] << 8 | p[pos + 1]) >> (12 - 2 * k) & 3);
        var chegadas = new List<long?>();
        foreach (int e in estados)
        {
            if (e == 0) { chegadas.Add(null); continue; }
            quando += (e == 1 ? p[pos] : (short)(p[pos] << 8 | p[pos + 1])) * 250;
            pos += e;
            chegadas.Add(quando);
        }
        return ((ushort)(p[12] << 8 | p[13]), chegadas, p[19]);
    }
    var r = new RetornoDeTransporte();
    Ok(r.Montar(1, 2) == null, "sem pacote não há retorno");
    r.Chegou(65534, 1_000_000); r.Chegou(65535, 1_005_000); r.Chegou(1, 1_205_000); // o 0 se perdeu, e o 1 veio 200 ms depois
    var p = r.Montar(0x11223344, 0x55667788)!;
    var (inicio, veio, contagem) = Ler(p);
    Ok((p[0] & 0xDF) == 0x8F && p[1] == 205 && p.Length % 4 == 0 && (p[2] << 8 | p[3]) == p.Length / 4 - 1 && p[4] == 0x11 && p[8] == 0x55, "cabeçalho RTCP do retorno de transporte");
    Ok((p[0] & 0x20) == 0 || p[^1] is >= 1 and <= 3, "o enchimento é contado no último byte");
    Ok(inicio == 65534 && contagem == 0 && veio.SequenceEqual(new long?[] { 1_000_000, 1_005_000, null, 1_205_000 }), "conta chegada, buraco e a volta dos 16 bits");
    Ok(r.Montar(1, 2) == null, "nada novo, nada a mandar");
    r.Chegou(0, 1_210_000); r.Chegou(2, 1_211_000); // o 0 chegou atrasado, depois de dado por perdido
    (inicio, veio, contagem) = Ler(r.Montar(1, 2)!);
    Ok(inicio == 0 && contagem == 1 && veio.SequenceEqual(new long?[] { 1_210_000, 1_205_000, 1_211_000 }), "o atrasado é contado de novo, com a hora de cada um");
}

// --- a ponte inteira, com par e remuxador de mentira
{
    var par = new ParFalso(); var remuxes = new List<RemuxFalso>();
    var porta = new Lazy<int>(() => 1234);
    using var ponte = new PonteEntrada(par, porta, "senha-de-teste-123", () => { var r = new RemuxFalso(); lock (remuxes) remuxes.Add(r); return r; });
    Ok(!porta.IsValueCreated, "a porta local não é escolhida antes de o repasse precisar dela");
    int prontas = 0; ponte.Pronta += () => Interlocked.Increment(ref prontas);
    par.Ligado = true;
    par.Manda(false, P(10, 1000, true, p1));
    Ok(Espera(() => par.Plis > 0) && remuxes.Count == 0, "pede quadro-chave e não abre o repasse sem IDR");
    var f = FuA(idr, 3);
    par.Manda(false, P(11, 4000, false, StapA(sps, pps))); par.Manda(false, P(12, 4000, false, f[0])); par.Manda(false, P(14, 4000, true, f[2]));
    Ok(Espera(() => par.Nacks.Contains((ushort)13)), "buraco vira NACK");
    par.Manda(false, P(13, 4000, false, f[1]));
    Ok(Espera(() => Volatile.Read(ref prontas) == 1) && remuxes.Count == 1, "reenvio completa o IDR: repasse aberto e player avisado");
    par.Manda(true, P(1, 0, false, 0x78, 1, 2));
    Ok(Espera(() => remuxes[0].Bytes > 3000), "o TS chega ao repasse");
    remuxes[0].Cair();
    Ok(Espera(() => remuxes.Count == 2 && remuxes[0].Fechado), "o repasse que cai é reaberto");
    long plis = par.Plis;
    Ok(Espera(() => par.Plis > plis), "e um quadro-chave novo é pedido");
    par.Manda(false, P(15, 7000, true, StapA(sps, pps, idr)));
    Ok(Espera(() => remuxes[1].Bytes > 3000) && Volatile.Read(ref prontas) == 1, "o repasse novo recomeça do quadro-chave, sem avisar o player de novo");
    Ok(Espera(() => ponte.Estatisticas.Chaves == 2 && ponte.Estatisticas.BandaKbps > 0) && par.Banda > 0, "estatísticas e REMB de segundo em segundo");
    // o navegador não manda IDR sozinho; sem pedir de tempos em tempos o player que perdeu o primeiro nunca mostra imagem
    long antes = par.Plis;
    Ok(Espera(() => par.Plis > antes), "sem perda nenhuma, um quadro-chave é pedido a cada 2 s");
    Ok(ponte.Porta == 1234 && ponte.Senha.Length >= 10 && RemuxSrt.NovaSenha() != RemuxSrt.NovaSenha(), "senha própria por ligação");
}

// --- o som que some e volta (o navegador troca de fonte: aba com som, janela sem som, aba de novo)
foreach (bool rtpAvanca in new[] { false, true })
{
    string caso = rtpAvanca ? "RTP do som avançando na pausa" : "RTP do som parado na pausa";
    var ms = new MemoryStream();
    var m = new MontadorDoNavegador(x => ms.Write(x));
    byte[] opus = [0x78, 7, 7, 7];
    static ulong Ntp(long emMs) => (3_900_000_000UL << 32) + (ulong)(emMs / 1000.0 * 4294967296.0);
    static uint RtpDoVideo(long emMs) => (uint)(1000 + emMs * 90);
    uint rtpSom = 0; long t = 0;
    void Ate(long fim, bool temSom)
    {
        for (t += 10; t <= fim; t += 10)
        {
            if (t % 30 == 0) m.Video(new QuadroH264(Annexb(p1), RtpDoVideo(t), false), t);
            if (t % 20 == 0)
            {
                if (temSom) m.Som(rtpSom, opus, t);
                if (temSom || rtpAvanca) rtpSom += 960;
            }
            m.Tique(t);
        }
        t = fim;
    }
    List<(long Pts, bool Real)> Sons()
    {
        var l = new List<PonteSaidaQuadro>(); new PonteSaidaTs(l.Add).Alimentar(ms.ToArray());
        return l.Where(q => q.Midia == PonteSaidaMidia.Audio).SelectMany(q => PonteSaidaTs.PacotesOpus(q.Dados).Select(o => (q.Pts90k, o.SequenceEqual(opus)))).ToList();
    }
    // o desvio dos pacotes de som de verdade de um trecho (em ms de chegada) para a linha do vídeo: o pacote chegado em T deveria estar em Inicio + T*90
    bool NoLugar(List<(long Pts, bool Real)> sons, long deMs, long ateMs, int minimo) =>
        sons.Count(x => x.Real && x.Pts >= LinhaDoTempoRtp.Inicio + (deMs - 200) * 90 && x.Pts <= LinhaDoTempoRtp.Inicio + (ateMs + 200) * 90) >= minimo;

    m.Video(new QuadroH264(Annexb(sps, pps, idr), RtpDoVideo(0), true), 0);
    Ate(20, true);
    m.Relatorio(false, Ntp(20), RtpDoVideo(20)); m.Relatorio(true, Ntp(20), 0);
    Ate(2000, true);
    long antes = m.QuadrosDeSom;
    Ate(12000, false);
    Ok(m.QuadrosDeSom == antes && m.Silencios > 400, $"{caso}: na pausa entra silêncio");
    Ate(14000, true);
    Ok(m.QuadrosDeSom - antes >= 90, $"{caso}: o som volta a entrar ({m.QuadrosDeSom - antes} de 100 pacotes)");
    Ok(NoLugar(Sons(), 12000, 14000, 90), $"{caso}: o som volta no lugar da imagem");
    // um relatório de vídeo depois da pausa não pode casar com o relatório de som de antes dela
    m.Relatorio(false, Ntp(14000), RtpDoVideo(14000));
    Ate(15000, true);
    Ok(NoLugar(Sons(), 14020, 14980, 40), $"{caso}: relatório de vídeo não puxa o som pelo relatório velho");
    antes = m.QuadrosDeSom;
    m.Relatorio(true, Ntp(t), rtpSom);
    Ate(16000, true);
    Ok(m.QuadrosDeSom - antes >= 45 && NoLugar(Sons(), 15020, 15980, 40), $"{caso}: relatório de som coerente mantém o som");
    // um relatório que mostra 500 ms de desvio é acatado (e o silêncio tapa o buraco)
    m.Relatorio(true, Ntp(t + 500), rtpSom);
    Ate(18000, true);
    Ok(m.CorrecaoDoSomMs is >= 400 and <= 600, $"{caso}: desvio de 500 ms no relatório é corrigido ({m.CorrecaoDoSomMs} ms)");
    var todos = Sons();
    Ok(todos.Zip(todos.Skip(1)).All(x => x.Second.Pts > x.First.Pts && x.Second.Pts - x.First.Pts <= 1800 + 90 * 40), $"{caso}: o PTS do som nunca volta nem deixa buraco");
}

// --- som que chega 600 ms depois da imagem: o relatório o punha atrás do silêncio, e ele sumia de novo a cada realinhada
{
    var m = new MontadorDoNavegador(_ => { });
    byte[] opus = [0x78, 7, 7, 7];
    static ulong Ntp(long emMs) => (3_900_000_000UL << 32) + (ulong)(emMs / 1000.0 * 4294967296.0);
    static uint RtpDoVideo(long emMs) => (uint)(1000 + emMs * 90);
    const long atraso = 600;
    long antes = 0, pior = long.MaxValue;
    m.Video(new QuadroH264(Annexb(sps, pps, idr), RtpDoVideo(0), true), 0);
    for (long t = 10; t <= 40000; t += 10)
    {
        if (t % 30 == 0) m.Video(new QuadroH264(Annexb(p1), RtpDoVideo(t), false), t);
        if (t % 20 == 0 && t >= atraso) m.Som((uint)((t - atraso) * 48), opus, t);
        if (t % 1000 == 0) { m.Relatorio(false, Ntp(t), RtpDoVideo(t)); m.Relatorio(true, Ntp(t), (uint)(t * 48)); }
        m.Tique(t);
        if (t % 1000 != 0) continue;
        if (t > 10000) pior = Math.Min(pior, m.QuadrosDeSom - antes);
        antes = m.QuadrosDeSom;
    }
    Ok(pior >= 45, $"som 600 ms atrasado: depois de realinhado não some de novo (pior segundo com {pior} de 50 pacotes)");
}

// --- repasse que devolve falso no meio de um silêncio longo: o laço tem de parar
{
    var par = new ParFalso { Ligado = true }; var remuxes = new List<RemuxFalso>();
    var ponte = new PonteEntrada(par, new Lazy<int>(1234), "senha-de-teste-123", () => { var r = new RemuxFalso(); lock (remuxes) remuxes.Add(r); return r; });
    par.Manda(false, P(1, 1000, true, StapA(sps, pps, idr)));
    par.Manda(true, P(1, 0, false, 0x78, 1, 2));
    bool abriu = Espera(() => remuxes.Count == 1 && remuxes[0].Bytes > 3000);
    Thread.Sleep(100);
    remuxes[0].Cheio = true;
    par.Manda(true, P(2, 48000 * 4, false, 0x78, 1, 2)); // 4 s à frente: o silêncio tem 200 quadros para encher
    Thread.Sleep(300);
    long escritas = Interlocked.Read(ref remuxes[0].Escritas);
    Thread.Sleep(300);
    long depois = Interlocked.Read(ref remuxes[0].Escritas);
    Ok(abriu && depois - escritas <= 2 && depois < 100, $"fila cheia no meio do silêncio não prende a ponte num laço ({escritas} -> {depois} escritas)");
    ponte.Dispose();
}

// --- quedas do remuxador: só conta a que ele teve sozinho, e a porta ganha um tempo
{
    var par = new ParFalso { Ligado = true }; var remuxes = new List<RemuxFalso>();
    using var ponte = new PonteEntrada(par, new Lazy<int>(1234), "senha-de-teste-123", () => { var r = new RemuxFalso(); lock (remuxes) remuxes.Add(r); return r; });
    string? frase = null; ponte.Encerrou += f => Volatile.Write(ref frase, f ?? "");
    RemuxFalso Ultimo() { lock (remuxes) return remuxes[^1]; }
    int Quantos() { lock (remuxes) return remuxes.Count; }
    par.Manda(false, P(1, 1000, true, StapA(sps, pps, idr)));
    Espera(() => Quantos() == 1);
    for (int i = 2; i <= 9; i++) { ponte.Reabrir(); int n = i; Espera(() => Quantos() == n); }
    Thread.Sleep(100);
    Ok(Quantos() == 9 && Volatile.Read(ref frase) == null, "reabertura pedida pelo player não conta como queda (8 seguidas)");
    var velho = remuxes[0];
    velho.Cair();
    Thread.Sleep(500);
    Ok(Quantos() == 9, "o aviso de queda de um remuxador já trocado é ignorado");
    var relogio = System.Diagnostics.Stopwatch.StartNew();
    Ultimo().Cair(); ponte.Reabrir(); // a mesma queda, vista pelo ffmpeg e pelo player
    Espera(() => Quantos() == 10);
    long levou = relogio.ElapsedMilliseconds;
    Thread.Sleep(200);
    Ok(Quantos() == 10 && levou >= PonteEntrada.EsperaDepoisDaQuedaMs - 20, $"queda e reabertura do mesmo tropeço abrem um só, depois da espera ({levou} ms)");
    for (int i = 11; i <= 14; i++) { Ultimo().Cair(); int n = i; Espera(() => Quantos() == n); }
    Thread.Sleep(100);
    Ok(Volatile.Read(ref frase) == null, "cinco quedas em 30 s ainda reabrem");
    Ultimo().Cair();
    Ok(Espera(() => Volatile.Read(ref frase) is { Length: > 0 }) && Quantos() == 14, "a sexta queda sozinha encerra com o motivo");
}

// --- imagem parada (janela minimizada de quem transmite): o remuxador novo recebe o último quadro-chave, com o PTS de agora
{
    var par = new ParFalso { Ligado = true }; var remuxes = new List<RemuxFalso>();
    using var ponte = new PonteEntrada(par, new Lazy<int>(1234), "senha-de-teste-123", () => { var r = new RemuxFalso(); lock (remuxes) remuxes.Add(r); return r; });
    int Quantos() { lock (remuxes) return remuxes.Count; }
    // os quadros de vídeo do TS: PID 0x100, começo de PES; devolve o PTS e se o bloco leva o IDR inteiro
    static List<long> PtsDoVideo(byte[] ts)
    {
        var l = new List<long>();
        for (int i = 0; i + 188 <= ts.Length; i += 188)
        {
            if (((ts[i + 1] & 0x1F) << 8 | ts[i + 2]) != 0x100 || (ts[i + 1] & 0x40) == 0) continue;
            int o = i + 4 + ((ts[i + 3] & 0x20) != 0 ? 1 + ts[i + 4] : 0) + 9;
            l.Add((long)(ts[o] & 0x0E) << 29 | (long)ts[o + 1] << 22 | (long)(ts[o + 2] & 0xFE) << 14 | (long)ts[o + 3] << 7 | (long)(ts[o + 4] >> 1));
        }
        return l;
    }
    par.Manda(false, P(1, 1000, true, StapA(sps, pps, idr)));
    Espera(() => Quantos() == 1);
    Thread.Sleep(600);
    Ok(PtsDoVideo(remuxes[0].Ts()).Count == 1, "sem remuxador novo nada se repete");
    long primeiro = PtsDoVideo(remuxes[0].Ts())[0];
    var relogio = System.Diagnostics.Stopwatch.StartNew();
    ponte.Reabrir();
    Ok(Espera(() => Quantos() == 2 && PtsDoVideo(remuxes[1].Ts()).Count == 1), "o remuxador novo recebe o quadro-chave guardado");
    Ok(relogio.ElapsedMilliseconds >= PonteEntrada.EsperaPelaChaveMs - 40, $"só depois de dar tempo ao quadro-chave pedido ({relogio.ElapsedMilliseconds} ms)");
    long repetido = PtsDoVideo(remuxes[1].Ts())[0];
    Ok(repetido - primeiro >= 90 * 1000 && repetido - primeiro < 90 * 3000, $"com o PTS de agora ({(repetido - primeiro) / 90} ms depois do original)");
    Ok(Espera(() => PtsDoVideo(remuxes[1].Ts()).Count >= 2) && PtsDoVideo(remuxes[1].Ts()).Zip(PtsDoVideo(remuxes[1].Ts()).Skip(1)).All(p => p.Second - p.First is > 90 * 1500 and < 90 * 3000), "e de novo a cada 2 s enquanto a imagem não volta");
    var lidos = new List<PonteSaidaQuadro>(); new PonteSaidaTs(lidos.Add).Alimentar(remuxes[1].Ts());
    Ok(lidos.First(q => q.Midia == PonteSaidaMidia.Video).Dados.SequenceEqual(Annexb(sps, pps, idr)), "o quadro repetido é o IDR inteiro, com SPS e PPS");
    int antes = PtsDoVideo(remuxes[1].Ts()).Count;
    par.Manda(false, P(2, 1000 + 90 * 6000, true, StapA(sps, pps, idr)));
    Thread.Sleep(2500);
    var depois = PtsDoVideo(remuxes[1].Ts());
    Ok(depois.Count == antes + 1 && depois.Zip(depois.Skip(1)).All(p => p.Second > p.First), "com um quadro de verdade a repetição para, e o PTS não volta");
    // queda do ffmpeg com a imagem parada: o mesmo
    remuxes[1].Cair();
    Ok(Espera(() => Quantos() == 3 && PtsDoVideo(remuxes[2].Ts()).Count >= 1), "depois de uma queda o remuxador novo também recebe o quadro guardado");
    // com a imagem andando, o quadro-chave pedido chega antes e nada se repete
    ponte.Reabrir();
    Espera(() => Quantos() == 4);
    par.Manda(false, P(3, 1000 + 90 * 12000, true, StapA(sps, pps, idr)));
    Thread.Sleep(800);
    Ok(PtsDoVideo(remuxes[3].Ts()).Count == 1, "com o quadro-chave novo a tempo, o guardado não entra");
}

Console.WriteLine(falhas == 0 ? $"OK: {total} verificações da ponte de entrada." : $"{falhas} de {total} verificações falharam.");
return falhas == 0 ? 0 : 1;

sealed class ParFalso : IParDeEntrada
{
    public bool Ligado { get; set; }
    public int Plis;
    public long Banda;
    public readonly System.Collections.Concurrent.ConcurrentBag<ushort> Nacks = new();
    public event Action? Ligou { add { } remove { } }
    public event Action? Encerrou { add { } remove { } }
    public event Action<CandidatoDoPar>? CandidatoLocal { add { } remove { } }
    public event Action<bool, PacoteRtp>? Recebeu;
    public event Action<bool, ulong, uint>? Relatorio { add { } remove { } }
    public void Manda(bool som, PacoteRtp p) => Recebeu?.Invoke(som, p);
    public string Ofertar() => "oferta";
    public void Responder(string sdpDaResposta) { }
    public void AdicionarCandidato(CandidatoDoPar candidato) { }
    public void PedirQuadroChave() => Interlocked.Increment(ref Plis);
    public void PedirReenvio(IReadOnlyList<ushort> sequencias) { foreach (var s in sequencias) Nacks.Add(s); }
    public void AnunciarBanda(long bps) => Banda = bps;
    public void Dispose() { }
}

sealed class RemuxFalso : IRemux
{
    public long Bytes, Escritas;
    public bool Fechado;
    public volatile bool Cheio; // como a fila do ffmpeg que ninguém lê
    public event Action? Abriu { add { } remove { } }
    public event Action? Morreu;
    readonly MemoryStream _ts = new();
    public byte[] Ts() { lock (_ts) return _ts.ToArray(); }
    public void Cair() => Morreu?.Invoke();
    public bool Escrever(byte[] bloco) { lock (_ts) _ts.Write(bloco); Interlocked.Add(ref Bytes, bloco.Length); Interlocked.Increment(ref Escritas); return !Cheio; }
    public void Esvaziar() { }
    public void Dispose() => Fechado = true;
}

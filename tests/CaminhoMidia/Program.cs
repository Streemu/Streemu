using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Streemu.Telemetria;

// Teste da telemetria do caminho de mídia (Telemetria/CaminhoMidia.cs e ContextoMidia.cs): códigos fechados, normalização, classificação das
// linhas do ffmpeg, montagem e ligação dos eventos (tentativa, vídeo, falha, recuperação), teto por abertura e gravação pela SessaoLocal no modo
// normal e no anônimo. Sem janela, sem ffmpeg, sem rede, numa pasta temporária própria (nunca %LOCALAPPDATA%\Streemu).
// O caminho do player de ponta a ponta (Vulkan → Direct3D 11 → CPU) fica no tests/ViewerFallback, que roda o Viewer com players de mentira.
Console.OutputEncoding = new UTF8Encoding(false);
string tmp = Path.Combine(Path.GetTempPath(), "streemu-caminho-midia-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Environment.ProcessId);
Directory.CreateDirectory(tmp);
// antes de tocar em qualquer tipo de Streemu.Telemetria: Pasta.Raiz lê STREEMU_TEST_DIR uma vez só
Environment.SetEnvironmentVariable("STREEMU_TEST_DIR", tmp);
Environment.SetEnvironmentVariable("STREEMU_TELEMETRIA_URL", null);

int falhas = 0;
void Caso(string nome, Action corpo)
{
    try { corpo(); Console.WriteLine($"OK    {nome}"); }
    catch (Exception e) { falhas++; Console.WriteLine($"FALHA {nome}: {e.Message}"); }
    finally { CaminhoMidia.Ligar(null); CaminhoMidia.MaxComuns = 400; CaminhoMidia.MaxFalhas = 400; CaminhoMidia.Reiniciar(); }
}
void Exigir(bool ok, string msg) { if (!ok) throw new Exception(msg); }

var codigo = new Regex("^[a-z0-9_]{1,32}$");

// Coletor: o que chegaria à sessão da telemetria, na ordem.
List<(string Tipo, JsonObject Dados)> Coletar()
{
    var l = new List<(string, JsonObject)>();
    CaminhoMidia.Ligar((t, d) => { lock (l) l.Add((t, d)); });
    return l;
}
List<(string Tipo, JsonObject Dados)> Esvaziar(List<(string Tipo, JsonObject Dados)> l)
{
    Exigir(CaminhoMidia.Descarregar(TimeSpan.FromSeconds(15)), "a fila não esvaziou");
    lock (l) return l.ToList();
}
string S(JsonObject o, string k) => o[k]?.GetValue<string>() ?? "";

// 90/120 FPS (beta): Preset.Pick normaliza e limita a 1440p; 30/60 continuam como eram; o limite pela taxa do monitor
Caso("preset-fps-beta", () =>
{
    Exigir(Streemu.Media.Preset.Pick(1080, 60).Name == "1080p60" && Streemu.Media.Preset.Pick(720, 30).Name == "720p30" && Streemu.Media.Preset.Pick(0, 60).Name == "Fonte60", "30/60 mudaram");
    Exigir(Streemu.Media.Preset.Pick(1080, 45).Name == "1080p30" && Streemu.Media.Preset.Pick(1080, 75).Name == "1080p60", "normalização para baixo");
    Exigir(Streemu.Media.Preset.Pick(720, 90).Name == "720p90" && Streemu.Media.Preset.Pick(1440, 120).Name == "1440p120" && Streemu.Media.Preset.Pick(1080, 100).Name == "1080p90", "90/120");
    Exigir(Streemu.Media.Preset.Pick(2160, 120).Name == "1440p120" && Streemu.Media.Preset.Pick(0, 120).Height == 1440 && Streemu.Media.Preset.Pick(0, 90).Name == "Fonte90", "limite de 1440p");
    Exigir(Streemu.Media.Preset.Pick(2160, 60).Name == "2160p60" && Streemu.Media.Preset.Pick(0, 60).Height == 2160, "60 não é limitado a 1440p");
    Exigir(Streemu.Media.Preset.Pick(1080, 90).Beta && !Streemu.Media.Preset.Pick(1080, 60).Beta, "beta só acima de 60");
    Exigir(Streemu.Media.Preset.FpsForRefresh(120, 60) == 60 && Streemu.Media.Preset.FpsForRefresh(120, 59) == 60 && Streemu.Media.Preset.FpsForRefresh(120, 100) == 90
        && Streemu.Media.Preset.FpsForRefresh(120, 144) == 120 && Streemu.Media.Preset.FpsForRefresh(60, 30) == 30 && Streemu.Media.Preset.FpsForRefresh(90, 20) == 30
        && Streemu.Media.Preset.FpsForRefresh(120, null) == 120 && Streemu.Media.Preset.FpsForRefresh(30, 60) == 30, "limite pela taxa do monitor");
    Exigir(Streemu.Media.Preset.Pick(0, 120).WithFps(60).Name == "Fonte60" && Streemu.Media.Preset.Pick(1080, 90).WithFps(60).Name == "1080p60", "WithFps");
});

Caso("codigos-fechados", () =>
{
    // a lista que está no docs/TELEMETRIA.md ("Caminho de mídia"): mudou aqui, muda lá
    string etapas = "captura escala encoder envio decodificacao renderizacao recepcao";
    string motivos = "encoder_indisponivel driver_incompativel sem_memoria parametro_recusado textura_recusada dispositivo_removido captura_nao_abriu " +
                     "demorou saiu_com_erro nenhum_encoder processo_saiu caiu_repetidas captura_travada poucos_quadros saida_aos_trancos audio_video_afastados " +
                     "envio_nao_abre vulkan_falhou janela_nao_abriu saiu_cedo d3d11_indisponivel d3d11_nao_abriu d3d11_sem_hardware d3d11_nao_manteve srt_estourou conexao_caiu imagem_travada pedido_do_espectador outro";
    string gatilhos = "inicio troca_config reabertura recuperacao reabertura_janela outro conserto_manual";
    Exigir(string.Join(" ", Enum.GetValues<EtapaMidia>().Select(CaminhoMidia.Codigo)) == etapas, "etapas fora da lista documentada");
    Exigir(string.Join(" ", Enum.GetValues<MotivoMidia>().Select(CaminhoMidia.Codigo)) == motivos, "motivos fora da lista documentada");
    Exigir(string.Join(" ", Enum.GetValues<GatilhoMidia>().Select(CaminhoMidia.Codigo)) == gatilhos, "gatilhos fora da lista documentada");
    foreach (var c in (etapas + " " + motivos + " " + gatilhos).Split(' ')) Exigir(codigo.IsMatch(c), $"código inválido: {c}");
    Exigir(CaminhoMidia.Tipos.All(t => t.Length <= 32 && codigo.IsMatch(t)), "tipo de evento maior que os 32 caracteres que o índice guarda");
});

// o campo "interface" de cada live (web|winforms) vai na tentativa, no vídeo confirmado e na falha; "hospedado" só na web e só quando já se sabe
Caso("interface-da-live", () =>
{
    var eventos = Coletar();
    var t = new CaminhoMidia.Tentativas(CaminhoMidia.Viewer);
    var web = t.Comecar(GatilhoMidia.Inicio, CaminhoMidia.NaInterface(() => new JsonObject { ["decodificador"] = "d3d11va" }, web: true, hospedado: true));
    web.VideoOk();
    web.Falhou(EtapaMidia.Renderizacao, MotivoMidia.Outro);
    t.Comecar(GatilhoMidia.Outro, CaminhoMidia.NaInterface(() => null, web: false, hospedado: false));
    t.Comecar(GatilhoMidia.Outro, CaminhoMidia.NaInterface(() => null, web: true, hospedado: null));
    var l = Esvaziar(eventos);
    for (int i = 0; i < 3; i++) Exigir(S(l[i].Dados, "interface") == "web" && l[i].Dados["hospedado"]!.GetValue<bool>(), $"{l[i].Tipo}: {l[i].Dados.ToJsonString()}");
    Exigir(S(l[3].Dados, "interface") == "winforms" && !l[3].Dados.ContainsKey("hospedado"), "winforms sem hospedado: " + l[3].Dados.ToJsonString());
    Exigir(S(l[4].Dados, "interface") == "web" && !l[4].Dados.ContainsKey("hospedado"), "sem saber, sem o campo: " + l[4].Dados.ToJsonString());
    Exigir(CaminhoMidia.Interface(true) == "web" && CaminhoMidia.Interface(false) == "winforms", "lista fechada");
});

Caso("normalizacao", () =>
{
    Exigir(CaminhoMidia.Encoder("h264_nvenc") == "nvenc" && CaminhoMidia.Encoder("h264_amf") == "amf" && CaminhoMidia.Encoder("h264_qsv") == "qsv"
        && CaminhoMidia.Encoder("h264_mf") == "mf" && CaminhoMidia.Encoder("libx264") == "x264" && CaminhoMidia.Encoder("h264_vaapi") == "outro"
        && CaminhoMidia.Encoder(null) == "outro", "encoder");
    Exigir(CaminhoMidia.Codec("libx264") == "h264" && CaminhoMidia.Codec("h264_nvenc") == "h264" && CaminhoMidia.Codec("hevc_amf") == "hevc" && CaminhoMidia.Codec("x") == "outro", "codec");
    Exigir(CaminhoMidia.Captura("ddagrab") == "ddagrab" && CaminhoMidia.Captura("gfxcapture-janela") == "gfxcapture_janela"
        && CaminhoMidia.Captura("gfxcapture-monitor") == "gfxcapture_monitor" && CaminhoMidia.Captura("Cyberpunk 2077") == "outro", "captura");
    Exigir(CaminhoMidia.DaLista("vulkan", CaminhoMidia.Decodificadores) == "vulkan" && CaminhoMidia.DaLista("nvdec", CaminhoMidia.Decodificadores) == "outro", "decodificador");
    Exigir(CaminhoMidia.Resolucao(1920, 1080) == "1920x1080" && CaminhoMidia.Resolucao(-5, 99999) == "0x16384", "resolução");
    Exigir(CaminhoMidia.Curto("NVIDIA GeForce(R) RTX(TM)   5070") == "NVIDIA GeForce RTX 5070", "marcas e espaços");
    Exigir(CaminhoMidia.Curto("Intel® UHD Graphics 620™") == "Intel UHD Graphics 620", "símbolos de marca");
    string? caminho = CaminhoMidia.Curto(@"X:\Jogos\Teste\""jogo"";x");
    Exigir(caminho != null && !caminho.Contains('\\') && !caminho.Contains(':') && !caminho.Contains('"') && !caminho.Contains(';'), "separadores de caminho passaram");
    Exigir(CaminhoMidia.Curto(new string('a', 200))!.Length == 64 && CaminhoMidia.Curto("   ") == null, "limite de tamanho");
    Exigir(ContextoMidia.Preset("1080p60") == "1080p60" && ContextoMidia.Preset("1440p60 ultrawide") == "1440p60_ultrawide" && ContextoMidia.Preset("meu preset") == "outro", "preset");
});

Caso("classificacao-ffmpeg", () =>
{
    var casos = new (string Linha, bool Demorou, string Esperado)[]
    {
        ("[h264_nvenc @ 0000] OpenEncodeSessionEx failed: out of memory (10): (no details)", false, "encoder/sem_memoria"),
        ("[h264_nvenc @ 0000] No capable devices found", false, "encoder/encoder_indisponivel"),
        ("[h264_nvenc @ 0000] Driver does not support the required nvenc API version. Required: 13.0 Found: 12.1", false, "encoder/driver_incompativel"),
        ("[h264_amf @ 0000] DLL amfrt64.dll failed to open", false, "encoder/encoder_indisponivel"),
        ("[h264_qsv @ 0000] Error creating a MFX session: -9.", false, "encoder/encoder_indisponivel"),
        ("[h264_mf @ 0000] could not find any MFT for the given media type", false, "encoder/encoder_indisponivel"),
        ("[Parsed_gfxcapture_0 @ 0000] Failed to create capture item", false, "captura/captura_nao_abriu"),
        ("[Parsed_ddagrab_0 @ 0000] DuplicateOutput failed: 887a0004", false, "captura/captura_nao_abriu"),
        ("[Parsed_hwmap_1 @ 0000] Failed to map frame: -38.", false, "escala/textura_recusada"),
        ("Impossible to convert between the formats supported by the filter 'Parsed_hwdownload_1' and the filter 'auto_scale_0'", false, "escala/textura_recusada"),
        ("Error while opening encoder - maybe incorrect parameters such as bit_rate, rate, width or height", false, "encoder/parametro_recusado"),
        ("[h264_amf @ 0000] DXGI_ERROR_DEVICE_REMOVED", false, "encoder/dispositivo_removido"),
        ("", true, "encoder/demorou"),
        ("Conversion failed!", false, "encoder/saiu_com_erro"),
    };
    foreach (var (linha, demorou, esperado) in casos)
    {
        var (e, m) = CaminhoMidia.ClassificarFfmpeg(linha, demorou, EtapaMidia.Encoder, MotivoMidia.SaiuComErro);
        string veio = CaminhoMidia.Codigo(e) + "/" + CaminhoMidia.Codigo(m);
        Exigir(veio == esperado, $"\"{linha}\": esperava {esperado}, veio {veio}");
    }
    // o processo da captura que sai sem linha conhecida fica com o padrão de quem chama
    var (e2, m2) = CaminhoMidia.ClassificarFfmpeg(null, false, EtapaMidia.Captura, MotivoMidia.ProcessoSaiu);
    Exigir(e2 == EtapaMidia.Captura && m2 == MotivoMidia.ProcessoSaiu, "sem linha");
});

Caso("motivos-da-reabertura-batem-com-o-streamsender", () =>
{
    Exigir(CaminhoMidia.FalhaDaReabertura("o ffmpeg da captura saiu sozinho (código 1)") == (EtapaMidia.Captura, MotivoMidia.ProcessoSaiu), "saiu sozinho");
    Exigir(CaminhoMidia.FalhaDaReabertura("captura travada") == (EtapaMidia.Captura, MotivoMidia.CapturaTravada), "travada");
    Exigir(CaminhoMidia.FalhaDaReabertura("captura travada de novo") == (EtapaMidia.Captura, MotivoMidia.CapturaTravada), "travada de novo");
    Exigir(CaminhoMidia.FalhaDaReabertura("trocando para ddagrab") == (EtapaMidia.Captura, MotivoMidia.PoucosQuadros), "troca de método");
    Exigir(CaminhoMidia.FalhaDaReabertura("encoder aos trancos") == (EtapaMidia.Encoder, MotivoMidia.SaidaAosTrancos), "trancos");
    Exigir(CaminhoMidia.FalhaDaReabertura("tempos de áudio e vídeo da origem afastados por mais de 5 s") == (EtapaMidia.Captura, MotivoMidia.AudioVideoAfastados), "sincronia");
    Exigir(CaminhoMidia.FalhaDaReabertura("relógio do áudio perdido") == (EtapaMidia.Captura, MotivoMidia.AudioVideoAfastados), "relógio do áudio");
    Exigir(CaminhoMidia.FalhaDaReabertura("imagem repetida com a captura em dia") == (EtapaMidia.Captura, MotivoMidia.AudioVideoAfastados), "imagem repetida");
    Exigir(CaminhoMidia.FalhaDaReabertura("pedido do espectador") == (EtapaMidia.Captura, MotivoMidia.PedidoDoEspectador), "pedido do espectador (spec 049, fase B)");
    Exigir(CaminhoMidia.Codigo(MotivoMidia.PedidoDoEspectador) == "pedido_do_espectador", "código do motivo novo");
    Exigir(CaminhoMidia.TipoConsertoPedido == "conserto_pedido" && !CaminhoMidia.Tipos.Contains(CaminhoMidia.TipoConsertoPedido), "conserto_pedido fica fora dos quatro eventos do caminho de mídia");
    Exigir(CaminhoMidia.FalhaDaReabertura("teste: reinício forçado") == null, "reinício de teste não é falha");
    // cada motivo que o StreamSender escreve hoje tem que ser reconhecido: texto mudou lá sem mudar aqui, o evento perderia a etapa
    string? raiz = AppContext.BaseDirectory;
    while (raiz != null && !File.Exists(Path.Combine(raiz, "app", "Streemu", "Media", "StreamSender.cs"))) raiz = Path.GetDirectoryName(raiz);
    Exigir(raiz != null, "não achei o StreamSender.cs");
    string fonte = File.ReadAllText(Path.Combine(raiz!, "app", "Streemu", "Media", "StreamSender.cs"));
    var textos = Regex.Matches(fonte, @"(?:_restartPending = |Schedule\(|RestartCapture\(|const string Motivo\w+ = )\$?""([^""{]+)").Select(m => m.Groups[1].Value).Distinct().ToList();
    Exigir(textos.Count >= 6, $"esperava ao menos 6 motivos de reabertura no StreamSender, achei {textos.Count}");
    foreach (var t in textos) Exigir(CaminhoMidia.FalhaDaReabertura(t) != null, $"motivo de reabertura sem código: \"{t}\"");
});

Caso("tentativas-ligadas-pelo-id", () =>
{
    var l = Coletar();
    var midia = new CaminhoMidia.Tentativas(CaminhoMidia.Host);
    midia.NovaLive();
    var t1 = midia.Preparar(GatilhoMidia.Inicio);
    // o teste do encoder reprova um candidato antes de o pipeline abrir: fala em nome da tentativa preparada
    midia.PreparadaOuAtual!.Falhou(EtapaMidia.Encoder, MotivoMidia.EncoderIndisponivel, teste: true,
        caminho: () => new JsonObject { ["encoder"] = "amf", ["caminho"] = "amf_map" });
    var c1 = midia.Comecar(GatilhoMidia.Outro, () => new JsonObject { ["captura"] = "ddagrab", ["encoder"] = "nvenc", ["caminho"] = "gpu", ["resolucao"] = "1920x1080", ["fps"] = 60 });
    Exigir(ReferenceEquals(c1, t1) && c1.Numero == 1, "a tentativa que abriu não é a preparada");
    Thread.Sleep(30);
    c1.VideoOk();
    c1.VideoOk(); // o laço de 1 s chama a cada segundo: só o primeiro conta
    c1.Falhou(EtapaMidia.Captura, MotivoMidia.CapturaTravada, medidas: () => new JsonObject { ["quadros_novos_s"] = 1 });
    midia.Preparar(GatilhoMidia.Reabertura);
    var c2 = midia.Comecar(GatilhoMidia.Outro, () => new JsonObject { ["captura"] = "gfxcapture_janela", ["encoder"] = "nvenc", ["caminho"] = "gpu" });
    c2.VideoOk();
    var ev = Esvaziar(l);
    string seq = string.Join(" ", ev.Select(e => e.Tipo + (e.Dados["teste"]?.GetValue<bool>() == true ? "(teste)" : "")));
    Exigir(seq == "midia_falha(teste) midia_tentativa midia_video_ok midia_falha midia_tentativa midia_video_ok midia_recuperada", "sequência: " + seq);
    Exigir(ev.Take(4).All(e => S(e.Dados, "tentativa") == c1.Id) && ev.Skip(4).All(e => S(e.Dados, "tentativa") == c2.Id), "id da tentativa não liga os eventos");
    Exigir(S(ev[0].Dados, "encoder") == "amf" && S(ev[0].Dados, "motivo") == "encoder_indisponivel", "a falha do teste não leva o caminho do candidato");
    Exigir(S(ev[1].Dados, "gatilho") == "inicio" && ev[1].Dados["numero"]!.GetValue<int>() == 1, "gatilho/número da primeira");
    Exigir(ev[2].Dados["ms"]!.GetValue<long>() >= 25 && S(ev[2].Dados, "captura") == "ddagrab", "tempo até o vídeo ou resumo do caminho");
    var falha = ev[3].Dados;
    Exigir(S(falha, "etapa") == "captura" && S(falha, "motivo") == "captura_travada" && falha["fatal"]!.GetValue<bool>() == false
        && falha["duracao_util_ms"] != null && falha["quadros_novos_s"]!.GetValue<int>() == 1 && S(falha, "encoder") == "nvenc", "campos da falha");
    Exigir(S(ev[4].Dados, "gatilho") == "reabertura" && ev[4].Dados["numero"]!.GetValue<int>() == 2, "gatilho/número da reabertura");
    Exigir(S(ev[6].Dados, "tentativa_falha") == c1.Id && ev[6].Dados["ms"]!.GetValue<long>() >= 0 && S(ev[6].Dados, "captura") == "gfxcapture_janela", "recuperação");
    // nada de texto livre: todo valor de texto é código, id, resolução ou versão
    foreach (var (tipo, d) in ev)
        foreach (var (k, v) in d)
            if (v is JsonValue jv && jv.TryGetValue<string>(out var s))
                Exigir(codigo.IsMatch(s) || Regex.IsMatch(s, @"^\d+x\d+$"), $"{tipo}.{k} = \"{s}\" não é código");
});

Caso("fatal-envio-e-fim-nao-viram-recuperacao", () =>
{
    var l = Coletar();
    var midia = new CaminhoMidia.Tentativas(CaminhoMidia.Host);
    midia.NovaLive();
    var a = midia.Comecar(GatilhoMidia.Inicio, () => new JsonObject());
    a.VideoOk();
    a.Falhou(EtapaMidia.Envio, MotivoMidia.EnvioNaoAbre, interrompe: false); // um espectador sem envio não para o vídeo dos outros
    midia.Preparar(GatilhoMidia.Reabertura);
    midia.Comecar(GatilhoMidia.Outro, () => new JsonObject()).VideoOk();
    var b = midia.Atual!;
    b.Falhou(EtapaMidia.Captura, MotivoMidia.CaiuRepetidas, fatal: true);
    midia.Comecar(GatilhoMidia.Reabertura, () => new JsonObject()).VideoOk();
    midia.Atual!.Falhou(EtapaMidia.Captura, MotivoMidia.ProcessoSaiu);
    midia.Encerrar(); // a live acabou antes de voltar
    midia.NovaLive();
    var nova = midia.Comecar(GatilhoMidia.Inicio, () => new JsonObject());
    nova.VideoOk();
    var ev = Esvaziar(l);
    Exigir(ev.All(e => e.Tipo != CaminhoMidia.TipoRecuperada), "recuperação onde não houve: " + string.Join(" ", ev.Select(e => e.Tipo)));
    Exigir(nova.Numero == 1, "a live nova não recomeçou do 1");
    // a preparada que não abriu cede o número
    midia.Preparar(GatilhoMidia.TrocaConfig);
    var p2 = midia.Preparar(GatilhoMidia.Reabertura);
    Exigir(p2.Numero == 2, "duas preparadas seguidas pularam número");
});

Caso("imagem-travada-recupera-no-lugar", () =>
{
    // a VigiaDoPlayer: a falha não interrompe (a próxima tentativa, depois de reabrir, não pode virar "recuperada" só porque o vídeo voltou) e a recuperação
    // é a da própria vigia, no id da tentativa que travou
    var l = Coletar();
    var midia = new CaminhoMidia.Tentativas(CaminhoMidia.Viewer);
    midia.NovaLive();
    var a = midia.Comecar(GatilhoMidia.Inicio, () => new JsonObject { ["decodificador"] = "d3d11va", ["renderizador"] = "d3d11" });
    a.VideoOk(() => null);
    a.Recuperou(); // sem falha pendente: nada
    a.Falhou(EtapaMidia.Renderizacao, MotivoMidia.ImagemTravada, interrompe: false, medidas: () => new JsonObject { ["resultado"] = "detectado", ["taxa_descartes_s"] = 80.7 });
    midia.Preparar(GatilhoMidia.ReaberturaJanela);
    midia.Comecar(GatilhoMidia.Outro, () => new JsonObject()).VideoOk(); // o player reaberto mostra vídeo: não é "recuperada" da vigia
    Thread.Sleep(20);
    a.Recuperou(() => new JsonObject { ["resultado"] = "recuperado", ["resolveu"] = "reabrir" });
    a.Recuperou(); // só uma vez
    var ev = Esvaziar(l);
    string seq = string.Join(" ", ev.Select(e => e.Tipo));
    Exigir(seq == "midia_tentativa midia_video_ok midia_falha midia_tentativa midia_video_ok midia_recuperada", "sequência: " + seq);
    var falha = ev[2].Dados;
    Exigir(S(falha, "etapa") == "renderizacao" && S(falha, "motivo") == "imagem_travada" && falha["fatal"]!.GetValue<bool>() == false
        && S(falha, "resultado") == "detectado" && falha["taxa_descartes_s"]!.GetValue<double>() > 80, "campos da falha: " + falha);
    var volta = ev[5].Dados;
    Exigir(S(volta, "tentativa_falha") == a.Id && S(volta, "tentativa") == a.Id && volta["ms"]!.GetValue<long>() >= 15 && S(volta, "resolveu") == "reabrir"
        && S(volta, "decodificador") == "d3d11va", "campos da recuperação: " + volta);
});

Caso("teto-por-abertura", () =>
{
    var l = Coletar();
    CaminhoMidia.MaxComuns = 3;
    CaminhoMidia.MaxFalhas = 2;
    var midia = new CaminhoMidia.Tentativas(CaminhoMidia.Viewer);
    for (int i = 0; i < 5; i++) midia.Comecar(GatilhoMidia.Outro, () => new JsonObject()).Falhou(EtapaMidia.Renderizacao, MotivoMidia.VulkanFalhou);
    var ev = Esvaziar(l);
    Exigir(ev.Count(e => e.Tipo == CaminhoMidia.TipoTentativa) == 3 && ev.Count(e => e.Tipo == CaminhoMidia.TipoFalha) == 2, "o teto não segurou");
    Exigir(CaminhoMidia.Descartados == 5, $"descartados: {CaminhoMidia.Descartados}");
});

Caso("desligado-nao-registra", () =>
{
    CaminhoMidia.Ligar(null);
    var midia = new CaminhoMidia.Tentativas(CaminhoMidia.Host);
    midia.Comecar(GatilhoMidia.Inicio, () => throw new Exception("não devia montar nada")).Falhou(EtapaMidia.Encoder, MotivoMidia.Outro);
    Exigir(CaminhoMidia.Pendentes == 0 && CaminhoMidia.Descartados == 0, "sem destino, algo entrou na fila");
});

Caso("erro-ao-montar-nao-derruba", () =>
{
    var l = Coletar();
    var midia = new CaminhoMidia.Tentativas(CaminhoMidia.Host);
    midia.Comecar(GatilhoMidia.Inicio, () => throw new InvalidOperationException("DXGI falhou"));
    midia.Comecar(GatilhoMidia.Inicio, () => new JsonObject { ["encoder"] = "x264" });
    var ev = Esvaziar(l);
    Exigir(ev.Count == 1 && S(ev[0].Dados, "encoder") == "x264", "um evento que falha ao montar levou o seguinte junto");
});

Caso("placas", () =>
{
    var gpus = new[] { "Intel(R) UHD Graphics 630 (driver 31.0.101.2111)", "NVIDIA GeForce RTX 3060 Laptop GPU (driver 32.0.15.6094)",
                       "AMD Radeon(TM) Graphics (driver 31.0.21001.45002)", "AMD Radeon RX 6750 XT (driver 31.0.21001.45002)" };
    Exigir(ContextoMidia.LerGpu(gpus[1]) == ("NVIDIA GeForce RTX 3060 Laptop GPU", "32.0.15.6094"), "leitura do WMI");
    Exigir(ContextoMidia.PlacaDoEncoder("nvenc", gpus) == "NVIDIA GeForce RTX 3060 Laptop GPU", "NVENC num híbrido");
    Exigir(ContextoMidia.PlacaDoEncoder("amf", gpus) == "AMD Radeon RX 6750 XT", "AMF prefere a dedicada");
    Exigir(ContextoMidia.PlacaDoEncoder("qsv", gpus) == "Intel(R) UHD Graphics 630", "Quick Sync");
    Exigir(ContextoMidia.PlacaDoEncoder("x264", gpus) == null && ContextoMidia.PlacaDoEncoder("mf", gpus) == null, "CPU e Media Foundation não têm placa própria");
    var ad = ContextoMidia.Adaptador("Intel(R) UHD Graphics 630", 0x8086, gpus)!;
    Exigir(S(ad, "nome") == "Intel UHD Graphics 630" && S(ad, "fabricante") == "intel" && S(ad, "driver") == "31.0.101.2111" && ad["integrada"]!.GetValue<bool>(), "integrada");
    var rtx = ContextoMidia.Adaptador("NVIDIA GeForce RTX 3060 Laptop GPU", 0x10DE, gpus)!;
    Exigir(S(rtx, "fabricante") == "nvidia" && S(rtx, "driver") == "32.0.15.6094" && !rtx["integrada"]!.GetValue<bool>(), "dedicada");
    Exigir(ContextoMidia.Fabricante(0x1414, "Microsoft Basic Render Driver") == "microsoft" && ContextoMidia.Fabricante(0, "Parsec Virtual Display Adapter") == "outro", "fabricante");
    Exigir(ContextoMidia.Adaptador(null, 0, gpus) == null, "sem nome");
});

Caso("caminho-do-envio-neste-pc", () =>
{
    // DXGI de verdade (só leitura, sem janela); o WMI não é lido aqui: sem a lista da live, o driver fica nulo
    var montar = ContextoMidia.Envio("ddagrab", 0, IntPtr.Zero, "h264_nvenc", "gpu", (2560, 1440), (1920, 1080), 60, 8000, "1080p60", "auto", lembrado: true);
    var o = montar()!;
    Exigir(S(o, "captura") == "ddagrab" && S(o, "encoder") == "nvenc" && S(o, "codec") == "h264" && o["escala"]!.GetValue<bool>()
        && S(o, "fonte") == "2560x1440" && S(o, "resolucao") == "1920x1080" && S(o, "preset") == "1080p60" && o["lembrado"]!.GetValue<bool>(), "campos do caminho");
    foreach (var k in new[] { "adaptador", "adaptador_captura" })
        if (o[k] is JsonObject a) Exigir(a.Select(x => x.Key).OrderBy(x => x).SequenceEqual(new[] { "driver", "fabricante", "integrada", "nome" }), $"{k} com campos a mais");
    var p = ContextoMidia.Player("vulkan", "vulkan", previa: false, onde: null)()!;
    Exigir(S(p, "decodificador") == "vulkan" && S(p, "renderizador") == "vulkan" && S(p, "codec") == "h264", "caminho do player");
});

Caso("ganchos-do-envio-ligados-pelo-app", () =>
{
    // Ui/LigacaoDoNucleo.cs (ModuleInitializer) liga ao envio o que só o app tem; sem ele a live esconderia a placa da memória do caminho e a pausa
    // sairia sem texto. Confere pelo Method do delegate, sem chamar o WMI nem desenhar nada.
    static string Nome(Delegate? d) => d == null ? "nulo" : $"{d.Method.DeclaringType?.FullName}.{d.Method.Name}";
    Exigir(Nome(Streemu.Media.StreamSender.FonteDasPlacas) == "Streemu.Util.SystemInfo.Gpus", "placas: " + Nome(Streemu.Media.StreamSender.FonteDasPlacas));
    Exigir(Nome(Streemu.Media.StreamSender.PintorDaPausa) == "Streemu.Ui.ImagemDaPausa.Desenhar", "pintor da pausa: " + Nome(Streemu.Media.StreamSender.PintorDaPausa));
    Exigir(Nome(CaminhoMidia.ProvedorDoEnvio) == "Streemu.Telemetria.ContextoMidia.Envio", "caminho do envio: " + Nome(CaminhoMidia.ProvedorDoEnvio));
    // o `ola` da sala anuncia a versão do app (Program.Version, que o teste não enxerga): vazia seria a sala sem versão
    Exigir(System.Text.RegularExpressions.Regex.IsMatch(Streemu.Net.GroupRoom.VersaoDoApp, @"^\d+\.\d+\.\d+"), "versão do ola: '" + Streemu.Net.GroupRoom.VersaoDoApp + "'");
});

Caso("grava-pela-sessao-normal-e-anonima", () =>
{
    foreach (bool anonima in new[] { false, true })
    {
        var sessao = SessaoLocal.Criar("teste-midia-" + (anonima ? "anonima" : "normal"), null, naoEnviar: false, reduzida: anonima);
        ContextoMidia.Ligar((t, d) => sessao.Evento(t, d));
        var midia = new CaminhoMidia.Tentativas(CaminhoMidia.Viewer);
        midia.NovaLive();
        var t = midia.Comecar(GatilhoMidia.Inicio, CaminhoMidia.CaminhoDoPlayer("d3d11va", "d3d11", false, null));
        t.Falhou(EtapaMidia.Decodificacao, MotivoMidia.D3d11SemHardware);
        Exigir(CaminhoMidia.Descarregar(TimeSpan.FromSeconds(15)) && Gravador.Descarregar(TimeSpan.FromSeconds(5)), "não chegou ao disco");
        var linhas = File.ReadAllLines(Path.Combine(sessao.Dir, SessaoLocal.Eventos)).Select(x => JsonNode.Parse(x)!.AsObject()).ToList();
        Exigir(linhas.Select(x => S(x, "tipo")).SequenceEqual(new[] { "midia_tentativa", "midia_falha" }), "eventos gravados: " + string.Join(",", linhas.Select(x => S(x, "tipo"))));
        var f = linhas[1];
        Exigir(S(f, "sessao") == sessao.Id && S(f, "eid").Length > 0 && S(f, "lado") == "viewer" && S(f, "motivo") == "d3d11_sem_hardware" && S(f, "versao").Length > 0, "campos gravados");
        // no modo anônimo o envio passa cada evento pelo Anonimizador: nenhum campo do caminho é de identidade, então nada some
        var subido = Anonimizador.Evento(f.DeepClone().AsObject())!;
        Exigir(subido.Count == f.Count, "o anonimizador tirou campo do caminho de mídia");
        CaminhoMidia.Ligar(null);
    }
});

Caso("carga-recente-resumo", () =>
{
    long agora = 100_000;
    var c = new CargaRecente(10, () => agora);
    Exigir(c.Resumo() == null, "buffer vazio devia ficar sem carga");
    c.Registrar("gpu_3d_pct", null);
    Exigir(c.Resumo() == null, "valor nulo virou leitura");
    foreach (int v in new[] { 10, 90, 20 }) { c.Registrar("gpu_3d_pct", v); agora += 1000; }
    c.Registrar("gpu_encoder_pct", null); // sem leitura: a métrica fica fora, nunca 0
    var r = c.Resumo()!;
    var m = r["metricas"]!.AsObject();
    Exigir(r["janela_s"]!.GetValue<int>() == 10, "janela_s");
    Exigir(m["gpu_3d_pct"]!["mediana"]!.GetValue<int>() == 20 && m["gpu_3d_pct"]!["max"]!.GetValue<int>() == 90 && m["gpu_3d_pct"]!["n_amostras"]!.GetValue<int>() == 3, "mediana, máximo e n_amostras");
    Exigir(!m.ContainsKey("gpu_encoder_pct"), "métrica sem leitura apareceu");
    c.Registrar("cpu_app_nucleo_pct", 0); // 0 medido é leitura de verdade
    Exigir(c.Resumo()!["metricas"]!["cpu_app_nucleo_pct"]!["max"]!.GetValue<int>() == 0, "0 medido sumiu");
    agora += 8500; // as três primeiras leituras (a mais nova com 8,5 s + 1 s) ... a última tem 8,5 s: ainda dentro; as outras saem
    var depois = c.Resumo()!["metricas"]!["gpu_3d_pct"]!;
    Exigir(depois["n_amostras"]!.GetValue<int>() == 1 && depois["max"]!.GetValue<int>() == 20, "janela não expirou as leituras antigas");
    agora += 5000;
    Exigir(c.Resumo() == null, "tudo expirado devia ficar sem carga");
    Exigir(CargaRecente.Host.JanelaS == 10 && CargaRecente.Viewer.JanelaS == 12, "janelas do host e do viewer");
});

Caso("resumo-live-minutos-limite-e-formato", () =>
{
    long agora = 0; var utc = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
    CaminhoMidia.Lives = () => JsonNode.Parse("[{\"id\":\"abc\"}]");
    var r = new ResumoLive("host", () => agora, () => utc.AddMilliseconds(agora));
    r.Iniciar();
    foreach (int q in new[] { 60, 20, 40 }) { r.Marcar(); r.Registrar(ResumoLive.QuadrosNovos, q); r.Registrar("gpu_3d_pct", q + 10); r.Registrar(ResumoLive.Espectadores, q / 20); agora += 1000; }
    r.Marcar(); r.Registrar("gpu_encoder_pct", null); // sem leitura: não vira 0
    agora = 61_000; r.Marcar(); r.Registrar("gpu_3d_pct", 5);
    agora = (ResumoLive.MaxMinutos + 2) * 60_000L; r.Marcar(); r.Registrar("gpu_3d_pct", 99); // além de 180 min: só conta como descartado
    var e = r.Fechar()!;
    CaminhoMidia.Lives = null;
    var min = e["minutos"]!.AsArray();
    Exigir(min.Count == 2 && min[0]!["m"]!.GetValue<int>() == 0 && min[1]!["m"]!.GetValue<int>() == 1, "um item por minuto, com o índice m");
    var m0 = min[0]!.AsObject();
    Exigir(m0["s"]!.GetValue<int>() == 4 && m0["quadros_novos_min"]!.GetValue<int>() == 20 && m0["quadros_novos_mediana"]!.GetValue<int>() == 40 && m0["espectadores_max"]!.GetValue<int>() == 3, "agregação do minuto");
    Exigir(m0["metricas"]!["gpu_3d_pct"]!["mediana"]!.GetValue<int>() == 50 && m0["metricas"]!["gpu_3d_pct"]!["max"]!.GetValue<int>() == 70, "mediana e máximo da carga");
    Exigir(m0["metricas"]!["gpu_encoder_pct"] == null, "métrica sem leitura apareceu");
    Exigir(min[1]!["quadros_novos_min"] == null && min[1]!["espectadores_max"] == null, "sem leitura virou campo");
    Exigir(e["minutos_descartados"]!.GetValue<int>() == 1 && e["lado"]!.GetValue<string>() == "host" && e["lives"] is JsonArray, "descartados, lado e lives");
    Exigir(e["inicio_utc"]!.GetValue<string>() == "2026-11-20T12:00:00Z" && e["fim_utc"]!.GetValue<string>().EndsWith("Z"), "inicio_utc e fim_utc");
    Exigir(!e.ToJsonString().Contains('.'), "números não estão arredondados para inteiros");
    Exigir(r.Fechar() == null, "fechar duas vezes devia ficar sem evento");
    // viewer, por ligação: pior A-V em módulo e descartes; o que não veio na amostra fica ausente
    var v = new ResumoLive("viewer", () => agora, () => utc);
    agora = 0; v.Marcar("L1"); v.Registrar(ResumoLive.AvMs, -120, "L1"); v.Registrar(ResumoLive.AvMs, 40, "L1"); v.Registrar(ResumoLive.Descartes, null, "L1");
    v.Marcar("L2"); v.Registrar(ResumoLive.Descartes, 7, "L2");
    var v1 = v.Fechar("L1")!["minutos"]![0]!.AsObject(); var v2 = v.Fechar("L2")!["minutos"]![0]!.AsObject();
    Exigir(v1["av_pior_ms"]!.GetValue<int>() == 120 && v1["descartes"] == null && v2["descartes"]!.GetValue<int>() == 7 && v2["av_pior_ms"] == null, "viewer por ligação");
    Exigir(m0["pausa_s"] == null, "minuto sem pausa ganhou pausa_s");
});

Caso("resumo-live-pausa-de-privacidade", () =>
{
    // live de 23/11: os minutos com o jogo fora da frente saíam com mediana 0 e o painel os lia como captura parada
    long agora = 0; var utc = new DateTime(2026, 11, 23, 23, 0, 0, DateTimeKind.Utc);
    var r = new ResumoLive("host", () => agora, () => utc.AddMilliseconds(agora));
    r.Iniciar();
    for (int i = 0; i < 3; i++) { r.Marcar(); r.Registrar(ResumoLive.QuadrosNovos, 60); agora += 1000; }
    for (int i = 0; i < 2; i++) { r.MarcarPausa(); agora += 1000; } // minuto 0: 3 s de captura e 2 s em pausa
    agora = 60_000;
    for (int i = 0; i < 4; i++) { r.MarcarPausa(); agora += 1000; } // minuto 1: só pausa
    var min = r.Fechar()!["minutos"]!.AsArray();
    var m0 = min[0]!.AsObject(); var m1 = min[1]!.AsObject();
    Exigir(m0["s"]!.GetValue<int>() == 5 && m0["pausa_s"]!.GetValue<int>() == 2, "segundos e pausa_s do minuto misto");
    Exigir(m0["quadros_novos_mediana"]!.GetValue<int>() == 60 && m0["quadros_novos_min"]!.GetValue<int>() == 60, "a pausa entrou nos quadros novos");
    Exigir(m1["s"]!.GetValue<int>() == 4 && m1["pausa_s"]!.GetValue<int>() == 4 && m1["quadros_novos_mediana"] == null, "minuto só em pausa");
});

Caso("resumo-live-segundo-da-serie-de-quadros", () =>
{
    // a ligação entre SerieQuadros.Segundo e o resumo: "pausa" vira pausa_s e fica fora dos quadros novos; os outros valores seguem normais
    long agora = 0; var utc = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
    var r = new ResumoLive("host", () => agora, () => utc.AddMilliseconds(agora));
    r.Iniciar();
    var gpu = new UsoGpu.Amostra(40, 30, 10, 0, 5, 1, 20, 50);
    for (int i = 0; i < 3; i++) { SerieQuadros.SomarNoResumo(r, 60, 2, "sensor", gpu); agora += 1000; }
    for (int i = 0; i < 2; i++) { SerieQuadros.SomarNoResumo(r, 0, 2, "pausa", null); agora += 1000; }
    var m0 = r.Fechar()!["minutos"]![0]!.AsObject();
    Exigir(m0["s"]!.GetValue<int>() == 5 && m0["pausa_s"]!.GetValue<int>() == 2, "s e pausa_s do minuto");
    Exigir(m0["quadros_novos_min"]!.GetValue<int>() == 60 && m0["quadros_novos_mediana"]!.GetValue<int>() == 60, "a pausa entrou em quadros_novos_*");
    Exigir(m0["espectadores_max"]!.GetValue<int>() == 2, "espectadores_max");
    Exigir(m0["metricas"]!["gpu_3d_pct"]!["max"]!.GetValue<int>() == 40, "métrica de GPU do segundo medido");
});

Caso("falha-leva-carga-e-lives", () =>
{
    var l = Coletar();
    CargaRecente.Host.Registrar("gpu_3d_pct", 77);
    CaminhoMidia.Lives = () => JsonNode.Parse("[{\"id\":\"abc\"}]");
    var midia = new CaminhoMidia.Tentativas(CaminhoMidia.Host);
    midia.NovaLive();
    var t = midia.Comecar(GatilhoMidia.Inicio, () => new JsonObject { ["encoder"] = "nvenc" });
    t.Falhou(EtapaMidia.Encoder, MotivoMidia.SaidaAosTrancos);
    var ev = Esvaziar(l);
    CaminhoMidia.Lives = null;
    Exigir(ev.All(e => e.Dados["lives"] is JsonArray), "todo evento midia_* devia ter lives");
    var f = ev.Single(e => e.Tipo == "midia_falha").Dados;
    Exigir(f["carga"]?["metricas"]?["gpu_3d_pct"]?["max"]?.GetValue<int>() == 77, "midia_falha sem carga");
    Exigir(ev.Where(e => e.Tipo != "midia_falha").All(e => e.Dados["carga"] == null), "carga só vai na falha");
    Exigir(SessaoLocal.EventoUrgente("midia_falha") && !SessaoLocal.EventoUrgente("midia_tentativa"), "só midia_falha é urgente");
});

Caso("lives-que-lanca-nao-derruba-o-evento", () =>
{
    var l = Coletar();
    CaminhoMidia.Lives = () => throw new InvalidOperationException("sem contexto");
    var midia = new CaminhoMidia.Tentativas(CaminhoMidia.Viewer);
    midia.NovaLive();
    var t = midia.Comecar(GatilhoMidia.Inicio, () => new JsonObject());
    t.Falhou(EtapaMidia.Decodificacao, MotivoMidia.Outro);
    var ev = Esvaziar(l);
    CaminhoMidia.Lives = null;
    Exigir(ev.Count == 2 && ev.All(e => e.Dados["lives"] == null), "o evento devia sair, sem lives, quando o provedor lança");
});

// ---- o FPS da live segue a captura e quem assiste (Media/FpsDaLive.cs; campo 2026-12-08: 90 FPS, GPU 94%, captura a ~69 quadros novos/s)

Caso("fps-efetivo-regras", () =>
{
    var E = (Func<int, int?, int?, int?, int>)Streemu.Media.FpsDaLive.Efetivo;
    Exigir(E(90, 300, null, null) == 90 && E(90, 60, null, null) == 60, "só o monitor do host: como era");
    Exigir(E(90, 300, 60, null) == 60 && E(120, 300, 90, null) == 90 && E(60, 300, 90, null) == 60, "o teto da captura só baixa, nunca sobe o pedido");
    Exigir(E(90, 300, null, 60) == 60 && E(90, 300, null, 59) == 60 && E(120, 300, null, 100) == 90 && E(90, 300, null, 144) == 90, "o monitor de quem assiste, com a folga de 1 Hz");
    Exigir(E(120, 300, 90, 60) == 60 && E(90, 60, 90, 144) == 60, "vale o menor dos freios");
    Exigir(E(60, 20, null, null) == 30 && E(30, 300, null, 10) == 30, "nunca abaixo de 30 (monitor do host)");
    Exigir(E(90, 300, null, 24) == 60 && E(90, 300, null, 30) == 60 && E(120, 300, null, 50) == 60, "quem assiste a 24, 30 ou 50 Hz não derruba a live abaixo de 60");
    Exigir(E(60, 300, null, 30) == 60 && E(60, 300, null, 50) == 60 && E(60, 300, null, 24) == 60, "a taxa de quem assiste só limita live acima de 60");
    Exigir(E(90, null, null, null) == 90, "sem a taxa de ninguém, não limita");
    Exigir(Streemu.Media.FpsDaLive.MenorTaxa(new[] { 144, 60, 75 }) == 60 && Streemu.Media.FpsDaLive.MenorTaxa(new[] { 5, 5000, 0 }) == null
        && Streemu.Media.FpsDaLive.MenorTaxa(Array.Empty<int>()) == null, "menor taxa válida; fora da faixa é ignorada");
});

Caso("fps-degrau-da-captura", () =>
{
    var D = (Func<int, int, int?>)Streemu.Media.FpsDaLive.DegrauParaCaptura;
    Exigir(D(90, 69) == 60, "o caso do campo: 90 com ~69 novos/s desce para 60");
    Exigir(D(120, 100) == 90 && D(120, 70) == 60 && D(120, 40) == 60, "120 desce ao degrau que a captura sustenta, no mínimo 60");
    Exigir(D(90, 40) == 60, "mesmo sem sustentar 60, não desce sozinho de 60 para 30");
    Exigir(D(60, 20) == null && D(30, 10) == null, "60 e 30 não descem sozinhos");
});

Caso("fps-seguidor-da-captura", () =>
{
    // a série do campo: 90 pedidos, mediana ~69; só decide depois dos 15 s de abertura + 45 s válidos
    var s = new Streemu.Media.SeguidorDaCaptura();
    var rng = new Random(7);
    int? decidiu = null; int segundo = 0;
    // saída do encoder como no campo: ~21% dos segundos abaixo de 50% (0 a 57)
    for (; segundo < 200 && decidiu == null; segundo++) decidiu = s.Observar(90, 62 + rng.Next(0, 14), segundo % 5 == 2 ? rng.Next(0, 58) : 88, "sensor");
    Exigir(decidiu == 60, $"devia decidir 60, veio {decidiu}");
    Exigir(segundo == 15 + 45, $"decidiu cedo ou tarde demais: no segundo {segundo}");
    // captura que acompanha: nunca decide
    var bom = new Streemu.Media.SeguidorDaCaptura();
    Exigir(Enumerable.Range(0, 600).All(_ => bom.Observar(90, 86 + rng.Next(0, 5), 88, "sensor") == null), "captura que acompanha não muda nada");
    // 75% dos 90 (acima de 72 = 80%): não é "bem abaixo"
    var quase = new Streemu.Media.SeguidorDaCaptura();
    Exigir(Enumerable.Range(0, 600).All(_ => quase.Observar(90, 75, 10, "sensor") == null), "75 novos/s com 90 pedidos ainda não desce");
    // um carregamento curto (20 s ruins no meio de bons) não conta; "mudo", "pausa" e "sem_medida" não contam como medida
    var carga = new Streemu.Media.SeguidorDaCaptura();
    bool nunca = true;
    for (int i = 0; i < 300; i++) nunca &= carga.Observar(90, (i % 100) is >= 30 and < 50 ? 20 : 88, (i % 100) is >= 30 and < 50 ? 10 : 88, "sensor") == null;
    Exigir(nunca, "um carregamento de 20 s não derruba o FPS");
    var outras = new Streemu.Media.SeguidorDaCaptura();
    Exigir(Enumerable.Range(0, 300).All(_ => outras.Observar(90, 0, 0, "mudo") == null && outras.Observar(90, 0, 0, "pausa") == null && outras.Observar(90, -1, 0, "sem_medida") == null), "só 'sensor' é medida");
    // despejo do contador depois de um engasgo (muito acima do FPS) é ignorado
    var despejo = new Streemu.Media.SeguidorDaCaptura();
    for (int i = 0; i < 200; i++) despejo.Observar(90, 400, 0, "sensor");
    Exigir(despejo.Mediana == 0, "valor absurdo entrou na janela");
    // reabertura do vigia: a janela fica, só a abertura é ignorada de novo (senão, reabrindo a cada ~67 s, nunca decidiria)
    var reab = new Streemu.Media.SeguidorDaCaptura();
    int? r = null;
    for (int ciclo = 0; ciclo < 4 && r == null; ciclo++) { reab.Reabriu(); for (int i = 0; i < 40 && r == null; i++) r = reab.Observar(90, 66, 88, "sensor"); }
    Exigir(r == null, "sem gargalo (encoder saindo 88), a reabertura de nada não decide");
    // reabertura do vigia por encoder aos trancos / 887a0026 dentro da janela É o sinal de gargalo, mesmo com a saída "média" boa
    var reab2 = new Streemu.Media.SeguidorDaCaptura();
    int? r2 = null;
    for (int ciclo = 0; ciclo < 4 && r2 == null; ciclo++) { reab2.Reabriu(); reab2.Reabertura(); for (int i = 0; i < 40 && r2 == null; i++) r2 = reab2.Observar(90, 66, 88, "sensor"); }
    Exigir(r2 == 60, "a janela e a reabertura devem sobreviver à reabertura");
    // cutscene de 60 s a 30 quadros novos/s com o encoder saindo os 90 de sempre: conteúdo, não gargalo; não desce
    var cut = new Streemu.Media.SeguidorDaCaptura();
    Exigir(Enumerable.Range(0, 600).All(_ => cut.Observar(90, 30, 90, "sensor") == null), "cutscene/menu/loading em 30 quadros novos com o encoder em dia não pode derrubar o FPS");
    // 4 segundos ruins de saída não bastam (5 pedem), 5 bastam
    var quatro = new Streemu.Media.SeguidorDaCaptura();
    int? q = null; for (int i = 0; i < 120 && q == null; i++) q = quatro.Observar(90, 60, i is >= 30 and < 34 ? 10 : 88, "sensor");
    Exigir(q == null, "4 segundos de saída ruim não são gargalo");
    var cinco = new Streemu.Media.SeguidorDaCaptura();
    int? c5 = null; for (int i = 0; i < 120 && c5 == null; i++) c5 = cinco.Observar(90, 60, i is >= 30 and < 35 ? 10 : 88, "sensor");
    Exigir(c5 == 60, "5 segundos de saída ruim com quadros novos baixos são gargalo");
    // já em 60 ou menos: não faz nada e limpa
    var em60 = new Streemu.Media.SeguidorDaCaptura();
    Exigir(Enumerable.Range(0, 300).All(_ => em60.Observar(60, 20, 0, "sensor") == null), "60 não desce sozinho");
});

Caso("fps-seguidor-887a0026-so-com-dois", () =>
{
    // um 887a0026 isolado (troca de modo, tela cheia exclusiva, UAC) com conteúdo lento e o encoder em dia NÃO é gargalo: não desce
    var um = new Streemu.Media.SeguidorDaCaptura();
    int? r1 = null;
    for (int i = 0; i < 300 && r1 == null; i++) { if (i == 5) { um.Reabriu(); um.AcessoPerdido(); } r1 = um.Observar(90, 30, 88, "sensor"); }
    Exigir(r1 == null, "um 887a0026 isolado com conteúdo lento não pode descer o FPS");
    // dois na validade (campo: 4 em 4,5 min) com quadros novos baixos: desce
    var dois = new Streemu.Media.SeguidorDaCaptura();
    int? r2 = null;
    for (int i = 0; i < 300 && r2 == null; i++) { if (i is 5 or 40) { dois.Reabriu(); dois.AcessoPerdido(); } r2 = dois.Observar(90, 66, 88, "sensor"); }
    Exigir(r2 == 60, $"dois 887a0026 na validade com quadros novos baixos devem descer para 60, veio {r2}");
    // dois, mas o primeiro já venceu (fora da validade): conta como um só
    var vencido = new Streemu.Media.SeguidorDaCaptura();
    int? r3 = null;
    int fim = Streemu.Media.SeguidorDaCaptura.SegundosDeValidadeDaReabertura + 30;
    for (int i = 0; i < fim + 120 && r3 == null; i++) { if (i == 2 || i == fim) { vencido.Reabriu(); vencido.AcessoPerdido(); } r3 = vencido.Observar(90, 30, 88, "sensor"); }
    Exigir(r3 == null, "887a0026 vencido não soma com o novo");
    // quadros novos bons com dois 887a0026: não desce (a captura acompanha)
    var bom = new Streemu.Media.SeguidorDaCaptura();
    bool nunca = true;
    for (int i = 0; i < 200; i++) { if (i is 5 or 40) { bom.Reabriu(); bom.AcessoPerdido(); } nunca &= bom.Observar(90, 88, 88, "sensor") == null; }
    Exigir(nunca, "dois 887a0026 com a captura em dia não descem");
    // "encoder aos trancos" continua valendo com UMA reabertura
    var trancos = new Streemu.Media.SeguidorDaCaptura();
    int? r4 = null;
    for (int i = 0; i < 300 && r4 == null; i++) { if (i == 5) { trancos.Reabriu(); trancos.Reabertura(); } r4 = trancos.Observar(90, 66, 88, "sensor"); }
    Exigir(r4 == 60, "uma reabertura por encoder aos trancos segue valendo como gargalo");
    // Reiniciar esquece os dois tipos
    var zera = new Streemu.Media.SeguidorDaCaptura();
    zera.AcessoPerdido(); zera.AcessoPerdido(); zera.Reiniciar();
    int? r5 = null; for (int i = 0; i < 200 && r5 == null; i++) r5 = zera.Observar(90, 66, 88, "sensor");
    Exigir(r5 == null, "Reiniciar devia esquecer os 887a0026");
    // LimparJanela (reabertura por engasgo) esquece só os segundos: os dois 887a0026 e a reabertura já contados seguem valendo
    var limpa = new Streemu.Media.SeguidorDaCaptura();
    limpa.AcessoPerdido(); limpa.AcessoPerdido(); limpa.LimparJanela();
    int? r6 = null; for (int i = 0; i < 200 && r6 == null; i++) r6 = limpa.Observar(90, 66, 88, "sensor");
    Exigir(r6 == 60, $"LimparJanela devia preservar os 887a0026, veio {r6}");
    var limpa2 = new Streemu.Media.SeguidorDaCaptura();
    limpa2.Reabertura(); limpa2.LimparJanela();
    int? r7 = null; for (int i = 0; i < 200 && r7 == null; i++) r7 = limpa2.Observar(90, 66, 88, "sensor");
    Exigir(r7 == 60, $"LimparJanela devia preservar a reabertura, veio {r7}");
});

Caso("fps-evento-so-com-mudanca-efetiva", () =>
{
    // o evento "a live desceu" sai no fim da troca, com o FPS de depois: troca que falhou (live continua em 90) não avisa nada
    Exigir(Streemu.Media.StreamSender.AjusteDoApp(90, 90, "captura", 66, null) == null, "troca que não mudou o FPS não gera evento");
    Exigir(Streemu.Media.StreamSender.AjusteDoApp(90, 60, null, null, null) == null, "troca da pessoa (sem motivo) não é do app");
    var ok = Streemu.Media.StreamSender.AjusteDoApp(90, 60, "captura", 66, 144);
    Exigir(ok is { Antes: 90, Depois: 60, Motivo: "captura", QuadrosNovosMediana: 66, HzEspectador: 144 }, "troca efetiva leva antes, depois, motivo, mediana e hz do pedido");
    // o FPS de depois é o que a live ficou (pode ser outro que o alvo pedido): quem monta recebe o real
    var real = Streemu.Media.StreamSender.AjusteDoApp(120, 90, "espectador", null, 60);
    Exigir(real is { Antes: 120, Depois: 90, Motivo: "espectador", QuadrosNovosMediana: null }, "descida por espectador 120 para 90");
});

Caso("fps-janela-recomeca-quando-o-fps-muda", () =>
{
    using var s = new Streemu.Media.StreamSender();
    // 15 s de abertura + 20 s de segundos válidos entram na janela
    for (int i = 0; i < 35; i++) s.SeguirACaptura(120, 100, 118, "sensor");
    Exigir(s.MedianaDaJanela == 100, $"janela devia ter amostras, mediana {s.MedianaDaJanela}");
    s.FpsEfetivoMudou(90, 90);
    Exigir(s.MedianaDaJanela == 100, "FPS igual não mexe na janela");
    s.FpsEfetivoMudou(120, 90); // por exemplo, espectador de 60 Hz saiu da sala
    Exigir(s.MedianaDaJanela == 0, "FPS mudou: a janela não pode misturar amostras do FPS anterior");
    // a sessão de quadros guarda o FPS de cada trecho, e o resumo diz qual era (a rajada se mede contra o FPS do trecho)
    var fs = new Streemu.Media.FrameStats(90);
    Exigir(fs.Summary()["fps_por_trecho"] == null, "sem troca não há trechos no resumo");
    fs.MudarFps(90);
    Exigir(fs.Summary()["fps_por_trecho"] == null, "mesmo FPS não abre trecho");
    fs.MudarFps(60);
    var tr = fs.Summary()["fps_por_trecho"] as JsonArray;
    Exigir(tr is { Count: 2 } && tr[0]!["fps"]!.GetValue<int>() == 90 && tr[1]!["fps"]!.GetValue<int>() == 60, "dois trechos, 90 e 60");
});

Caso("repetidos-por-segundo-pelos-totais-do-ffmpeg", () =>
{
    var fs = new Streemu.Media.FrameStats(60); var d = new Streemu.Media.DeltaDeQuadros();
    void Linha(int quadros, int repetidos) => fs.Feed($"frame={quadros,5} fps= 60 q=20.0 size=  1000KiB time=00:00:10.00 bitrate=1000.0kbits/s dup={repetidos} drop=0 speed=1x");
    Linha(60, 0);
    Exigir(d.Tirar(fs) == null, "primeiro segundo da sessão: não há de onde contar");
    Linha(207, 145);
    Exigir(d.Tirar(fs) == (147, 145), "um segundo com repetidos");
    Exigir(d.Tirar(fs) == (0, 0), "linha atrasada: este segundo fica em 0");
    Linha(267, 145); Linha(327, 146);
    Exigir(d.Tirar(fs) == (120, 1), "as duas linhas juntas: nada some nem conta em dobro");
    fs.NewProcess(); Linha(50, 2); // a captura reabriu: o ffmpeg novo conta do zero, a sessão continua
    Exigir(d.Tirar(fs) == (50, 2), "ffmpeg novo na mesma sessão");
    var outra = new Streemu.Media.FrameStats(60);
    outra.Feed("frame=   10 fps= 60 dup=0"); Exigir(d.Tirar(outra) == null, "sessão nova recomeça, sem número negativo");
    outra.Feed("frame=   70 fps= 60 dup=5"); Exigir(d.Tirar(outra) == (60, 5), "e conta dali em diante");
});

Caso("fps-limite-do-espectador-debounce", () =>
{
    var l = new Streemu.Media.LimiteDoEspectador();
    Exigir(!l.Atualizar(0, null) && l.Vigente == null, "ninguém disse nada");
    Exigir(!l.Atualizar(1, 60) && l.Vigente == null, "descer espera estabilidade");
    Exigir(!l.Atualizar(5, 60) && l.Atualizar(6.5, 60) && l.Vigente == 60, "60 Hz vale depois de 5 s estáveis");
    Exigir(!l.Atualizar(10, 144) && !l.Atualizar(30, 144) && l.Vigente == 60, "voltar espera mais (30 s)");
    Exigir(l.Atualizar(41, 144) && l.Vigente == 144, "voltou depois de 30 s estáveis");
    // quem reconecta some e volta em segundos: não faz o FPS subir e descer
    var m = new Streemu.Media.LimiteDoEspectador();
    m.Atualizar(0, 60); m.Atualizar(6, 60);
    Exigir(m.Vigente == 60, "preparo");
    m.Atualizar(10, null); m.Atualizar(20, null); // sumiu por 10 s
    m.Atualizar(21, 60);                          // voltou com a mesma taxa
    Exigir(m.Vigente == 60 && !m.Atualizar(60, 60), "reconexão curta não muda o limite");
    // mais restritivo ainda: desce de novo rápido
    Exigir(!m.Atualizar(100, 30) && m.Atualizar(105.5, 30) && m.Vigente == 30, "um segundo monitor mais lento desce em 5 s");
    m.Zerar();
    Exigir(m.Vigente == null, "live nova zera");
});

Caso("fps-taxa-do-espectador-mensagem", () =>
{
    var nova = Streemu.Media.TaxaDoEspectador.Montar("abc123", 60);
    Exigir(S(nova, "tipo") == "taxa_espectador" && S(nova, "sessao") == "abc123" && nova["hz"]?.GetValue<int>() == 60, "montagem");
    var ida = (JsonObject)JsonNode.Parse(nova.ToJsonString())!;
    Exigir(Streemu.Media.TaxaDoEspectador.Ler(ida) == 60, "ida e volta");
    Exigir(Streemu.Media.TaxaDoEspectador.Ler((JsonObject)JsonNode.Parse("{\"tipo\":\"taxa_espectador\",\"sessao\":\"x\"}")!) == null, "mensagem sem o campo (app antigo) não limita");
    Exigir(Streemu.Media.TaxaDoEspectador.Ler((JsonObject)JsonNode.Parse("{\"hz\":\"60\"}")!) == null && Streemu.Media.TaxaDoEspectador.Ler((JsonObject)JsonNode.Parse("{\"hz\":59.94}")!) == null
        && Streemu.Media.TaxaDoEspectador.Ler((JsonObject)JsonNode.Parse("{\"hz\":0}")!) == null && Streemu.Media.TaxaDoEspectador.Ler((JsonObject)JsonNode.Parse("{\"hz\":99999}")!) == null
        && Streemu.Media.TaxaDoEspectador.Ler((JsonObject)JsonNode.Parse("{\"hz\":-60}")!) == null && Streemu.Media.TaxaDoEspectador.Ler(null) == null, "valores inválidos são ignorados");
    Exigir(Streemu.Media.TaxaDoEspectador.Ler((JsonObject)JsonNode.Parse("{\"hz\":144,\"futuro\":{\"a\":1}}")!) == 144, "campo extra de versão futura é ignorado");
});

Caso("fps-taxa-do-espectador-momento-do-envio", () =>
{
    var T = Streemu.Media.TaxaDoEspectador.Enviar;
    // LIV-418: a primeira taxa da ligação sai no primeiro tique, sem esperar o de 5 s; as renovações seguem a cada 5 s
    Exigir(Streemu.Media.TaxaDoEspectador.LerAgora(jaEnviou: false, tiqueDeRenovar: false), "primeira vez lê já");
    Exigir(!Streemu.Media.TaxaDoEspectador.LerAgora(true, false) && Streemu.Media.TaxaDoEspectador.LerAgora(true, true), "depois, só no tique de 5 s");
    Exigir(T(null, 1e9, 60), "sem envio anterior manda");
    Exigir(!T(60, 5, 60) && !T(60, 29.9, 60), "a mesma taxa não se repete em menos de 30 s");
    Exigir(T(60, 30, 60), "renova com 30 s");
    Exigir(T(60, 2, 144) && T(144, 2, 60), "mudou: manda na hora");
});

Caso("fps-captura-segue-na-descida", () =>
{
    var C = Streemu.Media.FpsDaLive.FpsDaCaptura;
    // LIV-418: 120 -> 60 pelo app mantém o ddagrab em 120 (a 60 ele entregou ~31 novos/s com o jogo a ~55-66)
    // o 4o argumento é "a troca é por causa do monitor de quem assiste"
    Exigir(C(0, 120, 60, true) == 120, "descida por espectador mantém a captura no FPS de antes");
    Exigir(C(120, 60, 60, true) == 120, "sem mudança de FPS não mexe");
    Exigir(C(0, 120, 90, true) == 120 && C(120, 90, 60, true) == 120, "descidas seguidas por espectador mantêm a captura mais alta");
    Exigir(C(0, 120, 60, false) == 0 && C(120, 90, 60, false) == 0, "descida por captura/gargalo ou outro motivo reabre no FPS novo e zera a base (a descida tem de aliviar a GPU)");
    Exigir(C(120, 60, 90, true) == 120, "subida parcial por espectador ainda abaixo da base mantém a base");
    Exigir(C(120, 60, 120, true) == 0 && C(120, 60, 144, true) == 0, "subida até ou acima da base: a captura volta a seguir o FPS");
    Exigir(C(120, 60, 90, false) == 0, "subida por outro motivo: 0");
    Exigir(C(120, 120, 60, false) == 0 && C(0, 60, 120, false) == 0, "troca da pessoa ou live nova: como sempre");
    // o seguidor com a captura acima da saída: conta no máximo o FPS efetivo e o despejo vale contra o framerate da captura
    var alta = new Streemu.Media.SeguidorDaCaptura();
    int? dec = null;
    for (int i = 0; i < 200 && dec == null; i++) dec = alta.Observar(90, 118, 88, "sensor", 120); // a captura a 120 entrega 118 novos/s: com a saída em 90 é "acompanha"
    Exigir(dec == null && alta.Mediana == 90, $"captura a 120 com saída em 90: quadros novos limitados a 90 (mediana {alta.Mediana}) e sem descida");
    var despejo2 = new Streemu.Media.SeguidorDaCaptura();
    for (int i = 0; i < 100; i++) despejo2.Observar(90, 400, 0, "sensor", 120);
    Exigir(despejo2.Mediana == 0, "despejo acima do framerate da captura continua descartado");
    var normal = new Streemu.Media.SeguidorDaCaptura();
    for (int i = 0; i < 100; i++) normal.Observar(90, 105, 88, "sensor");
    Exigir(normal.Mediana == 0, "sem captura acima da saída o descarte de fpsEfetivo+10 segue como era");
    // o grafo do ddagrab: só o de saída leva o fps; o de contagem (sensor) conta o que a tela produz
    var (p, c) = Streemu.Media.Capture.GraphDda(1, 60, 120);
    Exigir(p == "ddagrab=output_idx=1:framerate=120:draw_mouse=1:dup_frames=1,fps=60", "principal: ddagrab a 120 e fps=60 na saída: " + p);
    Exigir(c == "ddagrab=output_idx=1:framerate=120:draw_mouse=1:dup_frames=0", "contagem sem o fps: " + c);
    var (n, nc) = Streemu.Media.Capture.GraphDda(1, 60);
    Exigir(n == "ddagrab=output_idx=1:framerate=60:draw_mouse=1:dup_frames=1" && nc.EndsWith("dup_frames=0"), "sem FPS de captura o grafo é o de sempre (60 normal não muda)");
    Exigir(Streemu.Media.Capture.GraphDda(1, 60, 60).Principal == n && Streemu.Media.Capture.GraphDda(1, 90, 60).Principal.Contains("framerate=90:") , "captura menor que a saída não vale");
});

Caso("fps-opcao-segue-captura", () =>
{
    // padrão ligado, inclusive em estado salvo antigo sem o campo
    Exigir(!new Streemu.Util.AppState().FpsSegueCapturaDesligado, "padrão devia ser ligado");
    var antigo = System.Text.Json.JsonSerializer.Deserialize<Streemu.Util.AppState>("{\"OpenMyLiveOnStart\":true}")!;
    Exigir(!antigo.FpsSegueCapturaDesligado, "estado antigo sem o campo devia virar ligado");
    var desligado = System.Text.Json.JsonSerializer.Deserialize<Streemu.Util.AppState>("{\"FpsSegueCapturaDesligado\":true}")!;
    Exigir(desligado.FpsSegueCapturaDesligado, "o campo desligado devia ser lido");
    // ligada, a captura fraca fixa o teto; desligada, o FPS não muda sozinho
    using var ligado = new Streemu.Media.StreamSender();
    Exigir(ligado.FpsSegueCaptura && ligado.TetoDaCaptura == null, "padrão do sender: ligado, sem teto");
    for (int i = 0; i < 120; i++) ligado.SeguirACaptura(90, 66, i % 5 == 2 ? 20 : 88, "sensor");
    Exigir(ligado.TetoDaCaptura == 60, $"ligada devia fixar o teto em 60, veio {ligado.TetoDaCaptura}");
    using var parado = new Streemu.Media.StreamSender { FpsSegueCaptura = false };
    for (int i = 0; i < 600; i++) parado.SeguirACaptura(90, 66, i % 5 == 2 ? 20 : 88, "sensor");
    Exigir(parado.TetoDaCaptura == null, "desligada não devia mudar o FPS");
});

try { Directory.Delete(tmp, true); } catch { }
Console.WriteLine(falhas == 0 ? "caminho-midia: tudo OK" : $"caminho-midia: {falhas} falha(s)");
return falhas == 0 ? 0 : 1;

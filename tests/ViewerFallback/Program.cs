using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Streemu.Media;
using Streemu.Telemetria;
using Streemu.Util;

static class Program
{
    const string SurfaceError = "Failed to create window: Installed Vulkan doesn't implement the VK_KHR_surface extension";
    // o que o ffplay de verdade escreve quando acha o vídeo e quando o laço de exibição roda (o player na CPU daqui confirma o vídeo com isso)
    const string VideoLine = "[info]   Stream #0:0[0x100]: Video: h264 (High) ([27][0][0][0] / 0x001B), yuv420p(progressive), 1280x720 [SAR 1:1 DAR 16:9], 60 fps";
    const string StatusLine = "[info]    1.23 A-V:  0.012 fd=   0 aq=   10KB vq=  100KB sq=    0B";
    static readonly List<(string Tipo, JsonObject Dados)> Midia = new();

    static async Task<int> Main(string[] args)
    {
        // Uma cópia do apphost se passa pelo ffplay. Nenhum teste abre janela, rede ou dispositivo de áudio.
        string executable = Path.GetFileNameWithoutExtension(Environment.ProcessPath)!;
        if (executable == "mpv") return await FakeDirect3D(args);
        if (executable == "ffplay") return await FakePlayer(args);
        // Os prazos de verdade (5 s na abertura direta, 12 s na recuperação, 30 s para o Vulkan valer como funcionou, 300 ms para o aviso "Ajustando o
        // player..." e 300 ms de espera da linha get_buffer() depois da falta de memória) ficam conferidos aqui e trocados por valores curtos: o teste não
        // espera 12 s. A recuperação tem que ser maior que a abertura, senão o caso d3d11-install-late não prova nada. A segunda tentativa do Direct3D 11
        // depois do reset do driver (1,5 s de espera, até 12 s depois do reset) também é conferida e trocada: o teste espera 200 ms.
        if (Viewer.Direct3DPreparationTimeout != TimeSpan.FromSeconds(5) || Viewer.Direct3DRecoveryPreparationTimeout != TimeSpan.FromSeconds(12)
            || Viewer.VulkanWorkedAfter != TimeSpan.FromSeconds(30) || Viewer.Direct3DPreparingNoticeAfter != TimeSpan.FromMilliseconds(300)
            || Viewer.MemoryFailureKillDelay != TimeSpan.FromMilliseconds(300)
            || Viewer.Direct3DPlacaPreparationTimeout != TimeSpan.FromSeconds(2)
            || Viewer.Direct3DRetryDelay != TimeSpan.FromMilliseconds(1500) || Viewer.Direct3DRetryWindow != TimeSpan.FromSeconds(12)
            || Viewer.DropGrace != TimeSpan.FromSeconds(3) || Viewer.StatusLogEvery != TimeSpan.FromSeconds(10))
        { Console.WriteLine("FALHA player-prazos: os prazos do Viewer mudaram (5 s, 12 s, 30 s, 300 ms, 300 ms, 1,5 s, 12 s, 3 s, 10 s e 2 s)."); return 1; }
        Viewer.Direct3DPreparationTimeout = TimeSpan.FromMilliseconds(300);
        Viewer.Direct3DRecoveryPreparationTimeout = TimeSpan.FromMilliseconds(1500);
        Viewer.Direct3DPlacaPreparationTimeout = TimeSpan.FromMilliseconds(150);
        Viewer.VulkanWorkedAfter = TimeSpan.FromMilliseconds(400);
        Viewer.Direct3DPreparingNoticeAfter = TimeSpan.FromMilliseconds(100);
        Viewer.Direct3DRetryDelay = TimeSpan.FromMilliseconds(200);
        Viewer.DropGrace = TimeSpan.FromMilliseconds(400);
        if (Viewer.QuadroAposVidAutoPrazo != TimeSpan.FromSeconds(5)) { Console.WriteLine("FALHA player-prazos: o prazo do quadro depois do vid=auto mudou (5 s)."); return 1; }
        Viewer.QuadroAposVidAutoPrazo = TimeSpan.FromMilliseconds(800);
        File.Copy(Environment.ProcessPath!, Path.Combine(AppContext.BaseDirectory, "ffplay.exe"), true);
        File.Copy(Environment.ProcessPath!, Path.Combine(AppContext.BaseDirectory, "mpv.exe"), true);
        var results = new List<string>();
        int failed = 0;
        CaminhoMidia.Ligar((tipo, dados) => { lock (Midia) Midia.Add((tipo, dados)); });
        foreach (var name in new[] { "surface-zero", "surface-late", "vram-loop", "d3d11-after-vram", "d3d11-fails", "d3d11-cooldown", "d3d11-not-memory", "d3d11-resize", "d3d11-surface", "d3d11-device-lost", "d3d11-device-lost-retry", "d3d11-device-lost-twice", "d3d11-install", "d3d11-install-late", "d3d11-install-timeout", "d3d11-install-stop", "d3d11-queda-srt", "d3d11-queda-conexao", "d3d11-fim-sem-srt", "d3d11-fecha-janela", "d3d11-live-acabou", "d3d11-prefere", "d3d11-prefere-sem-mpv", "d3d11-prefere-falha", "mpv-linhas", "player-por-fps", "exit-error", "normal-close", "cpu-error", "retry-cpu-error", "network-close", "stop-early", "stop-retry", "resize", "preview", "preview-vram", "vram-get-buffer", "vram-slab", "vulkan-worked", "vulkan-no-hwaccel", "vulkan-sem-extensao", "vulkan-com-extensao", "d3d11-placa", "d3d11-placa-sem-mpv", "d3d11-placa-sem-hardware", "d3d11-placa-nao-abre", "d3d11-placa-sem-video", "d3d11-placa-caiu", "d3d11-placa-vulkan-evitado", "d3d11-placa-volta-sem-video", "d3d11-placa-volta-parada", "d3d11-placa-queda-srt", "d3d11-placa-queda-conexao", "d3d11-placa-vigia", "d3d11-placa-mpv-lento", "d3d11-placa-e-fps", "vulkan-video-then-vram", "d3d11-vulkan-queda-tardia", "preview-vulkan-queda-tardia", "vulkan-queda-no-fim", "args-antigos", "hospedado-args", "hospedado-sem-peca", "hospedado-falha", "hospedado-recuperacao", "hospedado-estado", "hospedado-nulo", "antigo-ordem", "hospedado-cascata", "hospedado-parou-no-pedido", "hospedado-vid-falha", "hospedado-vid-recusado", "hospedado-sem-quadro", "hospedado-sem-linha", "navegador-args", "navegador-funciona", "navegador-reabre", "navegador-queda", "navegador-vram", "navegador-surface", "navegador-device-lost", "navegador-cpu-error" })
        {
            if (Environment.GetEnvironmentVariable("VIEWER_CASE_FILTER") is { } filter && name != filter) continue;
            // o padrão do palco é o ffplay: os casos do mpv hospedado o pedem como a instância de teste pede (spec 056); os outros rodam sem as variáveis
            bool hospedado = name.StartsWith("hospedado", StringComparison.Ordinal);
            Environment.SetEnvironmentVariable("STREEMU_NOSTATE", hospedado ? "1" : null);
            Environment.SetEnvironmentVariable("STREEMU_TEST_PALCO_MPV", hospedado ? "1" : null);
            try { CaminhoMidia.Descarregar(TimeSpan.FromSeconds(15)); lock (Midia) Midia.Clear(); await Check(name); ConferirMidia(name); results.Add($"OK    player-{name}"); }
            catch (Exception e) { failed++; results.Add($"FALHA player-{name}: {e.Message}"); }
        }
        foreach (var line in results) Console.WriteLine(line);
        if (args.Length == 1) File.WriteAllLines(args[0], results);
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Horário de cada comando que o mpv falso recebeu, para o estouro do <see cref="Until"/>. Arquivo que só o falso escreve e só o estouro lê.</summary>
    static void Anotar(string ipc, string texto)
    {
        try { File.AppendAllText(ipc + ".horas", $"{DateTime.Now:HH:mm:ss.fff} {texto}\n"); }
        catch (IOException) { }
    }

    static string Diagnostico()
    {
        static string Ler(string? caminho)
        {
            try { return caminho != null && File.Exists(caminho) ? File.ReadAllText(caminho) : "(nada)"; }
            catch (IOException e) { return "(" + e.Message + ")"; }
        }
        var ipc = Environment.GetEnvironmentVariable("VIEWER_FAKE_IPC");
        return $"\n--- IPC com horário (agora {DateTime.Now:HH:mm:ss.fff})\n{Ler(ipc == null ? null : ipc + ".horas")}--- IPC que o teste conta\n{Ler(ipc)}--- player\n{Ler(Environment.GetEnvironmentVariable("VIEWER_FAKE_TRACE"))}--- log\n{string.Join('\n', Log.Lines.TakeLast(20))}";
    }

    static async Task ServirPipe(string nome)
    {
        var arq = Environment.GetEnvironmentVariable("VIEWER_FAKE_IPC")!;
        int falhas = int.TryParse(Environment.GetEnvironmentVariable("VIEWER_FAKE_IPC_FALHAS"), out var n) ? n : 0;
        while (true)
        {
            // um cliente que desiste antes de ser atendido faz o pipe lançar: o laço tem de seguir, senão nenhum comando depois disso é contado
            try
            {
                using var servidor = new System.IO.Pipes.NamedPipeServerStream(nome, System.IO.Pipes.PipeDirection.InOut, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
                await servidor.WaitForConnectionAsync();
                using var leitor = new StreamReader(servidor, new System.Text.UTF8Encoding(false), false, 512, leaveOpen: true);
                if (await leitor.ReadLineAsync() is not { } linha) continue;
                Anotar(arq, linha);
                try { File.AppendAllText(arq, linha + "\n"); }
                catch (Exception e) { Anotar(arq, "SERVIDOR MORREU ao gravar o comando: " + e.Message); throw; }
                // os primeiros N "vid=auto" são recusados, como um mpv que não consegue religar o vídeo
                bool recusa = falhas > 0 && linha.Contains("\"vid\",\"auto\"", StringComparison.Ordinal) && falhas-- > 0;
                // "sem-linha": o vídeo voltou (o pipe diz os FPS), mas a linha de estado não se repetiu
                bool temFps = linha.Contains("\"estimated-vf-fps\"", StringComparison.Ordinal) && Environment.GetEnvironmentVariable("VIEWER_FAKE_CASE") == "hospedado-sem-linha";
                var resposta = System.Text.Encoding.UTF8.GetBytes(recusa ? "{\"error\":\"invalid parameter\"}\n" : temFps ? "{\"data\":60.0,\"error\":\"success\"}\n" : "{\"error\":\"success\"}\n");
                try { await servidor.WriteAsync(resposta); await servidor.FlushAsync(); servidor.WaitForPipeDrain(); }
                catch (IOException) { }
            }
            catch (IOException e) { Anotar(arq, "o servidor seguiu depois de: " + e.Message); }
        }
    }

    /// <summary>A linha de argumentos exata que o "player" recebeu, um por linha (o teste do modo antigo compara byte a byte).</summary>
    static void GuardarArgs(string[] args)
    {
        if (Environment.GetEnvironmentVariable("VIEWER_FAKE_ARGS") is not { Length: > 0 } arq) return;
        File.WriteAllLines(arq + ".novo", args);
        // o teste lê enquanto o player falso grava: a troca pode colidir com a leitura, e sem repetir o falso morreria antes do rastro
        for (int i = 0; ; i++)
            try { File.Move(arq + ".novo", arq, overwrite: true); return; }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && i < 100) { Thread.Sleep(10); }
    }

    static async Task<int> FakePlayer(string[] args)
    {
        GuardarArgs(args);
        string name = Environment.GetEnvironmentVariable("VIEWER_FAKE_CASE")!;
        // a live de app pede a placa com -enable_vulkan -hwaccel vulkan ("gpu"); a de navegador só com -hwaccel d3d11va ("d3d11va")
        bool hardware = args.Contains("-hwaccel");
        File.AppendAllText(Environment.GetEnvironmentVariable("VIEWER_FAKE_TRACE")!, !hardware ? "cpu\n" : args.Contains("-enable_vulkan") ? "gpu\n" : "d3d11va\n");
        if (!hardware && name is not ("cpu-error" or "retry-cpu-error" or "navegador-cpu-error"))
        {
            Console.Error.WriteLine(VideoLine);
            Console.Error.WriteLine(StatusLine);
            await Task.Delay(20000);
            return 0;
        }
        if (name is "vulkan-worked" or "d3d11-prefere-sem-mpv" or "d3d11-prefere-falha" or "navegador-funciona" or "navegador-reabre")
        {
            // o Vulkan que funciona: confirma o vídeo e segue rodando (também a volta de uma live que preferiu o Direct3D 11 e ele não abriu)
            Console.Error.WriteLine(VideoLine);
            Console.Error.WriteLine(StatusLine);
            await Task.Delay(20000);
            return 0;
        }
        if (name is "d3d11-placa-volta-sem-video" or "d3d11-placa-volta-parada")
        {
            // a volta ao ffplay abre e não chega vídeo nenhum: rede ruim ou quem transmite parado
            Console.Error.WriteLine("[h264 @ 000001f3] [error] Device does not support the VK_KHR_video_decode_queue extension!");
            await Task.Delay(20000);
            return 0;
        }
        // as duas linhas da placa sem a extensão (também a volta ao ffplay depois que o Direct3D 11 preferido não deu certo: a placa repete o aviso)
        if (name == "vulkan-sem-extensao" || name.StartsWith("d3d11-placa"))
        {
            Console.Error.WriteLine("[h264 @ 000001f3] [error] Device does not support the VK_KHR_video_decode_queue extension!");
            Console.Error.WriteLine("[h264 @ 000001f3] [warning] Failed setup for format vulkan: hwaccel initialisation returned error.");
            Console.Error.WriteLine(VideoLine);
            Console.Error.WriteLine(StatusLine);
            await Task.Delay(20000);
            return 0;
        }
        if (name == "vulkan-com-extensao")
        {
            // a placa TEM a extensão (no nível "verbose" o ffmpeg escreve o nome dela) e o hwaccel falhou por outro motivo: pode ser passageiro
            Console.Error.WriteLine("[Vulkan @ 000001f3] [verbose] Using device extension VK_KHR_video_decode_queue");
            Console.Error.WriteLine("[h264 @ 000001f3] [warning] Failed setup for format vulkan: hwaccel initialisation returned error.");
            Console.Error.WriteLine(VideoLine);
            Console.Error.WriteLine(StatusLine);
            await Task.Delay(20000);
            return 0;
        }
        if (name == "vulkan-no-hwaccel")
        {
            // o ffplay avisa que o hwaccel não iniciou e segue sozinho decodificando na CPU: o vídeo roda, mas não é o Vulkan que funcionou
            Console.Error.WriteLine("[warning] Failed setup for format vulkan: hwaccel initialisation returned error.");
            Console.Error.WriteLine(VideoLine);
            Console.Error.WriteLine(StatusLine);
            await Task.Delay(20000);
            return 0;
        }
        if (name == "vram-get-buffer")
        {
            // a assinatura das RDNA3: a falta de memória e, logo depois, o decodificador sem conseguir quadro (a VRAM está livre)
            Console.Error.WriteLine("[error] VK_ERROR_OUT_OF_DEVICE_MEMORY");
            Console.Error.WriteLine("[h264 @ 0000020a1b2c3d40] get_buffer() failed");
            await Task.Delay(20000);
            return 0;
        }
        if (name == "vram-slab")
        {
            // VRAM cheia de verdade: o renderizador fica sem memória, sem o get_buffer do decodificador
            Console.Error.WriteLine("[error] Failed creating LUT texture");
            Console.Error.WriteLine("[error] No slab to serve request for 1048576 bytes in pool 1");
            await Task.Delay(20000);
            return 0;
        }
        if (name == "vulkan-video-then-vram")
        {
            // o que as placas AMD RDNA3 faziam: o primeiro quadro aparece e logo depois falta memória
            Console.Error.WriteLine(VideoLine);
            Console.Error.WriteLine(StatusLine);
            Console.Error.WriteLine("[error] VK_ERROR_OUT_OF_DEVICE_MEMORY");
            await Task.Delay(20000);
            return 0;
        }
        if (name.EndsWith("vulkan-queda-tardia") || name is "vulkan-queda-no-fim" or "navegador-queda")
        {
            // 2026-12-18 (iGPU Intel, live 4K30): o vídeo aparece aos ~4,5 s e o ffplay cai com 0xC0000005 sem nenhuma linha de erro. Passou dos 4 s da regra "saiu cedo".
            Console.Error.WriteLine(VideoLine);
            Console.Error.WriteLine(StatusLine);
            await Task.Delay(4300);
            // no fim da live o SRT reclama antes de o driver derrubar o ffplay no desmonte: isso é o fim do stream, não falha do Vulkan
            if (name == "vulkan-queda-no-fim") { Console.Error.WriteLine("Connection to srt://127.0.0.1 failed: I/O error"); await Task.Delay(100); }
            return unchecked((int)0xC0000005);
        }
        if (name == "normal-close") { await Task.Delay(100); return 0; }
        if (name is "stop-early" or "resize" or "hospedado-falha") { await Task.Delay(20000); return 0; }
        if (name == "network-close") { Console.Error.WriteLine("Connection to srt://127.0.0.1 failed: I/O error"); return 0; }
        if (name == "exit-error") return 1;
        if (name == "surface-late") await Task.Delay(4200);
        if (name == "d3d11-not-memory")
        {
            Console.Error.WriteLine("Failed creating an unrelated resource");
            return 0;
        }
        if (name == "d3d11-surface") { Console.Error.WriteLine(SurfaceError); return 0; }
        if (name.StartsWith("d3d11-device-lost") || name == "navegador-device-lost")
        {
            // reset do driver (LIV-140, 2026-11-23), as linhas como o ffplay escreveu: a primeira não tem "Vulkan" nem "failed"
            Console.Error.WriteLine("[h264 @ 0000015695873e40] [vk @ 0000015695822080] Unable to submit command buffer: VK_ERROR_DEVICE_LOST");
            Console.Error.WriteLine("[h264 @ 0000015695873e40] hardware accelerator failed to decode picture");
            Console.Error.WriteLine("[Vulkan Renderer @ 000001569bccd000] Failed acquiring swapchain image: VK_ERROR_DEVICE_LOST");
            await Task.Delay(20000);
            return 0;
        }
        bool vram = name is "vram-loop" or "preview-vram" or "navegador-vram" || name.StartsWith("d3d11-");
        Console.Error.WriteLine(vram ? "[error] VK_ERROR_OUT_OF_DEVICE_MEMORY" : SurfaceError);
        if (vram) await Task.Delay(20000);
        return 0;
    }

    static async Task<int> FakeDirect3D(string[] args)
    {
        // o descarte na exibição (LIV-178) fica explícito, depois do perfil de baixa latência, e nunca no decodificador ("decoder" estraga o H.264 até o próximo quadro-chave)
        if (!args.Contains("--hwdec=d3d11va") || !args.Contains("--gpu-context=d3d11") || !args.Contains("--framedrop=vo")
            || args.Any(a => a.StartsWith("--framedrop=", StringComparison.Ordinal) && a != "--framedrop=vo")
            || Array.IndexOf(args, "--framedrop=vo") < Array.IndexOf(args, "--profile=low-latency"))
            return 2;
        // LIV-178 (confirmada em 2026-11-30): o perfil liga video-latency-hacks, que faz o mpv tocar a metade da velocidade num monitor de 60 Hz; o "no" tem que
        // vir DEPOIS do perfil (a ordem decide), e só uma vez
        if (args.Count(a => a == "--video-latency-hacks=no") != 1 || args.Any(a => a.StartsWith("--video-latency-hacks=", StringComparison.Ordinal) && a != "--video-latency-hacks=no")
            || Array.IndexOf(args, "--video-latency-hacks=no") < Array.IndexOf(args, "--profile=low-latency"))
            return 2;
        // a vigia do player (imagem travada) ressincroniza o mpv por um pipe nomeado único por processo, e a linha de estado leva o fps que o mpv mede
        if (args.Count(a => a.StartsWith(@"--input-ipc-server=\\.\pipe\streemu-live-", StringComparison.Ordinal)) != 1
            || !args.Any(a => a.StartsWith("--term-status-msg=", StringComparison.Ordinal) && a.EndsWith("${=estimated-vf-fps:0}", StringComparison.Ordinal)))
            return 2;
        GuardarArgs(args);
        File.AppendAllText(Environment.GetEnvironmentVariable("VIEWER_FAKE_TRACE")!, "d3d11\n");
        string name = Environment.GetEnvironmentVariable("VIEWER_FAKE_CASE")!;
        if (QuedaD3D(name) || name.StartsWith("d3d11-placa-queda"))
        {
            // o que o mpv de verdade escreve (conferido com o mpv do app, 2026-11-27): a linha de estado de 5 campos, "nan" no avsync enquanto não há áudio e
            // "Exiting... (Quit)" ao fechar a janela ou "Exiting... (End of file)" quando a conexão acaba; o SRT do ffmpeg reclama no stderr.
            // Só o d3d11-queda-srt chega com o player atrasado (áudio menos vídeo de 2,6 s); nos outros o atraso é pequeno
            Console.WriteLine("STREEMU_D3D11 d3d11va 3440 1370 2.5109");
            Console.WriteLine("STREEMU_MPV_STATUS nan 0 0 0");
            Console.WriteLine($"STREEMU_MPV_STATUS {(name.EndsWith("queda-srt") ? "2.600" : "-0.250")} 3 1 120.000000");
            if (name.EndsWith("queda-srt") || name.EndsWith("queda-conexao"))
            {
                Console.Error.WriteLine("[ffmpeg] srt: No room to store incoming packet: offset=1234 avail=0");
                Console.Error.WriteLine("[ffmpeg] srt: SEQUENCE DISCREPANCY. BREAKING CONNECTION");
            }
            await Task.Delay(300);
            Console.WriteLine(name == "d3d11-fecha-janela" ? "Exiting... (Quit)" : "Exiting... (End of file)");
            return 0;
        }
        // d3d11-device-lost-retry: o driver ainda voltando na 1ª abertura do mpv, já de volta na 2ª; d3d11-device-lost-twice: não volta
        if (name.StartsWith("hospedado-"))
        {
            // o pipe do mpv: cada comando que chega vai para o arquivo, e o "player" repete a linha de "tocando" sem hwdec (como ao religar o vídeo)
            _ = ServirPipe(args.Single(a => a.StartsWith(@"--input-ipc-server=\\.\pipe\", StringComparison.Ordinal)).Split('\\')[^1]);
            if (name is "hospedado-vid-falha" or "hospedado-vid-recusado" or "hospedado-sem-quadro" or "hospedado-sem-linha")
            {
                Console.WriteLine("STREEMU_D3D11 d3d11va 1280 720 1.7778");
                int fps = name is "hospedado-sem-quadro" or "hospedado-sem-linha" ? 0 : 60;
                for (int i = 0; i < 200; i++) { Console.WriteLine($"STREEMU_MPV_STATUS 0.001 0 0 60 {fps}"); await Task.Delay(100); }
                return 0;
            }
            if (name is "hospedado-falha" or "hospedado-cascata") { Console.WriteLine("STREEMU_D3D11 no 1280 720 1.7778"); await Task.Delay(20000); return 0; }
            Console.WriteLine("STREEMU_D3D11 d3d11va 1280 720 1.7778");
            await Task.Delay(500);
            Console.WriteLine("STREEMU_D3D11  1280 720 1.7778");
            Console.WriteLine("STREEMU_D3D11 no 1280 720 1.7778");
            await Task.Delay(20000);
            return 0;
        }
        int abertura = LerLinhas(Environment.GetEnvironmentVariable("VIEWER_FAKE_TRACE")!).Count(l => l == "d3d11");
        if (name is "d3d11-placa-sem-video" or "d3d11-placa-volta-sem-video" or "d3d11-placa-volta-parada") return 1;
        if (name == "d3d11-placa-caiu")
        {
            Console.WriteLine("STREEMU_D3D11 d3d11va 1280 720 1.7778");
            await Task.Delay(300);
            return 1;
        }
        bool semHardware = name is "d3d11-fails" or "antigo-ordem" or "d3d11-device-lost-twice" or "d3d11-prefere-falha" or "d3d11-placa-sem-hardware" or "d3d11-placa-vulkan-evitado" || name == "d3d11-device-lost-retry" && abertura == 1;
        Console.WriteLine(semHardware ? "STREEMU_D3D11 no 1280 720 1.7778" : "STREEMU_D3D11 d3d11va 1280 720 1.7778");
        Console.WriteLine("STREEMU_MPV_STATUS -0.012 9 2");
        await Task.Delay(20000);
        return 0;
    }

    /// <summary>Os casos em que o mpv simulado mostra vídeo de 3440x1370 a 120 FPS e depois sai, de jeitos diferentes.</summary>
    static bool QuedaD3D(string name) => name is "d3d11-queda-srt" or "d3d11-queda-conexao" or "d3d11-fim-sem-srt" or "d3d11-fecha-janela" or "d3d11-live-acabou";

    /// <summary>
    /// O modo antigo (sem Hospedeiro) tem de sair byte a byte igual ao de antes do player hospedado. As listas abaixo foram fotografadas do código anterior.
    /// Só o nome do pipe do mpv (processo + contador) é normalizado.
    /// </summary>
    static async Task ConferirArgsAntigos()
    {
        const string url = "srt://127.0.0.1:12345?mode=caller&latency=80000&passphrase=somente-teste&pbkeylen=16&transtype=live&connect_timeout=10000";
        string[] Ffplay(string[] janela, string[] placa) => ["-hide_banner", "-loglevel", "level+verbose", "-window_title", "teste", "-fflags", "nobuffer", "-flags", "low_delay", "-framedrop",
            "-probesize", "3000000", "-analyzeduration", "2500000", "-sync", "audio", "-autoexit", .. janela, .. placa,
            "-f", "mpegts", "-format_whitelist", "mpegts", "-protocol_whitelist", "srt", "-codec_whitelist", "h264,opus,libopus", url];
        string[] Mpv(string geometria, string borda) => ["--no-config", "--load-scripts=no", "--load-auto-profiles=no", "--ytdl=no",
            "--access-references=no", "--autoload-files=no", "--sid=no", "--no-osc", "--drag-and-drop=no", "--profile=low-latency", "--video-sync=audio",
            "--video-latency-hacks=no", "--framedrop=vo", "--vo=gpu-next", "--gpu-api=d3d11", "--gpu-context=d3d11", "--hwdec=d3d11va", "--hwdec-software-fallback=no",
            "--demuxer=lavf", "--demuxer-lavf-format=mpegts", "--vd=h264", "--ad=opus,libopus", "--demuxer-lavf-probesize=3000000", "--demuxer-lavf-analyzeduration=2.5",
            "--stream-lavf-o=protocol_whitelist=srt", "--demuxer-lavf-o=protocol_whitelist=srt,format_whitelist=mpegts,codec_whitelist=%17%h264,opus,libopus",
            "--title=teste", geometria, borda, "--msg-color=no", "--term-osd=force", "--input-ipc-server=PIPE",
            "--term-playing-msg=STREEMU_D3D11 ${hwdec-current} ${width} ${height} ${video-params/aspect}",
            "--term-status-msg=STREEMU_MPV_STATUS ${=avsync:nan} ${=frame-drop-count:0} ${=decoder-frame-drop-count:0} ${=container-fps:0} ${=estimated-vf-fps:0}",
            "--", url];

        string mpv = Path.Combine(AppContext.BaseDirectory, "mpv.exe");
        var onde = new System.Drawing.Rectangle(10, 20, 640, 360);
        foreach (var (rotulo, hardware, direct3D, comOnde, zero, esperado) in new (string, bool, bool, bool, bool, string[])[]
        {
            ("ffplay vulkan", true, false, false, false, Ffplay(["-x", "1280", "-y", "720"], ["-enable_vulkan", "-hwaccel", "vulkan"])),
            ("ffplay cpu sem borda", false, false, true, false, Ffplay(["-x", "640", "-y", "360", "-left", "10", "-top", "20", "-noborder"], [])),
            ("mpv", true, true, false, false, Mpv("--geometry=1280x720", "--border")),
            ("mpv sem borda", true, true, true, false, Mpv("--geometry=640x360", "--no-border")),
        })
        {
            string trace = Path.GetTempFileName(), arqArgs = Path.GetTempFileName();
            Environment.SetEnvironmentVariable("VIEWER_FAKE_CASE", direct3D ? "d3d11-resize" : "stop-early");
            Environment.SetEnvironmentVariable("VIEWER_FAKE_TRACE", trace);
            Environment.SetEnvironmentVariable("VIEWER_FAKE_ARGS", arqArgs);
            var viewer = new Viewer
            {
                UseHardware = hardware, AvoidVulkan = direct3D, Borderless = comOnde, OpenAt = comOnde ? onde : null,
                PrepareDirect3D = direct3D ? () => Task.FromResult<string?>(mpv) : null,
            };
            try
            {
                viewer.Start(12345, "somente-teste", 80, "teste");
                await Until(() => ReadTrace(arqArgs).Length > 0 && ReadTrace(trace).Length > 0);
                var veio = File.ReadAllLines(arqArgs).Select(a => System.Text.RegularExpressions.Regex.Replace(a, @"^--input-ipc-server=\\\\\.\\pipe\\streemu-live-\d+-\d+$", "--input-ipc-server=PIPE")).ToArray();
                Require(veio.SequenceEqual(esperado), $"{rotulo}: argumentos mudaram.\nveio:     {string.Join(' ', veio)}\nesperado: {string.Join(' ', esperado)}");
            }
            finally
            {
                viewer.Stop();
                Environment.SetEnvironmentVariable("VIEWER_FAKE_ARGS", null);
                await Until(() => !viewer.Running);
                File.Delete(trace); File.Delete(arqArgs);
            }
        }
    }

    /// <summary>
    /// Live de quem transmite pelo navegador (<see cref="Viewer.DeNavegador"/>): o ffplay decodifica pelo d3d11va e, se falhar, vai direto para a CPU. Mesmo com tudo que numa live de app
    /// levaria ao mpv ligado (Vulkan evitado, acima de 60 FPS, preferência de teste do palco): nunca prepara o mpv, nunca avisa falha nem sucesso do Vulkan, nem rejeita o Direct3D 11.
    /// </summary>
    static async Task ConferirNavegador(string name)
    {
        var f = PrepararFalso(name);
        string mpv = Path.Combine(AppContext.BaseDirectory, "mpv.exe");
        int preparos = 0, falhas = 0, funcionou = 0, rejeitado = 0, reinicios = 0, saidas = 0;
        Viewer Novo(bool placa, bool evitarVulkan = false)
        {
            var v = new Viewer
            {
                UseHardware = placa, DeNavegador = true, AvoidVulkan = evitarVulkan, PreferDirect3D = true, PlacaSemDecodificacaoVulkan = true,
                PrepareDirect3D = () => { Interlocked.Increment(ref preparos); return Task.FromResult<string?>(mpv); },
            };
            v.VulkanFailed += (_, _) => Interlocked.Increment(ref falhas);
            v.VulkanWorked += () => Interlocked.Increment(ref funcionou);
            v.Direct3DRejected += () => Interlocked.Increment(ref rejeitado);
            v.Restarting += () => Interlocked.Increment(ref reinicios);
            v.Exited += () => Interlocked.Increment(ref saidas);
            return v;
        }
        const string url = "srt://127.0.0.1:12345?mode=caller&latency=80000&passphrase=somente-teste&pbkeylen=16&transtype=live&connect_timeout=10000";
        Environment.SetEnvironmentVariable("STREEMU_NOSTATE", "1");
        Environment.SetEnvironmentVariable("STREEMU_TEST_PALCO_MPV", "1");
        var viewer = Novo(placa: true);
        try
        {
            if (name == "navegador-args")
            {
                // o ffplay desenha pelo Vulkan também com o d3d11va: onde o Vulkan é evitado, a live de navegador abre na CPU
                foreach (var (placa, evitar, hw) in new (bool, bool, string[])[] { (true, false, ["-hwaccel", "d3d11va", "-hwaccel_flags", "+allow_profile_mismatch"]), (false, false, []), (true, true, []) })
                {
                    await Until(() => !viewer.Running);
                    File.WriteAllText(f.Trace, ""); File.WriteAllText(f.Args, "");
                    viewer = Novo(placa, evitar);
                    viewer.Hospedeiro = () => new IntPtr(0x1234); // o palco da casca: o ffplay segue em janela própria, sem mpv
                    viewer.Start(12345, "somente-teste", 80, "teste");
                    await Until(() => ReadTrace(f.Args).Length > 0 && ReadTrace(f.Trace).Length > 0);
                    string[] esperado = ["-hide_banner", "-loglevel", "level+verbose", "-window_title", "teste", "-fflags", "nobuffer", "-flags", "low_delay", "-framedrop",
                        "-probesize", "3000000", "-analyzeduration", "2500000", "-sync", "audio", "-autoexit", "-x", "1280", "-y", "720", .. hw,
                        "-f", "mpegts", "-format_whitelist", "mpegts", "-protocol_whitelist", "srt", "-codec_whitelist", "h264,opus,libopus", url];
                    var veio = LerLinhas(f.Args);
                    Require(veio.SequenceEqual(esperado), $"argumentos do navegador (placa {placa}, evitar {evitar}):\nveio:     {string.Join(' ', veio)}\nesperado: {string.Join(' ', esperado)}");
                    Require(!viewer.Hospedado && viewer.Decoder == (placa && !evitar ? "d3d11va" : "cpu"), $"Player errado: {viewer.Decoder}.");
                    viewer.Stop();
                }
                Require(preparos == 0, "A live de navegador pediu o mpv.");
                // o mesmo pedido numa live de app continua indo para o mpv (a marca é a única diferença)
                await Until(() => !viewer.Running);
                File.WriteAllText(f.Trace, "");
                Environment.SetEnvironmentVariable("VIEWER_FAKE_CASE", "d3d11-resize");
                viewer = new Viewer { UseHardware = true, PreferDirect3D = true, PrepareDirect3D = () => Task.FromResult<string?>(mpv) };
                viewer.Start(12345, "somente-teste", 80, "teste");
                await Until(() => ReadTrace(f.Trace) == "d3d11");
                return;
            }
            viewer.Start(12345, "somente-teste", 80, "teste");
            if (name is "navegador-funciona" or "navegador-reabre")
            {
                await Until(() => viewer.VideoSize != null);
                await Task.Delay(900); // passa do VulkanWorkedAfter do teste (400 ms)
                Require(viewer.Running && viewer.UsingHardware && viewer.Decoder == "d3d11va" && ReadTrace(f.Trace) == "d3d11va", "Não ficou no d3d11va: " + ReadTrace(f.Trace));
                if (name == "navegador-reabre")
                {
                    viewer.Reopen(new Rectangle(0, 0, 640, 360));
                    await Until(() => ReadTrace(f.Trace) == "d3d11va,d3d11va" && !viewer.Reopening);
                    Require(viewer.UsingHardware && reinicios == 1 && saidas == 0, "Reabrir trocou a decodificação ou encerrou a live.");
                }
            }
            else
            {
                // falha explícita, queda ou CPU: uma volta para a CPU, sem mpv e sem repetir
                await Until(() => ReadTrace(f.Trace) == "d3d11va,cpu" && (name != "navegador-cpu-error" || Volatile.Read(ref saidas) == 1));
                await Task.Delay(700);
                Require(ReadTrace(f.Trace) == "d3d11va,cpu", "Caminho errado: " + ReadTrace(f.Trace));
                Require(reinicios == 1 && saidas == (name == "navegador-cpu-error" ? 1 : 0), $"Avisos errados: {reinicios} reinícios, {saidas} saídas.");
                Require(viewer.FellBackToCpu != null && !viewer.UsingHardware && viewer.Running == (name != "navegador-cpu-error"), "Não terminou na CPU.");
            }
            Require(preparos == 0 && falhas == 0 && funcionou == 0 && rejeitado == 0,
                $"A live de navegador mexeu no resto: preparos {preparos}, VulkanFailed {falhas}, VulkanWorked {funcionou}, Direct3DRejected {rejeitado}.");
        }
        finally
        {
            await EsperarMidia(name);
            await FecharFalso(viewer, f);
            Environment.SetEnvironmentVariable("STREEMU_NOSTATE", null);
            Environment.SetEnvironmentVariable("STREEMU_TEST_PALCO_MPV", null);
        }
    }

    /// <summary>
    /// O player hospedado (<see cref="Viewer.Hospedeiro"/>): a decisão hospedado/seguido, o <c>--wid</c> em toda abertura, o estado da peça pelo pipe e o descarte da abertura.
    /// O mpv é o falso deste teste (nada de janela); o mesmo caminho com o mpv de verdade fica em tests/PalcoPlayer.
    /// </summary>
    static async Task ConferirHospedado(string name)
    {
        string trace = Path.GetTempFileName(), arqArgs = Path.GetTempFileName(), arqIpc = Path.GetTempFileName();
        Environment.SetEnvironmentVariable("VIEWER_FAKE_CASE", name is "hospedado-args" or "hospedado-estado" ? "hospedado-ok" : name == "hospedado-falha" ? "hospedado-falha" : "d3d11-resize");
        Environment.SetEnvironmentVariable("VIEWER_FAKE_TRACE", trace);
        Environment.SetEnvironmentVariable("VIEWER_FAKE_ARGS", arqArgs);
        Environment.SetEnvironmentVariable("VIEWER_FAKE_IPC", arqIpc);
        Log.Lines.Clear();
        string mpv = Path.Combine(AppContext.BaseDirectory, "mpv.exe");
        string[] Args() { try { return File.Exists(arqArgs) ? LerLinhas(arqArgs) : []; } catch (IOException) { return []; } } // o falso pode estar gravando
        // os comandos têm vírgulas: lê por linha (não como o trace)
        string[] Comandos() { try { return LerLinhas(arqIpc); } catch (IOException) { return []; } }
        int Vezes(string trecho) => Comandos().Count(l => l.Contains(trecho, StringComparison.Ordinal));
        IntPtr peca = name == "hospedado-sem-peca" ? IntPtr.Zero : new IntPtr(0x1234);
        int preparos = 0;
        var viewer = new Viewer
        {
            UseHardware = true,
            // na recuperação o primeiro preparo falha (cai no ffplay, que estoura a memória de vídeo) e o segundo entrega o mpv
            PrepareDirect3D = () => Task.FromResult<string?>(name == "hospedado-recuperacao" && Interlocked.Increment(ref preparos) == 1 ? null : mpv),
        };
        viewer.Hospedeiro = () => peca;
        try
        {
            if (name == "hospedado-recuperacao") Environment.SetEnvironmentVariable("VIEWER_FAKE_CASE", "d3d11-after-vram");
            viewer.Start(12345, "somente-teste", 80, "teste");
            if (name == "hospedado-recuperacao")
            {
                await Until(() => ReadTrace(trace) == "gpu,d3d11" && viewer.Hospedado);
                Require(Args().Contains("--wid=4660") && viewer.Window.Peca == peca, "A recuperação pelo Direct3D 11 não levou o --wid: " + string.Join(' ', Args()));
                return;
            }
            if (name == "hospedado-falha")
            {
                await Until(() => ReadTrace(trace) == "d3d11,gpu");
                await Until(() => Args().Contains("-enable_vulkan"));
                Require(!viewer.Hospedado && viewer.Window.Peca == IntPtr.Zero, "Caiu para o ffplay e seguiu hospedado.");
                Require(!Args().Any(a => a.StartsWith("--wid", StringComparison.Ordinal)), "O ffplay levou --wid.");
                return;
            }
            if (name == "hospedado-sem-peca")
            {
                await Until(() => Args().Length > 0 && ReadTrace(trace) == "d3d11");
                Require(!viewer.Hospedado && !Args().Any(a => a.StartsWith("--wid", StringComparison.Ordinal) || a.StartsWith("--force-window", StringComparison.Ordinal)),
                    "Sem peça o mpv devia abrir como antes: " + string.Join(' ', Args()));
                Require(Log.Lines.Any(l => l.Contains("não há lugar dentro da janela")), "Abrir fora da peça tem de ficar no log.");
                // HWND que já não existe e hospedeiro que lança: mesma coisa, sem travar
                foreach (var ruim in new Func<IntPtr>[] { () => new IntPtr(0xDEAD), () => throw new InvalidOperationException("x") })
                {
                    viewer.Stop();
                    await Until(() => !viewer.Running);
                    File.WriteAllText(arqArgs, ""); Log.Lines.Clear();
                    // um Viewer por hospedeiro, como o app (um por live): no mesmo, o Start que vem logo depois do Stop desfaz a marca de parado antes de a saída do mpv morto ser lida,
                    // e ela virava uma falha da tentativa anterior no meio deste caso (intermitente)
                    viewer = new Viewer { UseHardware = true, PrepareDirect3D = viewer.PrepareDirect3D, Hospedeiro = ruim };
                    viewer.Start(12345, "somente-teste", 80, "teste");
                    await Until(() => Args().Length > 0);
                    Require(!viewer.Hospedado && !Args().Any(a => a.StartsWith("--wid", StringComparison.Ordinal)), "Peça inválida levou --wid.");
                    Require(Log.Lines.Any(l => l.Contains("não há lugar dentro da janela")), "Peça inválida sem aviso no log.");
                }
                return;
            }
            await Until(() => viewer.VideoSize != null && Args().Length > 0);
            Require(viewer.Hospedado && viewer.Window.Peca == peca, "Devia estar hospedado.");
            foreach (var a in new[] { "--wid=4660", "--force-window=yes", "--input-default-bindings=no", "--input-vo-keyboard=no", "--input-cursor=no" })
                Require(Args().Contains(a), $"Falta {a} no modo hospedado: {string.Join(' ', Args())}");
            Require(Array.IndexOf(Args(), "--wid=4660") < Array.IndexOf(Args(), "--"), "O --wid ficou depois do fim das opções.");
            if (name == "hospedado-args")
            {
                // reabrir: a peça nova é lida de novo, o mesmo vale na reabertura da vigia e na do conserto (todas passam pelo Reopen)
                peca = new IntPtr(0x5678);
                viewer.Reopen(null);
                await Until(() => ReadTrace(trace) == "d3d11,d3d11" && Args().Contains("--wid=22136"));
                await Until(() => viewer.Hospedado && viewer.Window.Peca == peca);
                await Task.Delay(1000); // as linhas "tocando" repetidas (sem hwdec e com "no") não podem derrubar o player hospedado
                Require(viewer.Running && viewer.Hospedado && ReadTrace(trace) == "d3d11,d3d11", "Uma linha de 'tocando' repetida derrubou o player.");
                // o descarte da abertura (#597): uma vez por processo, ~3 s depois do primeiro quadro
                await Until(() => Vezes("drop-buffers") >= 1);
                await Task.Delay(1000);
                Require(Vezes("drop-buffers") == 1, $"O descarte da abertura saiu {Vezes("drop-buffers")} vezes.");
                return;
            }
            // hospedado-estado
            viewer.ForaDeVista(true); viewer.ForaDeVista(true);
            viewer.PecaPequena(true); viewer.PecaPequena(true);
            await Until(() => Vezes("\"vid\",\"no\"") == 1 && Vezes("\"scale\",\"bilinear\"") == 1 && Vezes("\"dscale\",\"bilinear\"") == 1);
            Require(!viewer.ReabrirPelaVigia(), "Fora de vista a vigia não pode reabrir o player.");
            viewer.ForaDeVista(false);
            await Until(() => Vezes("\"vid\",\"auto\"") == 1);
            viewer.ForaDeVista(true);
            await Until(() => Vezes("\"vid\",\"no\"") == 2);
            // reabrir: o processo novo começa do zero, e o estado desejado é mandado de novo, uma vez
            viewer.Reopen(null);
            await Until(() => ReadTrace(trace) == "d3d11,d3d11" && Vezes("\"vid\",\"no\"") == 3 && Vezes("\"scale\",\"bilinear\"") == 2);
            viewer.PecaPequena(false);
            await Until(() => Vezes($"\"scale\",\"{Viewer.EscalaPadrao}\"") == 1 && Vezes($"\"dscale\",\"{Viewer.ReducaoPadrao}\"") == 1);
            await Task.Delay(300);
            Require(Vezes("\"vid\",\"no\"") == 3 && Vezes("\"vid\",\"auto\"") == 1 && Vezes("\"scale\",\"bilinear\"") == 2, "Comando repetido sem mudança: " + string.Join(" | ", Comandos()));
        }
        finally
        {
            viewer.Stop();
            await Until(() => !viewer.Running);
            Environment.SetEnvironmentVariable("VIEWER_FAKE_ARGS", null);
            Environment.SetEnvironmentVariable("VIEWER_FAKE_IPC", null);
            try { File.Delete(trace); File.Delete(arqArgs); File.Delete(arqIpc); } catch (IOException) { }
        }
    }

    static (string Trace, string Args, string Ipc) PrepararFalso(string caso, int falhasIpc = 0)
    {
        string trace = Path.GetTempFileName(), args = Path.GetTempFileName(), ipc = Path.GetTempFileName();
        Environment.SetEnvironmentVariable("VIEWER_FAKE_CASE", caso);
        Environment.SetEnvironmentVariable("VIEWER_FAKE_TRACE", trace);
        Environment.SetEnvironmentVariable("VIEWER_FAKE_ARGS", args);
        Environment.SetEnvironmentVariable("VIEWER_FAKE_IPC", ipc);
        Environment.SetEnvironmentVariable("VIEWER_FAKE_IPC_FALHAS", falhasIpc.ToString());
        Log.Lines.Clear();
        return (trace, args, ipc);
    }

    static async Task FecharFalso(Viewer viewer, (string Trace, string Args, string Ipc) f)
    {
        viewer.Stop();
        await Until(() => !viewer.Running);
        foreach (var v in new[] { "VIEWER_FAKE_ARGS", "VIEWER_FAKE_IPC", "VIEWER_FAKE_IPC_FALHAS" }) Environment.SetEnvironmentVariable(v, null);
        try { File.Delete(f.Trace); File.Delete(f.Args); File.Delete(f.Ipc); } catch (IOException) { }
    }

    /// <summary>Direct3D falha, o Vulkan falha, o Direct3D falha de novo e sobra a CPU: a mesma ordem de chamadas no modo antigo e no hospedado (que só acrescenta os avisos de hospedagem).</summary>
    static async Task ConferirCascata(string name)
    {
        bool hospedado = name == "hospedado-cascata";
        var f = PrepararFalso(name);
        var ordem = new List<string>();
        var hospedagem = new List<bool>();
        void Anotar(string s) { lock (ordem) ordem.Add(s); }
        string mpv = Path.Combine(AppContext.BaseDirectory, "mpv.exe");
        var viewer = new Viewer
        {
            UseHardware = true, PreferDirect3D = true,
            PrepareDirect3D = () => { Anotar("preparar"); return Task.FromResult<string?>(mpv); },
        };
        if (hospedado) viewer.Hospedeiro = () => new IntPtr(0x1234);
        viewer.HospedagemMudou += () => { lock (hospedagem) hospedagem.Add(viewer.Hospedado); };
        viewer.JanelaPropriaApareceu += () => Anotar("janela-propria");
        viewer.Direct3DRejected += () => Anotar("direct3d-rejeitado");
        viewer.VulkanFailed += (_, _) => Anotar("vulkan-falhou");
        viewer.Restarting += () => Anotar("reiniciando");
        viewer.Exited += () => Anotar("saiu");
        try
        {
            viewer.Start(12345, "somente-teste", 80, "teste");
            await Until(() => ReadTrace(f.Trace) == "d3d11,gpu,d3d11,cpu");
            await Task.Delay(500); // a CPU fica rodando
            Require(ReadTrace(f.Trace) == "d3d11,gpu,d3d11,cpu", "caminho errado: " + ReadTrace(f.Trace));
            string veio;
            lock (ordem) veio = string.Join(",", ordem);
            Require(veio == "preparar,direct3d-rejeitado,reiniciando,vulkan-falhou,preparar,reiniciando,direct3d-rejeitado,reiniciando" + (hospedado ? ",janela-propria" : ""), "ordem das chamadas: " + veio);
            string avisos;
            lock (hospedagem) avisos = string.Join(",", hospedagem);
            Require(avisos == (hospedado ? "True,False,True,False" : ""), "avisos de hospedagem: " + avisos);
            Require(!viewer.Hospedado, "acabou na CPU e seguiu hospedado");
        }
        finally { await FecharFalso(viewer, f); }
    }

    static async Task ConferirAntigoSemDescarte()
    {
        var f = PrepararFalso("hospedado-ok");
        int avisos = 0;
        string mpv = Path.Combine(AppContext.BaseDirectory, "mpv.exe");
        var viewer = new Viewer { UseHardware = true, AvoidVulkan = true, PrepareDirect3D = () => Task.FromResult<string?>(mpv) };
        viewer.HospedagemMudou += () => avisos++;
        viewer.JanelaPropriaApareceu += () => avisos++;
        try
        {
            viewer.Start(12345, "somente-teste", 80, "teste");
            await Until(() => viewer.VideoSize != null);
            await Task.Delay(Viewer.DescarteDaAberturaMs + 1500);
            Require(!LerLinhas(f.Ipc).Any(l => l.Contains("drop-buffers")), "o modo antigo mandou drop-buffers");
            Require(avisos == 0 && !viewer.Hospedado, "o modo antigo avisou hospedagem");
        }
        finally { await FecharFalso(viewer, f); }
    }

    static async Task ConferirParouNoPedido()
    {
        var f = PrepararFalso("hospedado-ok");
        int avisos = 0, pedidos = 0;
        string mpv = Path.Combine(AppContext.BaseDirectory, "mpv.exe");
        var viewer = new Viewer { UseHardware = true, PrepareDirect3D = () => Task.FromResult<string?>(mpv) };
        viewer.Hospedeiro = () => { pedidos++; viewer.Stop(); return new IntPtr(0x1234); };
        viewer.HospedagemMudou += () => avisos++;
        try
        {
            viewer.Start(12345, "somente-teste", 80, "teste");
            await Task.Delay(700);
            Require(pedidos == 1 && !viewer.Running && !viewer.Hospedado && avisos == 0 && ReadTrace(f.Trace) == "",
                $"a live fechada durante o pedido da peça abriu player: pedidos {pedidos}, avisos {avisos}, rastro {ReadTrace(f.Trace)}");
        }
        finally { await FecharFalso(viewer, f); }
    }

    /// <summary>O vid=auto que não vale: recusado ele é repetido; aceito sem quadro, ou recusado sempre, o player reabre. Fora de vista de novo, não.</summary>
    static async Task ConferirVidAuto(string name)
    {
        var f = PrepararFalso(name, name == "hospedado-vid-falha" ? 2 : name == "hospedado-vid-recusado" ? 5 : 0);
        string mpv = Path.Combine(AppContext.BaseDirectory, "mpv.exe");
        var viewer = new Viewer { UseHardware = true, PrepareDirect3D = () => Task.FromResult<string?>(mpv) };
        viewer.Hospedeiro = () => new IntPtr(0x1234);
        int Vezes() { try { return LerLinhas(f.Ipc).Count(l => l.Contains("\"vid\",\"auto\"")); } catch (IOException) { return 0; } }
        try
        {
            viewer.Start(12345, "somente-teste", 80, "teste");
            await Until(() => viewer.VideoSize != null);
            viewer.ForaDeVista(true);
            await Until(() => LerLinhas(f.Ipc).Any(l => l.Contains("\"vid\",\"no\"")));
            await Task.Delay(300);
            if (name == "hospedado-sem-quadro")
            {
                viewer.ForaDeVista(false);
                await Until(() => Vezes() == 1);
                viewer.ForaDeVista(true); // escondeu de novo antes do prazo: não reabre
                await Task.Delay(1500);
                Require(ReadTrace(f.Trace) == "d3d11", "reabriu um player que está fora de vista: " + ReadTrace(f.Trace));
            }
            viewer.ForaDeVista(false);
            if (name == "hospedado-vid-falha")
            {
                await Until(() => Vezes() == 3);
                await Task.Delay(1500);
                Require(Vezes() == 3 && ReadTrace(f.Trace) == "d3d11", $"depois de religar: {Vezes()} tentativas, rastro {ReadTrace(f.Trace)}");
                return;
            }
            if (name == "hospedado-sem-linha")
            {
                await Until(() => LerLinhas(f.Ipc).Any(l => l.Contains("\"estimated-vf-fps\"")));
                await Task.Delay(1500);
                Require(ReadTrace(f.Trace) == "d3d11", "reabriu um player com o vídeo de volta: " + ReadTrace(f.Trace));
                return;
            }
            await Until(() => ReadTrace(f.Trace) == "d3d11,d3d11");
            Require(Log.Lines.Any(l => l.Contains("vou reabrir o player")), "reabriu sem dizer o motivo no log");
            if (name == "hospedado-vid-recusado") Require(Vezes() == 5, "tentativas do vid=auto: " + Vezes());
            await Task.Delay(1500);
            Require(ReadTrace(f.Trace) == "d3d11,d3d11", "reabriu em laço: " + ReadTrace(f.Trace));
        }
        finally { await FecharFalso(viewer, f); }
    }

    static async Task Check(string name)
    {
        if (name == "mpv-linhas") { ConferirLinhasMpv(); return; }
        if (name == "args-antigos") { await ConferirArgsAntigos(); return; }
        if (name.StartsWith("navegador-")) { await ConferirNavegador(name); return; }
        if (name is "antigo-ordem" or "hospedado-cascata") { await ConferirCascata(name); return; }
        if (name == "hospedado-nulo") { await ConferirAntigoSemDescarte(); return; }
        if (name == "hospedado-parou-no-pedido") { await ConferirParouNoPedido(); return; }
        if (name is "hospedado-vid-falha" or "hospedado-vid-recusado" or "hospedado-sem-quadro" or "hospedado-sem-linha") { await ConferirVidAuto(name); return; }
        if (name.StartsWith("hospedado-")) { await ConferirHospedado(name); return; }
        if (name == "player-por-fps") { ConferirPlayerPorFps(); return; }
        string trace = Path.GetTempFileName();
        Environment.SetEnvironmentVariable("VIEWER_FAKE_CASE", name);
        Environment.SetEnvironmentVariable("VIEWER_FAKE_TRACE", trace);
        Log.Lines.Clear();
        bool direct3D = name.StartsWith("d3d11-");
        string mpv = Path.Combine(AppContext.BaseDirectory, "mpv.exe");
        var installation = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int preparations = 0;
        var viewer = new Viewer
        {
            UseHardware = name != "cpu-error",
            AvoidVulkan = name is "d3d11-cooldown" or "d3d11-placa-vulkan-evitado" || QuedaD3D(name),
            PlacaSemDecodificacaoVulkan = name.StartsWith("d3d11-placa"),
            // live acima de 60 FPS: o Direct3D 11 é só preferido, e a volta é o ffplay com Vulkan (não a CPU)
            PreferDirect3D = name.StartsWith("d3d11-prefere") || name == "d3d11-placa-e-fps",
            PrepareDirect3D = direct3D ? () =>
            {
                Interlocked.Increment(ref preparations);
                // mpv que demora: mais que o prazo curto da placa e menos que o de sempre
                if (name is "d3d11-placa-mpv-lento" or "d3d11-placa-e-fps") return Task.Delay(800).ContinueWith(_ => (string?)mpv, TaskScheduler.Default);
                // "nao-abre": o executável some entre o preparo e a abertura, e o Windows não inicia o processo
                return name.StartsWith("d3d11-install") ? installation.Task
                    : Task.FromResult<string?>(name is "d3d11-prefere-sem-mpv" or "d3d11-placa-sem-mpv" ? null : name == "d3d11-placa-nao-abre" ? mpv + ".nao-existe" : mpv);
            } : null,
        };
        int vulkanFailures = 0, rejected = 0, worked = 0;
        var motivos = new List<MotivoMidia>();
        var decodificacoes = new List<bool>();
        var preparando = new List<bool>();
        viewer.VulkanFailed += (motivo, decodificacao) => { lock (motivos) { motivos.Add(motivo); decodificacoes.Add(decodificacao); } Interlocked.Increment(ref vulkanFailures); };
        viewer.PreparingDirect3D += ligado => { lock (preparando) preparando.Add(ligado); };
        viewer.VulkanWorked += () => Interlocked.Increment(ref worked);
        int naoDecodifica = 0;
        var preferidoFalhou = new List<bool>();
        viewer.VulkanNaoDecodifica += () => Interlocked.Increment(ref naoDecodifica);
        viewer.Direct3DPreferidoFalhou += definitiva => { lock (preferidoFalhou) preferidoFalhou.Add(definitiva); };
        string Preferido() { lock (preferidoFalhou) return string.Join(",", preferidoFalhou); }
        viewer.Direct3DRejected += () => Interlocked.Increment(ref rejected);
        int restarts = 0, exits = 0;
        using var exited = new ManualResetEventSlim();
        viewer.Restarting += () =>
        {
            Interlocked.Increment(ref restarts);
            if (name == "stop-retry") viewer.Stop();
        };
        viewer.Exited += () => { Interlocked.Increment(ref exits); exited.Set(); };
        // a queda tardia passa dos 4 s; com os 400 ms dos testes o Vulkan já valeria como "funcionou" antes dela (no app são 30 s)
        var workedAfter = Viewer.VulkanWorkedAfter;
        var prazoDeSempre = Viewer.Direct3DPreparationTimeout;
        if (name is "d3d11-placa-mpv-lento" or "d3d11-placa-e-fps") Viewer.Direct3DPreparationTimeout = TimeSpan.FromSeconds(3);
        // o desistir da vigia é entregue direto (as amostras que a levariam até lá passam de 30 s; a regra dela é do tests/VigiaDoPlayer)
        var desistiu = new DecisaoDaVigia(AcaoDaVigia.Desistiu, false, 30_000, null, 80, 30, 69, 90, 60, null, "descartes", null, 2);
        if (name.EndsWith("vulkan-queda-tardia") || name == "vulkan-queda-no-fim") Viewer.VulkanWorkedAfter = TimeSpan.FromSeconds(30);
        try
        {
            if (name.StartsWith("preview")) viewer.StartLocal(_ => new Tap(), "teste");
            else viewer.Start(12345, "somente-teste", 80, "teste");
            if (direct3D)
            {
                if (name == "d3d11-not-memory")
                {
                    await Until(() => Volatile.Read(ref exits) == 1);
                    Require(vulkanFailures == 0 && preparations == 0 && restarts == 0 && ReadTrace(trace) == "gpu",
                        "Erro genérico disparou a recuperação do Vulkan.");
                    return;
                }
                if (name.StartsWith("d3d11-placa-queda"))
                {
                    // o mpv preferido sai sozinho no meio da live: só conta contra ele quando não acompanhou (SRT estourado com atraso), não na conexão caída
                    bool atrasou = name == "d3d11-placa-queda-srt";
                    await Until(() => Volatile.Read(ref exits) == 1);
                    Require(viewer.Drop is { } d && d.PlayerBehind == atrasou && ReadTrace(trace) == "d3d11", $"{name}: a queda não chegou classificada ou abriu outro player.");
                    Require(Preferido() == (atrasou ? "False" : ""), $"{name}: Direct3DPreferidoFalhou veio \"{Preferido()}\".");
                    return;
                }
                if (name == "d3d11-placa-vigia")
                {
                    await Until(() => viewer.UsingHardware && viewer.Decoder == "d3d11va");
                    Require(Preferido() == "", "Contou falha com o mpv funcionando.");
                    viewer.OnVigia(desistiu);
                    Require(Preferido() == "False", $"A vigia desistiu e Direct3DPreferidoFalhou veio \"{Preferido()}\".");
                    await Task.Delay(300);
                    Require(viewer.Running && ReadTrace(trace) == "d3d11" && restarts == 0 && exits == 0, "Desistir trocou ou encerrou a live em andamento.");
                    return;
                }
                if (name is "d3d11-placa-volta-sem-video" or "d3d11-placa-volta-parada")
                {
                    await Until(() => ReadTrace(trace) == "d3d11,gpu" && viewer.Running);
                    await Task.Delay(900);
                    Require(Preferido() == "", $"{name}: contou a falha sem a volta mostrar vídeo (\"{Preferido()}\").");
                    if (name == "d3d11-placa-volta-sem-video") return;
                    // fechada antes do vídeo: a pendência não pode passar para a abertura seguinte do mesmo player, que mostra vídeo
                    viewer.Stop();
                    await Until(() => !viewer.Running);
                    viewer.UseHardware = false;
                    viewer.Start(12345, "somente-teste", 80, "teste");
                    await Until(() => viewer.VideoSize != null);
                    await Task.Delay(300);
                    Require(ReadTrace(trace) == "d3d11,gpu,cpu" && Preferido() == "", $"{name}: a falha pendente passou para a abertura seguinte (\"{Preferido()}\", {ReadTrace(trace)}).");
                    return;
                }
                if (name == "d3d11-placa-mpv-lento")
                {
                    // só a placa pede o mpv: passado o prazo curto a live abre como sempre abriu, e o mpv que fica pronto depois não reabre nada
                    await Until(() => ReadTrace(trace) == "gpu" && viewer.Running);
                    await Task.Delay(1200);
                    Require(ReadTrace(trace) == "gpu" && restarts == 0 && exits == 0 && Preferido() == "" && viewer.FellBackToCpu == null,
                        $"{name}: esperou o mpv, reabriu ou contou falha ({ReadTrace(trace)}, \"{Preferido()}\").");
                    return;
                }
                if (name == "d3d11-placa-e-fps")
                {
                    // acima de 60 FPS o prazo é o de sempre, mesmo numa placa sem a decodificação
                    await Until(() => ReadTrace(trace) == "d3d11" && viewer.UsingHardware);
                    Require(Log.Lines.Any(l => l.Contains("live acima de 60 FPS")) && !Log.Lines.Any(l => l.Contains("não decodifica o vídeo")) && Preferido() == "",
                        $"{name}: o log ou o aviso de falha não batem.");
                    return;
                }
                if (QuedaD3D(name))
                {
                    await Until(() => viewer.VideoSize != null);
                    if (name == "d3d11-live-acabou")
                    {
                        // o transmissor encerra a live: o SRT fecha e o mpv sai antes da mensagem "parou de transmitir"; o Stop() dela, dentro do prazo, não é queda
                        await Until(() => !viewer.Running);
                        viewer.Stop();
                    }
                    await Until(() => Volatile.Read(ref exits) == 1);
                    Require(restarts == 0 && vulkanFailures == 0 && ReadTrace(trace) == "d3d11", "A saída do mpv disparou recuperação ou reabertura.");
                    Require(Preferido() == "", $"{name}: sem ser preferido, o Direct3D 11 avisou falha de preferência.");
                    if (name is "d3d11-fecha-janela" or "d3d11-live-acabou")
                    {
                        Require(viewer.Drop == null, $"{name}: contou como queda uma saída que ninguém precisa avisar.");
                        return;
                    }
                    // só o SRT estourado COM o player atrasado acusa o player; o resto (SRT sem atraso, ou fim sem sinal do SRT) é a conexão que caiu
                    bool atrasado = name == "d3d11-queda-srt";
                    var queda = viewer.Drop;
                    Require(queda is { Fps: 120 } && queda.PlayerBehind == atrasado && queda.WatchedSeconds >= 0, $"{name}: a queda não chegou classificada (player atrasado: {atrasado}).");
                    var aviso = queda!.Notice();
                    Require(aviso.Contains("Entre de novo"), "O aviso não diz a próxima ação.");
                    Require(atrasado ? aviso.Contains("60 FPS") && aviso.Contains("player")
                        : aviso.Contains("A conexão caiu") && aviso.Contains("internet de quem transmite") && !aviso.Contains("player") && !aviso.Contains("FPS"),
                        $"{name}: o aviso culpa quem não devia ou não dá a dica certa: {aviso}");
                    // o log passa a ter a sincronia do mpv (antes a linha só ia para a amostra da telemetria), uma vez, com o primeiro avsync medido e os FPS
                    var statusNoLog = Log.Lines.Where(l => l.StartsWith("Player (mpv): áudio menos vídeo")).ToList();
                    string avEsperado = atrasado ? "2600 ms" : "-250 ms";
                    Require(statusNoLog.Count == 1 && statusNoLog[0].Contains(avEsperado) && statusNoLog[0].Contains("120 FPS"), $"Status do mpv no log: {string.Join(" | ", statusNoLog)}");
                    return;
                }
                if (name.StartsWith("d3d11-install"))
                {
                    await Until(() => Volatile.Read(ref preparations) == 1);
                    Require(ReadTrace(trace) == "gpu" && restarts == 0, "Reabriu antes de o mpv estar pronto.");
                    if (name == "d3d11-install-stop") viewer.Stop();
                    // o mpv ainda baixava e termina depois do prazo da abertura direta e antes do da recuperação: a live NÃO pode cair na CPU
                    if (name == "d3d11-install-late")
                    {
                        await Task.Delay(700);
                        Require(viewer.IsPreparingDirect3D, "A espera longa pelo mpv não avisou o palco (\"Ajustando o player...\").");
                    }
                    if (name == "d3d11-install-timeout")
                        await Until(() => ReadTrace(trace) == "gpu,cpu");
                    installation.SetResult(mpv);
                    if (name is "d3d11-install-stop" or "d3d11-install-timeout")
                    {
                        await Task.Delay(1400);
                        bool stopped = name == "d3d11-install-stop";
                        Require(ReadTrace(trace) == (stopped ? "gpu" : "gpu,cpu") && restarts == (stopped ? 0 : 1),
                            "O mpv instalado atrasado reabriu uma live encerrada ou já recuperada.");
                        return;
                    }
                }
                if (name.StartsWith("d3d11-placa"))
                {
                    // abre direto pelo mpv, sem passar pelo Vulkan. Quando ele não dá certo, a volta é o ffplay com Vulkan, que repete o aviso da placa;
                    // com o Vulkan evitado a preferência não vale e a volta é a CPU, como antes
                    bool direto = name == "d3d11-placa", evitado = name == "d3d11-placa-vulkan-evitado";
                    bool semAbrir = name is "d3d11-placa-sem-mpv" or "d3d11-placa-nao-abre";
                    string trilha = direto ? "d3d11" : semAbrir ? "gpu" : evitado ? "d3d11,cpu" : "d3d11,gpu";
                    await Until(() => ReadTrace(trace) == trilha && viewer.Running && viewer.Decoder == (direto ? "d3d11va" : evitado ? "cpu" : "vulkan_solicitado"));
                    if (!direto && !evitado) await Until(() => Volatile.Read(ref naoDecodifica) == 1);
                    await Task.Delay(700);
                    Require(ReadTrace(trace) == trilha && viewer.Running && exits == 0, $"{name}: abriu player a mais, perdeu o player ou encerrou a live ({ReadTrace(trace)}).");
                    Require(vulkanFailures == 0 && worked == 0 && naoDecodifica == (direto || evitado ? 0 : 1), $"{name}: avisos do Vulkan errados ({vulkanFailures}, {worked}, {naoDecodifica}).");
                    string esperadoPreferido = name is "d3d11-placa-sem-hardware" or "d3d11-placa-nao-abre" ? "True"
                        : name is "d3d11-placa-sem-video" or "d3d11-placa-caiu" ? "False" : "";
                    Require(Preferido() == esperadoPreferido, $"{name}: Direct3DPreferidoFalhou veio \"{Preferido()}\", esperava \"{esperadoPreferido}\".");
                    Require(Log.Lines.Any(l => l.Contains("não decodifica o vídeo; abrindo pelo Direct3D 11")) == !evitado, $"{name}: o log da escolha do Direct3D 11 não bate.");
                    Require(!Log.Lines.Any(l => l.Contains("acima de 60 FPS")), $"{name}: o log fala de FPS.");
                    Require((viewer.FellBackToCpu != null) == evitado, $"{name}: caiu na CPU quando não devia (ou o contrário).");
                    viewer.Stop();
                    await Until(() => !viewer.Running);
                    await Task.Delay(300);
                    Require(Preferido() == esperadoPreferido, $"{name}: fechar a live contou como falha do Direct3D 11.");
                    return;
                }
                if (name.StartsWith("d3d11-prefere"))
                {
                    // d3d11-prefere: abre direto pelo mpv, sem passar pelo Vulkan. -sem-mpv: o mpv não ficou disponível e -falha: ele abriu sem hardware;
                    // nos dois a volta é o ffplay com Vulkan (nunca a CPU) e o Vulkan que funciona segue rodando
                    bool direto = name == "d3d11-prefere";
                    string trilha = direto ? "d3d11" : name == "d3d11-prefere-sem-mpv" ? "gpu" : "d3d11,gpu";
                    await Until(() => ReadTrace(trace) == trilha && viewer.Running && viewer.Decoder == (direto ? "d3d11va" : "vulkan_solicitado"));
                    await Task.Delay(500);
                    Require(ReadTrace(trace) == trilha && viewer.Running, $"{name}: abriu player a mais ou perdeu o player ({ReadTrace(trace)}).");
                    Require(vulkanFailures == 0 && exits == 0 && viewer.FellBackToCpu == null, $"{name}: tratou como falha do Vulkan, encerrou a live ou caiu na CPU.");
                    Require(restarts == (name == "d3d11-prefere-falha" ? 1 : 0), $"{name}: avisou o transmissor em uma hora errada ({restarts}).");
                    Require(rejected == (name == "d3d11-prefere-falha" ? 1 : 0), $"{name}: registro da rejeição do Direct3D 11 incorreto ({rejected}).");
                    Require(Preferido() == (name == "d3d11-prefere-falha" ? "True" : ""), $"{name}: Direct3DPreferidoFalhou veio \"{Preferido()}\".");
                    Require(Log.Lines.Any(l => l.Contains("live acima de 60 FPS; abrindo pelo Direct3D 11")), $"{name}: faltou o log da escolha do Direct3D 11.");
                    Require(Log.Lines.Any(l => l.Contains("abrindo pelo ffplay com Vulkan")) == !direto, $"{name}: o log da volta ao Vulkan não bate.");
                    Require(!Log.Lines.Any(l => l.Contains("decodificando na CPU")), $"{name}: o log fala de CPU.");
                    if (!direto) Require(viewer.UsingHardware, $"{name}: a volta não ficou no Vulkan.");
                    return;
                }
                bool naCpu = name is "d3d11-fails" or "d3d11-device-lost-twice";
                string expected = name == "d3d11-cooldown" ? "d3d11" : name == "d3d11-fails" ? "gpu,d3d11,cpu"
                    : name == "d3d11-device-lost-retry" ? "gpu,d3d11,d3d11" : name == "d3d11-device-lost-twice" ? "gpu,d3d11,d3d11,cpu" : "gpu,d3d11";
                await Until(() => ReadTrace(trace) == expected && viewer.Running && viewer.Decoder == (naCpu ? "cpu" : "d3d11va"));
                Require(vulkanFailures == (name == "d3d11-cooldown" ? 0 : 1) && worked == 0, "Registro da falha do Vulkan incorreto.");
                if (name == "d3d11-install-late")
                {
                    // o aviso liga com a espera longa e desliga quando a espera acaba; mpv já pronto (os outros casos) não pisca texto nenhum
                    await Until(() => { lock (preparando) return preparando.Count == 2; });
                    Require(preparando[0] && !preparando[1] && !viewer.IsPreparingDirect3D, "O aviso de preparo do Direct3D 11 não ligou e desligou uma vez.");
                }
                else if (!name.StartsWith("d3d11-install"))
                    Require(preparando.Count == 0 && !viewer.IsPreparingDirect3D, "O aviso de preparo apareceu com o mpv já pronto.");
                if (name == "d3d11-vulkan-queda-tardia")
                {
                    Require(motivos[0] == MotivoMidia.VulkanFalhou && !decodificacoes[0], $"A queda tardia chegou com o motivo errado ({string.Join(",", motivos)}).");
                    Require(Log.Lines.Any(l => l.Contains("0xC0000005")), "O log não registrou o código da queda.");
                }
                if (name.StartsWith("d3d11-device-lost"))
                    Require(motivos[0] == MotivoMidia.DispositivoRemovido && viewer.ErrorCounts()["placa_reiniciou"]?.GetValue<int>() >= 1,
                        $"O reset do driver não chegou como DispositivoRemovido ({string.Join(",", motivos)}).");
                // a 1ª falha do Direct3D 11 logo depois do reset não bloqueia o Direct3D 11 (nem cai na CPU); só a 2ª, que segue o caminho de sempre
                Require(rejected == (name is "d3d11-fails" or "d3d11-device-lost-twice" ? 1 : 0), "Registro da rejeição do Direct3D 11 incorreto.");
                Require(restarts == expected.Count(c => c == ',') && exits == 0, "Avisou o transmissor em uma hora errada.");
                if (!naCpu)
                {
                    Require(viewer.VideoSize == new Size(1280, 720) && viewer.UsingHardware, "Não confirmou o decoder ou a resolução.");
                    await Until(() => viewer.PlaybackSnapshot()["quadros_descartados_exibicao"]?.GetValue<int>() == 9);
                    var stats = viewer.PlaybackSnapshot();
                    Require(stats["quadros_descartados_decodificador"]?.GetValue<int>() == 2
                        && stats["audio_menos_video_ms"]?.GetValue<int>() == -12, "Misturou os contadores ou perdeu o valor de sincronia.");
                }
                if (name == "d3d11-cooldown")
                {
                    viewer.OnVigia(desistiu); // Vulkan evitado: não é preferência, e a vigia desistir não conta
                    Require(Preferido() == "", "A vigia avisou falha de preferência com o Vulkan evitado.");
                    Require(viewer.SampleCpuPerCore() == null, "A primeira leitura precisa de uma linha de base.");
                    await Task.Delay(40);
                    Require(viewer.SampleCpuPerCore() is >= 0, "O player aberto não produziu medida de CPU.");
                }
                if (name == "d3d11-resize")
                {
                    viewer.Reopen(new Rectangle(100, 100, 480, 270));
                    await Until(() => ReadTrace(trace) == "gpu,d3d11,d3d11" && viewer.Decoder == "d3d11va" && !viewer.Reopening);
                    Require(exits == 0 && restarts == 2, "Redimensionar desligou o player ou trocou de decoder.");
                }
                return;
            }
            if (name == "vulkan-worked")
            {
                await Until(() => Volatile.Read(ref worked) == 1);
                Require(viewer.Running && viewer.UsingHardware && vulkanFailures == 0 && restarts == 0 && ReadTrace(trace) == "gpu",
                    "O Vulkan que funcionou foi tratado como falha ou reaberto.");
                await Task.Delay(900);
                Require(Volatile.Read(ref worked) == 1, "VulkanWorked disparou mais de uma vez na mesma abertura.");
                Require(naoDecodifica == 0, "O Vulkan que funcionou foi dado como placa sem decodificação.");
                return;
            }
            if (name == "vulkan-no-hwaccel")
            {
                // o vídeo roda além do VulkanWorkedAfter, mas o hwaccel não iniciou: nunca vale como "funcionou"
                await Until(() => viewer.VideoSize != null);
                await Task.Delay(900);
                Require(Volatile.Read(ref worked) == 0, "VulkanWorked disparou com o hwaccel que não iniciou.");
                Require(naoDecodifica == 0, "Só a falha do hwaccel, sem a linha da extensão, foi dada como placa sem decodificação.");
                Require(viewer.Running && vulkanFailures == 0 && restarts == 0 && ReadTrace(trace) == "gpu", "O ffplay que caiu sozinho para a CPU foi derrubado ou reaberto.");
                return;
            }
            if (name == "vulkan-sem-extensao")
            {
                await Until(() => Volatile.Read(ref naoDecodifica) == 1);
                await Task.Delay(900);
                Require(Volatile.Read(ref naoDecodifica) == 1 && worked == 0, "Aviso da placa sem decodificação errado, ou o Vulkan contou como funcionou.");
                // a live aberta não é trocada: só o aviso
                Require(viewer.Running && vulkanFailures == 0 && restarts == 0 && exits == 0 && ReadTrace(trace) == "gpu", "O aviso mexeu na live em andamento.");
                return;
            }
            if (name == "vulkan-com-extensao")
            {
                await Until(() => viewer.VideoSize != null);
                await Task.Delay(900);
                Require(naoDecodifica == 0 && worked == 0, "A placa com a extensão foi dada como sem decodificação, ou o Vulkan contou como funcionou.");
                Require(viewer.Running && vulkanFailures == 0 && restarts == 0 && ReadTrace(trace) == "gpu", "A falha do hwaccel derrubou ou reabriu o player.");
                return;
            }
            if (name == "vulkan-video-then-vram")
            {
                // vídeo confirmado e falha logo depois: nunca vale como "funcionou", nem passado o tempo do VulkanWorkedAfter
                await Until(() => ReadTrace(trace) == "gpu,cpu");
                await Task.Delay(900);
                Require(Volatile.Read(ref worked) == 0, "VulkanWorked disparou numa abertura que falhou depois do primeiro quadro.");
                Require(vulkanFailures == 1 && motivos[0] == MotivoMidia.SemMemoria && viewer.Running && !viewer.UsingHardware, "A falha depois do primeiro quadro não foi tratada.");
                return;
            }
            bool shouldRetry = name is not ("normal-close" or "cpu-error" or "network-close" or "vulkan-queda-no-fim");
            if (name == "stop-early")
            {
                await Until(() => ReadTrace(trace) == "gpu");
                viewer.Stop();
                await Until(() => Volatile.Read(ref exits) == 1);
                Require(restarts == 0 && viewer.FellBackToCpu == null, "Stop tentou recuperar o player.");
                return;
            }
            if (name == "resize")
            {
                await Until(() => ReadTrace(trace) == "gpu");
                viewer.Reopen(new System.Drawing.Rectangle(0, 0, 640, 360));
                await Until(() => ReadTrace(trace) == "gpu,gpu" && !viewer.Reopening);
                Require(exits == 0 && restarts == 1 && viewer.Running && viewer.UsingHardware, "Redimensionar encerrou a live ou trocou a decodificação.");
                return;
            }
            if (name == "stop-retry")
            {
                await Until(() => Volatile.Read(ref restarts) == 1);
                await Task.Delay(1400); // Relaunch dá 1200 ms para o remetente refazer o SRT.
                Require(!viewer.Running && ReadTrace(trace) == "gpu", "Stop durante a recuperação abriu outro player.");
                return;
            }
            if (!shouldRetry)
            {
                await Until(() => Volatile.Read(ref exits) == 1);
                Require(restarts == 0 && viewer.FellBackToCpu == null, "Fechamento normal ou erro na CPU causou recuperação.");
                Require(name != "vulkan-queda-no-fim" || vulkanFailures == 0, "A queda no fim da live contou como falha do Vulkan.");
                Require(ReadTrace(trace) == (name == "cpu-error" ? "cpu" : "gpu"), "Abriu player extra.");
                return;
            }
            await Until(() => ReadTrace(trace) == "gpu,cpu");
            if (name == "retry-cpu-error")
            {
                await Until(() => Volatile.Read(ref exits) == 1);
                Require(restarts == 1 && !viewer.Running, "A recuperação entrou em repetição após a CPU falhar.");
                return;
            }
            Require(viewer.Running && !viewer.UsingHardware, "A recuperação não manteve o player na CPU.");
            Require(restarts == 1 && exits == 0, "Encerrou a live ou recuperou mais de uma vez.");
            Require(viewer.FellBackToCpu != null, "Não registrou o motivo da recuperação.");
            if (name is "surface-zero" or "surface-late" or "preview")
                Require(viewer.ErrorCounts()["vulkan_outro"]?.GetValue<int>() == 1, "Perdeu a última linha do stderr.");
            // a falha do Vulkan chega com o motivo (também na prévia da própria live, que cai na CPU sem o Direct3D 11)
            if (name is "vram-loop" or "preview-vram" or "vram-get-buffer" or "vram-slab" or "preview" or "surface-zero" or "preview-vulkan-queda-tardia")
            {
                var esperado = name == "preview-vulkan-queda-tardia" ? MotivoMidia.VulkanFalhou :name is "vram-loop" or "preview-vram" or "vram-get-buffer" or "vram-slab" ? MotivoMidia.SemMemoria : MotivoMidia.JanelaNaoAbriu;
                Require(vulkanFailures == 1 && motivos[0] == esperado, $"VulkanFailed com o motivo errado: {string.Join(",", motivos)} (esperava {esperado}).");
                // só a falta de memória seguida de get_buffer() failed é a assinatura da decodificação (RDNA3); o OOM do renderizador (VRAM cheia) não é
                Require(decodificacoes[0] == (name == "vram-get-buffer"), $"VulkanFailed com a assinatura da decodificação errada ({decodificacoes[0]}) no caso {name}.");
            }
            Require(worked == 0, "VulkanWorked disparou numa abertura que falhou.");
        }
        finally
        {
            Viewer.VulkanWorkedAfter = workedAfter;
            Viewer.Direct3DPreparationTimeout = prazoDeSempre;
            await EsperarMidia(name);
            viewer.Stop();
            await Until(() => !viewer.Running);
            // Aguarda a conclusão do observador antes de descartar o sinal e iniciar o próximo caso.
            if (name is not ("stop-retry" or "d3d11-install-stop")) exited.Wait(3000);
            File.Delete(trace);
        }
    }

    /// <summary>
    /// Os eventos do caminho de mídia (Telemetria/CaminhoMidia.cs) de cada caso: a tentativa que falhou, a falha com etapa e motivo da lista fechada,
    /// a tentativa da recuperação e o tempo até voltar, ligados pelo id. Sem texto livre: todo texto é código, versão ou id.
    /// </summary>
    static void ConferirMidia(string name)
    {
        Require(CaminhoMidia.Descarregar(TimeSpan.FromSeconds(15)), $"A fila dos eventos de mídia não esvaziou ({CaminhoMidia.Pendentes} pendentes).");
        List<(string Tipo, JsonObject Dados)> ev;
        lock (Midia) ev = Midia.ToList();
        foreach (var (tipo, d) in ev)
        {
            Require(CaminhoMidia.Tipos.Contains(tipo), $"Tipo de evento inesperado: {tipo}.");
            Require(d["lado"]?.GetValue<string>() == CaminhoMidia.Viewer, $"{tipo} sem lado viewer.");
            Require(Regex.IsMatch(d["tentativa"]?.GetValue<string>() ?? "", "^[0-9a-f]{12}$"), $"{tipo} sem id de tentativa.");
            foreach (var (k, v) in d)
                if (v is JsonValue jv && jv.TryGetValue<string>(out var texto))
                    Require(Regex.IsMatch(texto, @"^[a-z0-9_]{1,32}$") || k == "resolucao" && Regex.IsMatch(texto, @"^\d+x\d+$"),
                        $"{tipo}.{k} não é código fechado: {texto}.");
        }
        string Resumo((string Tipo, JsonObject Dados) e) => e.Tipo switch
        {
            CaminhoMidia.TipoTentativa => $"tentativa:{e.Dados["decodificador"]}/{e.Dados["renderizador"]}/{e.Dados["gatilho"]}",
            CaminhoMidia.TipoFalha => $"falha:{e.Dados["etapa"]}/{e.Dados["motivo"]}",
            CaminhoMidia.TipoVideoOk => "video",
            _ => "recuperada",
        };
        string got = string.Join(" ", ev.Select(Resumo));
        string? want = Esperado(name);
        if (want != null) Require(got == want, $"Eventos de mídia: esperava \"{want}\", veio \"{got}\".");
        // a mesma tentativa liga a falha à tentativa que falhou, e a volta à que falhou
        var falha = ev.FirstOrDefault(e => e.Tipo == CaminhoMidia.TipoFalha);
        var volta = ev.FirstOrDefault(e => e.Tipo == CaminhoMidia.TipoRecuperada);
        if (falha.Dados != null)
            Require(falha.Dados["tentativa"]?.GetValue<string>() == ev[0].Dados["tentativa"]?.GetValue<string>(), "A falha não aponta para a tentativa que falhou.");
        if (name.EndsWith("vulkan-queda-tardia") || name == "navegador-queda")
            Require(falha.Dados!["codigo_saida"]?.GetValue<string>() == "0xc0000005", "A falha da queda não leva o código de saída.");
        else if (falha.Dados != null)
            Require(!falha.Dados.ContainsKey("codigo_saida"), "codigo_saida só vale na queda.");
        if (name is "d3d11-queda-srt" or "d3d11-queda-conexao" or "d3d11-fim-sem-srt")
        {
            // o que o painel lê da queda: só números e códigos (a regra do laço acima proíbe texto livre), e a ligação com a sincronia do mpv e a live
            var q = falha.Dados!;
            bool comSrt = name != "d3d11-fim-sem-srt";
            Require(q["fatal"]?.GetValue<bool>() == true && q["teste"]?.GetValue<bool>() == false, "A queda do player é fatal para esta live e não é teste.");
            Require(q["srt_sem_espaco"]?.GetValue<bool>() == comSrt && q["srt_sequencia"]?.GetValue<bool>() == comSrt, "O SRT estourado não chegou como visto (ou chegou sem ter sido).");
            Require(q["assistiu_s"]?.GetValue<int>() is >= 0 and < 10 && q["av_ms"]?.GetValue<int>() == (name == "d3d11-queda-srt" ? 2600 : -250) && q["fps"]?.GetValue<int>() == 120,
                "Faltou o tempo assistido, o avsync ou os FPS.");
            Require(q["descartes_exibicao"]?.GetValue<int>() == 3 && q["descartes_decodificador"]?.GetValue<int>() == 1 && q["descartes_recentes"]?.GetValue<int>() == 4, "Faltaram os descartes (a primeira amostra com 0 serve de base, a seguinte soma 3 + 1).");
            Require(q["resolucao"]?.GetValue<string>() == "3440x1370", "Faltou a resolução da live.");
        }
        if (volta.Dados != null)
        {
            Require(volta.Dados["tentativa_falha"]?.GetValue<string>() == falha.Dados?["tentativa"]?.GetValue<string>(), "A recuperação não aponta para a falha.");
            Require(volta.Dados["ms"]?.GetValue<long>() is >= 0 and < 20000, "Tempo até voltar fora do esperado.");
            // quem volta é a última tentativa aberta antes da volta (depois dela pode vir a reabertura da janela, como no d3d11-resize)
            var antes = ev.Take(ev.FindIndex(e => e.Tipo == CaminhoMidia.TipoRecuperada)).Where(e => e.Tipo == CaminhoMidia.TipoTentativa).ToList();
            Require(volta.Dados["tentativa"]?.GetValue<string>() == antes[^1].Dados["tentativa"]?.GetValue<string>()
                && antes[^1].Dados["numero"]?.GetValue<int>() == antes.Count, "Numeração ou id da tentativa que voltou errados.");
        }
    }

    static string? Esperado(string name) => name switch
    {
        "surface-zero" => "tentativa:vulkan/vulkan/inicio falha:renderizacao/janela_nao_abriu tentativa:cpu/sdl/recuperacao video recuperada",
        "vram-loop" => "tentativa:vulkan/vulkan/inicio falha:renderizacao/sem_memoria tentativa:cpu/sdl/recuperacao video recuperada",
        "exit-error" => "tentativa:vulkan/vulkan/inicio falha:renderizacao/saiu_cedo tentativa:cpu/sdl/recuperacao video recuperada",
        "d3d11-after-vram" => "tentativa:vulkan/vulkan/inicio falha:renderizacao/sem_memoria tentativa:d3d11va/d3d11/recuperacao video recuperada",
        "d3d11-device-lost" => "tentativa:vulkan/vulkan/inicio falha:renderizacao/dispositivo_removido tentativa:d3d11va/d3d11/recuperacao video recuperada",
        "d3d11-device-lost-retry" => "tentativa:vulkan/vulkan/inicio falha:renderizacao/dispositivo_removido tentativa:d3d11va/d3d11/recuperacao falha:decodificacao/d3d11_sem_hardware tentativa:d3d11va/d3d11/recuperacao video recuperada",
        "d3d11-device-lost-twice" => "tentativa:vulkan/vulkan/inicio falha:renderizacao/dispositivo_removido tentativa:d3d11va/d3d11/recuperacao falha:decodificacao/d3d11_sem_hardware tentativa:d3d11va/d3d11/recuperacao falha:decodificacao/d3d11_sem_hardware tentativa:cpu/sdl/recuperacao video recuperada",
        "d3d11-fails" => "tentativa:vulkan/vulkan/inicio falha:renderizacao/sem_memoria tentativa:d3d11va/d3d11/recuperacao falha:decodificacao/d3d11_sem_hardware tentativa:cpu/sdl/recuperacao video recuperada",
        "d3d11-cooldown" => "tentativa:d3d11va/d3d11/inicio video",
        "d3d11-prefere" => "tentativa:d3d11va/d3d11/inicio video",
        "d3d11-prefere-sem-mpv" => "tentativa:d3d11va/d3d11/inicio falha:decodificacao/d3d11_indisponivel tentativa:vulkan/vulkan/recuperacao video recuperada",
        "d3d11-prefere-falha" => "tentativa:d3d11va/d3d11/inicio falha:decodificacao/d3d11_sem_hardware tentativa:vulkan/vulkan/recuperacao video recuperada",
        "d3d11-placa" => "tentativa:d3d11va/d3d11/inicio video",
        "d3d11-placa-sem-mpv" => "tentativa:d3d11va/d3d11/inicio falha:decodificacao/d3d11_indisponivel tentativa:vulkan/vulkan/recuperacao video recuperada",
        "d3d11-placa-sem-hardware" => "tentativa:d3d11va/d3d11/inicio falha:decodificacao/d3d11_sem_hardware tentativa:vulkan/vulkan/recuperacao video recuperada",
        "d3d11-placa-nao-abre" => "tentativa:d3d11va/d3d11/inicio falha:renderizacao/d3d11_nao_abriu tentativa:vulkan/vulkan/recuperacao video recuperada",
        "d3d11-placa-sem-video" => "tentativa:d3d11va/d3d11/inicio falha:decodificacao/d3d11_nao_manteve tentativa:vulkan/vulkan/recuperacao video recuperada",
        "d3d11-placa-caiu" => "tentativa:d3d11va/d3d11/inicio video falha:renderizacao/d3d11_nao_manteve tentativa:vulkan/vulkan/recuperacao video recuperada",
        "d3d11-placa-vulkan-evitado" => "tentativa:d3d11va/d3d11/inicio falha:decodificacao/d3d11_sem_hardware tentativa:cpu/sdl/recuperacao video recuperada",
        "d3d11-placa-volta-sem-video" => "tentativa:d3d11va/d3d11/inicio falha:decodificacao/d3d11_nao_manteve tentativa:vulkan/vulkan/recuperacao",
        "d3d11-placa-queda-srt" => "tentativa:d3d11va/d3d11/inicio video falha:recepcao/srt_estourou",
        "d3d11-placa-queda-conexao" => "tentativa:d3d11va/d3d11/inicio video falha:recepcao/conexao_caiu",
        "d3d11-placa-vigia" or "d3d11-placa-e-fps" => "tentativa:d3d11va/d3d11/inicio video",
        "d3d11-placa-mpv-lento" => "tentativa:d3d11va/d3d11/inicio falha:decodificacao/d3d11_indisponivel tentativa:vulkan/vulkan/recuperacao video recuperada",
        "d3d11-queda-srt" => "tentativa:d3d11va/d3d11/inicio video falha:recepcao/srt_estourou",
        "d3d11-queda-conexao" or "d3d11-fim-sem-srt" => "tentativa:d3d11va/d3d11/inicio video falha:recepcao/conexao_caiu",
        "d3d11-fecha-janela" or "d3d11-live-acabou" => "tentativa:d3d11va/d3d11/inicio video",
        "d3d11-vulkan-queda-tardia" => "tentativa:vulkan/vulkan/inicio video falha:renderizacao/vulkan_falhou tentativa:d3d11va/d3d11/recuperacao video recuperada",
        "preview-vulkan-queda-tardia" => "tentativa:vulkan/vulkan/inicio video falha:renderizacao/vulkan_falhou tentativa:cpu/sdl/recuperacao video recuperada",
        "vulkan-queda-no-fim" => "tentativa:vulkan/vulkan/inicio video",
        "normal-close" => "tentativa:vulkan/vulkan/inicio",
        "network-close" => "tentativa:vulkan/vulkan/inicio",
        "navegador-funciona" => "tentativa:d3d11va/vulkan/inicio video",
        "navegador-queda" => "tentativa:d3d11va/vulkan/inicio video falha:renderizacao/saiu_cedo tentativa:cpu/sdl/recuperacao video recuperada",
        "navegador-vram" => "tentativa:d3d11va/vulkan/inicio falha:renderizacao/sem_memoria tentativa:cpu/sdl/recuperacao video recuperada",
        "navegador-surface" => "tentativa:d3d11va/vulkan/inicio falha:renderizacao/janela_nao_abriu tentativa:cpu/sdl/recuperacao video recuperada",
        "navegador-device-lost" => "tentativa:d3d11va/vulkan/inicio falha:renderizacao/dispositivo_removido tentativa:cpu/sdl/recuperacao video recuperada",
        _ => null,
    };

    /// <summary>O player na CPU confirma o vídeo um instante depois de abrir: o caso espera os eventos esperados antes do Stop (que encerra a live).</summary>
    static async Task EsperarMidia(string name)
    {
        if (Esperado(name) is not { } want) return;
        int n = want.Split(' ').Length;
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed.TotalSeconds < 5)
        {
            lock (Midia) if (Midia.Count >= n && CaminhoMidia.Pendentes == 0) return;
            await Task.Delay(20);
        }
    }

    /// <summary>A regra pura de qual player abre a live pela taxa de quadros (como o transmissor anuncia, ex.: "1440p 120 FPS").</summary>
    static void ConferirPlayerPorFps()
    {
        foreach (var q in new[] { "1440p 120 FPS", "Fonte 90 FPS", "1080p 120 FPS", "720p 90 FPS", "fonte 144 fps", "1440p120FPS" })
            Require(PlayerPorFps.AbrePeloDirect3D(q), $"\"{q}\" (acima de 60 FPS) devia abrir pelo Direct3D 11.");
        foreach (var q in new[] { "1080p 60 FPS", "Fonte 60 FPS", "720p 30 FPS", "1440p 30 FPS", "Fonte 0 FPS" })
            Require(!PlayerPorFps.AbrePeloDirect3D(q), $"\"{q}\" (até 60 FPS) devia seguir o caminho de sempre.");
        foreach (var q in new string?[] { null, "", "   ", "sem número", "1440p", "FPS", "120", "999999 FPS" })
            Require(!PlayerPorFps.AbrePeloDirect3D(q), $"\"{q ?? "(nulo)"}\" não diz o FPS: devia seguir o caminho de sempre.");
        // o texto de verdade vem de Preset.Short; confere que o formato que o transmissor anuncia continua entendido
        Require(PlayerPorFps.AbrePeloDirect3D(Preset.Pick(1440, 120).Short) && PlayerPorFps.AbrePeloDirect3D(Preset.Pick(0, 90).Short)
            && !PlayerPorFps.AbrePeloDirect3D(Preset.Pick(1080, 60).Short), "O texto de Preset.Short não é entendido pela regra.");
    }

    /// <summary>As linhas do mpv (stdout e stderr) e o aviso, sem abrir processo.</summary>
    static void ConferirLinhasMpv()
    {
        Require(Viewer.ParseMpvExitReason("Exiting... (End of file)") == "End of file" && Viewer.ParseMpvExitReason("Exiting... (Quit)\r") == "Quit"
            && Viewer.ParseMpvExitReason("Exiting... ()") == null && Viewer.ParseMpvExitReason("Playing: x") == null, "Motivo da saída do mpv mal lido.");
        // a linha de 5 campos de agora, a de 4 de antes (sem os FPS) e a que ainda não tem áudio
        var cheia = Viewer.ParseMpvStatus("STREEMU_MPV_STATUS -0.250 3 1 119.880000");
        Require(cheia is { AudioVideoMs: -250, RenderDrops: 3, DecoderDrops: 1, Fps: 120 }, "Linha de estado de 5 campos mal lida.");
        // a de 6 campos: o fps que o mpv mede na saída do decodificador (a vigia usa este; o container-fps vem 0 em mpegts por SRT)
        Require(Viewer.ParseMpvStatus("STREEMU_MPV_STATUS -0.025 40 0 0 89.987654") is { RenderDrops: 40, Fps: null, VfFps: 90 }
            && Viewer.ParseMpvStatus("STREEMU_MPV_STATUS -0.025 40 0 120.000000 89.99") is { Fps: 120, VfFps: 90 }
            && Viewer.ParseMpvStatus("STREEMU_MPV_STATUS -0.025 40 0 0 0") is { VfFps: null }
            && Viewer.ParseMpvStatus("STREEMU_MPV_STATUS -0.025 40 0 0 90 7") == null, "Linha de estado de 6 campos mal lida.");
        // as medidas de fps do snapshot: presentes com valor; fps_container omitido com 0/ausente; quadros mostrados = vf_fps - descarte/s, em [0, Hz]
        var o1 = new System.Text.Json.Nodes.JsonObject();
        Viewer.AcrescentarMedidasDeFps(o1, new Viewer.Direct3DSample(0, 40, 0, 120, 90), 10.0, 60);
        Require(o1["vf_fps"]?.GetValue<double>() == 90 && o1["fps_container"]?.GetValue<double>() == 120 && o1["quadros_mostrados_s"]?.GetValue<double>() == 60,
            "Medidas de fps do snapshot mal montadas (limite em Hz).");
        var o2 = new System.Text.Json.Nodes.JsonObject();
        Viewer.AcrescentarMedidasDeFps(o2, new Viewer.Direct3DSample(0, 40, 0, null, 90), 25.5, 120);
        Require(o2["vf_fps"]?.GetValue<double>() == 90 && !o2.ContainsKey("fps_container") && o2["quadros_mostrados_s"]?.GetValue<double>() == 64.5,
            "fps_container ausente tem que ficar de fora, não 0.");
        var o3 = new System.Text.Json.Nodes.JsonObject();
        Viewer.AcrescentarMedidasDeFps(o3, new Viewer.Direct3DSample(0, 40, 0, null, 30), 99, 60);
        Viewer.AcrescentarMedidasDeFps(o3, null, 0, 60);
        Require(o3["quadros_mostrados_s"]?.GetValue<double>() == 0, "Quadros mostrados por segundo tem que ficar em 0 no mínimo.");
        var o5 = new System.Text.Json.Nodes.JsonObject();
        Viewer.AcrescentarMedidasDeFps(o5, new Viewer.Direct3DSample(0, 40, 0, null, 90), 30, 0);
        Require(o5["quadros_mostrados_s"]?.GetValue<double>() == 60, "Hz desconhecido (0) não pode limitar os quadros mostrados a 1/s.");
        var o4 = new System.Text.Json.Nodes.JsonObject();
        Viewer.AcrescentarMedidasDeFps(o4, new Viewer.Direct3DSample(0, 0, 0, 0, null), double.NaN, 60);
        Require(o4.Count == 0, "Sem vf_fps nem fps do container, o snapshot não ganha chave nenhuma.");
        Require(Viewer.ParseVideoFps("Stream #0:0[0x100]: Video: h264 (Main), yuv420p, 1920x1080 [SAR 1:1 DAR 16:9], 60 fps, 60 tbr, 90k tbn") == 60
            && Viewer.ParseVideoFps("Stream #0:0: Video: h264, 2560x1440, 29.97 fps, 30 tbr") == 30 && Viewer.ParseVideoFps("Stream #0:0: Video: h264, 1920x1080, 90k tbn") == null
            && Viewer.ParseVideoFps("Stream #0:0: Video: h264, 1920x1080, 0 fps") == null, "FPS da linha do vídeo do ffplay mal lido.");
        // queda do ffplay (2026-12-18): código de crash do Windows conta como falha do Vulkan; saída normal e kill do app, não
        Require(Viewer.EhQuedaDoPlayer(-1073741819) && Viewer.EhQuedaDoPlayer(unchecked((int)0xC0000409)) && Viewer.EhQuedaDoPlayer(unchecked((int)0xC000001D))
            && Viewer.EhQuedaDoPlayer(unchecked((int)0xC0000374))
            && !Viewer.EhQuedaDoPlayer(0) && !Viewer.EhQuedaDoPlayer(1) && !Viewer.EhQuedaDoPlayer(-1) && !Viewer.EhQuedaDoPlayer(255), "Código de queda do ffplay mal classificado.");
        // queda no desmonte, com o SRT já dito como encerrado: fim da live, não falha do Vulkan
        Require(!Viewer.EhQuedaDoPlayer(-1073741819, fimDoStream: true) && Viewer.LinhaDeFimDeStream("Connection to srt://127.0.0.1 failed: I/O error")
            && Viewer.LinhaDeFimDeStream("[srt @ 0000] Connection reset by peer") && !Viewer.LinhaDeFimDeStream("[error] VK_ERROR_OUT_OF_DEVICE_MEMORY")
            && !Viewer.LinhaDeFimDeStream(StatusLine), "Fim de stream no stderr mal reconhecido.");
        // só números e códigos nas medidas da telemetria da vigia
        var medidas = Viewer.MedidasDaVigia(new DecisaoDaVigia(AcaoDaVigia.Ressincronizar, true, 0, null, 80.7, 30, 69, 90, 60, 24, "descartes", null, 0, 2, false, 1), "detectado");
        Require(medidas["resultado"]!.GetValue<string>() == "detectado" && medidas["acao"]!.GetValue<string>() == "ressincronizar" && medidas["taxa_descartes_s"]!.GetValue<double>() == 80.7
            && medidas["monitor_hz"]!.GetValue<int>() == 60 && medidas["fps"]!.GetValue<int>() == 90 && medidas["av_ms"]!.GetValue<int>() == 24 && medidas["desistencias"]!.GetValue<int>() == 1 && medidas["desistencias_acumuladas"]!.GetValue<int>() == 2 && medidas["ate_recuperar_ms"] == null,
            "Medidas da vigia na telemetria (desistencias do episodio e acumuladas em campos separados).");
        // a vigia nunca reabre com a janela minimizada, escondida ou sem handle (nem pela ressincronizacao que falha depois); com a janela visivel, pede a reabertura
        {
            var v = new Viewer();
            try
            {
                Streemu.Media.PlayerWindow.FakeHandle = IntPtr.Zero;
                bool semHandle = v.ReabrirPelaVigia();
                Streemu.Media.PlayerWindow.FakeHandle = new IntPtr(1); Streemu.Media.PlayerWindow.FakeMinimizada = true;
                bool minimizada = v.ReabrirPelaVigia();
                Streemu.Media.PlayerWindow.FakeMinimizada = false; Streemu.Media.PlayerWindow.FakeEscondida = true;
                bool escondida = v.ReabrirPelaVigia();
                Streemu.Media.PlayerWindow.FakeEscondida = false;
                Require(!semHandle && !minimizada && !escondida, "A vigia reabriu o player com a janela minimizada, escondida ou sem handle.");
                Require(v.ReabrirPelaVigia(), "A vigia não pediu a reabertura com a janela visível.");
            }
            finally { Streemu.Media.PlayerWindow.FakeHandle = new IntPtr(1); Streemu.Media.PlayerWindow.FakeMinimizada = Streemu.Media.PlayerWindow.FakeEscondida = false; }
        }
        // o botão de conserto também não reabre nem avança prazo com a janela fora (a pessoa minimizou para voltar ao jogo): termina em "interrompido", sem culpa
        {
            long agora = Environment.TickCount64;
            try
            {
                var v = new Viewer();
                v.Conserto.Clicar(agora, temIpc: false);   // sem IPC: o conserto nasce reabrindo
                Require(v.ConsertoAtivo, "o conserto devia estar em andamento.");
                Streemu.Media.PlayerWindow.FakeMinimizada = true;
                v.ConsertoPasso();
                Require(!v.ConsertoAtivo && v.TextoDoConserto == ConsertoManual.Mensagem(ResultadoDoConserto.Interrompido), "O conserto seguiu (ou culpou alguém) com a janela minimizada: " + v.TextoDoConserto);
                Streemu.Media.PlayerWindow.FakeMinimizada = false;
                // a reabertura que chega depois (12 s após a ressincronização) com a janela escondida: não abre o player nem fica esperando 25 s
                var w = new Viewer();
                w.Conserto.Clicar(agora, temIpc: false);
                Streemu.Media.PlayerWindow.FakeEscondida = true;
                w.AplicarConserto(new DecisaoDoConserto(AcaoDoConserto.Reabrir, Etapa: ConsertoManual.Reabriu));
                Require(!w.ConsertoAtivo, "A reabertura do conserto seguiu com a janela escondida.");
                Streemu.Media.PlayerWindow.FakeEscondida = false;
                // sem handle o player está reabrindo (a janela nova ainda vai abrir): não é janela fora, o conserto segue
                var z = new Viewer();
                z.Conserto.Clicar(agora, temIpc: false);
                Streemu.Media.PlayerWindow.FakeHandle = IntPtr.Zero;
                z.AplicarConserto(new DecisaoDoConserto(AcaoDoConserto.Reabrir, Etapa: ConsertoManual.Reabriu));
                Streemu.Media.PlayerWindow.FakeHandle = new IntPtr(1);
                Require(z.ConsertoAtivo, "O conserto terminou como janela fora com o player reabrindo (sem handle).");
                // o clique chegou na mesma amostra em que a vigia decidiu reabrir: a vigia não reabre por cima do conserto
                var x = new Viewer();
                x.Conserto.Clicar(agora, temIpc: false);
                Require(!x.ReabrirPelaVigia(), "A vigia reabriu o player por cima de um conserto manual em andamento.");
                // app minimizado com o player reabrindo (sem handle, a checagem da janela é cega): o anfitrião fora interrompe do mesmo jeito; voltando à tela o relógio não interrompe mais
                var q = new Viewer();
                q.Conserto.Clicar(agora, temIpc: false);
                Streemu.Media.PlayerWindow.FakeHandle = IntPtr.Zero;
                q.ConsertoPasso();
                Require(q.ConsertoAtivo, "O conserto terminou sem o anfitrião fora e sem handle.");
                q.ConsertoPasso(anfitriaoFora: true);
                Streemu.Media.PlayerWindow.FakeHandle = new IntPtr(1);
                Require(!q.ConsertoAtivo && q.TextoDoConserto == ConsertoManual.Mensagem(ResultadoDoConserto.Interrompido), "O conserto seguiu com o app minimizado (anfitrião fora): " + q.TextoDoConserto);
                // os três consertos interrompidos foram registrados (e saem da lista: o ConferirMidia só aceita os tipos do caminho de mídia)
                Require(CaminhoMidia.Descarregar(TimeSpan.FromSeconds(15)), "A fila dos eventos de mídia não esvaziou.");
                lock (Midia)
                {
                    var feitos = Midia.Where(e => e.Tipo == CaminhoMidia.TipoConsertoManual).ToList();
                    Require(feitos.Count == 3 && feitos.All(e => e.Dados["resultado"]?.GetValue<string>() == "interrompido"), "O conserto interrompido não foi registrado como interrompido (" + feitos.Count + " eventos).");
                    // a recusada nunca reabriu (sem IPC, nada antes): sem etapa; a do ConsertoPasso já tinha pedido a reabertura: etapa reabriu (as duas do ConsertoPasso)
                    Require(feitos.Count(e => e.Dados["etapa"] == null) == 1 && feitos.Count(e => e.Dados["etapa"]?.GetValue<string>() == "reabriu") == 2,
                        "A etapa do conserto interrompido não reflete o que aconteceu: " + string.Join(", ", feitos.Select(e => e.Dados["etapa"]?.ToString() ?? "(sem)")));
                    Midia.RemoveAll(e => e.Tipo == CaminhoMidia.TipoConsertoManual);
                }
            }
            finally { Streemu.Media.PlayerWindow.FakeHandle = new IntPtr(1); Streemu.Media.PlayerWindow.FakeMinimizada = Streemu.Media.PlayerWindow.FakeEscondida = false; }
        }
        // no palco da casca (com Hospedeiro) quem esconde a janela seguida é o próprio palco enquanto o ffplay reabre: só o conserto pedido pela pessoa não toma isso por "fora" (o prazo anda e as
        // amostras chegam); a vigia sozinha, a linha parada e o travou_aqui continuam tratando escondida como fora
        {
            long agora = Environment.TickCount64;
            try
            {
                Streemu.Media.PlayerWindow.FakeEscondida = true;
                var v = new Viewer { Hospedeiro = () => IntPtr.Zero };
                v.Conserto.Clicar(agora, temIpc: false);
                v.ConsertoPasso();
                Require(v.ConsertoAtivo, "No palco da casca o conserto terminou porque o próprio palco escondeu a janela: " + v.TextoDoConserto);
                bool Vigia(Viewer x) => (bool)typeof(Viewer).GetMethod("JanelaVisivelParaVigia", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(x, [Environment.TickCount64])!;
                Require(Vigia(v), "Com o conserto ativo as amostras da janela escondida pelo palco não chegaram.");
                Require(!v.ReabrirPelaVigia(), "A vigia reabriu por cima do conserto.");
                // com a janela à vista também: acima a janela escondida sozinha já recusaria
                Streemu.Media.PlayerWindow.FakeEscondida = false;
                Require(!v.ReabrirPelaVigia(), "A vigia reabriu por cima do conserto, com a janela à vista.");
                Streemu.Media.PlayerWindow.FakeEscondida = true;
                var prazo = new Viewer { Hospedeiro = () => IntPtr.Zero };
                prazo.Conserto.Clicar(agora, temIpc: false);
                prazo.ConsertoPassoEm(agora + 120_000, false);
                Require(!prazo.ConsertoAtivo && prazo.TextoDoConserto != ConsertoManual.Mensagem(ResultadoDoConserto.Interrompido), "Com a janela escondida pelo palco o prazo do conserto não andou: " + prazo.TextoDoConserto);
                var sem = new Viewer { Hospedeiro = () => IntPtr.Zero };
                Require(!Vigia(sem), "Sem conserto, a vigia mediu uma live escondida atrás de outra.");
                Require(!sem.ReabrirPelaVigia(), "Sem conserto, a vigia reabriu uma live escondida.");
                typeof(Viewer).GetField("_videoSeen", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(sem, true);
                bool Parada() => (bool)typeof(Viewer).GetMethod("LinhaParada", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(sem, [1L])!;
                Require(!Parada(), "A linha parada foi lida com a janela escondida.");
                Streemu.Media.PlayerWindow.FakeEscondida = false;
                Require(Parada(), "A linha parada não foi lida com a janela à vista.");
                Streemu.Media.PlayerWindow.FakeEscondida = true;
                v.ConsertoPasso(anfitriaoFora: true);
                Require(!v.ConsertoAtivo && v.TextoDoConserto == ConsertoManual.Mensagem(ResultadoDoConserto.Interrompido), "Com o anfitrião fora o conserto seguiu: " + v.TextoDoConserto);
                var w = new Viewer { Hospedeiro = () => IntPtr.Zero }; int avisos = 0; w.TravouAqui += () => avisos++;
                w.AplicarConserto(new DecisaoDoConserto(AcaoDoConserto.Concluir, ResultadoDoConserto.NaoVoltou, ConsertoManual.Reabriu, 20_000, 5, 90, 80, 10, Registrar: true));
                Require(avisos == 0, "O nao_voltou com a janela escondida mandou travou_aqui (" + avisos + ").");
                Streemu.Media.PlayerWindow.FakeEscondida = false;
                w.AplicarConserto(new DecisaoDoConserto(AcaoDoConserto.Concluir, ResultadoDoConserto.NaoVoltou, ConsertoManual.Reabriu, 20_000, 5, 90, 80, 10, Registrar: true));
                Require(avisos == 1, "O nao_voltou à vista no palco da casca não avisou quem transmite (" + avisos + ").");
                w.Stop();
                Require(CaminhoMidia.Descarregar(TimeSpan.FromSeconds(15)), "A fila dos eventos de mídia não esvaziou.");
                lock (Midia) Midia.RemoveAll(e => e.Tipo == CaminhoMidia.TipoConsertoManual);
            }
            finally { Streemu.Media.PlayerWindow.FakeEscondida = false; }
        }
        // fase B da spec 049: o conserto que termina em nao_voltou, com a janela à vista, avisa o host (travou_aqui) uma vez e espera a resposta; o conserto_manual sai com o campo host
        {
            long agora = Environment.TickCount64;
            DecisaoDoConserto NaoVoltou() => new(AcaoDoConserto.Concluir, ResultadoDoConserto.NaoVoltou, ConsertoManual.Reabriu, 20_000, 5, 90, 80, 10, Registrar: true);
            List<JsonObject> Eventos() { Require(CaminhoMidia.Descarregar(TimeSpan.FromSeconds(15)), "A fila dos eventos de mídia não esvaziou."); lock (Midia) return Midia.Where(e => e.Tipo == CaminhoMidia.TipoConsertoManual).Select(e => e.Dados).ToList(); }
            void Limpa() { Eventos(); lock (Midia) Midia.RemoveAll(e => e.Tipo == CaminhoMidia.TipoConsertoManual); }
            try
            {
                Limpa();
                // só o nao_voltou avisa o host; cedo demais, limite, interrompido e voltou nunca
                var v = new Viewer(); int avisos = 0; v.TravouAqui += () => avisos++;
                foreach (var r in new[] { ResultadoDoConserto.Voltou, ResultadoDoConserto.ReabriuVoltou, ResultadoDoConserto.CedoDemais, ResultadoDoConserto.Limite, ResultadoDoConserto.Interrompido })
                    v.AplicarConserto(new DecisaoDoConserto(AcaoDoConserto.Concluir, r, ConsertoManual.Reabriu, 1000, Registrar: true));
                Require(avisos == 0, "O host foi avisado por um resultado que não é nao_voltou (" + avisos + ").");
                Require(Eventos().Count == 5 && Eventos().All(e => e["host"] == null), "Os resultados que não são nao_voltou ganharam o campo host.");
                Limpa();
                // nao_voltou com a janela à vista: avisa uma vez e segura o evento até a resposta
                v.AplicarConserto(NaoVoltou());
                Require(avisos == 1, "O nao_voltou não avisou o host exatamente uma vez (" + avisos + ").");
                Require(Eventos().Count == 0, "O conserto_manual do nao_voltou saiu antes da resposta do host.");
                Require(v.HostNaBarra.Visual == VisualDoHost.Nada, "O ícone mudou antes da resposta do host.");
                Require(v.RespostaDoHost(AcaoDoHost.Reabrindo, agora) && v.HostNaBarra.Visual == VisualDoHost.Girando && v.HostNaBarra.Frase == EsperaDaRespostaDoHost.FraseReabrindo, "A resposta reabrindo não pôs a chave a girar com a frase.");
                var ev = Eventos();
                Require(ev.Count == 1 && ev[0]["resultado"]?.GetValue<string>() == "nao_voltou" && ev[0]["host"]?.GetValue<string>() == "reabrindo", "O conserto_manual não saiu com host=reabrindo: " + string.Join(";", ev.Select(e => e.ToJsonString())));
                Require(!v.RespostaDoHost(AcaoDoHost.Esperando, agora) && Eventos().Count == 1, "A segunda resposta valeu ou regravou o evento.");
                Limpa();
                // sem resposta em 5 s: sem_resposta, uma vez só (o relógio da barra)
                var w = new Viewer(); w.AplicarConserto(NaoVoltou());
                w.ConsertoPassoEm(Environment.TickCount64 + 3_000, false);
                Require(Eventos().Count == 0, "O sem_resposta saiu antes dos 5 s.");
                w.ConsertoPassoEm(Environment.TickCount64 + 5_500, false); w.ConsertoPassoEm(Environment.TickCount64 + 9_000, false);
                ev = Eventos();
                Require(ev.Count == 1 && ev[0]["host"]?.GetValue<string>() == "sem_resposta", "Sem resposta o evento não saiu uma vez com host=sem_resposta: " + string.Join(";", ev.Select(e => e.ToJsonString())));
                Require(!w.RespostaDoHost(AcaoDoHost.Reabrindo, Environment.TickCount64 + 9_500) && Eventos().Count == 1, "A resposta tardia valeu.");
                Limpa();
                // o player fecha antes dos 5 s: grava na hora, uma vez só
                var x = new Viewer(); x.AplicarConserto(NaoVoltou()); x.Stop(); x.Stop();
                ev = Eventos();
                Require(ev.Count == 1 && ev[0]["host"]?.GetValue<string>() == "sem_resposta", "O player fechado não gravou sem_resposta uma vez: " + ev.Count);
                Limpa();
                // janela fora (minimizada): não avisa o host (ninguém o culpa) e o evento sai na hora, sem o campo host
                Streemu.Media.PlayerWindow.FakeMinimizada = true;
                var y = new Viewer(); int avisosY = 0; y.TravouAqui += () => avisosY++;
                y.AplicarConserto(NaoVoltou());
                Streemu.Media.PlayerWindow.FakeMinimizada = false;
                ev = Eventos();
                Require(avisosY == 0 && ev.Count == 1 && ev[0]["host"] == null, "Com a janela fora o host foi avisado ou o evento ganhou host: " + avisosY);
                Limpa();
                // a imagem nova depois do reabrindo vira o visto; a resposta esperando também
                var z = new Viewer(); z.AplicarConserto(NaoVoltou()); z.RespostaDoHost(AcaoDoHost.Esperando, agora);
                Require(z.HostNaBarra.Visual == VisualDoHost.AmbarParado, "esperando não deixou a chave âmbar parada.");
                z.ImagemNovaDoHost(agora + 3_000);
                Require(z.HostNaBarra.Visual == VisualDoHost.AmbarParado, "O esperando virou visto sem o host ter reaberto.");
            }
            finally { Streemu.Media.PlayerWindow.FakeHandle = new IntPtr(1); Streemu.Media.PlayerWindow.FakeMinimizada = Streemu.Media.PlayerWindow.FakeEscondida = false; Limpa(); }
        }
        // o clique numa live em que a vigia nunca reabriu (o instante da última reabertura é um sentinela): não é "ocupado", o conserto começa. O cálculo com o sentinela
        // (TickCount64 - long.MinValue) estoura e dava "cedo demais" em todo clique, sem nada que consertasse
        {
            try
            {
                var v = new Viewer();
                Require(!v.CliqueOcupado(Environment.TickCount64) && !v.CliqueOcupado(0) && !v.CliqueOcupado(long.MaxValue), "Sem reabertura da vigia, o clique foi tratado como ocupado (estouro do sentinela).");
                v.IniciarConserto(Environment.TickCount64);
                Require(v.ConsertoAtivo, "O clique numa live em que a vigia nunca reabriu não começou o conserto (virou \"cedo demais\"): " + v.TextoDoConserto);
                Require(CaminhoMidia.Descarregar(TimeSpan.FromSeconds(15)), "A fila dos eventos de mídia não esvaziou.");
                lock (Midia) Midia.RemoveAll(e => e.Tipo == CaminhoMidia.TipoConsertoManual);
            }
            finally { Streemu.Media.PlayerWindow.FakeHandle = new IntPtr(1); Streemu.Media.PlayerWindow.FakeMinimizada = Streemu.Media.PlayerWindow.FakeEscondida = false; }
        }
        // o clique recusado ("cedo demais") não regrava o que a vigia via no conserto em andamento (só o aceito mede): sem isto um segundo clique zerava o "vigia viu" do primeiro
        {
            try
            {
                var v = new Viewer();
                var campo = typeof(Viewer).GetField("_consertoVigiaViu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                v.IniciarConserto(Environment.TickCount64);   // aceito (vigia Normal: viu = falso)
                Require(v.ConsertoAtivo && !(bool)campo.GetValue(v)!, "O primeiro clique devia ter começado o conserto com a vigia em Normal.");
                campo.SetValue(v, true);                       // como se a vigia tivesse visto a trava no clique aceito
                v.IniciarConserto(Environment.TickCount64 + 10);   // recusado: já há conserto em andamento
                Require((bool)campo.GetValue(v)!, "O clique recusado regravou o que a vigia via no conserto em andamento.");
                Require(CaminhoMidia.Descarregar(TimeSpan.FromSeconds(15)), "A fila dos eventos de mídia não esvaziou.");
                lock (Midia) Midia.RemoveAll(e => e.Tipo == CaminhoMidia.TipoConsertoManual);
            }
            finally { Streemu.Media.PlayerWindow.FakeHandle = new IntPtr(1); Streemu.Media.PlayerWindow.FakeMinimizada = Streemu.Media.PlayerWindow.FakeEscondida = false; }
        }
        // no meio de uma reabertura do player (o antigo já morreu, o novo ainda não abriu: Running falso) o clique responde "cedo demais" em vez de sumir
        {
            try
            {
                var v = new Viewer();
                var flag = typeof(Viewer).GetField("_reopeningFlag", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                Require(!v.Running, "Um Viewer novo não devia estar rodando.");
                v.ConsertarAgora();
                Require(!v.ConsertoAtivo && v.TextoDoConserto == null, "Sem player nem reabertura o clique devia ser ignorado: " + v.TextoDoConserto);
                flag.SetValue(v, 1);
                v.ConsertarAgora();
                Require(!v.ConsertoAtivo && v.TextoDoConserto == ConsertoManual.Mensagem(ResultadoDoConserto.CedoDemais), "O clique durante a reabertura sumiu sem resposta: " + v.TextoDoConserto);
                flag.SetValue(v, 0);
                Require(CaminhoMidia.Descarregar(TimeSpan.FromSeconds(15)), "A fila dos eventos de mídia não esvaziou.");
                lock (Midia) Midia.RemoveAll(e => e.Tipo == CaminhoMidia.TipoConsertoManual);
            }
            finally { Streemu.Media.PlayerWindow.FakeHandle = new IntPtr(1); Streemu.Media.PlayerWindow.FakeMinimizada = Streemu.Media.PlayerWindow.FakeEscondida = false; }
        }
        // "ocupado" cobre a reabertura da vigia inteira: do pedido dela até a primeira amostra do player novo (o mpv com D3D leva mais de 5 s para mostrar imagem), com teto de 15 s
        {
            var v = new Viewer();
            long t = 1_000_000;
            v.VigiaPediuReabertura(t);
            Require(v.CliqueOcupado(t + 1_000), "O clique logo depois do pedido da vigia não foi tratado como ocupado.");
            v.VigiaAmostraChegou();   // amostra do player velho, antes de o novo abrir: não libera
            Require(v.CliqueOcupado(t + 2_000), "Uma amostra do player velho liberou o clique.");
            v.VigiaPlayerAbriu();
            Require(v.CliqueOcupado(t + 7_000) && v.CliqueOcupado(t + 14_999), "Com o player novo aberto e ainda sem imagem, o clique 5 a 15 s depois do pedido reabriria de novo.");
            Require(!v.CliqueOcupado(t + 15_000), "O teto de 15 s não liberou o clique (a imagem nunca chegou).");
            v.VigiaAmostraChegou();   // a primeira imagem do player novo
            Require(!v.CliqueOcupado(t + 8_000), "A primeira amostra do player novo não liberou o clique.");
            // pedido novo recomeça a conta
            v.VigiaPediuReabertura(t + 100_000);
            Require(v.CliqueOcupado(t + 100_000 + 6_000), "O segundo pedido da vigia não voltou a ocupar o clique.");
        }
        Require(Viewer.ParseMpvStatus("STREEMU_MPV_STATUS -0.012 9 2") is { AudioVideoMs: -12, RenderDrops: 9, DecoderDrops: 2, Fps: null }, "Linha de estado de 4 campos mal lida.");
        Require(Viewer.ParseMpvStatus("STREEMU_MPV_STATUS nan 0 0 0") is { AudioVideoMs: null, Fps: null }, "O avsync ainda sem medida não pode virar zero.");
        Require(Viewer.ParseMpvStatus("STREEMU_MPV_STATUS  0 0") == null && Viewer.ParseMpvStatus("VO: [gpu-next] 1280x720") == null
            && Viewer.ParseMpvStatus("STREEMU_MPV_STATUS 0.1 a b 60") == null, "Aceitou uma linha que não é de estado.");
        Require(Viewer.StatusLogText(cheia!).Contains("-250 ms") && Viewer.StatusLogText(cheia!).Contains("120 FPS"), "Texto do log sem o avsync ou os FPS.");
        // a sincronia vai para o log uma vez a cada 10 s, não a cada linha
        long ultimo = 0;
        var cada = TimeSpan.FromSeconds(10);
        Require(Viewer.StatusLogDue(ref ultimo, 5_000, cada) && !Viewer.StatusLogDue(ref ultimo, 6_000, cada) && !Viewer.StatusLogDue(ref ultimo, 14_999, cada)
            && Viewer.StatusLogDue(ref ultimo, 15_000, cada) && !Viewer.StatusLogDue(ref ultimo, 15_001, cada), "A sincronia do mpv não sai a cada 10 s.");
        // o aviso: o motivo provável e a próxima ação; a dica dos 60 FPS só quando a live passa disso
        var srt120 = new Viewer.PlayerDrop(true, 120, 112).Notice();
        Require(srt120.Contains("Entre de novo") && srt120.Contains("60 FPS"), "Aviso do player que não acompanhou sem a próxima ação.");
        Require(!new Viewer.PlayerDrop(true, 60, 5).Notice().Contains("60 FPS") && new Viewer.PlayerDrop(true, null, 5).Notice().Contains("baixar a qualidade"), "Dica de 60 FPS numa live que já é de 60.");
        var conexao = new Viewer.PlayerDrop(false, 120, 5).Notice();
        Require(conexao.Contains("A conexão caiu") && conexao.Contains("Entre de novo") && conexao.Contains("internet de quem transmite") && !conexao.Contains("player") && !conexao.Contains("FPS"),
            "Aviso da conexão que caiu culpa o player ou dá dica de FPS.");
        // quem é "player que não acompanhou": o SRT estourado E (atraso de áudio menos vídeo > 2 s, para qualquer lado, ou descartes subindo); o SRT sozinho é a conexão
        Viewer.Direct3DSample Amostra(int? av, int render = 0, int decoder = 0) => new(av, render, decoder);
        Require(Viewer.PlayerFellBehind(true, Amostra(2600), 0) && Viewer.PlayerFellBehind(true, Amostra(-2600), 0), "SRT estourado com atraso grande não acusou o player.");
        Require(Viewer.PlayerFellBehind(true, Amostra(50, 40), 10) && Viewer.PlayerFellBehind(true, null, 25), "SRT estourado com descartes subindo não acusou o player.");
        Require(!Viewer.PlayerFellBehind(true, Amostra(2000), 9) && !Viewer.PlayerFellBehind(true, Amostra(-250), 0) && !Viewer.PlayerFellBehind(true, null, 0)
            && !Viewer.PlayerFellBehind(true, Amostra(null), 0), "SRT estourado sem atraso nem descartes subindo acusou o player.");
        Require(!Viewer.PlayerFellBehind(false, Amostra(9000), 500), "Atraso sem sinal do SRT acusou o player (é a conexão).");
    }

    /// <summary>
    /// Lê um arquivo que o player falso está gravando. O <c>File.ReadAllLines</c> nega escrita enquanto lê: o <c>AppendAllText</c> do falso estourava,
    /// o servidor do pipe morria e nenhum comando depois disso era contado ("Tempo limite", 2 em 40 rodadas medidas em 2026-12-23).
    /// </summary>
    static string[] LerLinhas(string caminho)
    {
        using var leitor = new StreamReader(new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var linhas = new List<string>();
        while (leitor.ReadLine() is { } linha) linhas.Add(linha);
        return linhas.ToArray();
    }

    static string ReadTrace(string path)
    {
        try { return string.Join(',', LerLinhas(path)); }
        catch (IOException) { return ""; }
    }

    static async Task Until(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            if (elapsed.Elapsed.TotalSeconds > 10) {
                Console.WriteLine(Diagnostico());
                throw new Exception("Tempo limite esperando o player.");
            }
            await Task.Delay(20);
        }
    }

    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    sealed class Tap : IDisposable { public void Dispose() { } }
}

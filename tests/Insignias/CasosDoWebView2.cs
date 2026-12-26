using System.ComponentModel;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Streemu.Telemetria;
using Streemu.Ui.Web;
using Streemu.Util;
using R = Streemu.Ui.Web.ResultadoDaInstalacao;

// Instalar o WebView2 sem sair do app (spec 053, 4.10), tudo simulado: nada é baixado da rede, nada é executado e o runtime deste PC não é tocado. A assinatura é conferida em arquivos que o PC já tem.
static class CasosDoWebView2
{
    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    /// <summary>Uma instalação de mentira: por padrão baixa, confere, roda (saída 0) e o runtime aparece.</summary>
    sealed class Falsa : IDisposable
    {
        public readonly string Raiz = Path.Combine(Path.GetTempPath(), "streemu-caso-webview2-" + Guid.NewGuid().ToString("N"));
        public bool Runtime, Autentico = true, ApareceAoRodar = true;
        public int Baixadas, Conferidas, Execucoes, Saida;
        public string? Exe;
        public Func<CancellationToken, Task>? Baixando;
        public Func<Task<int>>? Rodando;
        public Exception? ErroAoBaixar, ErroAoRodar, ErroAoConferir;
        public Action<string>? AoConferir, AoRodar;
        public PrazosDaInstalacao Prazos = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(10));

        public Falsa() => Directory.CreateDirectory(Raiz);

        public InstaladorDoWebView2 Criar() => new(
            async (destino, andamento, token) =>
            {
                Baixadas++;
                if (ErroAoBaixar != null) throw ErroAoBaixar;
                if (Baixando != null) await Baixando(token);
                andamento.Report(50);
                await File.WriteAllTextAsync(destino, "falso", token);
            },
            aberto => { Conferidas++; AoConferir?.Invoke(aberto.Name); if (ErroAoConferir != null) throw ErroAoConferir; return Autentico; },
            exe =>
            {
                Execucoes++; Exe = exe; AoRodar?.Invoke(exe);
                if (ErroAoRodar != null) throw ErroAoRodar;
                if (ApareceAoRodar) Runtime = true;
                return Rodando?.Invoke() ?? Task.FromResult(Saida);
            },
            () => Runtime, Prazos, Raiz);

        public void Dispose() { try { Directory.Delete(Raiz, true); } catch (IOException) { } }
    }

    static R Instalar(Falsa f, CancellationToken token = default) => f.Criar().InstalarAsync(null, token).GetAwaiter().GetResult();

    static void SemContexto(Action corpo)
    {
        var antes = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null); // o caso bloqueia esperando: a continuação não pode voltar para a thread dele
        try { corpo(); }
        finally { SynchronizationContext.SetSynchronizationContext(antes); }
    }

    /// <summary>O fluxo do cartão com tudo anotado.</summary>
    sealed class Cena
    {
        public readonly Falsa F = new();
        public bool Parado = true;
        public string? Conta = "c-a";
        public string? ErroAoGravar;
        public int Gravados, Recusas;
        public readonly List<string> Eventos = new();
        public readonly FluxoDoWebView2 Fluxo;

        public Cena(OrigemWebView2 origem = OrigemWebView2.Convite)
        {
            Fluxo = new FluxoDoWebView2(F.Criar(), origem, () =>
                {
                    Exige(F.Runtime, "o aceite nunca pode ser gravado sem o runtime");
                    Gravados++; return Task.FromResult(ErroAoGravar);
                }, () => Parado, () => Recusas++,
                (acao, motivo, duracao) => Eventos.Add(InstalacaoWebView2.Evento(acao, origem, motivo, duracao).ToJsonString()), () => Conta);
        }

        public void Esperar() => Fluxo.Trabalho.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        public string Acoes => string.Join(",", Eventos.Select(e => System.Text.Json.Nodes.JsonNode.Parse(e)!["acao"]!.GetValue<string>()));
    }

    sealed class Transporte(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? Pedido;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) { Pedido = request; return Task.FromResult(responder(request)); }
    }

    public static void Registrar(Action<string, Action> caso)
    {
        caso("webview2-instala-e-apaga-a-pasta", () =>
        {
            using var f = new Falsa();
            var sobra = Path.Combine(f.Raiz, InstaladorDoWebView2.PrefixoDaPasta + "velha");
            Directory.CreateDirectory(sobra); File.WriteAllText(Path.Combine(sobra, "x"), "x");
            var etapas = new List<EtapaDaInstalacao>();
            bool travado = false;
            f.AoConferir = exe => travado = !Escreve(exe);
            f.AoRodar = exe => travado &= !Escreve(exe);
            var r = f.Criar().InstalarAsync(new Direto(a => { lock (etapas) etapas.Add(a.Etapa); }), default).GetAwaiter().GetResult();
            Exige(r == R.Instalado && f.Baixadas == 1 && f.Conferidas == 1 && f.Execucoes == 1, $"sucesso: {r}");
            Exige(travado, "o arquivo tem de ficar travado contra escrita da conferência até o processo iniciar");
            Exige(Path.GetFileName(f.Exe) == InstaladorDoWebView2.NomeDoArquivo && Path.GetFileName(Path.GetDirectoryName(f.Exe))!.StartsWith(InstaladorDoWebView2.PrefixoDaPasta), f.Exe!);
            Exige(Directory.GetDirectories(f.Raiz).Length == 0, "a pasta do download e as sobras antigas saem no fim");
            Exige(etapas.Distinct().SequenceEqual([EtapaDaInstalacao.Baixando, EtapaDaInstalacao.Conferindo, EtapaDaInstalacao.Instalando]), string.Join(",", etapas));
            Exige(InstaladorDoWebView2.Argumentos == "/silent /install", "os argumentos oficiais");
        });

        caso("webview2-ja-instalado-nao-baixa", () =>
        {
            using var f = new Falsa { Runtime = true };
            Exige(Instalar(f) == R.Instalado && f.Baixadas == 0 && f.Execucoes == 0, "quem instalou por fora não baixa nada");
        });

        caso("webview2-cada-falha", () =>
        {
            void Um(string nome, R esperado, Action<Falsa> preparar, bool executa = false)
            {
                using var f = new Falsa { ApareceAoRodar = false };
                preparar(f);
                var r = Instalar(f);
                Exige(r == esperado, $"{nome}: esperado {esperado}, veio {r}");
                Exige(f.Execucoes == (executa ? 1 : 0), $"{nome}: execuções {f.Execucoes}");
            }
            Um("sem internet", R.SemInternet, f => f.ErroAoBaixar = new HttpRequestException(HttpRequestError.NameResolutionError, "x"));
            Um("sem conexão", R.SemInternet, f => f.ErroAoBaixar = new HttpRequestException(HttpRequestError.ConnectionError, "x"));
            Um("servidor respondeu erro", R.BaixarFalhou, f => f.ErroAoBaixar = new HttpRequestException("x", null, HttpStatusCode.ServiceUnavailable));
            Um("disco", R.BaixarFalhou, f => f.ErroAoBaixar = new IOException("x"));
            Um("prazo do download", R.Tempo, f => { f.Baixando = t => Task.Delay(Timeout.Infinite, CancellationToken.None); f.Prazos = f.Prazos with { Baixar = TimeSpan.FromMilliseconds(80) }; });
            Um("assinatura inválida", R.Assinatura, f => f.Autentico = false);
            Um("conferência que lança", R.Assinatura, f => f.ErroAoConferir = new InvalidOperationException("x"));
            Um("UAC cancelado", R.UacCancelado, f => f.ErroAoRodar = new Win32Exception(1223), executa: true);
            foreach (int erro in new[] { 740, 5, 225, 1260 })
                Um($"bloqueio {erro}", R.Bloqueado, f => f.ErroAoRodar = new Win32Exception(erro), executa: true);
            Um("saída com erro e sem runtime", R.InstaladorFalhou, f => f.Saida = 1, executa: true);
            Um("saída 0 e sem runtime", R.RuntimeAusente, _ => { }, executa: true);
            Um("saída com erro e com runtime", R.Instalado, f => { f.Saida = 1; f.ApareceAoRodar = true; }, executa: true);
        });

        caso("webview2-prazo-e-cancelamento-nao-matam-o-instalador", () =>
        {
            var rodando = new TaskCompletionSource<int>();
            using var f = new Falsa { ApareceAoRodar = false };
            f.Rodando = () => rodando.Task;
            f.Prazos = f.Prazos with { Instalar = TimeSpan.FromMilliseconds(80) };
            var instalador = f.Criar();
            Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.Tempo, "prazo da instalação");
            Exige(instalador.EmExecucao is { IsCompleted: false }, "o app só deixa de esperar: o instalador segue rodando");
            Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.Tempo && f.Execucoes == 1 && f.Baixadas == 1, "tentar de novo com ele rodando espera, sem baixar nem abrir outro");
            f.Prazos = f.Prazos with { Instalar = TimeSpan.FromSeconds(5) };
            using var cancelar = new CancellationTokenSource(200);
            instalador = f.Criar();
            Exige(instalador.InstalarAsync(null, cancelar.Token).GetAwaiter().GetResult() == R.Desistiu && instalador.EmExecucao is { IsCompleted: false }, "cancelar no meio da instalação também");
            rodando.SetResult(0);
            using var jaCancelado = new CancellationTokenSource();
            jaCancelado.Cancel();
            using var g = new Falsa();
            Exige(Instalar(g, jaCancelado.Token) == R.Desistiu && g.Baixadas == 0, "cancelado antes de começar");
        });

        caso("webview2-download-so-https-e-com-teto", () =>
        {
            using var f = new Falsa();
            var endereco = new Uri(InstaladorDoWebView2.Endereco);
            Exige(endereco.Scheme == "https" && endereco.Host == "go.microsoft.com", "o endereço oficial");
            void Baixar(Transporte t, string nome) => InstaladorDoWebView2.BaixarAsync(t, endereco, Path.Combine(f.Raiz, nome), null, default).GetAwaiter().GetResult();
            void Recusa(string nome, Func<HttpRequestMessage, HttpResponseMessage> responder)
            {
                try { Baixar(new Transporte(responder), nome); }
                catch (Exception e) when (e is InvalidDataException or HttpRequestException) { return; }
                throw new Exception($"deveria recusar: {nome}");
            }
            var bom = new Transporte(pedido => new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]), RequestMessage = pedido });
            Baixar(bom, "bom");
            Exige(File.ReadAllBytes(Path.Combine(f.Raiz, "bom")).Length == 3, "gravou");
            Exige(!bom.Pedido!.Headers.Any(), "sem cabeçalho nenhum: nada que identifique a pessoa");
            Recusa("http", _ => new(HttpStatusCode.OK) { Content = new ByteArrayContent([1]), RequestMessage = new(HttpMethod.Get, "http://exemplo.invalid/x.exe") });
            Recusa("redirecionado sem seguir", p => new(HttpStatusCode.Found) { RequestMessage = p });
            Recusa("vazio", p => new(HttpStatusCode.OK) { Content = new ByteArrayContent([]), RequestMessage = p });
            Recusa("grande", p => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[InstaladorDoWebView2.TetoDoDownload + 1]), RequestMessage = p });
        });

        caso("webview2-executa-com-o-arquivo-travado", () =>
        {
            // o Executar de verdade, com um programa inofensivo do Windows no lugar do instalador: o arquivo aberto (FileShare.Read) não pode impedir o processo de iniciar
            var pasta = Directory.CreateTempSubdirectory("streemu-caso-executar-").FullName;
            try
            {
                var exe = Path.Combine(pasta, "inofensivo.exe");
                File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), exe);
                Task<int> saida;
                using (new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read)) saida = InstaladorDoWebView2.Executar(exe);
                Exige(saida.WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult() != 0, "o where.exe não conhece /silent /install e sai com erro");
            }
            finally { try { Directory.Delete(pasta, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        });

        caso("webview2-simulacao-sem-rede", () =>
        {
            var antes = Environment.GetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2");
            Environment.SetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2", "1");
            try
            {
                var etapas = new List<EtapaDaInstalacao>();
                var r = InstaladorDoWebView2.DeVerdade().InstalarAsync(new Direto(a => { lock (etapas) etapas.Add(a.Etapa); }), default).GetAwaiter().GetResult();
                Exige(r == R.RuntimeAusente, $"a simulação termina em runtime_ausente, veio {r}");
                Exige(etapas.Count(e => e == EtapaDaInstalacao.Baixando) >= 4 && etapas.Contains(EtapaDaInstalacao.Instalando), "passos de andamento para ver o cartão");
                Exige(!AmbienteWeb.Disponivel() && !AmbienteWeb.Reler(), "o PC continua sem o runtime");
            }
            finally { Environment.SetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2", antes); AmbienteWeb.ReiniciarParaTeste(); }
        });

        caso("webview2-cartao-sucesso-e-erro-ao-gravar", () => SemContexto(() =>
        {
            var c = new Cena { ErroAoGravar = "Sem conexão. Tente de novo." };
            using var _ = c.F;
            c.Fluxo.Instalar(); c.Esperar();
            Exige(c.Fluxo.Estado == EstadoDoCartao.Falhou && c.Fluxo.Motivo == "Sem conexão. Tente de novo." && c.Gravados == 1, $"erro ao gravar: {c.Fluxo.Estado} {c.Fluxo.Motivo}");
            c.ErroAoGravar = null;
            c.Fluxo.Instalar(); c.Esperar();
            Exige(c.Fluxo.Estado == EstadoDoCartao.Fechado && c.Gravados == 2 && c.F.Baixadas == 1 && c.Fluxo.NaoVoltaNaSessao, "tentar de novo passa pela detecção e só grava");
            Exige(c.Recusas == 0 && c.Acoes == "aceito,instalado,instalado", c.Acoes);
        }));

        caso("webview2-cartao-falha-nunca-grava", () => SemContexto(() =>
        {
            foreach (var origem in new[] { OrigemWebView2.Convite, OrigemWebView2.Sistema })
            {
                var c = new Cena(origem);
                using var _ = c.F;
                c.F.Autentico = false;
                c.Fluxo.Instalar(); c.Esperar();
                Exige(c.Fluxo.Estado == EstadoDoCartao.Falhou && c.Fluxo.Motivo == ConviteInterfaceNova.MotivoDaInstalacao(R.Assinatura) && c.Gravados == 0 && c.F.Execucoes == 0, "falha");
                c.Fluxo.Fechar(pelaPessoa: true);
                Exige(c.Recusas == (origem == OrigemWebView2.Convite ? 1 : 0) && c.Fluxo.NaoVoltaNaSessao, $"{origem}: 'Agora não' na falha só é recusa gravada no convite ({c.Recusas})");
                Exige(c.Acoes == "aceito,falhou,recusado" && c.Eventos[1].Contains("\"motivo\":\"assinatura\""), c.Acoes);
            }
        }));

        caso("webview2-cartao-recusa-na-oferta", () => SemContexto(() =>
        {
            var c = new Cena();
            using var _ = c.F;
            c.Fluxo.Fechar(pelaPessoa: true);
            Exige(c.Recusas == 1 && c.Gravados == 0 && c.F.Baixadas == 0 && c.Acoes == "recusado", "Agora não");
            c.Fluxo.Instalar(); c.Esperar();
            Exige(c.F.Baixadas == 0, "cartão fechado não instala");
            var live = new Cena();
            using var __ = live.F;
            live.Fluxo.Fechar(pelaPessoa: false);
            Exige(live.Recusas == 0 && !live.Fluxo.NaoVoltaNaSessao && live.Acoes == "", "a live fechando a oferta não grava nada e o convite volta");
        }));

        caso("webview2-cartao-live-e-cancelar-no-meio", () => SemContexto(() =>
        {
            // no meio do download e no meio da instalação: por live ou transferência (não grava, volta depois) e pela pessoa (não grava recusa, não volta)
            foreach (bool instalando in new[] { false, true })
            foreach (bool pessoa in new[] { false, true })
            {
                var c = new Cena();
                using var _ = c.F;
                var chegou = new TaskCompletionSource();
                var rodando = new TaskCompletionSource<int>();
                if (instalando) { c.F.ApareceAoRodar = false; c.F.Rodando = () => { chegou.TrySetResult(); return rodando.Task; }; }
                else c.F.Baixando = t => { chegou.TrySetResult(); return Task.Delay(Timeout.Infinite, t); };
                c.Fluxo.Instalar();
                Exige(c.Fluxo.Estado == EstadoDoCartao.Trabalhando, "resposta imediata ao clique");
                chegou.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                c.Fluxo.Fechar(pelaPessoa: pessoa);
                c.Esperar();
                Exige(c.Gravados == 0 && c.Recusas == 0 && c.Fluxo.NaoVoltaNaSessao == pessoa && c.Acoes == "aceito,cancelado", $"instalando={instalando} pessoa={pessoa}: {c.Acoes}");
                Exige(c.F.Execucoes == (instalando ? 1 : 0), "cancelado no download, nada é executado");
                rodando.TrySetResult(0);
            }
            var tarde = new Cena();
            using var __ = tarde.F;
            tarde.F.AoRodar = _ => tarde.Parado = false; // a transferência começa e a janela ainda não viu
            tarde.Fluxo.Instalar(); tarde.Esperar();
            Exige(tarde.Gravados == 0 && tarde.Fluxo.Estado == EstadoDoCartao.Fechado && !tarde.Fluxo.NaoVoltaNaSessao && tarde.Recusas == 0, "instalou já em live: não grava e volta depois");
            var outra = new Cena();
            using var ____ = outra.F;
            outra.F.AoRodar = _ => outra.Conta = "c-b";
            outra.Fluxo.Instalar(); outra.Esperar();
            Exige(outra.Gravados == 0 && outra.Recusas == 0 && outra.Fluxo.Estado == EstadoDoCartao.Fechado, "a conta mudou durante a instalação: o aceite não cai na outra");
            var antes = new Cena { Parado = false };
            using var ___ = antes.F;
            antes.Fluxo.Instalar(); antes.Esperar();
            Exige(antes.F.Baixadas == 0 && antes.Gravados == 0 && antes.Acoes == "", "clique já em live: nada começa");
        }));

        caso("webview2-textos-dos-motivos", () =>
        {
            var esperados = new Dictionary<R, (string Codigo, string Texto)>
            {
                [R.SemInternet] = ("sem_internet", "Sem conexão com a Microsoft. Confira a internet e tente de novo."),
                [R.BaixarFalhou] = ("baixar_falhou", "O download da Microsoft falhou. Tente de novo em instantes."),
                [R.Tempo] = ("tempo", "Demorou demais. Espere alguns minutos e tente de novo."),
                [R.Assinatura] = ("assinatura", "O arquivo não veio da Microsoft e foi apagado. Tente em outra rede ou pela página oficial."),
                [R.Bloqueado] = ("bloqueado", "O Windows ou o antivírus bloqueou a instalação. Tente pela página da Microsoft."),
                [R.UacCancelado] = ("uac_cancelado", "O pedido do Windows foi cancelado. Tente de novo e escolha Sim."),
                [R.InstaladorFalhou] = ("instalador_falhou", "A instalação não terminou. Reinicie o PC e tente de novo."),
                [R.RuntimeAusente] = ("runtime_ausente", $"Instalou, mas o Windows ainda não achou. Feche e abra o {UiBrand.Name}."),
            };
            foreach (var (r, (codigo, texto)) in esperados)
                Exige(InstaladorDoWebView2.Codigo(r) == codigo && ConviteInterfaceNova.MotivoDaInstalacao(r) == texto, $"{r}: {InstaladorDoWebView2.Codigo(r)} / {ConviteInterfaceNova.MotivoDaInstalacao(r)}");
            Exige(InstaladorDoWebView2.Codigo(R.Instalado) == "instalado" && InstaladorDoWebView2.Codigo(R.Desistiu) == "desistiu", "os outros códigos");
            Exige(ConviteInterfaceNova.PaginaDaMicrosoft == "https://developer.microsoft.com/microsoft-edge/webview2/consumer/", "a página oficial");
        });

        caso("webview2-telemetria-campos-exatos", () =>
        {
            string E(AcaoWebView2 a, R? m = null, double? s = null) => InstalacaoWebView2.Evento(a, OrigemWebView2.Convite, m, s is { } v ? TimeSpan.FromSeconds(v) : null).ToJsonString();
            Exige(E(AcaoWebView2.Oferecido, R.Tempo, 3) == "{\"acao\":\"oferecido\",\"origem\":\"convite\"}", E(AcaoWebView2.Oferecido, R.Tempo, 3));
            foreach (var a in new[] { AcaoWebView2.Aceito, AcaoWebView2.Recusado, AcaoWebView2.Cancelado })
                Exige(E(a, R.Tempo, 3) == $"{{\"acao\":\"{InstalacaoWebView2.Codigo(a)}\",\"origem\":\"convite\"}}", E(a, R.Tempo, 3));
            Exige(E(AcaoWebView2.Instalado, R.Tempo, 42.7) == "{\"acao\":\"instalado\",\"origem\":\"convite\",\"duracao_s\":42}", E(AcaoWebView2.Instalado, R.Tempo, 42.7));
            Exige(E(AcaoWebView2.Falhou, R.UacCancelado, 5) == "{\"acao\":\"falhou\",\"origem\":\"convite\",\"motivo\":\"uac_cancelado\",\"duracao_s\":5}", E(AcaoWebView2.Falhou, R.UacCancelado, 5));
            var saidas = new List<string>();
            var registro = new RegistroWebView2((t, d) => saidas.Add(t + " " + d["origem"]));
            registro.Registrar(AcaoWebView2.Oferecido, OrigemWebView2.Convite);
            registro.Registrar(AcaoWebView2.Oferecido, OrigemWebView2.Convite);
            registro.Registrar(AcaoWebView2.Oferecido, OrigemWebView2.Sistema);
            registro.Registrar(AcaoWebView2.Aceito, OrigemWebView2.Convite);
            registro.Registrar(AcaoWebView2.Aceito, OrigemWebView2.Convite);
            Exige(saidas.Count == 4 && saidas.All(s => s.StartsWith("webview2_instalacao ")), "oferecido uma vez por origem; o resto sempre: " + string.Join("|", saidas));
            new RegistroWebView2((_, _) => throw new IOException("x")).Registrar(AcaoWebView2.Aceito, OrigemWebView2.Sistema); // falha de telemetria não sai daqui
        });

        caso("webview2-assinatura-da-microsoft", () =>
        {
            var microsoft = BinarioDaMicrosoft();
            var pasta = Directory.CreateTempSubdirectory("streemu-caso-assinatura-").FullName;
            try
            {
                Exige(!Conferir(System.Reflection.Assembly.GetExecutingAssembly().Location), "exe sem assinatura tem de reprovar");
                var outro = BinarioDeOutraEmpresa();
                if (outro != null) Exige(!Conferir(outro), "assinado por outra empresa tem de reprovar: " + Path.GetFileName(outro));
                else Console.WriteLine("      (pulado: não achei exe assinado por outra empresa)");
                if (microsoft == null) { Console.WriteLine("      (pulado: não achei o Edge nem o WebView2 neste PC para a assinatura da Microsoft)"); return; }
                Exige(Conferir(microsoft), "binário da Microsoft com assinatura embutida deveria passar: " + Path.GetFileName(microsoft));
                var adulterado = Path.Combine(pasta, "adulterado.exe");
                var bytes = File.ReadAllBytes(microsoft);
                bytes[bytes.Length / 2] ^= 0x01;
                File.WriteAllBytes(adulterado, bytes);
                Exige(!Conferir(adulterado), "um byte mudado tem de reprovar");
            }
            finally { Directory.Delete(pasta, true); }
        });
    }

    static bool Conferir(string caminho)
    {
        using var f = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read);
        return AssinaturaMicrosoft.Conferir(f);
    }

    static string? BinarioDaMicrosoft()
    {
        var x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var edge = Path.Combine(x86, "Microsoft", "Edge", "Application", "msedge.exe");
        if (File.Exists(edge)) return edge;
        var webview = Path.Combine(x86, "Microsoft", "EdgeWebView", "Application");
        return Directory.Exists(webview) ? Directory.EnumerateDirectories(webview).Select(d => Path.Combine(d, "msedgewebview2.exe")).FirstOrDefault(File.Exists) : null;
    }

    /// <summary>Um exe com assinatura embutida de outra empresa: o Node (o build já o exige) ou o Git.</summary>
    static string? BinarioDeOutraEmpresa()
    {
        foreach (var pasta in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            foreach (var nome in new[] { "node.exe", "git.exe" })
            {
                try
                {
                    var caminho = Path.Combine(pasta, nome);
                    if (!File.Exists(caminho)) continue;
#pragma warning disable SYSLIB0057 // só para saber quem assinou
                    if (!X509Certificate.CreateFromSignedFile(caminho).Subject.Contains("O=Microsoft Corporation")) return caminho;
#pragma warning restore SYSLIB0057
                }
                catch (Exception) { /* sem assinatura: o próximo */ }
            }
        return null;
    }

    static bool Escreve(string caminho)
    {
        try { using var _ = new FileStream(caminho, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); return true; }
        catch (IOException) { return false; }
    }

    sealed class Direto(Action<AndamentoDaInstalacao> f) : IProgress<AndamentoDaInstalacao>
    {
        public void Report(AndamentoDaInstalacao v) => f(v);
    }
}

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
        public Action<string>? AoConferir, AoRodar, AoElevar;
        /// <summary>O registro falso, por raiz; o diagnóstico usa o mesmo <see cref="Runtime"/> e nunca acha o msedgewebview2.exe.</summary>
        public ChaveLida? NoPc, NoUsuario;
        public bool PodeElevar = true, ApareceAoElevar = true, ArquivoExiste;
        public Func<TimeSpan>? Relogio;
        public int Elevacoes, SaidaElevada;
        public Func<Task<int>>? Elevando;
        public Exception? ErroAoElevar;
        public EspacoDoWebView2? Espaco;
        public IProgress<int>? Andamento;
        public PrazosDaInstalacao Prazos = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(10));

        public Falsa() => Directory.CreateDirectory(Raiz);

        public InstaladorDoWebView2 Criar() => new(
            async (destino, andamento, token) =>
            {
                Baixadas++;
                Andamento = andamento;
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
            () => Runtime, Prazos, Raiz,
            new(new RegistroOrfaoDoWebView2(
                    onde => onde == ChaveDoWebView2.Maquina32 ? NoPc : onde == ChaveDoWebView2.Usuario ? NoUsuario : null,
                    () => Runtime, _ => ArquivoExiste, _ => [], [@"C:\Program Files\Microsoft\EdgeWebView\Application"]),
                !PodeElevar ? null : exe =>
                {
                    Elevacoes++; Exe = exe; AoElevar?.Invoke(exe);
                    if (ErroAoElevar != null) throw ErroAoElevar;
                    if (ApareceAoElevar) Runtime = true;
                    return Elevando?.Invoke() ?? Task.FromResult(SaidaElevada);
                }),
            Espaco, Relogio);

        /// <summary>O registro órfão só é visto na releitura de depois do instalador dizer "já instalado".</summary>
        public void OrfaSoNaReleitura() => AoRodar = _ => NoPc = Sumido;

        // o instalador pode estar apagando a pasta dele ao mesmo tempo, em outra thread (solta o arquivo quando o processo termina): o arquivo já sendo apagado dá acesso negado
        public void Dispose() => EspacoDoWebView2.Apagar(Raiz);
    }

    static readonly ChaveLida Sumido = new("159.0.4402.78", @"C:\Program Files (x86)\Microsoft\EdgeWebView\Application");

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

    /// <summary>A lista de etapas do cartão numa linha: B, C, P(ermissão), I, V e + feita, * atual, . pendente, x falhou.</summary>
    static string Marcas(EtapasDaInstalacao etapas) => string.Join(" ", etapas.Linhas.Select(l => $"{"BCPIV"[(int)l.Etapa]}{".*+x"[(int)l.Marca]}"));

    /// <summary>Roda o instalador falso alimentando a lista como o cartão faz e devolve cada desenho por que ela passou.</summary>
    static (R Resultado, List<string> Fotos, EtapasDaInstalacao Etapas) Percorrer(Falsa f, bool previsto = false)
    {
        var etapas = new EtapasDaInstalacao();
        etapas.Recomecar(previsto);
        var fotos = new List<string>();
        void Foto() { if (etapas.Comecou && fotos.LastOrDefault() != Marcas(etapas)) fotos.Add(Marcas(etapas)); }
        var r = f.Criar().InstalarAsync(new Direto(a => { lock (fotos) { etapas.Andar(a); Foto(); } }), default).GetAwaiter().GetResult();
        if (r == R.Instalado) etapas.Concluir(); else etapas.Falhar(r);
        Foto();
        return (r, fotos, etapas);
    }

    public static void Registrar(Action<string, Action> caso)
    {
        caso("webview2-etapas-no-caminho-direto", () =>
        {
            using var f = new Falsa();
            var (r, fotos, _) = Percorrer(f);
            Exige(r == R.Instalado && string.Join(" | ", fotos) == "B* C. I. V. | B+ C* I. V. | B+ C+ I* V. | B+ C+ I+ V* | B+ C+ I+ V+", string.Join(" | ", fotos));
        });

        caso("webview2-etapas-com-o-conserto-desde-o-comeco", () =>
        {
            using var f = new Falsa { NoPc = Sumido };
            var (r, fotos, _) = Percorrer(f, previsto: true);
            Exige(r == R.Instalado && string.Join(" | ", fotos) == "B* C. P. I. V. | B+ C* P. I. V. | B+ C+ P* I. V. | B+ C+ P+ I* V. | B+ C+ P+ I+ V* | B+ C+ P+ I+ V+", string.Join(" | ", fotos));
        });

        caso("webview2-etapas-conserto-descoberto-no-meio", () =>
        {
            using var f = new Falsa { Saida = InstaladorDoWebView2.JaInstalado, ApareceAoRodar = false };
            f.OrfaSoNaReleitura();
            var (r, fotos, _) = Percorrer(f);
            Exige(r == R.Instalado && string.Join(" | ", fotos) == "B* C. I. V. | B+ C* I. V. | B+ C+ I* V. | B+ C+ I+ V* | B+ C+ P* I. V. | B+ C+ P+ I* V. | B+ C+ P+ I+ V* | B+ C+ P+ I+ V+",
                "a permissão entra, instalar volta a pendente e nada vira falha: " + string.Join(" | ", fotos));
        });

        caso("webview2-etapas-na-falha-marcam-onde-parou", () =>
        {
            void Um(string nome, R esperado, string fim, Action<Falsa> preparar)
            {
                using var f = new Falsa { ApareceAoRodar = false, ApareceAoElevar = false };
                preparar(f);
                var (r, _, etapas) = Percorrer(f);
                Exige(r == esperado && Marcas(etapas) == fim && etapas.Atual == null && etapas.Comando == null, $"{nome}: {r}, {Marcas(etapas)}");
            }
            Um("download", R.BaixarFalhou, "Bx C. I. V.", f => f.ErroAoBaixar = new IOException("x"));
            Um("assinatura", R.Assinatura, "B+ Cx I. V.", f => f.Autentico = false);
            Um("instalador com erro", R.InstaladorFalhou, "B+ C+ Ix V.", f => f.Saida = 1);
            Um("já instalado e sem administrador", R.InstaladorFalhou, "B+ C+ Ix V.", f => { f.Saida = InstaladorDoWebView2.JaInstalado; f.PodeElevar = false; });
            Um("saiu bem e não apareceu", R.RuntimeAusente, "B+ C+ I+ Vx", _ => { });
            Um("saiu bem com administrador e não apareceu", R.RuntimeAusente, "B+ C+ P+ I+ Vx", f => f.NoPc = Sumido);
            Um("pedido recusado", R.UacCancelado, "B+ C+ Px I. V.", f => { f.NoPc = Sumido; f.ErroAoElevar = new System.ComponentModel.Win32Exception(1223); });
            Um("conserto falhou", R.ConsertoFalhou, "B+ C+ P+ Ix V.", f => { f.NoPc = Sumido; f.SaidaElevada = 1; });
            Um("já instalado com os arquivos no lugar", R.NaoAbriu, "B+ C+ I+ V.", f => f.Saida = InstaladorDoWebView2.JaInstalado);
            Um("os arquivos voltam antes do pedido", R.NaoAbriu, "B+ C+ I. V.", f => { f.NoPc = Sumido; f.AoConferir = _ => f.ArquivoExiste = true; });
            using var cheio = new Falsa();
            cheio.Espaco = new EspacoDoWebView2(_ => 800L << 20, cheio.Raiz, cheio.Raiz, Path.Combine(cheio.Raiz, "atualizacao"), () => null, () => false);
            var (semEspaco, fotos, parada) = Percorrer(cheio);
            Exige(semEspaco == R.SemEspaco && !parada.Comecou && fotos.Count == 0, "sem espaço antes de baixar não há etapa a mostrar");
        });

        caso("webview2-etapas-com-o-runtime-achado-apesar-do-erro", () =>
        {
            foreach (bool elevado in new[] { false, true })
            {
                using var f = new Falsa { Saida = 1, SaidaElevada = 1, NoPc = elevado ? Sumido : null };
                var (r, _, etapas) = Percorrer(f);
                Exige(r == R.Instalado && Marcas(etapas) == (elevado ? "B+ C+ P+ I+ V+" : "B+ C+ I+ V+"), $"quem decide é a detecção: {r}, {Marcas(etapas)}");
            }
        });

        caso("webview2-etapas-recomecam-limpas-e-descricao", () =>
        {
            var e = new EtapasDaInstalacao();
            e.Recomecar(conserto: true);
            e.Andar(new(EtapaDaInstalacao.Instalando));
            Exige(Marcas(e) == "B+ C+ I* V.", "previu conserto e não houve: a permissão não vira feita: " + Marcas(e));
            Exige(e.Comando == "MicrosoftEdgeWebview2Setup.exe /silent /install", e.Comando ?? "nulo");
            e.Andar(new(EtapaDaInstalacao.PedindoPermissao, Conserto: true));
            Exige(e.Descricao == "Baixar da Microsoft: feito. Conferir a assinatura: feito. Clique em Sim no pedido do Windows: em andamento. Instalar o WebView2: pendente. Conferir se funcionou: pendente.", e.Descricao);
            e.Falhar();
            Exige(e.Descricao.Contains("Pedir permissão ao Windows: falhou."), e.Descricao);
            string parada = Marcas(e);
            e.Andar(new(EtapaDaInstalacao.Verificando));
            Exige(Marcas(e) == parada, "andamento atrasado depois da falha não muda nada");
            e.Recomecar(conserto: false);
            Exige(!e.Comecou && Marcas(e) == "B. C. I. V." && e.Comando == null && e.Porcento == null, "tentar de novo começa limpo: " + Marcas(e));
            e.Andar(new(EtapaDaInstalacao.Baixando, 40));
            Exige(e.Porcento == 40 && e.Comando == null, "baixando não há comando");
            e.Concluir();
            e.Andar(new(EtapaDaInstalacao.Baixando, 41));
            Exige(Marcas(e) == "B+ C+ I+ V+", "nem depois de concluir: " + Marcas(e));
        });

        caso("webview2-andamento-atrasado-nao-chega-ao-cartao", () => SemContexto(() =>
        {
            var c = new Cena();
            using var _ = c.F;
            c.F.Autentico = false;
            int chegou = 0;
            c.Fluxo.Andou += _ => Interlocked.Increment(ref chegou);
            c.Fluxo.Instalar(); c.Esperar();
            Exige(c.Fluxo.Estado == EstadoDoCartao.Falhou, c.Fluxo.Estado.ToString());
            Thread.Sleep(200);
            int antes = Volatile.Read(ref chegou);
            var velho = c.F.Andamento!;
            velho.Report(77);
            Thread.Sleep(200);
            Exige(Volatile.Read(ref chegou) == antes, "depois de falhar");
            c.F.Autentico = true;
            var baixando = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            c.F.Baixando = t => baixando.Task.WaitAsync(t);
            c.Fluxo.Instalar();
            SpinWait.SpinUntil(() => c.F.Baixadas == 2, 5000);
            Thread.Sleep(200);
            antes = Volatile.Read(ref chegou);
            velho.Report(88);
            Thread.Sleep(200);
            Exige(Volatile.Read(ref chegou) == antes, "a tentativa anterior não mexe na nova");
            c.Fluxo.Fechar(pelaPessoa: false);
            baixando.SetResult();
            c.Esperar();
            var novo = c.F.Andamento!;
            antes = Volatile.Read(ref chegou);
            novo.Report(99);
            Thread.Sleep(200);
            Exige(Volatile.Read(ref chegou) == antes, "nem depois de fechado");
        }));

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
            Exige(etapas.Distinct().SequenceEqual([EtapaDaInstalacao.Baixando, EtapaDaInstalacao.Conferindo, EtapaDaInstalacao.Instalando, EtapaDaInstalacao.Verificando]), string.Join(",", etapas));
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

        // O conserto de quando os arquivos do WebView2 sumiram (spec 053, 4.14). Registro, instalador, administrador e disco são todos falsos: nada do PC é lido nem mudado.

        caso("webview2-registro-orfao-regras", () =>
        {
            const string pasta = @"C:\Program Files (x86)\Microsoft\EdgeWebView\Application";
            const string padrao = @"C:\Program Files\Microsoft\EdgeWebView\Application";
            var boa = new ChaveLida("159.0.4402.78", pasta);
            var chaves = new Dictionary<ChaveDoWebView2, ChaveLida> { [ChaveDoWebView2.Maquina32] = boa };
            var arquivos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var versoes = new List<string>();
            bool runtime = false;
            Exception? aoLer = null, aoOlhar = null, aoListar = null;
            int leituras = 0;
            var r = new RegistroOrfaoDoWebView2(
                onde => { leituras++; if (aoLer != null) throw aoLer; return chaves.GetValueOrDefault(onde); },
                () => runtime,
                p => { if (aoOlhar != null) throw aoOlhar; return arquivos.Contains(p); },
                _ => aoListar != null ? throw aoListar : versoes,
                [padrao]);
            void Vale(ChaveDoWebView2 esperado, string nome) => Exige(r.Diagnosticar() == esperado, $"{nome}: {r.Diagnosticar()}");

            Vale(ChaveDoWebView2.Maquina32, "o caso medido na VM");
            runtime = true; Vale(ChaveDoWebView2.Nenhuma, "o app acha o runtime"); runtime = false;
            foreach (var pv in new[] { null, "", "0.0.0.0", "qualquer coisa" })
            {
                chaves[ChaveDoWebView2.Maquina32] = boa with { Pv = pv };
                Vale(ChaveDoWebView2.Nenhuma, $"pv '{pv}'");
            }
            chaves[ChaveDoWebView2.Maquina32] = boa with { Location = @"relativo\pasta" }; Vale(ChaveDoWebView2.Nenhuma, "location que não é caminho completo");
            chaves[ChaveDoWebView2.Maquina32] = boa with { Location = null }; Vale(ChaveDoWebView2.Maquina32, "sem location valem as pastas padrão");
            chaves[ChaveDoWebView2.Maquina32] = boa;
            arquivos.Add(Path.Combine(pasta, "159.0.4402.78", "msedgewebview2.exe")); Vale(ChaveDoWebView2.Nenhuma, "o exe está em location\\pv"); arquivos.Clear();
            versoes.Add(Path.Combine(padrao, "150.0.4000.1"));
            Vale(ChaveDoWebView2.Maquina32, "pasta de versão sem o exe");
            arquivos.Add(Path.Combine(padrao, "150.0.4000.1", "msedgewebview2.exe")); Vale(ChaveDoWebView2.Nenhuma, "há um exe de outra versão numa pasta padrão"); arquivos.Clear(); versoes.Clear();
            aoLer = new UnauthorizedAccessException(); Vale(ChaveDoWebView2.Nenhuma, "erro de leitura do registro"); aoLer = null;
            aoOlhar = new UnauthorizedAccessException(); Vale(ChaveDoWebView2.Nenhuma, "não deu para saber se o exe existe"); aoOlhar = null;
            aoListar = new IOException(); Vale(ChaveDoWebView2.Nenhuma, "não deu para listar as versões"); aoListar = null;
            chaves.Clear(); Vale(ChaveDoWebView2.Nenhuma, "sem chave");
            chaves[ChaveDoWebView2.Usuario] = boa; Vale(ChaveDoWebView2.Usuario, "só no HKCU");
            chaves[ChaveDoWebView2.Maquina64] = boa; Vale(ChaveDoWebView2.Usuario | ChaveDoWebView2.Maquina64, "HKCU e a visão de 64 bits");

            r.Esquecer(); leituras = 0;
            Exige(r.Conhecido() == r.Conhecido() && r.Conhecido() != ChaveDoWebView2.Nenhuma && leituras == 3, $"lê uma vez e guarda (o tique de 1 s pergunta): {leituras}");
            chaves.Clear();
            Exige(r.Conhecido() != ChaveDoWebView2.Nenhuma, "continua com o que leu");
            r.Esquecer();
            Exige(r.Conhecido() == ChaveDoWebView2.Nenhuma, "relê depois de Esquecer");
        });

        caso("webview2-pedido-elevado-inicia-com-o-arquivo-travado", () =>
        {
            var pasta = Directory.CreateTempSubdirectory("streemu-caso-elevado-").FullName;
            try
            {
                var exe = Path.Combine(pasta, "inofensivo.exe");
                File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), exe);
                var psi = InstaladorDoWebView2.PedidoElevado(exe);
                Exige(psi.FileName == exe && psi.Arguments == "/silent /install" && psi.UseShellExecute && psi.Verb == "runas", $"o próprio instalador com administrador: {psi.FileName} {psi.Arguments} {psi.Verb}");
                Exige(InstaladorDoWebView2.JaInstalado == -2147219416, "0x80040828");
                // o mesmo pedido sem o "runas" (o pedido do Windows só se prova na VM): o ShellExecute inicia o exe aberto com FileShare.Read
                psi.Verb = "";
                using var aberto = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var processo = System.Diagnostics.Process.Start(psi)!;
                Exige(processo.WaitForExit(20_000) && processo.ExitCode != 0, "o where.exe não conhece /silent /install e sai com erro");
            }
            finally { try { Directory.Delete(pasta, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        });

        caso("webview2-orfa-vai-direto-com-administrador", () =>
        {
            using var f = new Falsa { NoPc = Sumido, ApareceAoRodar = false };
            bool travado = false;
            f.AoElevar = exe => travado = !Escreve(exe);
            var etapas = new List<EtapaDaInstalacao>();
            var instalador = f.Criar();
            var r = instalador.InstalarAsync(new Direto(a => { lock (etapas) etapas.Add(a.Etapa); }), default).GetAwaiter().GetResult();
            Exige(r == R.Instalado && f.Execucoes == 0 && f.Elevacoes == 1 && travado, $"direto com administrador, arquivo travado: {r}, normal {f.Execucoes}, elevado {f.Elevacoes}, travado {travado}");
            Exige(instalador.OrfaDetectada && instalador.ConsertoElevado, "o que a telemetria leva");
            lock (etapas) Exige(etapas.Contains(EtapaDaInstalacao.PedindoPermissao), string.Join(",", etapas));
            Exige(Directory.GetDirectories(f.Raiz).Length == 0, "a pasta sai quando o processo termina");
        });

        caso("webview2-arquivo-fica-travado-ate-o-processo-elevado-terminar", () =>
        {
            var rodando = new TaskCompletionSource<int>();
            using var f = new Falsa { NoPc = Sumido, ApareceAoElevar = false };
            f.Elevando = () => rodando.Task;
            f.Prazos = f.Prazos with { Instalar = TimeSpan.FromMilliseconds(500) };
            var instalador = f.Criar();
            Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.Tempo, "o app deixa de esperar");
            var exe = f.Exe!;
            Exige(File.Exists(exe) && !Escreve(exe), "o processo ainda roda: o arquivo segue travado");
            Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.Tempo && f.Elevacoes == 1 && instalador.ConsertoElevado, "tentar de novo espera o que já roda, sem pedir de novo");
            rodando.SetResult(5);
            var fim = Environment.TickCount64 + 5000;
            while (File.Exists(exe) && Environment.TickCount64 < fim) Thread.Sleep(20);
            Exige(!File.Exists(exe), "terminou: solta e apaga");
        });

        caso("webview2-pedido-aberto-nao-abre-outro-e-cancelar-solta-na-hora", () =>
        {
            foreach (bool recusa in new[] { false, true })
            {
                // o Process.Start de verdade com "runas" bloqueia até a pessoa responder: o falso também
                using var chamou = new ManualResetEventSlim();
                using var resposta = new ManualResetEventSlim();
                using var f = new Falsa { NoPc = Sumido, ApareceAoElevar = !recusa };
                f.AoElevar = _ => { chamou.Set(); resposta.Wait(20_000); };
                if (recusa) f.ErroAoElevar = new Win32Exception(1223);
                var instalador = f.Criar();
                using var cancelar = new CancellationTokenSource();
                var primeira = instalador.InstalarAsync(null, cancelar.Token);
                Exige(chamou.Wait(5000), "o pedido não apareceu");
                cancelar.Cancel();
                Exige(primeira.Wait(5000) && primeira.Result == R.Desistiu, "cancelar solta na hora, com o pedido aberto");
                Exige(!instalador.ConsertoElevado, "o processo não iniciou");
                var exe = f.Exe!;
                Exige(File.Exists(exe) && !Escreve(exe), "com o pedido aberto o arquivo segue travado");
                Exige(instalador.EmExecucao is { IsCompleted: false } && instalador.Rodando, "há o que esperar para reler o runtime, e a atualização automática espera");
                var releu = instalador.EmExecucao!.ContinueWith(_ => { });
                var segunda = instalador.InstalarAsync(null, default);
                Exige(!segunda.Wait(300) && f.Elevacoes == 1, "a segunda tentativa espera o pedido aberto, sem abrir outro");
                resposta.Set();
                Exige(segunda.Wait(10_000) && segunda.Result == (recusa ? R.UacCancelado : R.Instalado), $"recusa {recusa}: {segunda.Result}");
                Exige(f.Elevacoes == 1 && f.Execucoes == 0 && instalador.ConsertoElevado == !recusa, $"um pedido só; com administrador {instalador.ConsertoElevado}");
                Exige(releu.Wait(5000) && !instalador.Rodando, "o instalador (ou a recusa) terminou: dá para reler");
                var fim = Environment.TickCount64 + 5000;
                while (File.Exists(exe) && Environment.TickCount64 < fim) Thread.Sleep(20);
                Exige(!File.Exists(exe), "terminou ou recusou: solta e apaga");
                if (recusa) Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.UacCancelado && f.Elevacoes == 2, "depois da recusa, um clique novo pede de novo");
            }
        });

        caso("webview2-tentar-de-novo-com-o-normal-rodando-conserta", () =>
        {
            foreach (var (saida, esperado, pedidos, baixadas) in new[] { (InstaladorDoWebView2.JaInstalado, R.Instalado, 1, 2), (1, R.InstaladorFalhou, 0, 1) })
            {
                var rodando = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var f = new Falsa { ApareceAoRodar = false };
                f.OrfaSoNaReleitura();
                f.Rodando = () => rodando.Task;
                f.Prazos = f.Prazos with { Instalar = TimeSpan.FromSeconds(2) }; // vale para as duas tentativas: o instalador nasce com ele
                var instalador = f.Criar();
                Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.Tempo, "o app deixa de esperar");
                var segunda = instalador.InstalarAsync(null, default);
                Exige(!segunda.Wait(100) && f.Execucoes == 1, "espera o que já roda");
                rodando.SetResult(saida);
                Exige(segunda.Wait(10_000) && segunda.Result == esperado, $"saída {saida}: {segunda.Result}");
                Exige(f.Execucoes == 1 && f.Elevacoes == pedidos && f.Baixadas == baixadas, $"saída {saida}: normal {f.Execucoes}, elevado {f.Elevacoes}, baixadas {f.Baixadas}");
            }
        });

        caso("webview2-pasta-com-mais-coisa-nao-eleva", () =>
        {
            void Plantar(string exe) => File.WriteAllText(Path.Combine(Path.GetDirectoryName(exe)!, "version.dll"), "x");
            using (var f = new Falsa { NoPc = Sumido })
            {
                f.AoConferir = Plantar;
                var instalador = f.Criar();
                Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.Bloqueado && f.Elevacoes == 0 && f.Execucoes == 0 && !instalador.ConsertoElevado, "direto: não eleva");
            }
            using (var g = new Falsa { ApareceAoRodar = false, Saida = InstaladorDoWebView2.JaInstalado })
            {
                g.AoRodar = exe => { g.NoPc = Sumido; Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(exe)!, "sobra")); };
                Exige(Instalar(g) == R.Bloqueado && g.Execucoes == 1 && g.Elevacoes == 0, "depois do caminho normal: também confere");
            }
        });

        caso("webview2-so-a-resposta-gasta-a-oferta-do-conserto", () =>
        {
            var agora = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
            Func<bool> orfa = () => true, sa = () => false;
            var estado = new AppState { OfertaWebView2AdiadaAte = agora.AddDays(3) };
            var primeira = new ConviteInterfaceNova.OfertaDoConserto(estado);
            Exige(!primeira.Adiada(agora, orfa), "registro órfão: aparece já");
            primeira.Mostrada(true);
            Exige(!primeira.Adiada(agora, sa) && !estado.ConsertoWebView2Oferecido, "na tela: não some sozinho e não gastou a vez");
            var reaberto = new ConviteInterfaceNova.OfertaDoConserto(estado); // o app fechou sem resposta
            Exige(!reaberto.Adiada(agora, orfa), "sem resposta: oferece de novo");
            reaberto.Mostrada(true);
            reaberto.Respondida();
            estado.OfertaWebView2AdiadaAte = agora.AddDays(7);
            Exige(estado.ConsertoWebView2Oferecido, "a resposta gasta a vez");
            Exige(reaberto.Adiada(agora, orfa) && new ConviteInterfaceNova.OfertaDoConserto(estado).Adiada(agora, orfa), "respondeu: vale o adiamento, nesta sessão e nas próximas");
            var comum = new AppState();
            var cartao = new ConviteInterfaceNova.OfertaDoConserto(comum);
            cartao.Mostrada(false);
            cartao.Respondida();
            Exige(!comum.ConsertoWebView2Oferecido, "recusar o cartão comum não gasta a oferta do conserto");
        });

        caso("webview2-recusar-o-conserto-pelas-configuracoes-responde", () => SemContexto(() =>
        {
            // a ligação da MainForm: cada ação do cartão passa pela oferta, e o fluxo de Sistema nunca chama o recusar
            foreach (bool conserto in new[] { true, false })
            {
                using var f = new Falsa { NoPc = Sumido };
                var adiada = new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc);
                var estado = new AppState { OfertaWebView2AdiadaAte = adiada };
                var oferta = new ConviteInterfaceNova.OfertaDoConserto(estado);
                oferta.Mostrada(conserto);
                int gravacoes = 0, recusas = 0;
                FluxoDoWebView2 Fluxo() => new(f.Criar(), OrigemWebView2.Sistema, () => Task.FromResult<string?>(null), () => true, () => recusas++,
                    (acao, _, _) => oferta.DoCartao(acao, OrigemWebView2.Sistema, () => gravacoes++));
                Fluxo().Fechar(pelaPessoa: false);
                Exige(!estado.ConsertoWebView2Oferecido && gravacoes == 0, "fechado pelo app (live, troca pela opção) não é resposta");
                Fluxo().Fechar(pelaPessoa: true);
                Exige(estado.ConsertoWebView2Oferecido == conserto && gravacoes == (conserto ? 1 : 0), $"conserto {conserto}: gravações {gravacoes}");
                Exige(recusas == 0 && estado.OfertaWebView2AdiadaAte == adiada, "sem recusa na conta e sem mexer no adiamento");
            }
        }));

        caso("webview2-orfa-no-hkcu-segue-sem-administrador", () =>
        {
            using var f = new Falsa { NoUsuario = Sumido };
            var instalador = f.Criar();
            Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.Instalado && f.Execucoes == 1 && f.Elevacoes == 0 && instalador.OrfaDetectada && !instalador.ConsertoElevado, "caminho normal");
            using var g = new Falsa { NoUsuario = Sumido, ApareceAoRodar = false, Saida = InstaladorDoWebView2.JaInstalado };
            var sem = g.Criar();
            var r = sem.InstalarAsync(null, default).GetAwaiter().GetResult();
            Exige(r == R.SemConserto && g.Execucoes == 1 && g.Elevacoes == 0 && sem.OrfaDetectada && !sem.ConsertoElevado, $"já instalado com o registro órfão só da pessoa: não pede administrador nem diz que está no PC ({r})");
        });

        caso("webview2-ja-instalado-eleva-uma-vez-so", () =>
        {
            Falsa Recusado()
            {
                var f = new Falsa { ApareceAoRodar = false, ApareceAoElevar = false, Saida = InstaladorDoWebView2.JaInstalado };
                f.OrfaSoNaReleitura();
                return f;
            }
            foreach (var (saida, esperado) in new[] { (InstaladorDoWebView2.JaInstalado, R.ConsertoFalhou), (unchecked((int)0x8004090D), R.ConsertoFalhou), (0, R.RuntimeAusente) })
            {
                using var f = Recusado();
                f.SaidaElevada = saida;
                var instalador = f.Criar();
                var r = instalador.InstalarAsync(null, default).GetAwaiter().GetResult();
                Exige(r == esperado && f.Execucoes == 1 && f.Elevacoes == 1 && instalador.ConsertoElevado && instalador.OrfaDetectada, $"saída {saida}: {r}, elevações {f.Elevacoes}");
            }
            using (var f = Recusado())
            {
                f.ErroAoElevar = new Win32Exception(1223);
                var instalador = f.Criar();
                Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.UacCancelado && f.Elevacoes == 1 && !instalador.ConsertoElevado, "pedido recusado");
                Exige(Directory.GetDirectories(f.Raiz).Length == 0, "recusado: nada fica travado");
            }
            using (var f = Recusado()) { f.ErroAoElevar = new Win32Exception(5); Exige(Instalar(f) == R.Bloqueado, "o Windows não iniciou"); }
            using (var f = Recusado()) { f.PodeElevar = false; f.NoPc = Sumido; Exige(Instalar(f) == R.InstaladorFalhou && f.Execucoes == 1 && f.Elevacoes == 0, "--instalar-webview2 nunca pede administrador"); }
            using (var f = Recusado()) { f.Saida = 1; Exige(Instalar(f) == R.InstaladorFalhou && f.Elevacoes == 0, "outra saída não eleva"); }
            using (var f = Recusado())
            {
                using var cancelar = new CancellationTokenSource();
                f.AoRodar = _ => cancelar.Cancel(); // a live começou enquanto o instalador normal rodava
                Exige(Instalar(f, cancelar.Token) == R.Desistiu && f.Elevacoes == 0, "cancelado: nenhum pedido aparece");
            }
            using (var f = Recusado())
            {
                f.Prazos = f.Prazos with { Detectar = TimeSpan.FromSeconds(30) };
                f.ApareceAoElevar = true;
                var relogio = System.Diagnostics.Stopwatch.StartNew();
                Exige(Instalar(f) == R.Instalado && relogio.Elapsed < TimeSpan.FromSeconds(10), "'já instalado' não espera o prazo da detecção");
            }
        });

        caso("webview2-cartao-do-conserto", () => SemContexto(() =>
        {
            var c = new Cena();
            using var _ = c.F;
            Exige(!c.Fluxo.VaiConsertar, "sem registro órfão é o cartão de sempre");
            var d = new Cena();
            using var __ = d.F;
            d.F.NoPc = Sumido; d.F.ApareceAoElevar = false; d.F.SaidaElevada = 1;
            Exige(d.Fluxo.VaiConsertar, "registro órfão do PC: o cartão avisa antes do clique");
            d.Fluxo.Instalar(); d.Esperar();
            Exige(d.Fluxo.Estado == EstadoDoCartao.Falhou && d.Fluxo.Falha == R.ConsertoFalhou && d.Fluxo.Motivo == "O conserto não resolveu. Instale o WebView2 pela página da Microsoft." && d.Gravados == 0, d.Fluxo.Motivo);
            Exige(d.Acoes == "aceito,falhou", d.Acoes);
            Exige(ConviteInterfaceNova.TextoDoConserto == "Os arquivos do WebView2 sumiram deste PC. Clique em Consertar e depois em Sim." && ConviteInterfaceNova.ConsertarEInstalar == "Consertar e instalar"
                && ConviteInterfaceNova.CliqueEmSim == "Clique em Sim no pedido do Windows" && ConviteInterfaceNova.Comando == "MicrosoftEdgeWebview2Setup.exe /silent /install" && ConviteInterfaceNova.LimpezaDoWindows == "ms-settings:storagesense", "os textos da spec");
        }));

        caso("webview2-adiamento-ignorado-uma-vez", () =>
        {
            var agora = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
            DateTime adiada = agora.AddDays(3), passada = agora.AddDays(-1);
            int perguntas = 0;
            Func<bool> orfa = () => { perguntas++; return true; }, sa = () => false;
            Exige(!ConviteInterfaceNova.OfertaAdiada(agora, adiada, false, false, orfa), "registro órfão e nunca oferecido: aparece já");
            Exige(ConviteInterfaceNova.OfertaAdiada(agora, adiada, false, false, sa), "sem registro órfão o adiamento vale");
            perguntas = 0;
            Exige(ConviteInterfaceNova.OfertaAdiada(agora, adiada, false, true, orfa) && perguntas == 0, "já oferecido: adiamento normal, sem ler o registro");
            Exige(!ConviteInterfaceNova.OfertaAdiada(agora, adiada, true, true, orfa) && perguntas == 0, "o cartão desta sessão não some sozinho");
            Exige(!ConviteInterfaceNova.OfertaAdiada(agora, passada, false, false, orfa) && perguntas == 0, "sem adiamento não se pergunta nada");
        });

        caso("webview2-espaco-minimos-e-mensagem", () =>
        {
            long livre = 3L << 30, livreNoTemp = 3L << 30;
            bool edge = false;
            var espaco = new EspacoDoWebView2(p => p.StartsWith("D:") ? livreNoTemp : livre, @"C:\Windows\System32", @"D:\Temp", @"C:\nao-existe", () => null, () => edge);
            Exige(EspacoDoWebView2.MinimoNoWindows == 1229L << 20 && EspacoDoWebView2.MinimoComEdge == 300L << 20, "1,2 GB sem o Edge, 300 MB com ele");
            Exige(espaco.Falta() == null, "com folga");
            livre = (1229L << 20) - 1;
            Exige(espaco.Falta() is { Unidade: "C:", Precisa: 1288699904 }, "abaixo de 1,2 GB");
            edge = true;
            Exige(espaco.Falta() == null, "com o Edge no PC o instalador quase não ocupa: segue");
            livre = 200L << 20;
            Exige(espaco.Falta() is { Precisa: 314572800 }, "abaixo de 300 MB nem com o Edge");
            livre = 3L << 30; livreNoTemp = 100L << 20;
            Exige(espaco.Falta() is { Unidade: "D:" }, "o Temp em outra unidade também é medido");
            var semMedida = new EspacoDoWebView2(_ => null, @"C:\Windows", @"C:\Temp", @"C:\nao-existe", () => null, () => false);
            Exige(semMedida.Falta() == null, "sem conseguir medir, segue");
            var motivo = ConviteInterfaceNova.MotivoDaInstalacao(R.SemEspaco, new FaltaDeEspaco("C:", 800L << 20, EspacoDoWebView2.MinimoNoWindows));
            Exige(motivo == "Falta espaço em C: (há 800 MB, precisa de 1,2 GB). Libere espaço e tente de novo.", motivo);
            Exige(EspacoDoWebView2.Tamanho(1786L << 20) == "1,7 GB" && EspacoDoWebView2.Tamanho((2L << 30) - 1) == "1,9 GB", "arredonda para baixo");
        });

        caso("webview2-espaco-apaga-so-as-sobras-do-streemu", () =>
        {
            var raiz = Directory.CreateTempSubdirectory("streemu-caso-espaco-").FullName;
            try
            {
                string temp = Path.Combine(raiz, "temp"), atualizacao = Path.Combine(raiz, "atualizacao"), preciosa = Path.Combine(raiz, "preciosa");
                string Criar(string onde, string nome) { var p = Path.Combine(onde, nome); Directory.CreateDirectory(p); File.WriteAllText(Path.Combine(p, "x"), "x"); return p; }
                void Juncao(string link, string alvo)
                {
                    using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c mklink /J \"{link}\" \"{alvo}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
                    p.WaitForExit(10_000);
                    Exige(p.ExitCode == 0, "não criei a junção do teste");
                }
                Criar(raiz, "preciosa"); Directory.CreateDirectory(temp);
                var instalador = Criar(temp, InstaladorDoWebView2.PrefixoDaPasta + "velha");
                var outro = Criar(temp, "de-outro-programa");
                File.WriteAllText(Path.Combine(temp, "arquivo.tmp"), "x");
                Juncao(Path.Combine(instalador, "dentro"), preciosa);
                var comoJuncao = Path.Combine(temp, InstaladorDoWebView2.PrefixoDaPasta + "juncao");
                Juncao(comoJuncao, preciosa);
                var preparo = Criar(atualizacao, "novo-aaa");
                var emCurso = Criar(atualizacao, "novo-bbb");
                var pacote = Path.Combine(atualizacao, "streemu-abc.zip");
                File.WriteAllText(pacote, "x");
                var depois = DateTime.UtcNow.AddHours(2);
                var agora = DateTime.UtcNow;
                var espaco = new EspacoDoWebView2(_ => 100L << 20, temp, temp, atualizacao, () => emCurso, () => false, () => agora);
                espaco.LimparSobras();
                Exige(Directory.Exists(preparo), "preparo recente pode ser de uma atualização em andamento");
                agora = depois; espaco.LimparSobras();
                Exige(!Directory.Exists(instalador) && !Directory.Exists(preparo), "as sobras do Streemu saem");
                Exige(Directory.Exists(emCurso), "o preparo em uso fica");
                Exige(Directory.Exists(outro) && File.Exists(Path.Combine(temp, "arquivo.tmp")) && File.Exists(pacote), "nada de outro programa nem o pacote baixado");
                Exige(File.Exists(Path.Combine(preciosa, "x")), "junção nunca é seguida");
                if (Directory.Exists(comoJuncao)) Directory.Delete(comoJuncao);

                // no instalador: faltou, limpou e mediu de novo
                using var f = new Falsa();
                var sobra = Criar(atualizacao, "novo-ccc");
                f.Espaco = new EspacoDoWebView2(_ => Directory.Exists(sobra) ? 100L << 20 : 3L << 30, f.Raiz, f.Raiz, atualizacao, () => null, () => false, () => depois);
                Exige(Instalar(f) == R.Instalado && f.Baixadas == 1 && !Directory.Exists(sobra), "a limpeza resolveu: segue");
                using var g = new Falsa();
                g.Espaco = new EspacoDoWebView2(_ => 100L << 20, g.Raiz, g.Raiz, atualizacao, () => null, () => false);
                var sem = g.Criar();
                Exige(sem.InstalarAsync(null, default).GetAwaiter().GetResult() == R.SemEspaco && g.Baixadas == 0 && sem.FaltaDeEspaco is { Livre: 104857600 }, "sem espaço nem baixa");
            }
            finally { try { Directory.Delete(raiz, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        });

        caso("webview2-disco-cheio-no-meio-do-instalador", () =>
        {
            const int Cheio = unchecked((int)0x80040902);
            Exige(InstaladorDoWebView2.SemEspacoNoInstalador == -2147219198 && Cheio == InstaladorDoWebView2.SemEspacoNoInstalador, "0x80040902");
            // com o Edge o corte antes de baixar é 300 MB, mas a falha do instalador se confere contra 1,2 GB
            EspacoDoWebView2 Disco(string raiz, long livre) => new(_ => livre, raiz, raiz, Path.Combine(raiz, "atualizacao"), () => null, () => true);
            foreach (var (normal, elevada, livre, esperado) in new[]
            {
                (Cheio, 0, 700L << 20, R.SemEspaco),
                (InstaladorDoWebView2.JaInstalado, Cheio, 700L << 20, R.SemEspaco),
                (Cheio, 0, 3L << 30, R.InstaladorFalhou),
                (InstaladorDoWebView2.JaInstalado, Cheio, 3L << 30, R.ConsertoFalhou),
                (1, 0, 700L << 20, R.InstaladorFalhou),
            })
            {
                using var f = new Falsa { ApareceAoRodar = false, ApareceAoElevar = false, Saida = normal, SaidaElevada = elevada };
                if (normal == InstaladorDoWebView2.JaInstalado) f.OrfaSoNaReleitura();
                f.Espaco = Disco(f.Raiz, livre);
                var instalador = f.Criar();
                var r = instalador.InstalarAsync(null, default).GetAwaiter().GetResult();
                Exige(r == esperado && (instalador.FaltaDeEspaco != null) == (esperado == R.SemEspaco), $"saídas {normal}/{elevada} com {livre >> 20} MB: {r}");
            }
        });

        caso("webview2-atualizacao-que-falha-nao-deixa-o-preparo", () =>
        {
            var antes = Environment.GetEnvironmentVariable("STREEMU_TEST_DIR");
            var raiz = Directory.CreateTempSubdirectory("streemu-caso-preparo-").FullName;
            Environment.SetEnvironmentVariable("STREEMU_TEST_DIR", raiz);
            try
            {
                var zip = Path.Combine(raiz, "sem-exe.zip");
                using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                    using (var w = new StreamWriter(z.CreateEntry("leia.txt").Open())) w.Write("x");
                try { Updater.ApplyAndRestart(zip, "abcdef123456", restart: false); throw new Exception("o pacote sem Streemu.exe deveria falhar"); }
                catch (InvalidOperationException) { }
                Exige(!Directory.Exists(Updater.Folder) || Directory.GetDirectories(Updater.Folder).Length == 0, "o preparo sai na falha");
            }
            finally { Environment.SetEnvironmentVariable("STREEMU_TEST_DIR", antes); try { Directory.Delete(raiz, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        });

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
                [R.SemEspaco] = ("sem_espaco", "Falta espaço em disco. Libere espaço e tente de novo."),
                [R.ConsertoFalhou] = ("conserto_falhou", "O conserto não resolveu. Instale o WebView2 pela página da Microsoft."),
                [R.NaoAbriu] = ("nao_abriu", "O WebView2 está neste PC, mas não abriu. Reinicie o PC e tente de novo."),
                [R.SemConserto] = ("sem_conserto", "Não dá para consertar por aqui. Instale o WebView2 pela página da Microsoft."),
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
            // os dois booleanos da 4.14 só aparecem quando verdadeiros, e só nos eventos deles
            string C(AcaoWebView2 a) => InstalacaoWebView2.Evento(a, OrigemWebView2.Convite, R.ConsertoFalhou, TimeSpan.FromSeconds(1), orfa: true, conserto: true).ToJsonString();
            Exige(C(AcaoWebView2.Oferecido) == "{\"acao\":\"oferecido\",\"origem\":\"convite\",\"orfa\":true}", C(AcaoWebView2.Oferecido));
            Exige(C(AcaoWebView2.Falhou) == "{\"acao\":\"falhou\",\"origem\":\"convite\",\"motivo\":\"conserto_falhou\",\"duracao_s\":1,\"orfa\":true,\"conserto\":true}", C(AcaoWebView2.Falhou));
            Exige(C(AcaoWebView2.Instalado) == "{\"acao\":\"instalado\",\"origem\":\"convite\",\"duracao_s\":1,\"orfa\":true,\"conserto\":true}", C(AcaoWebView2.Instalado));
            Exige(C(AcaoWebView2.Aceito) == "{\"acao\":\"aceito\",\"origem\":\"convite\"}", C(AcaoWebView2.Aceito));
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

    /// <summary>A confirmação da falta com relógio e espera falsos: a primeira leitura é a da abertura do app, em zero.</summary>
    sealed class Tiques
    {
        public TimeSpan Agora;
        public RuntimeDoPc Resposta = RuntimeDoPc.Falta;
        public bool Atualizando;
        public readonly List<TimeSpan> Leituras = new();
        readonly List<(TimeSpan Em, TaskCompletionSource Feita)> _esperas = new();
        public readonly ConfirmacaoDaFalta Confirmacao;
        public int Confirmadas;

        public Tiques() => Confirmacao = new(() => { Leituras.Add(Agora); return Resposta; }, () => Atualizando, () => Agora,
            espera => { var feita = new TaskCompletionSource(); _esperas.Add((Agora + espera, feita)); return feita.Task; },
            leitura => leitura(), () => Confirmadas++);

        public SituacaoDaFalta Tique() => Confirmacao.Avancar(TimeSpan.Zero);

        public void Passar(double segundos = 1)
        {
            Agora += TimeSpan.FromSeconds(segundos);
            foreach (var (em, feita) in _esperas.ToArray())
                if (em <= Agora) { _esperas.RemoveAll(e => e.Feita == feita); feita.SetResult(); }
        }

        /// <summary>Tiques de 1 s até sair de "aguardando"; devolve o segundo em que saiu.</summary>
        public (SituacaoDaFalta Situacao, double Segundo) AteResponder(int limite = 300)
        {
            for (int i = 0; i <= limite; i++)
            {
                var s = Tique();
                if (s != SituacaoDaFalta.Aguardando) return (s, Agora.TotalSeconds);
                Passar();
            }
            return (SituacaoDaFalta.Aguardando, Agora.TotalSeconds);
        }
    }

    public static void RegistrarAFalta(Action<string, Action> caso)
    {
        caso("webview2-falta-confirmada-nao-atrasa-o-cartao", () => SemContexto(() =>
        {
            var t = new Tiques();
            var conta = new Streemu.Net.InterfaceNovaDaConta(false, true);
            int? saiu = null;
            for (int s = 0; s <= 6 && saiu == null; s++)
            {
                var falta = t.Tique();
                if (ConviteInterfaceNova.Deve(conta, null, false, true, TimeSpan.FromSeconds(s), false, false, true, false))
                {
                    Exige(falta == SituacaoDaFalta.Confirmada, $"aos {s} s o cartão já podia sair e a falta não estava confirmada");
                    saiu = s;
                }
                t.Passar();
            }
            Exige(saiu == (int)ConviteInterfaceNova.Espera.TotalSeconds, $"saiu aos {saiu} s");
            Exige(t.Leituras.Count == 1 && t.Leituras[0] >= ConfirmacaoDaFalta.Intervalo, "uma leitura nova, pelo menos 3 s depois da primeira: " + string.Join(",", t.Leituras));
            for (int i = 0; i < 5; i++, t.Passar()) t.Tique();
            Exige(t.Confirmadas == 1, $"o registro se relê uma vez, quando a falta se confirma ({t.Confirmadas})");
        }));

        caso("webview2-falta-que-nao-se-confirma-nao-abre-o-cartao", () => SemContexto(() =>
        {
            foreach (var resposta in new[] { RuntimeDoPc.Existe, RuntimeDoPc.SemResposta })
            {
                var t = new Tiques { Resposta = resposta }; // a atualização terminou entre as duas leituras, ou a segunda não deu para perguntar
                Exige(t.AteResponder().Situacao == SituacaoDaFalta.Desmentida && t.Confirmadas == 0, $"{resposta}: desmentida");
                for (int i = 0; i < 20; i++, t.Passar()) Exige(t.Tique() == SituacaoDaFalta.Aguardando, "desmentida sai uma vez e o cartão não volta");
                Exige(t.Leituras.Count == 1, "sem ficar perguntando");
                t.Confirmacao.Recomecar();
                t.Resposta = RuntimeDoPc.Falta;
                Exige(t.AteResponder().Situacao == SituacaoDaFalta.Confirmada, "a tela parada de novo: lê de novo");
            }
        }));

        caso("webview2-atualizador-rodando-segura-ate-terminar-ou-ate-o-teto", () => SemContexto(() =>
        {
            var termina = new Tiques { Atualizando = true };
            for (int i = 0; i < 12; i++, termina.Passar()) Exige(termina.Tique() == SituacaoDaFalta.Aguardando, "com o atualizador rodando, espera");
            termina.Atualizando = false;
            var (s, quando) = termina.AteResponder();
            Exige(s == SituacaoDaFalta.Confirmada && quando <= 12 + ConfirmacaoDaFalta.Reconferir.TotalSeconds, $"saiu e a falta continua: aparece ({quando} s)");
            var intervalos = termina.Leituras.Zip(termina.Leituras.Skip(1), (a, b) => (b - a).TotalSeconds).ToArray();
            Exige(intervalos.All(x => x >= ConfirmacaoDaFalta.Reconferir.TotalSeconds), "confere de novo a cada 5 s: " + string.Join(",", intervalos));

            var instalou = new Tiques { Atualizando = true };
            for (int i = 0; i < 12; i++, instalou.Passar()) instalou.Tique();
            (instalou.Atualizando, instalou.Resposta) = (false, RuntimeDoPc.Existe);
            Exige(instalou.AteResponder().Situacao == SituacaoDaFalta.Desmentida, "o atualizador instalou: não abre");

            var preso = new Tiques { Atualizando = true };
            var (p, teto) = preso.AteResponder();
            Exige(ConfirmacaoDaFalta.TetoDoAtualizador == TimeSpan.FromMinutes(2), "teto de 2 min");
            Exige(p == SituacaoDaFalta.Confirmada && teto >= 120 && teto <= 135, $"preso: aparece no teto ({teto} s)");
        }));

        caso("webview2-live-no-meio-da-espera-nao-zera-o-teto", () => SemContexto(() =>
        {
            var t = new Tiques { Atualizando = true };
            for (int i = 0; i < 60; i++, t.Passar()) t.Tique();
            t.Confirmacao.Recomecar(); // a live começou: a janela para de chamar
            int lidas = t.Leituras.Count;
            for (int i = 0; i < 40; i++) t.Passar();
            Exige(t.Leituras.Count <= lidas + 1, "durante a live não há leituras novas");
            var (s, quando) = t.AteResponder();
            Exige(s == SituacaoDaFalta.Confirmada && quando >= 100 && quando <= 135, $"o teto conta desde a primeira vez que viu o atualizador: {s} aos {quando} s");
        }));

        caso("webview2-nao-deu-para-perguntar-nao-e-falta", () =>
        {
            var linhas = new List<string>();
            void Ouvir(string l) { if (l.Contains("não deu para perguntar")) lock (linhas) linhas.Add(l); }
            AmbienteWeb.ReiniciarParaTeste(null);
            Log.Line += Ouvir;
            try
            {
                AmbienteWeb.LerVersao = () => throw new DllNotFoundException("WebView2Loader.dll em um caminho qualquer");
                Exige(AmbienteWeb.Perguntar() == RuntimeDoPc.SemResposta && !AmbienteWeb.PerguntarAoPc() && !AmbienteWeb.Disponivel(), "o fallback de quem pergunta só sim ou não é o de antes");
                Exige(AmbienteWeb.SemRespostaConhecida && AmbienteWeb.SemRuntimeConhecido, "guardado como sem resposta");
                Exige(linhas.Count == 1 && linhas[0].Contains(nameof(DllNotFoundException)) && !linhas[0].Contains("caminho qualquer"), "o tipo, uma vez por sessão, sem a mensagem: " + string.Join(";", linhas));
                Exige(RegistroOrfaoDoWebView2.DoApp.Diagnosticar() == ChaveDoWebView2.Nenhuma, "na dúvida nada está sumido");
                AmbienteWeb.LerVersao = () => throw new Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException();
                Exige(!AmbienteWeb.Reler() && AmbienteWeb.Perguntar() == RuntimeDoPc.Falta && !AmbienteWeb.SemRespostaConhecida && AmbienteWeb.SemRuntimeConhecido, "não existe");
                foreach (int hr in new[] { unchecked((int)0x80070002), unchecked((int)0x80070003) })
                {
                    AmbienteWeb.LerVersao = () => throw System.Runtime.InteropServices.Marshal.GetExceptionForHR(hr, new IntPtr(-1))!;
                    Exige(AmbienteWeb.Perguntar() == RuntimeDoPc.Falta, $"0x{hr:X8} é falta");
                    AmbienteWeb.LerVersao = () => throw new System.Runtime.InteropServices.COMException("x", hr);
                    Exige(AmbienteWeb.Perguntar() == RuntimeDoPc.Falta, $"0x{hr:X8} como COMException");
                }
                // o mesmo código por outro motivo: um assembly do app que não carregou, ou outro erro do Windows
                foreach (var (nome, lancar) in new (string, Func<string?>)[]
                {
                    ("assembly ausente", () => { System.Reflection.Assembly.Load("Streemu.NaoExiste"); return null; }),
                    ("arquivo com nome", () => throw new FileNotFoundException("x", "Microsoft.Web.WebView2.Core")),
                    ("loader ausente", () => throw new DllNotFoundException("x")),
                    ("imagem errada", () => throw new BadImageFormatException("x")),
                    ("acesso negado", () => throw new System.Runtime.InteropServices.COMException("x", unchecked((int)0x80070005))),
                })
                {
                    AmbienteWeb.LerVersao = lancar;
                    Exige(AmbienteWeb.Perguntar() == RuntimeDoPc.SemResposta, $"{nome}: não é falta");
                }
                AmbienteWeb.LerVersao = () => "159.0.4402.78";
                Exige(AmbienteWeb.Reler() && AmbienteWeb.Perguntar() == RuntimeDoPc.Existe && !AmbienteWeb.SemRuntimeConhecido, "existe");
            }
            finally { Log.Line -= Ouvir; AmbienteWeb.ReiniciarParaTeste(null); }
        });

        caso("webview2-com-os-arquivos-no-lugar-nao-pede-administrador", () =>
        {
            using (var f = new Falsa { NoPc = Sumido, ArquivoExiste = true, ApareceAoRodar = false, Saida = InstaladorDoWebView2.JaInstalado })
            {
                var instalador = f.Criar();
                var r = instalador.InstalarAsync(null, default).GetAwaiter().GetResult();
                Exige(r == R.NaoAbriu && f.Execucoes == 1 && f.Elevacoes == 0 && !instalador.ConsertoElevado && !instalador.OrfaDetectada, $"0x80040828 com os arquivos: {r}, elevações {f.Elevacoes}");
            }
            using (var f = new Falsa { NoPc = Sumido })
            {
                f.AoConferir = _ => f.Runtime = true; // o atualizador terminou durante o download
                Exige(Instalar(f) == R.Instalado && f.Execucoes == 0 && f.Elevacoes == 0, "o runtime apareceu logo antes do pedido: instalado, sem pedir nada");
                Exige(Directory.GetDirectories(f.Raiz).Length == 0, "a pasta sai");
            }
        });

        caso("webview2-nao-abriu-nunca-leva-arquivos-sumidos", () =>
        {
            using var f = new Falsa { NoPc = Sumido };
            f.AoConferir = _ => f.ArquivoExiste = true; // os arquivos voltaram depois da primeira leitura
            var instalador = f.Criar();
            var r = instalador.InstalarAsync(null, default).GetAwaiter().GetResult();
            Exige(r == R.NaoAbriu && !instalador.OrfaDetectada && f.Elevacoes == 0 && f.Execucoes == 0, $"caminho direto: {r}, órfã {instalador.OrfaDetectada}");
            var evento = InstalacaoWebView2.Evento(AcaoWebView2.Falhou, OrigemWebView2.Convite, r, TimeSpan.FromSeconds(1), instalador.OrfaDetectada, instalador.ConsertoElevado).ToJsonString();
            Exige(evento == "{\"acao\":\"falhou\",\"origem\":\"convite\",\"motivo\":\"nao_abriu\",\"duracao_s\":1}", evento);
        });

        caso("webview2-instalador-preso-segura-a-atualizacao-por-30-min", () =>
        {
            var agora = TimeSpan.FromHours(5);
            var rodando = new TaskCompletionSource<int>();
            var linhas = 0;
            void Ouvir(string l) { if (l.Contains("passou de 30 min")) linhas++; }
            using var f = new Falsa { ApareceAoRodar = false, Relogio = () => agora };
            f.Rodando = () => rodando.Task;
            f.Prazos = f.Prazos with { Instalar = TimeSpan.FromMilliseconds(300) };
            var instalador = f.Criar();
            Log.Line += Ouvir;
            try
            {
                Exige(!instalador.SeguraAtualizacao, "nada rodando");
                Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.Tempo, "o app deixa de esperar");

                agora += TimeSpan.FromMinutes(5); // o cartão novo espera o mesmo processo: o tempo é o dele
                var andamentos = new List<AndamentoDaInstalacao>();
                Exige(instalador.InstalarAsync(new Direto(a => { lock (andamentos) andamentos.Add(a); }), default).GetAwaiter().GetResult() == R.Tempo, "ainda roda");
                lock (andamentos) Exige(andamentos[0] is { Etapa: EtapaDaInstalacao.Instalando } primeiro && primeiro.JaRodando == TimeSpan.FromMinutes(5), $"há quanto roda: {andamentos[0].JaRodando}");
                using var lista = new ListaDeEtapas();
                lista.Andar(andamentos[0]);
                Exige(lista.Tempo.StartsWith("5:0"), "o relógio do cartão continua do começo de verdade: " + lista.Tempo);
                lista.Andar(new(EtapaDaInstalacao.Instalando));
                Exige(lista.Tempo.StartsWith("5:0"), "um andamento sem o tempo não zera: " + lista.Tempo);

                agora += TimeSpan.FromMinutes(25) - TimeSpan.FromSeconds(1);
                Exige(instalador.SeguraAtualizacao && linhas == 0, "29:59: ainda segura");
                agora += TimeSpan.FromSeconds(1);
                Exige(!instalador.SeguraAtualizacao && !instalador.SeguraAtualizacao && instalador.Rodando && linhas == 1, $"30 min: solta e avisa uma vez ({linhas})");
            }
            finally { Log.Line -= Ouvir; rodando.TrySetResult(0); }
        });

        caso("webview2-tempo-do-conserto-conta-do-processo-e-nao-do-pedido", () =>
        {
            var agora = TimeSpan.FromHours(5);
            var rodando = new TaskCompletionSource<int>();
            using var f = new Falsa { NoPc = Sumido, ApareceAoElevar = false, Relogio = () => agora };
            f.AoElevar = _ => agora += TimeSpan.FromMinutes(10); // o pedido ficou 10 min na tela
            f.Elevando = () => rodando.Task;
            f.Prazos = f.Prazos with { Instalar = TimeSpan.FromMilliseconds(500) };
            var instalador = f.Criar();
            try
            {
                Exige(instalador.InstalarAsync(null, default).GetAwaiter().GetResult() == R.Tempo, "o app deixa de esperar");
                agora += TimeSpan.FromMinutes(1);
                var andamentos = new List<AndamentoDaInstalacao>();
                _ = instalador.InstalarAsync(new Direto(a => { lock (andamentos) andamentos.Add(a); }), default).GetAwaiter().GetResult();
                lock (andamentos) Exige(andamentos[0].JaRodando == TimeSpan.FromMinutes(1), $"desde que o processo começou: {andamentos[0].JaRodando}");
                Exige(instalador.SeguraAtualizacao, "11 min desde o começo da tentativa");
                agora += TimeSpan.FromMinutes(19);
                Exige(!instalador.SeguraAtualizacao, "o teto conta desde o começo da tentativa");
            }
            finally { rodando.TrySetResult(0); }
        });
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

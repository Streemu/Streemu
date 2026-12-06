using System.Text.Json.Nodes;
using Streemu.Filme;
using Streemu.Net;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// Filme pela transmissão (spec 011): o anfitrião manda o arquivo dele como vídeo ao vivo e quem não tem o arquivo assiste sem baixar. Fica fora do
/// MainForm.Filme.cs para dar menos conflito; lá entram só os ganchos <see cref="ConectarStreamFilme"/>, o anúncio com "stream" e o fim da ligação.
/// O lado do anfitrião (o envio, quem o recebe e os pedidos de quem assiste) está em <see cref="TransmissaoDoFilme"/> e o de quem assiste (o player <see cref="StreamTela"/>)
/// em <see cref="AssistirTransmissao"/>; aqui ficam a ligação dos dois com a janela, a série do filme.csv e os testes automáticos. As mensagens (type) estão descritas no <see cref="TransmissaoDoFilme"/>.
/// </summary>
public sealed partial class MainForm
{
    TransmissaoDoFilme? _transmissaoDoFilme;

    /// <summary>O lado do anfitrião da transmissão; nasce no primeiro uso (o filme_fim, a série do filme.csv ou a tela do filme podem vir antes uns dos outros).</summary>
    TransmissaoDoFilme Transmissao => _transmissaoDoFilme ??= new TransmissaoDoFilme(new(
        Tela: () => _filmeForm,
        Links: _filmeLinks,
        Anuncio: () => _filmeMeu,
        AnunciarSala: AnunciarSala,
        CortarDownloads: () => { foreach (var t in _filmeEnvios.Keys.ToList()) { var envio = _filmeEnvios[t]; _filmeEnvios.Remove(t); Task.Run(envio.Dispose); } },
        Notify: Notify,
        Nick: () => Nick,
        Ui: Ui,
        Encerrado: () => IsDisposed));

    AssistirTransmissao? _assistirTransmissao;

    /// <summary>O lado de quem assiste pela transmissão; nasce no primeiro uso (o Busy da atualização e o ícone o leem antes de qualquer filme).</summary>
    AssistirTransmissao Assistir => _assistirTransmissao ??= new AssistirTransmissao(new(
        Tela: () => _filmeForm,
        Links: _filmeLinks,
        Encerrado: () => IsDisposed,
        Descartando: () => Disposing,
        Automatizado: () => Automated,
        TelaCheia: () => _fullscreenStage,
        AlternarTelaCheia: ToggleFullscreen,
        MostrarFilme: MostrarFilme,
        Relay: () => RelayConfig.Load(_state),
        LigarAoAnfitriao: LigarAoAnfitriaoAsync,
        SairLigacao: SairLigacao,
        MeuId: () => _room?.MyId,
        Telemetria: () => _teleSessao,
        GravarSerie: GravarSerieFilme,
        Notify: Notify,
        Nick: () => Nick));

    // fachadas com os nomes de antes: Acompanhar, Atualizacao (Busy), Filme, FilmeSinal e Icone continuam lendo o player de quem assiste por elas
    StreamTela? _streamTela => Assistir.Tela;
    /// <summary>A ligação do player aberto aqui (quem assiste); o MainForm.FilmeSinal.cs a zera de propósito.</summary>
    string? _streamSid { get => Assistir.Sid; set => Assistir.Sid = value; }
    bool _streamAbrindo => Assistir.Abrindo;
    Task AssistirStreamAsync(JsonObject? anuncio, bool teste = false) => Assistir.AssistirStreamAsync(anuncio, teste);
    void RetomarStreamFilme() => Assistir.RetomarStreamFilme();
    void AlternarTelaCheiaCinema() => Assistir.AlternarTelaCheiaCinema();
    void StreamAnfitriaoFechou(string peerId) => Assistir.StreamAnfitriaoFechou(peerId);

    void ComplementarFimFilme(JsonObject campos) => Transmissao.ComplementarFimFilme(campos);
    void FimFilmeDoAnfitriao() => Transmissao.FimFilmeDoAnfitriao();

    /// <summary>Os campos do filme fluxo no filme.csv (MainForm.Filme.cs): época, cache do mpv de quem assiste, velocidade e Mbps do envio do anfitrião.</summary>
    (string Epoca, string CacheS, string ParadoCache, string Velocidade, string Espectadores, string Mbps) SerieStream()
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        if (_streamTela is { } t)
            return (t.EpocaAtual.ToString(ci), double.IsNaN(t.CacheS) ? "" : t.CacheS.ToString("0.##", ci), t.ParadoCache ? "1" : "0", "", "", "");
        return Transmissao.SerieDoEnvio();
    }

    /// <summary>Chamado ao criar a tela do filme: liga o interruptor do anfitrião e o botão "Assistir agora" de quem assiste.</summary>
    void ConectarStreamFilme(FilmeTela tela)
    {
        tela.TransmitirPedido += ligar => _ = Transmissao.LigarStreamFilmeAsync(ligar);
        tela.AnalisarParaTransmissao = Transmissao.AnalisarProximoParaStreamAsync;
        tela.AnfitriaoTrocouArquivo = Transmissao.AnfitriaoTrocouArquivo;
        tela.AssistirStreamPedido += anuncio => _ = AssistirStreamAsync(anuncio);
    }

    /// <summary>
    /// Mensagens da ligação do filme sobre o fluxo; chamado pelo AdicionarLinkFilme. As das ligações em que este PC é o anfitrião (<c>link.IAmSender</c>) vão para o
    /// <see cref="TransmissaoDoFilme.Controle"/>; as de quem assiste (todas com <c>!link.IAmSender</c>), para o <see cref="AssistirTransmissao.Controle"/>.
    /// </summary>
    void FilmeStreamControle(PeerLink link, JsonObject m)
    {
        if (link.IAmSender) { Transmissao.Controle(link, m); return; }
        Assistir.Controle(link, m);
    }

    /// <summary>A ligação com um amigo do filme acabou: ele deixa de receber o fluxo; se era a ligação do player aberto aqui, o player fecha.</summary>
    void FimStreamDaLigacao(string sid)
    {
        Transmissao.FimDaLigacao(sid);
        Assistir.FimDaLigacao(sid);
    }

    // ------------------------------------------------------------------ teste automático

    /// <summary>
    /// STREEMU_TEST_FILME_STREAM=1 (com STREEMU_TEST_FILME=&lt;arquivo&gt;, par A/B pela sala): A abre o filme e liga a transmissão; B não tem o arquivo e assiste pelo botão "Assistir agora".
    /// Roteiro de A: tocar em 10 s, pular para 40 s, pausar, continuar. B pede "ir 15" no fim (A libera todos controlarem). Cada um grava &lt;papel&gt;-filme-stream.json com os
    /// horários, para o teste conferir que a posição de B acompanha a de A. Janelas fora da tela e sem som.
    /// </summary>
    async Task TesteFilmeStreamAsync(string arquivo)
    {
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_FILME_FILA") == "1") { await TesteFilmeFilaAsync(arquivo); return; }
        await Task.Delay(1000);
        var form = AbrirFilme();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = new JsonObject();
        var marcas = new JsonArray();
        void Marca(string o, double? v = null) => marcas.Add(new JsonObject { ["o"] = o, ["utc_ms"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["v"] = v });
        if (TestRole == "A")
        {
            await form.EscolherAsync(arquivo);
            // A abertura deve ligar sozinha: chamar LigarStreamFilmeAsync aqui esconderia uma regressão do padrão.
            while (Transmissao.Ligando && sw.Elapsed.TotalSeconds < 20) await Task.Delay(50);
            r["stream_ligado"] = Transmissao.EnvioAtual != null;
            while (Transmissao.Espectadores == 0 && sw.Elapsed.TotalSeconds < 40) await Task.Delay(100);
            r["espectadores"] = Transmissao.Espectadores;
            if (form.Sessao is { } s && Transmissao.EnvioAtual is { } e)
            {
                s.MudarPermissao(true);
                s.EsperarTodos = false;
                Marca("tocar", 10); s.Tocar(10); await Task.Delay(8000);
                Marca("ir", 40); s.Ir(40); await Task.Delay(8000);
                int epocaPausa = e.Epoca;
                Marca("pausar"); s.Pausar(); await Task.Delay(4000);
                Marca("tocar"); s.Tocar(); await Task.Delay(2000);
                r["epocas_na_pausa"] = e.Epoca - epocaPausa;
                await Task.Delay(6000); // B pede o pulo depois: não contar essa reabertura como se fosse da pausa
                r["perfil"] = e.Perfil.ToString(); r["info"] = e.Info.Resumo; r["epocas"] = e.Epoca;
                await Task.Delay(14000); // B ainda pede "ir 15" e confere
                // seta segurada (caso de 11/11): 8 pulos em 1,6 s têm que virar no máximo 2 épocas (o primeiro na hora e o ponto final). Para trás (−5 s, de ~69 s
                // a ~30 s): para frente o vídeo de teste (90 s) acaba no meio da rajada, e parado cada pulo só muda o ponto (conta época sem reabrir nada)
                int antes = e.Epoca;
                Marca("rajada");
                for (int i = 0; i < 8; i++) { s.Ir(Math.Max(0, s.Posicao - 5)); await Task.Delay(200); }
                await Task.Delay(2500);
                r["rajada_epocas"] = e.Epoca - antes;
            }
            else await Task.Delay(14000);
            // fechar o filme desliga o envio (caso de 11/11: o filme seguinte saía do arquivo anterior) e fecha o player de B
            Marca("fechar");
            form.Fechar();
            r["stream_desligado"] = Transmissao.EnvioAtual == null;
            await Task.Delay(1500);
            _filmeJanelaTeste?.Close();
            string segundo = Path.Combine(TestDir!, "segundo-" + Path.GetFileName(arquivo));
            File.Copy(arquivo, segundo, overwrite: true);
            form = AbrirFilme();
            await form.EscolherAsync(segundo);
            await Transmissao.LigarStreamFilmeAsync(true);
            r["segundo_arquivo_certo"] = Transmissao.EnvioAtual?.Info.Caminho == segundo;
        }
        else
        {
            while (!_filmeAbertos.Values.Any(v => v.Msg["stream"]?.GetValue<bool>() == true) && sw.Elapsed.TotalSeconds < 40) await Task.Delay(100);
            var anuncio = _filmeAbertos.Values.Select(v => v.Msg).FirstOrDefault(m => m["stream"]?.GetValue<bool>() == true);
            var ate = System.Diagnostics.Stopwatch.StartNew();
            var task = AssistirStreamAsync(anuncio, teste: true);
            var duplo = AssistirStreamAsync(anuncio, teste: true); // clique duplo (caso de 11/11): tem que abrir um player e uma ligação só
            while (_streamTela?.PosicaoMpv is not > 0.5 && ate.Elapsed.TotalSeconds < 40) await Task.Delay(100);
            r["primeiro_quadro_ms"] = ate.ElapsedMilliseconds;
            await task; await duplo;
            await AssistirStreamAsync(anuncio, teste: true); // com o player aberto, o botão só o traz para a frente
            r["players_abertos"] = StreamTela.Abertas;
            r["ligacoes"] = _filmeLinks.Values.Count(l => !l.IAmSender);
            var tela = _streamTela;
            var amostras = new JsonArray();
            bool pediu = false;
            sw.Restart();
            while (sw.Elapsed.TotalSeconds < 40 && _streamTela != null)
            {
                amostras.Add(new JsonObject { ["utc_ms"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["pos"] = _streamTela.PosicaoMpv is null ? null : _streamTela.PosicaoFilme, ["tocando"] = _streamTela.Tocando });
                if (!pediu && sw.Elapsed.TotalSeconds > 24) { pediu = true; Marca("pedir_ir", 15); _streamTela.PedirParaTeste("ir", 15); }
                await Task.Delay(150);
            }
            r["amostras"] = amostras; r["epocas_recebidas"] = _streamTela?.EpocasRecebidas;
            // contra a linha do tempo do anfitrião, depois de alinhar (a meta da spec 011 é 100 ms)
            r["erro_p95_ms"] = _streamTela?.ErroP95Ms; r["amostras_erro"] = _streamTela?.AmostrasErro;
            // A fecha o filme: o player de B tem que fechar sozinho (caso de 11/11: ficava aberto e congelado)
            sw.Restart();
            while (tela is { IsDisposed: false } && sw.Elapsed.TotalSeconds < 40) await Task.Delay(100);
            r["fechou_sozinho"] = tela?.IsDisposed == true;
            r["motivo_fechou"] = tela?.MotivoFechou;
            Marca("fechou");
            _streamTela?.Close();
        }
        r["marcas"] = marcas;
        File.WriteAllText(Path.Combine(TestDir!, TestRole + "-filme-stream.json"), r.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Log.Info("teste-filme-stream: " + TestRole + " gravou o relatório.");
        form.Fechar();
        _filmeJanelaTeste?.Close();
    }

    /// <summary>
    /// STREEMU_TEST_FILME_FILA=1 (junto com STREEMU_TEST_FILME_STREAM=1 e STREEMU_TEST_FILME=&lt;arquivo&gt;, par A/B pela sala): a fila de episódios. A abre o arquivo e uma cópia dele (com 1 byte
    /// a mais, para ser outro arquivo de verdade: outra identidade) como fila de 2; B NÃO tem o arquivo e assiste pela transmissão. A toca, pede Próximo, depois Anterior, e por último
    /// pula para perto do fim do episódio 1 para o fim sozinho chamar o próximo. B grava, a cada 150 ms, o título, a posição e se toca (para o teste medir quanto levou a voltar a tocar
    /// depois de cada troca) e, no fim, se a janela continuou a mesma (a troca não pode fechá-la nem abrir outra), o erro p95 depois da troca e as ligações. Cada um grava
    /// &lt;papel&gt;-filme-fila.json. Janelas fora da tela e sem som (regra 2 do AGENTS.md).
    /// </summary>
    async Task TesteFilmeFilaAsync(string arquivo)
    {
        await Task.Delay(1000);
        var form = AbrirFilme();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = new JsonObject();
        var marcas = new JsonArray();
        void Marca(string o, double? v = null) => marcas.Add(new JsonObject { ["o"] = o, ["utc_ms"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["v"] = v });
        if (TestRole == "A")
        {
            string segundo = Path.Combine(TestDir!, "episodio2-" + Path.GetFileName(arquivo));
            File.Copy(arquivo, segundo, overwrite: true);
            using (var fs = new FileStream(segundo, FileMode.Append)) fs.WriteByte(0);
            await form.EscolherAsync(arquivo);
            while (Transmissao.Ligando && sw.Elapsed.TotalSeconds < 20) await Task.Delay(50);
            form.AdicionarNaFila([segundo]);
            r["nome1"] = Path.GetFileNameWithoutExtension(arquivo); r["nome2"] = Path.GetFileNameWithoutExtension(segundo);
            r["itens_na_fila"] = form.FilaItens.Count;
            r["stream_ligado"] = Transmissao.EnvioAtual != null;
            while (Transmissao.Espectadores == 0 && sw.Elapsed.TotalSeconds < 40) await Task.Delay(100);
            r["espectadores"] = Transmissao.Espectadores;
            if (form.Sessao is { } s && Transmissao.EnvioAtual is { } e)
            {
                string filme1 = s.Filme;
                s.EsperarTodos = false;
                Marca("tocar", 10); s.Tocar(10); await Task.Delay(9000);
                Marca("proximo"); await form.ProximoAsync();
                r["indice_apos_proximo"] = form.FilaIndice;
                r["anuncio_mudou"] = _filmeMeu?["filme"]?.GetValue<string>() != filme1;
                r["ligacoes_apos_proximo"] = _filmeLinks.Values.Count(l => l.IAmSender);
                r["envio_no_arquivo_novo"] = Transmissao.EnvioAtual?.Info.Caminho == segundo;
                r["pessoas_a"] = new JsonArray(form.NomesNaSessao.Select(n => (JsonNode?)n).ToArray()); // quem assiste pela transmissão tem que aparecer aqui (caso de 2026-11-18)
                await Task.Delay(9000);
                Marca("anterior"); await form.AnteriorAsync();
                r["indice_apos_anterior"] = form.FilaIndice;
                r["envio_no_arquivo_velho"] = Transmissao.EnvioAtual?.Info.Caminho == arquivo;
                await Task.Delay(9000);
                // o fim sozinho: perto do fim do episódio 1 (o filme de teste tem ~90 s); o mpv para no fim e a fila passa para o episódio 2 sem ninguém clicar
                double dur = e.Info.DuracaoS;
                Marca("ir_fim", Math.Max(0, dur - 6)); form.Sessao?.Ir(Math.Max(0, dur - 6));
                var fim = System.Diagnostics.Stopwatch.StartNew();
                while (form.FilaIndice != 1 && fim.Elapsed.TotalSeconds < 25) await Task.Delay(100);
                r["indice_apos_fim"] = form.FilaIndice;
                r["fim_sozinho_s"] = Math.Round(fim.Elapsed.TotalSeconds, 1);
                await Task.Delay(12000);
                r["trocas"] = form.TrocasDaFila;
                r["ligacoes_no_fim"] = _filmeLinks.Values.Count(l => l.IAmSender);
                r["espectadores_no_fim"] = Transmissao.Espectadores;
            }
            Marca("fechar");
            form.Fechar();
            await Task.Delay(1500);
        }
        else
        {
            while (!_filmeAbertos.Values.Any(v => v.Msg["stream"]?.GetValue<bool>() == true) && sw.Elapsed.TotalSeconds < 40) await Task.Delay(100);
            var anuncio = _filmeAbertos.Values.Select(v => v.Msg).FirstOrDefault(m => m["stream"]?.GetValue<bool>() == true);
            var ate = System.Diagnostics.Stopwatch.StartNew();
            await AssistirStreamAsync(anuncio, teste: true);
            while (_streamTela?.PosicaoMpv is not > 0.5 && ate.Elapsed.TotalSeconds < 40) await Task.Delay(100);
            r["primeiro_quadro_ms"] = ate.ElapsedMilliseconds;
            var tela = _streamTela;
            r["titulo_inicial"] = tela?.TituloAtual;
            var amostras = new JsonArray();
            sw.Restart();
            bool mesmaJanela = true;
            int maxAbertas = 0;
            while (sw.Elapsed.TotalSeconds < 110 && tela is { IsDisposed: false })
            {
                if (!ReferenceEquals(_streamTela, tela)) mesmaJanela = false; // a troca de episódio não pode fechar nem trocar a janela
                maxAbertas = Math.Max(maxAbertas, StreamTela.Abertas);
                amostras.Add(new JsonObject
                {
                    ["utc_ms"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["pos"] = tela.PosicaoMpv is null ? null : tela.PosicaoFilme,
                    ["tocando"] = tela.Tocando, ["titulo"] = tela.TituloAtual, ["trocas"] = tela.Trocas, ["lig"] = _filmeLinks.Values.Count(l => !l.IAmSender),
                });
                await Task.Delay(150);
            }
            r["amostras"] = amostras;
            r["janela_igual"] = mesmaJanela; r["max_players_abertos"] = maxAbertas;
            r["ligacoes"] = _filmeLinks.Values.Count(l => !l.IAmSender);
            r["trocas"] = tela?.Trocas;
            r["titulo_final"] = tela?.TituloAtual;
            r["fila_vista"] = tela == null ? 0 : tela.FilaNomes.Count;
            r["pessoas_vistas"] = new JsonArray((tela?.PessoasVistas ?? []).Select(n => (JsonNode?)n).ToArray());
            r["erro_p95_pos_troca_ms"] = tela?.ErroP95PosTrocaMs; r["amostras_pos_troca"] = tela?.AmostrasPosTroca;
            r["epocas_recebidas"] = tela?.EpocasRecebidas; r["epocas_sem_tocar"] = tela?.EpocasSemTocar;
            r["motivo_fechou"] = tela?.MotivoFechou;
            Marca("fechou");
            _streamTela?.Close();
        }
        r["marcas"] = marcas;
        File.WriteAllText(Path.Combine(TestDir!, TestRole + "-filme-fila.json"), r.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Log.Info("teste-filme-fila: " + TestRole + " gravou o relatório.");
        form.Fechar();
        _filmeJanelaTeste?.Close();
    }
}

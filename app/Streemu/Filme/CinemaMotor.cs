using System.Text.Json.Nodes;
using Streemu.Util;

namespace Streemu.Filme;

/// <summary>
/// O dono do Cinema (spec 010, 11.1 e 11.2; migração para a casca, spec 048): estado, abrir, baixar, conferir, sessão, fila, troca de episódio, avisos, permissões e telemetria. <b>Não é um controle</b>:
/// as vistas (a <see cref="FilmeTela"/> do WinForms e a tela <c>cinema</c> da casca web) só leem o estado, repintam no <see cref="Redesenhar"/> e chamam os métodos daqui. O vídeo é o <see cref="Palco"/>,
/// um Panel nativo que é o MESMO nas duas vistas (o mpv não aceita trocar de janela): muda o pai e o retângulo, nunca o HWND. Só existe um motor por janela e trocar de vista não derruba a sessão.
/// </summary>
public sealed partial class CinemaMotor : IDisposable
{
    readonly FilmeLigacao _lig;
    string MeuId => _lig.MeuId?.Invoke() ?? "";
    readonly bool _teste;
    /// <summary>A superfície de vídeo (o mpv do arquivo e o player da transmissão ficam dentro dela).</summary>
    public CinemaPalco Palco { get; } = new();
    Panel _tela => Palco.Video;
    Panel _transmissaoHost => Palco.Transmissao;
    /// <summary>Só para voltar à thread da janela (eventos do mpv e da sessão chegam de outras).</summary>
    readonly Control _ui = new();
    bool _descartado;
    bool IsDisposed => _descartado;
    long? _parcial; string? _parcialDe; DateTime _parcialEm;
    /// <summary>A pessoa vê a tela agora? (a vista diz; fora de vista o motor não redesenha nem manda a interface ao mpv).</summary>
    public Func<bool> AVista { get; set; } = () => true;
    /// <summary>A janela dona dos diálogos de arquivo e de pasta.</summary>
    public Func<IWin32Window?> Dono { get; set; } = () => null;
    /// <summary>O estado mudou e está à vista: as vistas repintam.</summary>
    public event Action? Redesenhar;
    /// <summary>A linha de status, a sala de espera e o card de entrada como estão no último <see cref="Atualizar"/> (as vistas só copiam).</summary>
    public string Linha { get; private set; } = "";
    public string SalaTexto { get; private set; } = "";
    public bool SalaVisivel { get; private set; }
    /// <summary>A lista ou a entrada do Cinema está à vista (e não o player).</summary>
    public bool Navegando { get; private set; } = true;
    public EntradaDoCinema? Entrada { get; private set; }
    /// <summary>O relógio do redesenho (teste: parado quando não há o que mudar).</summary>
    public System.Windows.Forms.Timer Relogio => _relogioTela;
    /// <summary>Falso enquanto uma escolha de arquivo ou um download ocupa o "já tenho o arquivo".</summary>
    public bool Livre { get; private set; } = true;

    /// <summary>Anfitrião: manda o filme como vídeo ao vivo para quem não tem o arquivo (spec 011), com qualidade menor e sem download.</summary>
    public bool TransmitirLigado { get; private set; }
    public bool TodosMarcado { get; private set; }
    public bool EsperarMarcado { get; private set; } = true;
    /// <summary>O anfitrião ligou (true) ou desligou a transmissão do filme sem download.</summary>
    public event Action<bool>? TransmitirPedido;
    /// <summary>Quem assiste clicou em "Assistir agora, sem baixar" no filme anunciado.</summary>
    public event Action<JsonObject?>? AssistirStreamPedido;
    /// <summary>"Assistir agora" está conectando (o botão fica travado até o player abrir ou falhar).</summary>
    public bool StreamAbrindo { get => _streamAbrindoTela; set { if (_streamAbrindoTela == value) return; _streamAbrindoTela = value; Atualizar(); } }
    bool _streamAbrindoTela;
    bool _disposing;
    /// <summary>A transmissão não pôde ligar: desmarca o interruptor sem disparar de novo.</summary>
    public void StreamRecusado() { TransmitirLigado = false; Atualizar(); }
    public void DefinirTransmitir(bool ligar) { if (ligar == TransmitirLigado) return; TransmitirLigado = ligar; TransmitirPedido?.Invoke(ligar); }
    public void DefinirTodos(bool todos) { if (todos == TodosMarcado) return; TodosMarcado = todos; Sessao?.MudarPermissao(todos); }
    public void DefinirEsperar(bool esperar)
    {
        if (esperar == EsperarMarcado) return;
        EsperarMarcado = esperar;
        if (Sessao is { } s) { s.EsperarTodos = esperar; if (!esperar) s.ComecarAgora(); }
    }
    readonly System.Windows.Forms.Timer _relogioTela = new() { Interval = 250 };
    string? _aviso; DateTime _avisoAte;
    bool AvisoAtivo => _aviso != null && DateTime.Now < _avisoAte;
    /// <summary>A linha de cima com os controles do WinForms: durante o filme sem a interface do mpv, e nos avisos da lista.</summary>
    public bool StatusVisivel => (Sessao != null && !MpvUi.Ligada && !_catalogo) || (Navegando && (_avisoFixo != null || AvisoAtivo));
    /// <summary>A barra de controles do WinForms (com a interface do mpv ela some: em tela cheia tirava altura do vídeo, que aparecia com faixas pretas).</summary>
    public bool BarraVisivel => Sessao != null && !MpvUi.Ligada && !_catalogo;
    /// <summary>O aviso ou o aviso fixo para a lista e a entrada (nulo = nenhum).</summary>
    public string? Aviso => _avisoFixo ?? (AvisoAtivo ? _aviso : null);

    public Sessao? Sessao { get; private set; }
    /// <summary>A última sessão, mesmo depois de fechada (relatório do teste).</summary>
    public Sessao? UltimaSessao { get; private set; }
    /// <summary>Anfitrião: o arquivo que ele serve a quem baixa (4.2).</summary>
    public string? ArquivoAnfitriao { get; private set; }
    /// <summary>O download em curso (ou o último, para o relatório do teste).</summary>
    public Download? UltimoDownload { get; private set; }
    CancellationTokenSource? _baixando, _conferindo;
    DateTime _progressoEnviado;

    /// <summary>O botão de tela cheia (ou Esc em tela cheia): a janela principal alterna.</summary>
    public event Action? TelaCheiaPedida;
    /// <summary>Eventos para a telemetria (spec 009): "filme", "filme_fim", "filme_download_fim". O MainForm grava na sessão.</summary>
    public event Action<string, JsonObject>? Telemetria;
    /// <summary>O player da sessão aberta (a série por segundo do MainForm lê quadros perdidos dele).</summary>
    public Mpv? Player { get; private set; }
    DateTime _inicioSessao;
    string _como = "";
    /// <summary>"Sair do filme": a janela principal volta para o Início.</summary>
    public event Action? Saiu;
    /// <summary>A janela principal diz se está em tela cheia (muda o texto do botão; o Esc sai).</summary>
    public bool EmTelaCheia { get => _emTelaCheia; set { _emTelaCheia = value; Atualizar(); } }
    bool _emTelaCheia;
    /// <summary>Há filme aberto ou download em curso (a barra lateral mostra o "Filme" marcado e o app não se atualiza).</summary>
    public bool Ocupado => Sessao != null || _transmissao != null || _baixando != null || _abrindo || StreamAbrindo;
    /// <summary>Há um download em curso (com o "Parar").</summary>
    public bool Baixando => _baixando != null;
    public bool Conferindo => _conferindo != null;
    /// <summary>A escolha de arquivo ou o download está montando a entrada (clique duplo não abre dois).</summary>
    public bool Abrindo => _abrindo;

    public CinemaMotor(FilmeLigacao lig, bool teste)
    {
        _lig = lig; _teste = teste;
        _ = _ui.Handle; // nasce na thread da janela
        _relogioTela.Tick += (_, _) => Atualizar();
        InitFila(); // CinemaMotor.Fila.cs
    }

    /// <summary>"Escolher arquivo", "Baixar e assistir" ou "Parar o download": o botão principal da entrada.</summary>
    public async Task PrincipalAsync()
    {
        if (_baixando != null) _baixando.Cancel();
        else if (AnuncioAtual() != null) await BaixarAsync(null);
        else await EscolherAsync(null);
    }

    public void PararDownload() => _baixando?.Cancel();

    /// <summary>"Assistir sem baixar" (caso de 11/11: um clique duplo abria dois players e duas ligações; a janela só aparece depois de conectar, ~1 s, e o MainForm desliga o StreamAbrindo no fim).</summary>
    public void AssistirSemBaixar()
    {
        if (!PodeEntrar()) return;
        var anuncio = AnuncioAtual();
        if (anuncio?["stream"]?.GetValue<bool>() != true) return;
        StreamAbrindo = true; AssistirStreamPedido?.Invoke(anuncio);
    }

    public void PedirTelaCheia() => TelaCheiaPedida?.Invoke();
    public void Pular(double segundos) => Sessao?.Ir(Sessao.Posicao + segundos);

    /// <summary>Espaço, setas e Esc valem com o foco em qualquer controle da tela (o mpv não recebe teclado: --input-vo-keyboard=no).</summary>
    public bool Tecla(Keys keyData)
    {
        if (keyData == Keys.Escape && EmTelaCheia) { TelaCheiaPedida?.Invoke(); return true; }
        // direto na sessão e não PerformClick: com a interface do mpv os botões ficam escondidos, e PerformClick num botão escondido não faz nada
        if (keyData == Keys.L && Sessao != null) { AlternarFila(); return true; } // F já é a tela cheia
        if (Sessao is { } s && keyData is Keys.Space or Keys.Left or Keys.Right)
        {
            if (!s.PodeControlar) return true; // como antes: o botão desligado engolia a tecla
            if (keyData == Keys.Space) TocarOuPausar();
            else s.Ir(s.Posicao + (keyData == Keys.Left ? -Passo : Passo));
            return true;
        }
        return false;
    }

    /// <summary>Quanto as setas pulam: 5 s com a interface do mpv (−5/+5, pedido do 2º teste), 10 s com os botões de antes.</summary>
    static int Passo => MpvUi.Ligada ? 5 : 10;

    public void TocarOuPausar() { if (Sessao is { } s) { if (s.Tocando) s.Pausar(); else s.Tocar(); } }

    public void SairDoFilme() { _baixando?.Cancel(); Encerrar(); Saiu?.Invoke(); }

    /// <summary>Botão da interface do mpv (MpvUi): o mesmo caminho dos botões da tela.</summary>
    void AcaoUi(string[] args)
    {
        if (MpvUi.Ler(args) is not var (acao, v) || Sessao is not { } s) return;
        switch (acao)
        {
            case "cheia": TelaCheiaPedida?.Invoke(); return;
            case "sair": SairDoFilme(); return;
            // as escolhas do anfitrião: os mesmos caminhos das caixas da barra (permissão, transmitir, esperar)
            case "todos" when s.Anfitriao: DefinirTodos(!TodosMarcado); return;
            case "transmitir" when s.Anfitriao: DefinirTransmitir(!TransmitirLigado); return;
            case "esperar" when s.Anfitriao: DefinirEsperar(!EsperarMarcado); return;
            case "fila": AlternarFila(); return;
            case "anterior" when s.Anfitriao: _ = AnteriorAsync(); return;
            case "proximo" when s.Anfitriao: _ = ProximoAsync(); return;
        }
        if (!s.PodeControlar) { Avisar($"Só {s.NomeAnfitriao} controla o filme agora."); return; }
        switch (acao)
        {
            case "tocar": TocarOuPausar(); break;
            case "pular" when v is double d: s.Ir(s.Posicao + d); break;
            case "ir" when v is double p: s.Ir(p); break;
        }
    }

    /// <summary>Escolhe o arquivo (diálogo, ou <paramref name="caminho"/> no teste) e abre o mpv. Vira anfitrião, ou entra no filme aberto se for o mesmo arquivo.</summary>
    public async Task EscolherAsync(string? caminho)
    {
        if (!PrepararEntrada() || !PodeEntrar()) return;
        _abrindo = true;
        try
        {
            if (_lig.SemRede() is string sem) { Avisar(sem); return; }
            List<string>? resto = null;
            if (caminho == null)
            {
                // vários arquivos viram a fila (episódios): em ordem natural, o primeiro toca e o resto espera. Entrando no filme de um amigo, é um arquivo só
                using var dlg = new OpenFileDialog { Title = "Escolha o filme", Filter = FiltroVideos, Multiselect = AnuncioAtual() == null };
                if (dlg.ShowDialog(Dono()) != DialogResult.OK) return;
                var escolhidos = Fila.Ordenar(dlg.FileNames);
                caminho = escolhidos[0];
                if (escolhidos.Count > 1) resto = escolhidos.Skip(1).ToList();
            }
            Livre = false;
            try
            {
                await AbrirAsync(caminho);
                if (resto != null && Sessao is { Anfitriao: true }) AdicionarNaFila(resto);
            }
            finally { Livre = true; }
        }
        finally { _abrindo = false; Atualizar(); }
    }

    /// <summary>
    /// Quem não tem o arquivo (ou tem outra versão) baixa o do anfitrião pela ligação do filme (4.2). Um download parado na última
    /// pasta continua sozinho; senão pergunta a pasta (<paramref name="pasta"/> no teste). Terminou e conferiu: entra no filme.
    /// </summary>
    public async Task BaixarAsync(string? pasta)
    {
        if (!PrepararEntrada() || !PodeEntrar()) return;
        if (_lig.SemRede() is string sem) { Avisar(sem); return; }
        if (AnuncioAtual() is not { } anuncio) { Avisar("Escolha uma sessão no Cinema para baixar."); return; }
        _abrindo = true;
        try
        {
            string filme = anuncio["filme"]?.GetValue<string>() ?? "", dono = anuncio["anfitriao"]?.GetValue<string>() ?? "o amigo";
            long tam = Download.TamanhoDe(filme);
            if (pasta == null)
            {
                var saved = await Task.Run(() => { string path = Download.PastaPadrao; return (Path: path, Partial: Download.JaBaixado(path, filme)); });
                string padrao = saved.Path;
                if (saved.Partial != null) pasta = padrao;
                else
                {
                    using var dlg = new FolderBrowserDialog { Description = $"Onde guardar o filme de {dono}?", SelectedPath = padrao, UseDescriptionForTitle = true };
                    if (dlg.ShowDialog(Dono()) != DialogResult.OK) return;
                    pasta = dlg.SelectedPath;
                }
            }
            if (await Task.Run(() => Download.FaltaEspaco(pasta, tam - (Download.JaBaixado(pasta, filme) ?? 0))) is string semEspaco) { Avisar(semEspaco); return; }
            await Task.Run(() => Download.PastaPadrao = pasta);
            var cts = _baixando = new CancellationTokenSource();
            Livre = false;
            Atualizar();
            try
            {
                Avisar($"Conectando com {dono}...");
                if (await _lig.Entrar(anuncio) is string erro) { Avisar(erro); return; }
                if (_lig.TunelAnfitriao() is not { } t) { _lig.Sair(); Avisar($"A ligação com {dono} caiu. Tente de novo."); return; }
                if (t.Target is { Kind: not Net.CandKind.Direct })
                {
                    // D1 (spec 010, 8): liberado no beta para testar com arquivos leves (2026-11-11); o relay é pago por GB acima
                    // de 1.000 GB/mês, então as regras de gasto da 8.3 entram antes de abrir para filmes grandes
                    Avisar($"A conexão com {dono} passa pelo relay de reserva: o download usa {Download.TamanhoDe(filme) / 1e9:N1} GB da cota do grupo e pode ser mais lento.");
                    Log.Info($"[filme] download pelo relay ({t.Target}): {Download.TamanhoDe(filme) / 1e6:N0} MB da cota do grupo.");
                }
                _aviso = null;
                var d = UltimoDownload = new Download(t, filme, pasta);
                string final;
                try
                {
                    final = await Task.Run(() => d.RodarAsync(p => Ui(() => Progredir(filme, p)), cts.Token));
                }
                catch (OperationCanceledException) { TeleDownload(d, t, "parado"); _lig.Sair(); Avisar("Download parado. O que já veio fica guardado: clique em Baixar para continuar."); return; }
                catch (Exception e) { TeleDownload(d, t, "erro: " + e.Message); _lig.Sair(); Avisar($"O download parou: {e.Message}"); Log.Info($"[filme] download parou: {e.Message}"); return; }
                TeleDownload(d, t, "ok");
                // O arquivo veio do PC de um amigo, que pode estar infectado: confere pelo conteúdo que é um vídeo antes de o mpv abrir. Uma
                // lista (.m3u8, EDL...) com nome de .mkv faria o mpv buscar URLs ou abrir arquivos daqui. Só este caminho: o arquivo que a
                // pessoa escolhe (EscolherAsync) é dela e não passa pela conferência.
                string? ruim = await Task.Run(() => ConferirFormato.Motivo(Media.Tools.FfmpegOuNulo, final));
                if (ruim != null)
                {
                    Log.Info($"[filme] arquivo baixado recusado, não abri no player: {ruim}");
                    _lig.Sair();
                    // apaga: um arquivo recusado largado na pasta seria aceito depois pelo "já tenho o arquivo" (a identidade bate) e iria ao mpv
                    try { File.Delete(final); } catch (Exception e) { Log.Info($"[filme] não consegui apagar o arquivo recusado: {e.GetType().Name}"); }
                    Avisar($"O arquivo que veio de {dono} não é um vídeo que o {UiBrand.Name} reconhece; não abri. Peça para ele conferir o arquivo.");
                    return;
                }
                await AbrirAsync(final, jaLigado: true);
            }
            finally
            {
                _baixando = null;
                cts.Dispose();
                Livre = true;
                Atualizar();
            }
        }
        finally { _abrindo = false; Atualizar(); }
    }

    /// <summary>
    /// 4.1: confere o arquivo inteiro contra o manifesto do anfitrião sem segurar o filme (o mpv já segue o anfitrião). Enquanto isso o
    /// anfitrião vê "conferindo N%"; no fim, "pronto" ou o aviso de defeito. Anfitrião sem o download (versão antiga): segue como pronto,
    /// a identidade já bateu.
    /// </summary>
    async Task ConferirAsync(string caminho, string filme)
    {
        JsonObject Msg(JsonObject extra)
        {
            var m = new JsonObject { ["type"] = "filme_pronto", ["filme"] = filme, ["pronto"] = false, ["nome"] = _lig.MeuNome, ["id"] = MeuId };
            foreach (var kv in extra) m[kv.Key] = kv.Value?.DeepClone();
            return m;
        }
        _lig.Enviar(Msg(new JsonObject { ["conferindo"] = new JsonObject { ["pct"] = 0 }, ["primeiro"] = true }));
        if (_lig.TunelAnfitriao() is not { } t) return;
        var cts = _conferindo = new CancellationTokenSource();
        var d = new Download(t, filme, "");
        DateTime enviado = DateTime.Now;
        try
        {
            int ruins = await Task.Run(() => d.ConferirAsync(caminho, p =>
            {
                if (p.Fase != "conferindo" || DateTime.Now - enviado < TimeSpan.FromSeconds(1)) return;
                enviado = DateTime.Now;
                Ui(() => { if (Sessao?.Filme == filme) _lig.Enviar(Msg(new JsonObject { ["conferindo"] = new JsonObject { ["pct"] = p.Pct } })); });
            }, cts.Token));
            if (Sessao?.Filme != filme) return;
            if (ruins == 0) _lig.Enviar(Msg(new JsonObject { ["pronto"] = true }));
            else
            {
                _lig.Enviar(Msg(new JsonObject { ["defeito"] = ruins }));
                Avisar($"Seu arquivo tem {ruins} pedaço(s) diferentes do de {Sessao.NomeAnfitriao} (arquivo corrompido?). Feche o filme e clique em Baixar para trazer o arquivo certo.");
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Info($"[filme] não deu para conferir o arquivo ({e.Message}); sigo como pronto.");
            if (Sessao?.Filme == filme) _lig.Enviar(Msg(new JsonObject { ["pronto"] = true }));
        }
        finally { if (_conferindo == cts) _conferindo = null; cts.Dispose(); }
    }

    /// <summary>Progresso do download: na tela e, a cada segundo, para o anfitrião (o "baixando" com % e tempo da 4.3).</summary>
    void Progredir(string filme, Progresso p)
    {
        Atualizar();
        if (p.Fase != "baixando" || DateTime.Now - _progressoEnviado < TimeSpan.FromSeconds(1)) return;
        _progressoEnviado = DateTime.Now;
        _lig.Enviar(new JsonObject
        {
            ["type"] = "filme_pronto", ["filme"] = filme, ["pronto"] = false, ["nome"] = _lig.MeuNome, ["id"] = MeuId,
            ["baixando"] = new JsonObject { ["pct"] = p.Pct, ["eta_s"] = Math.Round(p.EtaS) },
        });
    }

    async Task AbrirAsync(string caminho, bool jaLigado = false)
    {
        string? exe = await Task.Run(Mpv.Find); // fora da janela: a primeira conferência do SHA-256 do mpv leva uns instantes
        if (exe == null)
        {
            try { exe = await Task.Run(() => MpvInstalador.InstalarAsync(_lig.Grupo(), new Progress<string>(Avisar), CancellationToken.None)); }
            catch (Exception e) { Avisar($"Não consegui baixar o player do filme: {e.Message}."); Log.Info($"[filme] mpv: {e.Message}"); return; }
        }
        Avisar("Conferindo o arquivo...");
        string id;
        try { id = await Task.Run(() => Identidade.De(caminho)); }
        catch (Exception e) { Avisar($"Não consegui ler o arquivo ({e.Message})."); return; }
        string nome = Path.GetFileNameWithoutExtension(caminho);
        var anuncio = AnuncioAtual();
        bool anfitriao = anuncio == null;
        string nomeAnfitriao = _lig.MeuNome;
        if (!anfitriao)
        {
            string dono = anuncio!["anfitriao"]?.GetValue<string>() ?? "o amigo";
            if (anuncio["filme"]?.GetValue<string>() != id)
            {
                Avisar($"Esse arquivo é outra versão do filme de {dono} (tamanho ou conteúdo diferente). Clique em \"Baixar e assistir\" para trazer o arquivo de {dono}.");
                return;
            }
            if (!jaLigado)
            {
                Avisar($"Conectando com {dono}...");
                if (await _lig.Entrar(anuncio) is string erro) { Avisar(erro); return; }
            }
            nome = anuncio["nome"]?.GetValue<string>() ?? nome;
            nomeAnfitriao = dono;
        }
        Mpv mpv;
        try { mpv = await Mpv.OpenAsync(exe, caminho, _tela.Handle, _teste ? 0 : 100); }
        catch (Exception e) { if (!anfitriao) _lig.Sair(); Avisar($"O player não abriu: {e.Message}."); return; }
        Func<long?> relogio = anfitriao ? () => Net.Tunnel.NowUs : () => _lig.OffsetAnfitriaoUs() is long o ? Net.Tunnel.NowUs + o : null;
        var s = new Sessao(anfitriao, id, nome, nomeAnfitriao, _lig.MeuNome, mpv, relogio, _lig.IdaVolta, _lig.Enviar, MeuId) { NomeNaSala = _lig.NomeDe };
        Sessao = UltimaSessao = s;
        _catalogo = false;
        LigarSessao(s); // FilmeTela.Fila.cs
        _caminhoArquivo = caminho;
        mpv.Saiu += () => Ui(() => { if (!IsDisposed) Avisar("O player fechou."); });
        Log.Info($"[filme] {(anfitriao ? "anfitrião" : "espectador")}: (nome do filme fora do log) ({id})"); // o nome do filme é o do arquivo da pessoa: fica na tela, não na telemetria (spec 018)
        Player = mpv;
        if (MpvUi.Ligada) mpv.Mensagem += a => Ui(() => AcaoUi(a));
        _inicioSessao = DateTime.Now;
        _como = anfitriao ? "anfitriao" : jaLigado ? "baixou" : "mesmo_arquivo";
        var tun = anfitriao ? null : _lig.TunelAnfitriao();
        string como = _como;
        _ = Task.Run(async () =>
        {
            await Task.Delay(1500); // o mpv termina de abrir o arquivo
            var info = await mpv.InfoAsync();
            Log.Info("[filme] player: " + info.ToJsonString());
            Ui(() =>
            {
                if (!ReferenceEquals(Sessao, s)) return; // não anunciar um player que já fechou ou foi trocado
                Telemetria?.Invoke("filme", new JsonObject
                {
                    ["papel"] = anfitriao ? "anfitriao" : "espectador", ["filme"] = id, ["tamanho_mb"] = Math.Round(Download.TamanhoDe(id) / 1e6),
                    ["como"] = como, ["caminho"] = Caminho(tun), ["relogio_ida_volta_ms"] = tun == null ? null : Math.Round(tun.PeerClockRttMs, 2), ["player"] = info,
                });
            });
        });
        if (anfitriao) ArquivoAnfitriao = caminho;
        if (anfitriao)
        {
            // "Transmitir para quem não tem o arquivo" começa ligado (pedido de 11/11): o envio só lê o arquivo quando alguém clica em "Assistir agora", então
            // ligado e sem ninguém custa só a leitura do cabeçalho do arquivo. O anfitrião desmarca se não quiser.
            DefinirTransmitir(true);
            _fila.Iniciar([caminho]);
            AnunciarMeu(s, new JsonObject { ["filme"] = id, ["nome"] = nome, ["anfitriao"] = _lig.MeuNome }); // FilmeTela.Fila.cs
            _difusao.Start();
            _ = VigiarFimAsync(s, mpv);
            // a lista de pedaços (manifesto) é calculada só quando alguém pede o download (Envio.Responder): caso de 11/11, num arquivo de 30 GB ela levou 391 s lendo o
            // disco a ~77 MB/s ao mesmo tempo que o mpv e o envio pela transmissão, sem ninguém baixando
        }
        // baixado agora: já conferido no download; com o próprio arquivo: confere em segundo plano (4.1) antes de ficar "pronto"
        else if (jaLigado) _lig.Enviar(new JsonObject { ["type"] = "filme_pronto", ["filme"] = id, ["pronto"] = true, ["nome"] = _lig.MeuNome, ["id"] = MeuId, ["primeiro"] = true });
        else _ = ConferirAsync(caminho, id);
        _aviso = null;
    }

    /// <summary>Mensagem filme_* de quem está junto (já na thread da janela).</summary>
    public void Receber(JsonObject m)
    {
        if (ReceberDaTroca(m)) return; // FilmeTela.Fila.cs: antes do filtro por id, que jogaria fora o filme_trocar e o que chega para o episódio novo
        if (m["filme"] is { } filme && (string?)filme != (Sessao?.Filme ?? (string?)AnuncioAtual()?["filme"])) return;
        if (m["type"]?.GetValue<string>() == "filme_fim" && _baixando != null && UltimoDownload != null)
        {
            _baixando.Cancel();
            return;
        }
        if (m["type"]?.GetValue<string>() == "filme_fim" && Sessao is { Anfitriao: false } s && m["filme"]?.GetValue<string>() == s.Filme)
        {
            Encerrar();
            Avisar($"{s.NomeAnfitriao} fechou o filme.");
            return;
        }
        if (ReceberDaFila(m)) return;
        Sessao?.Receber(m);
    }

    /// <summary>Anfitrião: alguém saiu do filme.</summary>
    public void AmigoSaiu(string id) => Sessao?.AmigoSaiu(id);

    void Encerrar()
    {
        _baixando?.Cancel();
        _conferindo?.Cancel();
        var s = Sessao;
        if (s == null) return;
        // 7.4 + 4.3 da sessão inteira: erro contra o relógio comum, pulos, espera do pulo, com quem começou, quanto tempo durou
        var rel = s.Relatorio();
        rel["filme"] = s.Filme;
        rel["como"] = _como;
        rel["minutos"] = Math.Round((DateTime.Now - _inicioSessao).TotalMinutes, 1);
        if (s.Anfitriao) rel["amigos"] = string.Join(",", s.Amigos.Select(kv => $"{s.NomeDe(kv.Key)}={kv.Value}"));
        Telemetria?.Invoke("filme_fim", rel);
        Player = null;
        Sessao = null;
        _avisoFixo = null;
        ArquivoAnfitriao = null;
        LimparFila();
        if (s.Anfitriao) { _lig.Enviar(new JsonObject { ["type"] = "filme_fim", ["filme"] = s.Filme }); _lig.Anunciar(null); }
        else _lig.Sair();
        s.Dispose();
        Livre = true;
        Atualizar();
    }

    public void Avisar(string texto)
    {
        if (_ui.InvokeRequired) { Ui(() => Avisar(texto)); return; }
        _aviso = texto; _avisoAte = DateTime.Now.AddSeconds(6); Atualizar();
    }

    /// <summary>
    /// Aviso que fica na tela até alguém tirá-lo (o "Avisar" some em 6 s): o sinal do anfitrião (MainForm.FilmeSinal.cs). Nulo tira.
    /// Vem da thread da janela principal, que é a mesma desta tela.
    /// </summary>
    public void AvisoFixo(string? texto)
    {
        if (_ui.InvokeRequired) { Ui(() => AvisoFixo(texto)); return; }
        _avisoFixo = texto; Atualizar();
    }
    string? _avisoFixo;

    /// <summary>O anfitrião ficou 30 s sem sinal: o filme pausa aqui e o aviso fica na tela até a pessoa sair (a janela não fecha sozinha, para dar tempo de ler).</summary>
    public void AnfitriaoCaiu(string texto)
    {
        if (_ui.InvokeRequired) { Ui(() => AnfitriaoCaiu(texto)); return; }
        if (Sessao is { Anfitriao: false } s) s.PararPorQueda();
        AvisoFixo(texto);
    }

    void Ui(Action a) { if (IsDisposed || !_ui.IsHandleCreated) return; try { _ui.BeginInvoke(a); } catch { } }

    public void Atualizar()
    {
        if (IsDisposed || _disposing) return;
        if (!AVista()) { _relogioTela.Stop(); return; }
        // Descoberta muda pelos anúncios, não por sondagem a cada 250 ms. Detalhes em reprodução precisam do relógio.
        _relogioTela.Interval = Ocupado || AvisoAtivo ? 250 : 1000;
        _relogioTela.Enabled = _transmissao == null && (Ocupado || _selecao.Detail && !_listaCinema) || AvisoAtivo;
        var s = Sessao;
        AtualizarCinema();
        var anuncio = s == null ? AnuncioAtual() : null;
        string linha;
        if (_avisoFixo != null && s != null) linha = _avisoFixo;
        else if (AvisoAtivo) linha = _aviso!;
        else if (_baixando != null && UltimoDownload?.Atual is { } p)
            linha = p.Fase switch
            {
                "preparando" => $"O PC de {anuncio?["anfitriao"]} está preparando o arquivo ({p.Feito}%)...",
                "manifesto" => "Recebendo a lista de pedaços...",
                "conferindo" => $"Conferindo o arquivo baixado ({p.Pct}%)...",
                "baixando" => $"Baixando \"{anuncio?["nome"]}\": {p.Pct}% · {p.BytesPorSegundo / 1e6:N1} MB/s" + (p.EtaS >= 0 ? " · " + Progresso.Faltam(p.EtaS) : ""),
                _ => "Conectando...",
            };
        else if (s == null)
        {
            var a = AnuncioAtual();
            linha = _lig.SemRede() ?? (a != null
                ? $"{a["anfitriao"]} abriu \"{a["nome"]}\". Escolha o seu arquivo do mesmo filme para assistir junto."
                : "Escolha um filme para ser o anfitrião. Quem quiser assistir junto precisa ter o mesmo arquivo.");
        }
        else if (s.Anfitriao)
            linha = $"Você é o anfitrião de \"{s.Nome}\" · " + (s.Amigos.Count == 0 ? "ninguém entrou ainda" : string.Join(" · ", s.Amigos.Select(kv => $"{s.NomeDe(kv.Key)}: {s.EstadoVisto(kv.Key, kv.Value)}")))
                + (s.Aguardando ? " · começa quando todos estiverem prontos" : "");
        else linha = $"\"{s.Nome}\" com {s.NomeAnfitriao}" + (_lig.OffsetAnfitriaoUs() == null ? " · acertando o relógio..." : "");
        Linha = linha;

        // sala de espera (11.2): antes de começar, pausado ou baixando, quem está junto e como está
        string eu = _conferindo != null ? "conferindo o arquivo" : s is { Tocando: true } ? "assistindo" : "pronto";
        string sala = s switch
        {
            { Anfitriao: true } => "Na sala\n\nVocê (anfitrião): pronto\n" + string.Join("\n", s.Amigos.Select(kv => $"{s.NomeDe(kv.Key)}: {s.EstadoVisto(kv.Key, kv.Value)}"))
                + (!AlguemEntrou(s) ? "\nNinguém entrou ainda. Os amigos veem o filme na barra lateral." : "")
                + (s.Aguardando ? "\n\nComeça sozinho quando todos estiverem prontos." : ""),
            { } => $"Na sala\n\n{s.NomeAnfitriao} (anfitrião)\nVocê: {eu}" + (s.Tocando ? "" : $"\n\nEsperando {s.NomeAnfitriao} dar o play."),
            null when _baixando != null => $"Na sala\n\n{anuncio?["anfitriao"]} (anfitrião)\nVocê: baixando {UltimoDownload?.Atual.Pct ?? 0}%",
            _ => "",
        };
        // com a interface do mpv, quem está na sala vai para dentro do vídeo: o painel ao lado encolhia o vídeo toda vez que pausava (1º teste, 11/11)
        SalaVisivel = !_catalogo && sala.Length > 0 && (s is not { Tocando: true }) && !(MpvUi.Ligada && s != null);
        SalaTexto = sala;
        AtualizarCard(s, anuncio);
        if (MpvUi.Ligada && s != null && Player is { } mpv) MandarInterface(s, mpv); // CinemaMotor.Interface.cs
        Redesenhar?.Invoke();
    }

    /// <summary>Posição do anfitrião agora: a do anúncio, andando desde que ele chegou se o filme está rolando.</summary>
    static double PosicaoDe(System.Text.Json.Nodes.JsonObject a)
    {
        double pos = a["pos"]?.GetValue<double>() ?? 0;
        if (a["estado"]?.GetValue<string>() == "rolando" && a["recebido"]?.GetValue<long>() is long em) pos += (Environment.TickCount64 - em) / 1000.0;
        return pos;
    }

    static string Tamanho(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):N1} GB" : $"{b / (double)(1 << 20):N0} MB";

    static string? Caminho(Net.Tunnel? t) => t?.Target is { } c ? (c.Kind == Net.CandKind.Direct ? "direto" : "relay") : null;

    void TeleDownload(Download d, Net.Tunnel t, string resultado)
    {
        var r = d.Relatorio();
        r["resultado"] = resultado.Length > 300 ? resultado[..300] : resultado;
        r["fase"] = d.Atual.Fase;
        r["caminho"] = Caminho(t);
        Telemetria?.Invoke("filme_download_fim", r);
    }

    /// <summary>Fecha o filme e o que estiver em curso (o app vai fechar, ou o teste terminou).</summary>
    public void Fechar() { _baixando?.Cancel(); _transmissao?.FecharPor("o app encerrou o filme"); Encerrar(); }

    /// <summary>Põe o palco dentro de <paramref name="pai"/> (a vista da vez). O HWND é o mesmo: só o pai muda.</summary>
    public void PalcoEm(Control pai, int indice = 0)
    {
        if (_descartado || Palco.IsDisposed || pai.IsDisposed || Palco.Parent == pai) return;
        pai.Controls.Add(Palco);
        pai.Controls.SetChildIndex(Palco, indice);
    }

    public void Dispose()
    {
        if (_descartado) return;
        _disposing = true; _relogioTela.Stop(); _relogioTela.Dispose(); Fechar(); _difusao.Dispose();
        _descartado = true;
        _ui.Dispose();
    }
}

using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Streemu.Filme;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O Cinema na casca web (módulo <c>cinema</c>, CONTRATO-INTERFACE). A página desenha a lista, a entrada, a sala e a fila; o dono de tudo é o <see cref="CinemaMotor"/>. O vídeo continua sendo o mpv num
/// Panel nativo (o <see cref="CinemaPalco"/>), que sobe para cima da WebView2 no "buraco" que a página mediu (<c>cinema.area</c>): muda o pai e o retângulo, nunca o HWND. Perguntas com o vídeo por cima da
/// página não cabem na página (airspace): vão para a janela de página ou o diálogo do Windows (<see cref="PalcoSobreAPagina"/>).
/// </summary>
public sealed partial class MainForm
{
    readonly CinemaDaPonte.NumeradorDeSessao _sessaoDoCinema = new();
    /// <summary>A última medida que a página mandou (px CSS), ou nulo: recarregando, ou ainda sem desenhar o buraco.</summary>
    Rectangle? _areaCss;
    Rectangle? _ultimaAreaBoa;
    readonly CinemaDaPonte.EsperaDoBuraco _esperaDoBuraco = new();
    System.Windows.Forms.Timer? _esperaDaArea;
    bool _cinemaNaTela, _dialogoDoCinema;
    /// <summary>As imagens que os últimos estados anunciaram (capa e fotos): a página as pede por chave.</summary>
    readonly CinemaDaPonte.ImagensDoCinema _imagensDoCinema = new();

    CinemaMotor? Motor => _filmeForm is { IsDisposed: false } f ? f.Motor : null;

    /// <summary>O vídeo está por cima da página (a página não pode mostrar caixa nenhuma ali).</summary>
    bool PalcoSobreAPagina => Motor is { } m && m.Palco.Parent == _cascaHost && m.Palco.Visible || PalcoDaCasca is { SobreAPagina: true };

    /// <summary>Com o foco no vídeo (um clique nele) as teclas não passam pela página nem pela <see cref="FilmeTela"/>: vão daqui ao motor. Na transmissão, só o Esc em tela cheia.</summary>
    bool TeclaNoVideoDaCasca(Keys tecla) => Motor is { } m && m.Palco.Parent == _cascaHost && m.Palco.ContainsFocus
        && CinemaDaPonte.TeclaVaiAoMotor(m.Transmissao != null, m.EmTelaCheia, tecla == Keys.Escape) && m.Tecla(tecla);

    ModuloDaPonte ModuloDoCinema()
    {
        _cascaHost.SizeChanged += (_, _) => ColocarPalcoDoCinema();
        FormClosed += (_, _) => DevolverPalcoDoCinema();
        Disposed += (_, _) => _esperaDaArea?.Dispose();
        return new ModuloDaPonte(CinemaDaPonte.Modulo, EstadoDoCinemaWeb)
            .Acao("entrar", d =>
            {
                string id = d.Texto("id", 32);
                var m = MotorAberto();
                var a = m.Anuncios().FirstOrDefault(a => CinemaDaPonte.IdDoAnuncio(a) == id) ?? throw SessaoMudou();
                m.SelecionarCinema(a);
                return Feito();
            })
            .Acao("criar", _ => { MotorAberto().Criar(); return Feito(); })
            .Acao("voltar", _ => { MotorAberto().Voltar(); return Feito(); })
            .Acao("retomar", _ => { var m = MotorAberto(); BeginInvoke(m.Retomar); return Feito(); })
            .Acao("escolher", d => AbrirDialogoDoCinema(d, m => m.EscolherAsync(null)))
            .Acao("baixar", d => AbrirDialogoDoCinema(d, m => m.BaixarAsync(null)))
            .Acao("parar", d => { var m = MotorAberto(); ConferirEntrada(m, d.Texto("id", 32)); m.PararDownload(); return Feito(); })
            .Acao("assistir", d => { var m = MotorAberto(); ConferirEntrada(m, d.Texto("id", 32)); m.AssistirSemBaixar(); return Feito(); })
            .Acao("soltar", SoltarNoCinema)
            .Acao("area", d =>
            {
                var medida = new Rectangle(d.Inteiro("x", -20000, 20000), d.Inteiro("y", -20000, 20000), d.Inteiro("largura", 0, 20000), d.Inteiro("altura", 0, 20000));
                DefinirAreaDoCinema(medida.Width > 0 && medida.Height > 0 ? medida : null);
                return Feito();
            })
            .Acao("imagem", d =>
            {
                string chave = d.Texto("chave", 48);
                return new JsonObject { ["imagem"] = _imagensDoCinema.Obter(chave) };
            })
            .Acao("sair", d =>
            {
                var m = SessaoVista(d);
                BeginInvoke(() => { if (m.Transmissao is { } t) t.FecharPor("a pessoa saiu da sessão"); else m.SairDoFilme(); });
                return Feito();
            })
            .Acao("telaCheia", d => { var m = SessaoVista(d); BeginInvoke(m.PedirTelaCheia); return Feito(); })
            .Acao("tecla", d =>
            {
                var tecla = d.UmDe("tecla", "espaco", "esquerda", "direita", "esc", "l", "f") switch
                {
                    "espaco" => Keys.Space, "esquerda" => Keys.Left, "direita" => Keys.Right, "esc" => Keys.Escape, "l" => Keys.L, _ => Keys.F,
                };
                if (Motor is not { } m) return Feito();
                // tela cheia: F liga e desliga, Esc só sai (e o Esc sozinho nunca fecha o filme)
                if (tecla == Keys.F || tecla == Keys.Escape) { if ((tecla == Keys.F && m.Ocupado) || m.EmTelaCheia) BeginInvoke(m.PedirTelaCheia); }
                else if (m.Transmissao is { } t && m.Sessao == null) t.Tecla(tecla);
                else m.Tecla(tecla);
                AvisarModulo(CinemaDaPonte.Modulo);
                return Feito();
            })
            .Acao("tocar", d => { var m = SessaoDoArquivo(d, anfitriao: false); if (m.Sessao!.PodeControlar) m.TocarOuPausar(); return Feito(); })
            .Acao("pular", d => { var m = SessaoDoArquivo(d, anfitriao: false); int s = d.Inteiro("segundos", -60, 60); if (m.Sessao!.PodeControlar) m.Pular(s); return Feito(); })
            .Acao("todos", d => { var m = SessaoDoArquivo(d); m.DefinirTodos(d.Booleano("ligado")); m.Atualizar(); return Feito(); })
            .Acao("transmitir", d => { var m = SessaoDoArquivo(d); m.DefinirTransmitir(d.Booleano("ligado")); m.Atualizar(); return Feito(); })
            .Acao("esperar", d => { var m = SessaoDoArquivo(d); m.DefinirEsperar(d.Booleano("ligado")); m.Atualizar(); return Feito(); })
            .Acao("comecar", d => { var m = SessaoDoArquivo(d); m.Sessao!.ComecarAgora(); m.Atualizar(); return Feito(); })
            .Acao("fila.tocar", d => { var m = SessaoDoArquivo(d); m.TocarDaFila(ItemDaFila(m, d, "indice")); return Feito(); })
            .Acao("fila.remover", d => { var m = SessaoDoArquivo(d); m.RemoverDaFila(ItemDaFila(m, d, "indice")); m.Atualizar(); return Feito(); })
            .Acao("fila.mover", d =>
            {
                var m = SessaoDoArquivo(d);
                int de = ItemDaFila(m, d, "indice"), para = d.Inteiro("para", 0, m.FilaNaTela.Itens.Count - 1);
                m.MoverNaFila(de, para); m.Atualizar();
                return Feito();
            })
            .Acao("fila.anterior", d => { var m = SessaoDoArquivo(d); _ = m.AnteriorAsync(); return Feito(); })
            .Acao("fila.proximo", d => { var m = SessaoDoArquivo(d); _ = m.ProximoAsync(); return Feito(); })
            .Acao("fila.adicionar", d =>
            {
                var m = SessaoDoArquivo(d);
                if (_dialogoDoCinema) return Feito();
                _dialogoDoCinema = true;
                BeginInvoke(() => { try { m.AdicionarPeloDialogo(); } finally { _dialogoDoCinema = false; } });
                return Feito();
            });
    }

    static RecusaDaPonte SessaoMudou() => new(Ponte.Motivo.ValorInvalido, "Essa sessão mudou ou acabou. Volte ao Cinema e escolha de novo.");

    CinemaMotor MotorAberto() => Motor ?? throw SessaoMudou();

    /// <summary>A entrada que a pessoa viu ainda é a escolhida (<c>criar</c> = a sessão própria).</summary>
    static void ConferirEntrada(CinemaMotor m, string id)
    {
        bool mesma = m.Selecao.Detail && !m.ListaCinema && !m.Selecao.Missing
            && (m.AnuncioAtual() is { } a ? CinemaDaPonte.IdDoAnuncio(a) == id : id == "criar");
        if (!mesma) throw SessaoMudou();
    }

    /// <summary>O diálogo do Windows abre DEPOIS da resposta à página; o segundo clique, com o diálogo (ou a entrada) em curso, não faz nada.</summary>
    JsonObject? AbrirDialogoDoCinema(LeitorDeDados d, Func<CinemaMotor, Task> fazer)
    {
        var m = MotorAberto();
        ConferirEntrada(m, d.Texto("id", 32));
        if (_dialogoDoCinema || m.Abrindo || m.Baixando) return Feito();
        _dialogoDoCinema = true;
        BeginInvoke(async () =>
        {
            try { await fazer(m); }
            catch (Exception e) { Log.Info($"[filme] a entrada pela interface nova falhou: {e.GetType().Name}"); m.Avisar("Não deu para abrir o filme. Tente de novo."); }
            finally { _dialogoDoCinema = false; }
        });
        return Feito();
    }

    static readonly string[] ExtensoesDeVideo = [".mkv", ".mp4", ".avi", ".mov", ".webm", ".m4v", ".ts"];

    /// <summary>Arquivos arrastados para a página (os caminhos chegam à janela pela WebView2, nunca à página): na fila, se sou o anfitrião; senão como "escolher arquivo".</summary>
    JsonObject? SoltarNoCinema(LeitorDeDados d)
    {
        var m = MotorAberto();
        string id = d.Texto("id", 32);
        var videos = (_cascaWeb?.PegarArquivosSoltos() ?? []).Where(c => ExtensoesDeVideo.Contains(Path.GetExtension(c), StringComparer.OrdinalIgnoreCase)).ToArray();
        if (videos.Length == 0) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Não recebi um vídeo. Arraste um arquivo MKV, MP4, AVI, MOV ou WEBM, ou use o botão de escolher.");
        if (m.Sessao != null)
        {
            if (!m.Sessao.Anfitriao || id != _sessaoDoCinema.Id(m.Sessao)) throw SessaoMudou();
            m.AdicionarNaFila(videos); m.Atualizar();
            return Feito();
        }
        ConferirEntrada(m, id);
        if (_dialogoDoCinema || m.Abrindo) return Feito();
        _dialogoDoCinema = true;
        BeginInvoke(async () =>
        {
            try
            {
                var emOrdem = Fila.Ordenar(videos);
                await m.EscolherAsync(emOrdem[0]);
                if (emOrdem.Count > 1 && m.Sessao is { Anfitriao: true }) m.AdicionarNaFila(emOrdem.Skip(1));
            }
            catch (Exception e) { Log.Info($"[filme] o arquivo arrastado não abriu: {e.GetType().Name}"); m.Avisar("Não deu para abrir o filme. Tente de novo."); }
            finally { _dialogoDoCinema = false; }
        });
        return Feito();
    }

    /// <summary>A sessão (arquivo ou transmissão) que a pessoa viu ainda é a mesma.</summary>
    CinemaMotor SessaoVista(LeitorDeDados d)
    {
        var m = MotorAberto();
        string id = d.Texto("sessao", 16);
        if (id != _sessaoDoCinema.Id(m.Sessao ?? (object?)m.Transmissao)) throw SessaoMudou();
        return m;
    }

    CinemaMotor SessaoDoArquivo(LeitorDeDados d, bool anfitriao = true)
    {
        var m = SessaoVista(d);
        if (m.Sessao == null || anfitriao && !m.Sessao.Anfitriao) throw SessaoMudou();
        return m;
    }

    /// <summary>O item da fila é o que a pessoa viu (índice e nome): a fila anda sozinha.</summary>
    static int ItemDaFila(CinemaMotor m, LeitorDeDados d, string campo)
    {
        var itens = m.FilaNaTela.Itens;
        int i = d.Inteiro(campo, 0, 9999);
        if (i >= itens.Count || CinemaDaPonte.Resumo(d.Texto("nome", 200)) != CinemaDaPonte.Resumo(TransmitirDaPonte.LimparTexto(itens[i], 160)))
            throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "A fila mudou. Confira e tente de novo.");
        return i;
    }

    // ------------------------------------------------------------------ o estado

    string? ChaveDaFoto(CinemaMotor m, string? id, string nome)
    {
        if (m.Foto(id, nome) is not { } imagem) return null;
        string chave = $"f{CinemaDaPonte.Resumo(id ?? nome)}-{RuntimeHelpers.GetHashCode(imagem):x}";
        _imagensDoCinema.Anunciar(chave, () => ArteParaAPagina.DoAvatar(imagem));
        return chave;
    }

    string? ChaveDaCapa(CinemaMotor m, JsonObject? anuncio)
    {
        if (m.CapaDe(anuncio) is not { } capa) return null;
        string chave = $"c{CinemaDaPonte.Resumo((string?)anuncio!["filme"] + "|" + (string?)anuncio["capa"])}";
        _imagensDoCinema.Anunciar(chave, () => ArteParaAPagina.DaCapa(capa));
        return chave;
    }

    JsonObject EstadoDoCinemaWeb()
    {
        _imagensDoCinema.Comecar();
        var estado = MontarEstadoDoCinema();
        _imagensDoCinema.Terminar();
        return estado;
    }

    JsonObject MontarEstadoDoCinema()
    {
        if (Motor is not { } m)
            return CinemaDaPonte.Montar(new("lista", null, null, false, [], null, null));

        bool naEntrada = m.Navegando && m.Selecao.Detail && !m.ListaCinema && m.Sessao == null;
        string vista = !m.Navegando ? "sessao" : naEntrada ? "entrada" : "lista";
        var cartoes = vista != "lista" ? [] : m.Anuncios().Select(a => new CartaoDoCinema(CinemaDaPonte.IdDoAnuncio(a), (string?)a["nome"] ?? "Filme",
            (string?)a["anfitriao"] ?? "Um amigo", CinemaStatus.Of((string?)a["estado"]).Text, (int?)a["pessoas"], QuemNoCartao(m, a), ChaveDaCapa(m, a))).ToList();
        return CinemaDaPonte.Montar(new(vista, m.Aviso, m.SemRede, m.Participando, cartoes,
            vista == "entrada" ? EntradaDoMotor(m) : null, vista == "sessao" ? SessaoDoMotor(m) : null));
    }

    /// <summary>Quem aparece no cartão: o anfitrião e quem já entrou (<c>quem</c>/<c>quem_ids</c>, como o cartão do WinForms).</summary>
    IReadOnlyList<PessoaDoCinema> QuemNoCartao(CinemaMotor m, JsonObject a)
    {
        string? de = (string?)a["de"];
        string anfitriao = (string?)a["anfitriao"] ?? "Um amigo";
        var lista = new List<PessoaDoCinema> { new(anfitriao, Foto: ChaveDaFoto(m, de, anfitriao)) };
        var vistos = new HashSet<string>(StringComparer.Ordinal) { de is { Length: > 0 } ? de : "n:" + anfitriao };
        if (a["quem"] is JsonArray quem)
        {
            var ids = a["quem_ids"] as JsonArray;
            for (int i = 0; i < quem.Count && lista.Count < 8; i++)
            {
                if ((string?)quem[i] is not { Length: > 0 } nome) continue;
                string? id = ids != null && i < ids.Count && (string?)ids[i] is { Length: > 0 } x ? x : null;
                if (vistos.Add(id ?? "n:" + nome)) lista.Add(new(nome, Foto: ChaveDaFoto(m, id, nome)));
            }
        }
        return lista;
    }

    EntradaDaPagina? EntradaDoMotor(CinemaMotor m)
    {
        if (m.Entrada is not { } e) return null;
        var opcoes = e.Opcoes.Select(o => o.Codigo switch
        {
            "assistir" => new OpcaoDaPagina(o.Codigo, o.Titulo, o.Detalhe, e.RotuloAssistir ?? "Assistir agora", true, e.AssistirHabilitado ?? false),
            "tenho" => new OpcaoDaPagina(o.Codigo, o.Titulo, o.Detalhe, e.RotuloTenho ?? "Escolher arquivo", false, e.TenhoHabilitado ?? false),
            _ => new OpcaoDaPagina(o.Codigo, o.Titulo, o.Detalhe, e.RotuloPrincipal ?? "Baixar e assistir", e.PrincipalPrimario ?? false, e.PrincipalHabilitado ?? false),
        }).ToList();
        ProgressoDoCinema? progresso = e.Tipo == "baixando" && m.UltimoDownload?.Atual is { Fase: "baixando" } p
            ? new(p.Pct, p.BytesPorSegundo, p.EtaS >= 0 ? Progresso.Faltam(p.EtaS) : "") : null;
        return new(e.Anuncio is { } a ? CinemaDaPonte.IdDoAnuncio(a) : "criar", e.Tipo, e.Titulo, e.Subtitulo, e.ComEstado ? CinemaStatus.Of(e.Estado).Text : "",
            e.Pergunta, e.Rodape, opcoes, ChaveDaCapa(m, e.Anuncio), progresso);
    }

    SessaoDaPagina? SessaoDoMotor(CinemaMotor m)
    {
        if (m.Sessao is { } s)
        {
            var fila = m.FilaNaTela;
            var pessoas = m.PessoasDaSessao(s).Select(p => new PessoaDoCinema(p.Nome, p.Papel, p.Estado, p.Tom, ChaveDaFoto(m, p.Id.Length > 0 ? p.Id : null, p.Nome))).ToList();
            return new(_sessaoDoCinema.Id(s)!, "arquivo", s.Nome, s.Anfitriao ? m.Meu : s.NomeAnfitriao, s.Anfitriao, m.Aviso ?? m.Linha, pessoas,
                new(fila.Itens, fila.Atual, fila.Minha, fila.Dono, fila.Aberta),
                s.Anfitriao ? new(m.TodosMarcado, m.TransmitirLigado, m.EsperarMarcado, CinemaMotor.MostraEsperar(s)) : null,
                MpvUi.Ligada ? null : new(s.Tocando, s.PodeControlar, s.Aguardando, Sessao.Tempo(s.Posicao)), m.EmTelaCheia);
        }
        if (m.Transmissao is { } t)
        {
            // AnfitriaoSelecionado é o id da conta (o "de" do anúncio): a página leva o nome
            string dono = CinemaDaPonte.NomeDoAnfitriao(m.AnfitriaoSelecionado is { Length: > 0 } de ? m.NomeDe(de) : null, (string?)m.AnuncioAtual()?["anfitriao"]);
            return new(_sessaoDoCinema.Id(t)!, "transmissao", t.TituloAtual, dono, false, m.Aviso ?? $"Com {dono}",
                t.PessoasVistas.Select(n => new PessoaDoCinema(n, Foto: ChaveDaFoto(m, null, n))).ToList(),
                new(t.FilaNomes, t.FilaAtual, false, dono, t.FilaAberta), null, null, m.EmTelaCheia);
        }
        return null;
    }

    // ------------------------------------------------------------------ o vídeo

    /// <summary>Do fim do <see cref="SincronizarCascaWeb"/>: a tela do Cinema da casca entrou ou saiu da vista.</summary>
    void SincronizarPalcoDoCinema()
    {
        bool naTela = _cascaCobre && _telaNaCasca == RotasDaCasca.Cinema && Motor != null;
        if (naTela && Motor is { } m && (!_cinemaNaTela || m.Palco.Parent != _cascaHost))
        {
            _cinemaNaTela = true;
            // como a FilmeTela (Visible): minimizar não para o relógio, só sair da tela
            m.AVista = () => _cascaCobre && _telaNaCasca == RotasDaCasca.Cinema;
            m.Dono = () => this;
            m.PalcoEm(_cascaHost);
            m.Palco.Dock = DockStyle.None;
            m.Atualizar();
        }
        _cinemaNaTela = naTela;
        ColocarPalcoDoCinema();
    }

    /// <summary>A casca deixou de existir (chave desligada, queda, fechamento): o palco volta para a tela do WinForms, com o mesmo HWND e o filme tocando.</summary>
    void DevolverPalcoDoCinema()
    {
        _cinemaNaTela = false; _areaCss = null; _ultimaAreaBoa = null;
        _esperaDoBuraco.Precisar(false, false, DateTime.UtcNow);
        _esperaDaArea?.Stop();
        if (_filmeForm is not { IsDisposed: false } f || f.Motor.Palco.Parent != _cascaHost) return;
        if (f.Motor.Transmissao is { } t) t.FilaNaPagina = false;
        f.Motor.Dono = () => f.FindForm();
        f.ReceberPalco();
    }

    /// <summary>A página vai recarregar (ou acabou de): a medida de antes não vale mais.</summary>
    void EsquecerAreaDoCinema() => DefinirAreaDoCinema(null);

    void DefinirAreaDoCinema(Rectangle? css)
    {
        if (css == null && _areaCss != null) _esperaDoBuraco.Perdeu(DateTime.UtcNow);
        bool mudou = _areaCss != css;
        _areaCss = css;
        if (!mudou) return;
        ContarAreaPerdida();
        ColocarPalcoDoCinema();
    }

    void ContarAreaPerdida()
    {
        if (_areaCss != null) { _esperaDaArea?.Stop(); return; }
        if (_esperaDaArea == null)
        {
            _esperaDaArea = new() { Interval = (int)CinemaDaPonte.EsperaDaArea.TotalMilliseconds + 100 };
            _esperaDaArea.Tick += (_, _) => { _esperaDaArea!.Stop(); ColocarPalcoDoCinema(); };
        }
        _esperaDaArea.Stop(); _esperaDaArea.Start();
    }

    void ColocarPalcoDoCinema()
    {
        if (Motor is not { } m || m.Palco.Parent != _cascaHost) return;
        var palco = m.Palco;
        if (m.Transmissao is { } t) t.FilaNaPagina = true;
        // o prazo sem medida conta de quando o vídeo passa a precisar do buraco, não da entrada na lista
        if (_esperaDoBuraco.Precisar(_cinemaNaTela && !m.Navegando, _areaCss != null, DateTime.UtcNow)) ContarAreaPerdida();
        var onde = !_cinemaNaTela || m.Navegando ? null : CinemaDaPonte.Onde(m.EmTelaCheia, _areaCss is { } c ? CinemaDaPonte.Converter(c.X, c.Y, c.Width, c.Height, PxDaPagina, _cascaHost.ClientSize) : null,
            _ultimaAreaBoa, _areaCss == null ? _esperaDoBuraco.Ha(DateTime.UtcNow) : TimeSpan.Zero, _cascaHost.ClientSize);
        if (onde is not { } r) { palco.Visible = false; return; }
        if (!m.EmTelaCheia && _areaCss != null) _ultimaAreaBoa = r;
        if (palco.Bounds != r) palco.Bounds = r;
        bool apareceu = !palco.Visible;
        palco.Visible = true;
        if (apareceu) // o vídeo cobre o que a página tinha aberto: a central fecha e a pergunta do app sai pela janela própria
        {
            FecharCentralDeAvisos();
            _dialogos?.CancelarDaTela(caixaPerdida: true);
        }
        if (_cascaHost.Controls.GetChildIndex(palco) != 0) palco.BringToFront();
    }

    /// <summary>Liga o motor de uma tela do filme nova à casca.</summary>
    void LigarCinemaNaCasca(FilmeTela tela) => tela.Motor.Redesenhar += () =>
    {
        AvisarModulo(CinemaDaPonte.Modulo);
        if (tela.Motor.Palco.Parent == _cascaHost) ColocarPalcoDoCinema();
    };
}

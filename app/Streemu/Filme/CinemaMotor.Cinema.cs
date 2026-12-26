using System.Text.Json.Nodes;
using Streemu.Ui;
using Streemu.Util;

namespace Streemu.Filme;

public sealed partial class CinemaMotor
{
    readonly CinemaSelection _selecao = new();
    StreamTela? _transmissao;
    bool _catalogo = true, _listaCinema = true, _abrindo, _parcialPendente;

    /// <summary>A sessão escolhida na lista.</summary>
    public CinemaSelection Selecao => _selecao;
    /// <summary>A pessoa está na lista (e não na entrada de uma sessão).</summary>
    public bool ListaCinema => _listaCinema;
    /// <summary>A transmissão aberta aqui (quem assiste sem baixar).</summary>
    public StreamTela? Transmissao => _transmissao;
    public string? SemRede => _lig.SemRede();
    public Ui.Avatars.AvatarImage? Foto(string? id, string nome) => _lig.Avatar?.Invoke(id, nome);
    public string Meu => _lig.MeuNome;
    public string? NomeDe(string id) => _lig.NomeDe?.Invoke(id);

    public IReadOnlyList<JsonObject> Anuncios() => _lig.Anuncios?.Invoke() ?? (_lig.Anuncio() is { } a ? [a] : []);
    public JsonObject? AnuncioAtual() => _selecao.Selected;
    public string? AnfitriaoSelecionado => (string?)_selecao.Selected?["de"];
    public bool Participando => Ocupado || _lig.OutraParticipacao?.Invoke() == true;
    /// <summary>O player (filme com o arquivo ou pela transmissão) está à vista, e não a lista ou a entrada do Cinema: a barra flutuante não abre por cima dele.</summary>
    public bool VideoNaTela => (Sessao != null || _transmissao != null) && !_catalogo;

    public void Criar() { if (PodeMudar()) { _selecao.Create(); _listaCinema = false; Livre = true; Atualizar(); } }
    public void Voltar() { if (!Ocupado) _selecao.Back(); _listaCinema = true; _catalogo = true; Atualizar(); }
    /// <summary>"Voltar à sessão".</summary>
    public void Retomar()
    {
        if (Sessao != null || Ocupado || _transmissao != null) { RetomarPlayer(); }
        else _lig.Retomar?.Invoke();
    }

    // O formulário existente vira filho antes de abrir o mpv. Navegar nunca troca o HWND do vídeo.
    public void MostrarTransmissao(StreamTela tela)
    {
        if (_transmissao != null && _transmissao != tela) throw new InvalidOperationException("Saia da sessão atual antes de entrar em outra.");
        _transmissao = tela;
        tela.TopLevel = false;
        tela.FormBorderStyle = FormBorderStyle.None;
        tela.Dock = DockStyle.Fill;
        _transmissaoHost.Controls.Add(tela);
        tela.Fechou += () =>
        {
            if (_transmissao != tela) return;
            _transmissao = null;
            _catalogo = _listaCinema = true;
            Atualizar();
        };
        tela.Show();
        RetomarPlayer();
    }

    public void RetomarPlayer()
    {
        _listaCinema = _catalogo = false;
        Atualizar();
        if (_transmissao is { IsDisposed: false } tela) tela.FocusVideo();
        else _tela.Focus();
    }

    public void SelecionarCinema(JsonObject a)
    {
        if (!PodeMudar()) return;
        _selecao.Select(a); _listaCinema = false; _parcial = null; Livre = true; _catalogo = true; Atualizar();
    }

    public void MostrarCatalogo() { _catalogo = _listaCinema = true; Atualizar(); }
    public void AtualizarAnuncios() => Atualizar();

    /// <summary>Chegou uma capa (spec 017): o anúncio não mudou, então as vistas redesenham.</summary>
    public void AtualizarCapas() => Atualizar();

    /// <summary>A capa do anúncio (pelo id do filme e o hash), ou nulo para o degradê.</summary>
    public Image? CapaDe(JsonObject? anuncio) =>
        anuncio == null || _lig.Capa == null ? null : _lig.Capa((string?)anuncio["filme"] ?? "", (string?)anuncio["capa"]);

    bool PodeMudar()
    {
        if (!Participando) return true;
        Avisar("Você já participa de uma sessão. Volte à sessão e saia dela antes de criar ou entrar em outra.");
        return false;
    }

    public bool PodeEntrar()
    {
        if (!PodeMudar()) return false;
        _selecao.Refresh(Anuncios(), false);
        if (_selecao.Missing) { Avisar("Esta sessão encerrou. Volte ao Cinema e escolha outra."); return false; }
        if (!_selecao.Detail) { Avisar("Escolha uma sessão ou crie a sua no Cinema."); return false; }
        return true;
    }

    // Os ensaios existentes chamam Escolher/Baixar sem clique; só inferir quando não existe ambiguidade.
    bool PrepararEntrada()
    {
        if (!Participando) _listaCinema = false;
        if (_selecao.Detail) return true;
        var anuncios = Anuncios();
        if (anuncios.Count == 0) _selecao.Create();
        else if (anuncios.Count == 1) _selecao.Select(anuncios[0]);
        else { Avisar("Escolha a sessão no Cinema antes de abrir o arquivo."); return false; }
        return true;
    }

    void AtualizarCinema()
    {
        bool browser = Sessao == null && _transmissao == null || _catalogo;
        Navegando = browser;
        _tela.Visible = !browser && _transmissao == null;
        _transmissaoHost.Visible = !browser && _transmissao != null;
        if (!browser) return;
        // O HWND do mpv permanece no mesmo painel. Ocultar a apresentação não encerra a sessão.
        _selecao.Refresh(Anuncios(), Ocupado);
    }

    void ConsultarParcial(string filme)
    {
        if (_parcialPendente || (_parcialDe == filme && DateTime.Now - _parcialEm <= TimeSpan.FromSeconds(2))) return;
        _parcialPendente = true; _parcialDe = filme; _parcialEm = DateTime.Now;
        _ = Task.Run(() => Download.JaBaixado(Download.PastaPadrao, filme)).ContinueWith(result => Ui(() =>
        {
            _parcialPendente = false;
            if (result.IsCompletedSuccessfully && (string?)_selecao.Selected?["filme"] == filme) _parcial = result.Result;
        }));
    }
}

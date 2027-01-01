using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// As telas da casca por módulo (spec 048): a lista das migradas, o host WinForms que cada uma cobre, o aviso <c>&lt;módulo&gt;.mudou</c>, o <c>tela.ir</c> e os diálogos.
/// Migrar uma tela é uma linha em <see cref="TelasMigradasDaCasca"/>, o módulo num partial próprio e a tela em <c>web/src/telas/</c>.
/// </summary>
public sealed partial class MainForm
{
    /// <param name="Rota">A tela (<see cref="RotasDaCasca"/>) que a casca passa a mostrar; nulo = só o módulo.</param>
    /// <param name="Modulo">O módulo da tela; nulo nas que usam os comandos fixos da ponte.</param>
    /// <param name="PrecisaDeTique">O estado depende do tempo: é conferido a cada segundo enquanto a tela está à vista.</param>
    sealed record TelaMigrada(string? Rota, Func<ModuloDaPonte>? Modulo = null, bool PrecisaDeTique = false);

    TelaMigrada[] TelasMigradasDaCasca() =>
    [
        new(RotasDaCasca.Novidades), // F5
        new(RotasDaCasca.Fichario), // F7b: o fichário do Perfil, na mesma vista das Configurações
        new(RotasDaCasca.Configuracoes), // F6
        new(RotasDaCasca.Configuracoes, ModuloDeAjustesDaCasca), // Firewall e selo de exemplo (MainForm.ConfigWeb.cs)
        new(RotasDaCasca.Configuracoes, ModuloDeDetalhesDaCasca, PrecisaDeTique: true), // envios, detalhes técnicos e registro (MainForm.DiagnosticoWeb.cs); o tique acompanha o log
        new(RotasDaCasca.Inicio, ModuloDoInicio, PrecisaDeTique: true), // MainForm.InicioWeb.cs (o tique: o tempo no ar e o que não avisa)
        new(null, ModuloDasOutrasVersoes), // o cartão das outras versões no Início (MainForm.OutrasVersoesWeb.cs; o tique dele é o TiqueDasOutrasVersoes)
        new(RotasDaCasca.Arquivos, () => ArquivosWeb.Modulo()), // fatia E (MainForm.ArquivosWeb.cs)
        new(RotasDaCasca.Arquivos, () => ArquivosWeb.ModuloDosAmigos()),
        new(RotasDaCasca.Arquivos, () => ArquivosWeb.ModuloDoHistorico()),
        new(null, () => ArquivosWeb.ModuloDosPedidos()), // os pedidos esperando por mim: valem também na Início
        new(RotasDaCasca.Transmitir, ModuloDoTransmitir, PrecisaDeTique: true), // MainForm.TransmitirWeb.cs
        new(RotasDaCasca.Transmitir, ModuloDasReacoes), // a conversa da minha live (MainForm.Reacoes.cs)
        new(null, ModuloDosEmotes), // o catálogo dos emotes (MainForm.Emotes.cs)
        new(RotasDaCasca.Grupos, ModuloDosGrupos), // MainForm.GruposWeb.cs
        new(RotasDaCasca.Grupos, ModuloDosEmotesDoGrupo), // MainForm.EmotesDoGrupoWeb.cs
        new(RotasDaCasca.Configuracoes, ModuloDaMinhaConta), // o Perfil: nome, avatar e conta (MainForm.ContaWeb.cs)
        new(RotasDaCasca.Entrada, ModuloDaEntrada), // a tela sem conta
        new(RotasDaCasca.Mumu, ModuloDaMumu), // fatia F
        new(RotasDaCasca.Apoiar, ModuloDoApoiar), // fatia F
        new(null, ModuloDosAvisos, PrecisaDeTique: true), // fatia F: a central do sino e as faixas
        new(RotasDaCasca.Cinema, ModuloDoCinema, PrecisaDeTique: true), // MainForm.CinemaWeb.cs
        new(RotasDaCasca.Palco, ModuloDoPalco, PrecisaDeTique: true), // MainForm.PalcoWeb.cs
    ];

    readonly List<(TelaMigrada Tela, ModuloDaPonte Modulo)> _modulosWeb = [];
    readonly HashSet<string> _modulosAvisados = new(StringComparer.Ordinal);
    DialogosDaCasca? _dialogos;
    /// <summary>O host WinForms que a casca escondeu na última sincronização: volta quando ela sai da frente sem um <c>ApplyView</c>.</summary>
    Control? _hostCoberto;
    /// <summary>A casca é a tela agora. Não se usa o <c>Visible</c> do host: com a janela na bandeja ele responde falso.</summary>
    bool _cascaCobre;
    bool _cascaOlhando;

    /// <summary>Perguntas e avisos: na página com a casca à vista, senão o diálogo e o aviso de sempre.</summary>
    internal DialogosDaCasca Dialogos => _dialogos ??= new DialogosDaCasca(
        () => _cascaPaginaPronta && _cascaWeb is { EmPe: true } && _cascaHost.Visible && JanelaAVista && !PalcoSobreAPagina,
        (tipo, dados) => _cascaWeb?.EmitirEvento(tipo, dados) == true,
        PerguntarNativo,
        Notify,
        acao => { if (IsDisposed) _dialogos?.CancelarTudo(); else if (IsHandleCreated) BeginInvoke(acao); else acao(); })
    {
        Fora = ForaDaCasca, // MainForm.MenusWeb.cs: com a interface só web, fora de vista é a janela de página, não o diálogo do Windows
        CancelarFora = d => _janelaDePagina?.Dialogos.Cancelar(d),
        Focar = () => { if (Form.ActiveForm == this) _cascaWeb?.Focar(); }, // só com a janela ativa: nada de roubar o foco de quem está no jogo
        Depois = (prazo, acao) =>
        {
            var relogio = new System.Windows.Forms.Timer { Interval = (int)prazo.TotalMilliseconds };
            relogio.Tick += (_, _) => { relogio.Dispose(); if (!IsDisposed) acao(); };
            relogio.Start();
        },
    };

    bool JanelaAVista => Visible && WindowState != FormWindowState.Minimized;

    void RegistrarTelasDaCasca()
    {
        foreach (var tela in TelasMigradasDaCasca())
        {
            if (tela.Rota != null) TelasDaCasca.Registrar(tela.Rota); // só vale com a chave ligada: sem ela a casca nem nasce
            if (tela.Modulo == null) continue;
            var modulo = tela.Modulo();
            modulo.ConferirRota(tela.Rota);
            _modulosWeb.Add((tela, modulo));
        }
    }

    /// <summary>Liga uma casca nova (antes de ela subir) aos módulos, ao <c>tela.ir</c> e aos diálogos.</summary>
    void LigarModulosNaCasca(CascaWeb casca)
    {
        foreach (var (_, modulo) in _modulosWeb) casca.Ponte.Registrar(modulo);
        casca.Ponte.IrParaTela = IrParaTelaDaCasca;
        casca.Ponte.ResponderDialogo = (id, botao, texto) => Dialogos.Responder(id, botao, texto);
        casca.PaginaPronta += () => { if (IsHandleCreated) BeginInvoke(AplicarFaixas); }; // as faixas de sempre passam para a página
        casca.Ponte.DialogoAberto = id => Dialogos.Abriu(id);
        casca.Ponte.Perguntando = () => _dialogos?.Perguntando == true;
        // no Início valem as ações do Transmitir: é o painel da direita que as pede, a começar pela que o abre
        casca.Ponte.NaTela = nome => _modulosWeb.Any(m => m.Modulo.Nome == nome && m.Tela.Rota == TelaDaPagina(casca))
            || nome == ModuloTransmitir && TelaDaPagina(casca) == RotasDaCasca.Inicio;
    }

    /// <summary>A rota da vista de agora, ou nulo quando ela é sempre do WinForms.</summary>
    string? RotaDaVistaAtual()
    {
        if (_entradaNaCasca) return RotasDaCasca.Entrada; // sem conta a entrada cobre tudo (MainForm.ContaWeb.cs)
        var vista = VistaAtual();
        return vista switch
        {
            SideView.Settings => NomeDaTelaDasConfiguracoes, // "fichario" (F7b) ou "configuracoes": MainForm.FicharioWeb.cs
            SideView.Insignias => null, // os bolsos de sempre seguem no WinForms; o fichário web é a rota acima
            SideView.Stage => PalcoDaCasca is { EmReserva: false } ? RotasDaCasca.Palco : null, // o palco de sempre segue no WinForms
            SideView.Home => InicioPodeSerDaCasca ? RotasDaCasca.Inicio : null, // sem conta, a Início de sempre (MainForm.InicioWeb.cs)
            _ => RotasDaCasca.Tela(vista),
        };
    }

    Control HostDaVista(SideView vista) => vista switch
    {
        SideView.Stage => _stageCanvas,
        SideView.Settings => _settingsHost,
        SideView.Filme => _filmeHost,
        SideView.Transmit => _preparationHost,
        SideView.Arquivos => _arquivosHost,
        SideView.Grupos => _gruposHost,
        SideView.Novidades => _novidadesHost,
        SideView.Mumu => _mumuHost,
        SideView.Apoiar => _apoiarHost,
        SideView.Insignias => _ficharioHost,
        _ => _homeHost,
    };

    /// <summary>Esconde o host da vista atual se a casca o substitui, e devolve o que ela escondeu antes e já não cobre. Pode ser chamado de novo: o <c>ApplyView</c> mexe no palco e na preparação depois da casca.</summary>
    void CobrirHostDaVista()
    {
        var cobrir = _cascaCobre && !PaginaDeTesteDaCasca ? HostDaVista(VistaAtual()) : null;
        if (_hostCoberto != null && _hostCoberto != cobrir) _hostCoberto.Visible = _hostCoberto == HostDaVista(VistaAtual());
        _hostCoberto = cobrir;
        if (cobrir != null) cobrir.Visible = false;
        AplicarFaixas(); // MainForm.AvisosWeb.cs: faixas de sempre ou da casca, conforme a tela
    }

    /// <summary>
    /// O estado de um módulo pode ter mudado. Barato de chamar de qualquer lugar: os avisos do mesmo ciclo de mensagens viram um, o estado só é montado com a tela à vista
    /// (ou módulo global) e só viaja se mudou.
    /// </summary>
    internal void AvisarModulo(string nome)
    {
        if (InvokeRequired) { Ui(() => AvisarModulo(nome)); return; }
        if (!ModuloPodeSair(nome) || !_modulosAvisados.Add(nome)) return;
        BeginInvoke(() =>
        {
            _modulosAvisados.Remove(nome);
            if (!IsDisposed && ModuloPodeSair(nome)) _cascaWeb?.EmitirModuloMudou(nome);
        });
    }

    bool ModuloPodeSair(string nome)
    {
        if (!IsHandleCreated || !_cascaPaginaPronta || _cascaWeb is not { EmPe: true }) return false;
        foreach (var (tela, modulo) in _modulosWeb)
            if (modulo.Nome == nome) return modulo.Global || (RotaDoModuloAVista(tela, modulo) && JanelaAVista);
        return false;
    }

    /// <summary>A tela entrou na vista, ou a janela voltou: o módulo dela pode ter mudado enquanto ninguém olhava.</summary>
    void AvisarModuloDaTelaAtual()
    {
        foreach (var (tela, modulo) in _modulosWeb)
            if (tela.Rota != null && RotaDoModuloAVista(tela, modulo)) AvisarModulo(modulo.Nome);
    }

    /// <summary>Do tique de 1 s que já existe (<c>KeepLiveCards</c>).</summary>
    void TickDosModulosWeb()
    {
        foreach (var (tela, modulo) in _modulosWeb)
            if (tela.PrecisaDeTique && !(modulo.Nome == ModuloTransmitir && PainelSemFoco && !_preparationBusy)) AvisarModulo(modulo.Nome);
    }

    /// <summary><c>tela.ir</c>: adiado para depois da resposta e com o mesmo descarte dos outros pedidos de tela (MainForm.ConfigWeb.cs).</summary>
    void IrParaTelaDaCasca(string tela, string? id)
    {
        if (!IsHandleCreated || _telaNaCasca == null || _pedidoDeTelaPendente) return;
        _pedidoDeTelaPendente = true;
        BeginInvoke(() =>
        {
            _pedidoDeTelaPendente = false;
            if (IsDisposed) return;
            try { IrParaRota(tela, id); }
            catch (Exception e) { Log.Info($"Interface web: não deu para abrir a tela pedida ({e.GetType().Name})."); }
        });
    }

    /// <summary>Os mesmos métodos que a barra lateral chama (MainForm.BarraWeb.cs).</summary>
    void IrParaRota(string tela, string? id)
    {
        switch (tela)
        {
            case RotasDaCasca.Inicio: HideFlyout(); ShowView(stage: false); break;
            case RotasDaCasca.Palco: HideFlyout(); ShowView(stage: true); break;
            case RotasDaCasca.Transmitir: HideFlyout(); OpenTransmission(); break;
            case RotasDaCasca.Cinema: HideFlyout(); AbrirFilme(); break;
            case RotasDaCasca.Arquivos: MostrarArquivos(); break;
            case RotasDaCasca.Mumu: MostrarMumu(); break;
            case RotasDaCasca.Grupos: MostrarGrupos(); break;
            case RotasDaCasca.Novidades: MostrarNovidades(); break;
            case RotasDaCasca.Apoiar: MostrarApoiar(); break;
            case RotasDaCasca.Configuracoes: HideFlyout(); ZerarPedidoDoFichario(); ShowSettings(); break;
            case RotasDaCasca.Fichario: HideFlyout(); AbrirFicharioNaCasca(id); break;
        }
    }

    /// <summary>O diálogo de reserva (<see cref="DialogoNativo"/>). Com campo de texto, o de sempre.</summary>
    RespostaDoDialogo? PerguntarNativo(DialogoWeb d)
    {
        if (d.Campo is { } campo)
            return DialogoTexto.Pedir(this, d.Titulo, campo.Rotulo ?? d.Texto, campo.ValorNoTeto, campo.Maximo) is { } texto ? new(d.Principal.Id, texto) : null;
        var escolhido = DialogoNativo.Perguntar(d,
            pagina => TaskDialog.ShowDialog(this, pagina),
            r => MessageBox.Show(this, r.Texto, r.Titulo, r.Ok == null ? MessageBoxButtons.OK : MessageBoxButtons.OKCancel, r.Atencao ? MessageBoxIcon.Warning : MessageBoxIcon.Information,
                r.PadraoNoCancelar ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1) == DialogResult.OK,
            e => Log.Info($"Interface web: o TaskDialog não abriu ({e.GetType().Name}); usei o MessageBox."));
        return escolhido == null ? null : new(escolhido, null);
    }
}

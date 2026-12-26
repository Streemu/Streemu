using Streemu.Arquivos;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A tela Arquivos na casca web (spec 048, fatia E): a ponte entre os módulos (<c>Ui/Web/ArquivosDaPonte.cs</c>) e o fluxo de sempre (MainForm.Arquivos.cs e MainForm.ArquivosTela.cs).
/// </summary>
public partial class MainForm
{
    ArquivosDaPonte? _arquivosWeb;
    ArquivosDaPonte ArquivosWeb => _arquivosWeb ??= new ArquivosDaPonte(new FonteDeArquivosDaJanela(this));
    string _amigosAvisados = "";
    int _historicoAvisado;

    /// <summary>Chamado no redesenho da tela (no máximo 4 vezes por segundo, e sempre 1 vez por segundo); o <c>mudou</c> só sai com a página à vista e se o estado mudou.</summary>
    void AvisarArquivosNaWeb(bool umSegundo)
    {
        if (!_cascaPaginaPronta) return;
        AvisarModulo(ArquivosDaPonte.Nome);
        AvisarModulo(ArquivosDaPonte.NomeDosPedidos);
        if (!umSegundo) return;
        // o histórico tem até 200 linhas: só monta quando mudou (o módulo da tela ao voltar e o Mudou() continuam avisando)
        int historico = ArquivosDaPonte.AssinaturaDoHistorico(HistoricoArquivos.Itens, DateTime.Now);
        if (historico != _historicoAvisado)
        {
            _historicoAvisado = historico;
            AvisarModulo(ArquivosDaPonte.NomeDoHistorico);
        }
        // as fotos pesam: só confere o estado dos amigos quando algo da lista mudou
        string amigos = string.Join("\n", (_room?.Friends ?? []).Select(f => $"{f.Id}|{NomeNaTela(f)}|{f.Visual}|{_friendAvatars?.ImageOf(f.Id)?.GetHashCode()}"));
        if (amigos == _amigosAvisados) return;
        _amigosAvisados = amigos;
        AvisarModulo(ArquivosDaPonte.NomeDosAmigos);
    }

    sealed class FonteDeArquivosDaJanela(MainForm janela) : IFonteDeArquivos
    {
        public bool Ligado => ArquivosLigado;
        public DateTime Agora => DateTime.Now;

        public IReadOnlyList<AmigoDaPonte> Amigos => (janela._room?.Friends ?? []).OrderBy(f => janela.NomeNaTela(f))
            .Select(f => new AmigoDaPonte(f.Id, janela.NomeNaTela(f), f.Visual?.Cor, f.Visual?.Insignia)).ToList();

        public string? Foto(string id) => ArteParaAPagina.DoAvatar(janela._friendAvatars?.ImageOf(id));
        public string? ArteDaInsignia(string id) => ArteParaAPagina.DaInsignia(id);
        public IReadOnlyList<PedidoEmCurso> Pedidos => janela.PedidosArquivo;
        public IReadOnlyList<ItemHistorico> Historico => janela.HistoricoArquivos.Itens;
        public string PastaRecebidos => janela.HistoricoArquivos.PastaRecebidos;
        public Task<string?> OferecerAsync(string amigoId, IReadOnlyList<string> caminhos) => janela.OferecerArquivosAsync(amigoId, caminhos);
        public Task<string?> FazerNoPedidoAsync(string pedido, string codigo) => janela.FazerNoPedidoAsync(pedido, codigo);
        public Task<string?> PedirDeNovoAsync(ItemHistorico item) => janela.PedirArquivoDeNovoAsync(item);
        public IReadOnlyList<string> PegarSoltos() => janela._cascaWeb?.PegarArquivosSoltos() ?? [];

        // as ações assíncronas já começam fora do evento da página (a ponte as posta): a janela modal não trava a WebView2
        public Task<IReadOnlyList<string>> EscolherArquivosAsync()
        {
            if (janela.IsDisposed) return Task.FromResult<IReadOnlyList<string>>([]);
            using var dlg = new OpenFileDialog { Multiselect = true, Title = "Escolher arquivos para enviar" };
            return Task.FromResult<IReadOnlyList<string>>(dlg.ShowDialog(janela) == DialogResult.OK ? dlg.FileNames : []);
        }

        public Task TrocarPastaAsync()
        {
            if (!janela.IsDisposed) janela.TrocarPastaDeRecebidos();
            return Task.CompletedTask;
        }

        public void LimparHistorico()
        {
            janela.HistoricoArquivos.Limpar();
            janela._arquivosSujo = true;
        }

        public string? Abrir(string caminho, bool naPasta) => AbrirNoWindows(caminho, naPasta);
        public Task<string?> PerguntarAsync(DialogoWeb dialogo) => janela.Dialogos.PerguntarAsync(dialogo);
        public void Avisar(string texto) => janela.Dialogos.Avisar(texto, TipoDeAviso.Sucesso);

        public void Mudou()
        {
            janela._arquivosSujo = true; // a tela WinForms (e a conta na barra) redesenha no próximo tique
            janela.AvisarModulo(ArquivosDaPonte.Nome);
            janela.AvisarModulo(ArquivosDaPonte.NomeDoHistorico);
            janela.AvisarModulo(ArquivosDaPonte.NomeDosPedidos);
        }
    }
}

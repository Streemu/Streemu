using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Insignias;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A tela Grupos da interface nova (spec 048; <c>web/src/telas/grupos.ts</c>): o estado que a página desenha e as ações dela. As chamadas ao servidor são as de <c>MainForm.Grupos.cs</c> (as
/// mesmas da tela de sempre); aqui ficam as perguntas na página e a conferência do estado depois de cada resposta.
/// </summary>
public sealed partial class MainForm
{
    AvisoDosGrupos? _gruposAviso;
    bool _gruposOcupado;

    ModuloDaPonte ModuloDosGrupos() => GruposDaPonte.Criar(new FonteDosGrupos(
        Obter: EstadoDosGruposAgora,
        Erro: frase => AvisoGrupos(frase, true),
        Criar: nome => ExecutarGrupoAsync(() => CriarGrupoUiAsync(nome)),
        Entrar: texto => ExecutarGrupoAsync(() => EntrarGrupoUiAsync(texto)),
        Copiar: id => ExecutarGrupoAsync(() => CopiarConviteUiAsync(id)),
        Renomear: RenomearNaPaginaAsync,
        Trocar: TrocarNaPaginaAsync,
        Sair: SairNaPaginaAsync,
        Remover: RemoverNaPaginaAsync));

    /// <summary>Só memória: nada de rede nem disco (a busca dos detalhes é do <see cref="AtualizarGruposUi"/>).</summary>
    EstadoDosGrupos EstadoDosGruposAgora()
    {
        string? meu = _conta?.ContaId;
        var grupos = LinhasDeGrupos().Select(g => new GrupoDaPagina(g.Id, g.Nome, g.Papel,
            g.Membros?.Select(m => PessoaDoGrupoAgora(m, meu)).OrderByDescending(p => p.Dono).ThenBy(p => p.Nome, StringComparer.CurrentCultureIgnoreCase).ToList())).ToList();
        return new EstadoDosGrupos(_gruposCarregando, _gruposOcupado, _gruposAviso, grupos, grupos.Count == 0 ? MumuSemGrupo() : null);
    }

    string? _mumuSemGrupo;
    bool _mumuSemGrupoClara;

    /// <summary>A Mumu dormindo, pequena, para a tela sem grupo (feita uma vez por tema).</summary>
    string? MumuSemGrupo()
    {
        if (_mumuSemGrupo != null && _mumuSemGrupoClara == Theme.IsLight) return _mumuSemGrupo;
        try
        {
            using var arte = UiBrand.LoadArt(UiBrand.ThemedName(UiBrand.SleepingMumu));
            using var pequena = new Bitmap(arte, new Size(200, Math.Max(1, 200 * arte.Height / arte.Width)));
            using var saida = new MemoryStream();
            pequena.Save(saida, System.Drawing.Imaging.ImageFormat.Png);
            _mumuSemGrupoClara = Theme.IsLight;
            return _mumuSemGrupo = ArteParaAPagina.DataPng(saida.ToArray());
        }
        catch (Exception e) { Log.Info($"Interface web: a arte da tela Grupos não carregou ({e.GetType().Name})."); return null; }
    }

    PessoaDoGrupo PessoaDoGrupoAgora(MembroInfo m, string? meu)
    {
        bool eu = m.Id == meu;
        var visual = eu ? VisualProprio() ?? m.Visual : m.Visual;
        string? insignia = Insignias07.Ligado && visual?.Insignia is { } i && CatalogoDeInsignias.Conhece(i) ? i : null;
        return new PessoaDoGrupo(
            m.Id, eu ? m.Apelido : NomeNaTela(m.Id, m.Apelido), !eu && Apelidos.Tem(m.Id) ? m.Apelido : null, m.Papel == "dono", eu,
            Cor: Insignias07.Ligado ? visual?.Cor : null,
            Nivel: insignia != null && visual!.NivelDaMoldura > 0 ? visual.NivelDaMoldura : null,
            NivelConta: Insignias07.Ligado ? visual?.NivelConta : null,
            Insignia: insignia,
            InsigniaNome: insignia == null ? null : CatalogoDeInsignias.Nome(insignia),
            InsigniaArte: insignia == null ? null : ArteParaAPagina.DaInsignia(insignia),
            Avatar: ArteParaAPagina.DoAvatar(eu ? MyAvatarImage() : _friendAvatars?.ImageOf(m.Id)));
    }

    bool SouDonoDe(string id) => _conta?.Grupos.Any(g => g.Id == id) == true && _gruposInfo.TryGetValue(id, out var d) && d.Info.Papel == "dono";

    async Task<bool> ConfirmarNaPaginaAsync(string titulo, string texto, string acao, TipoDeBotao tipo) =>
        await Dialogos.PerguntarAsync(new DialogoWeb(titulo, texto, [new("cancelar", "Cancelar"), new("sim", acao, tipo)])) == "sim" && !IsDisposed;

    async Task RenomearNaPaginaAsync(string id)
    {
        if (NomeDoGrupo(id) is not { } atual) { AvisoGrupos(TextosDosGrupos.SumiuGrupo, true); return; }
        var novo = await Dialogos.PedirTextoAsync(new DialogoWeb(TextosDosGrupos.TituloRenomear, TextosDosGrupos.RotuloNovoNome,
            [new("salvar", "Salvar", TipoDeBotao.Primario), new("cancelar", "Cancelar")], Campo: new(GruposDaPonte.LimiteDoNome, atual)));
        if (novo == null || IsDisposed) return;
        if (!SouDonoDe(id)) { AvisoGrupos(TextosDosGrupos.SumiuGrupo, true); return; }
        await ExecutarGrupoAsync(() => RenomearGrupoUiAsync(id, novo));
    }

    async Task TrocarNaPaginaAsync(string id)
    {
        if (!await ConfirmarNaPaginaAsync(TextosDosGrupos.TituloTrocar, TextosDosGrupos.ConfirmaTrocar, "Trocar", TipoDeBotao.Primario)) return;
        if (!SouDonoDe(id)) { AvisoGrupos(TextosDosGrupos.SumiuGrupo, true); return; }
        await ExecutarGrupoAsync(() => TrocarConviteUiAsync(id));
    }

    async Task SairNaPaginaAsync(string id)
    {
        if (!await ConfirmarNaPaginaAsync(TextosDosGrupos.TituloSair, GruposView.ConfirmaSair, "Sair", TipoDeBotao.Perigo)) return;
        if (_conta?.Grupos.Any(g => g.Id == id) != true) { AvisoGrupos(TextosDosGrupos.SumiuGrupo, true); return; }
        await ExecutarGrupoAsync(() => SairGrupoUiAsync(id));
    }

    async Task RemoverNaPaginaAsync(string id, string pessoa)
    {
        string nome = _gruposInfo.TryGetValue(id, out var d) && d.Info.Membros.FirstOrDefault(m => m.Id == pessoa) is { } m ? NomeNaTela(m.Id, m.Apelido) : "";
        if (!await ConfirmarNaPaginaAsync(TextosDosGrupos.TituloRemover, TextosDosGrupos.ConfirmaRemover(nome), "Remover", TipoDeBotao.Perigo)) return;
        if (!SouDonoDe(id) || !_gruposInfo[id].Info.Membros.Any(x => x.Id == pessoa)) { AvisoGrupos(TextosDosGrupos.SumiuGrupo, true); return; }
        await ExecutarGrupoAsync(() => RemoverMembroUiAsync(id, pessoa));
    }
}

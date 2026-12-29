using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui.Web;

namespace Streemu;

/// <summary>Os emotes do grupo na interface nova (spec 061, E6): o módulo <c>emotesgrupo</c> da tela Grupos. A tela WinForms, congelada, não os mostra.</summary>
public sealed partial class MainForm
{
    ModuloDaPonte ModuloDosEmotesDoGrupo() => EmotesDoGrupoDaPonte.Criar(new FonteDosEmotesDoGrupo(
        Listas: () => _emotesDosGrupos,
        Conta: () => _conta is { TemConta: true } c ? c : null,
        Servico: () => Emotes,
        Nome: NomeNoGrupo,
        Saiu: SaiuDoGrupo,
        AoVivo: () => TransmitindoAgora,
        Animar: () => AnimarEmotes,
        Denunciar: async corpo =>
        {
            if (_conta is not { TemConta: true } conta) return;
            try { await Task.Run(() => conta.DenunciarAsync(corpo)); } catch { /* como a da live: sem log e sem dizer se o servidor aceitou */ }
        }));

    /// <summary>Como a pessoa aparece para mim: nos detalhes do grupo ou na sala (quem entrou depois da última leitura deles). Nulo = não sei quem é.</summary>
    string? NomeNoGrupo(string grupoId, string contaId)
    {
        if (contaId == _conta?.ContaId) return "Você";
        if (LinhasDeGrupos().FirstOrDefault(g => g.Id == grupoId)?.Membros?.FirstOrDefault(m => m.Id == contaId) is { } membro) return NomeNaTela(membro.Id, membro.Apelido);
        if (_room?.Find(contaId) is { } naSala) return NomeNaTela(naSala);
        return _room?.Ausentes.FirstOrDefault(a => a.Id == contaId) is { } ausente ? NomeNaTela(ausente.Id, ausente.Nick) : null;
    }

    /// <summary>Só com os detalhes do grupo em mãos e a pessoa fora deles; sem eles, não se diz que saiu.</summary>
    bool SaiuDoGrupo(string grupoId, string contaId) =>
        contaId != _conta?.ContaId && LinhasDeGrupos().FirstOrDefault(g => g.Id == grupoId)?.Membros is { } membros && membros.All(m => m.Id != contaId);
}

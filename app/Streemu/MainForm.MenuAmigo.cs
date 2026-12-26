using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O menu que abre ao clicar na foto de um amigo na barra lateral (spec 013): Assistir/Fechar, Convidar e Silenciar avisos.
/// Convidar sem live abre a janela Transmitir já em "Só convidados" com ele marcado; com a live privada no ar manda o convite na hora.
/// Novas ações por amigo entram em <see cref="ItensDoMenuAmigo"/>.
/// </summary>
public sealed partial class MainForm
{
    ContextMenuStrip? _menuAmigo; // o menu aberto (o teste o fotografa)

    void LigarMenuAmigo(SidePanel painel) => painel.FriendAvatarClicked += (amigo, fotoNaTela) => MostrarMenuAmigo(amigo, fotoNaTela);

    void MostrarMenuAmigo(SideFriend amigo, Rectangle fotoNaTela)
    {
        string id = amigo.Id;
        // remontado na escolha (menu da página): pelo estado de agora, não o de quando abriu
        var menu = AbrirMenuDoApp("amigo:" + id, CabecalhoDoAmigo(amigo), () => ModeloDoMenuAmigo(AmigoDaBarra(id) ?? amigo), fotoNaTela, LadoDoMenu.Direita);
        if (menu != null) _menuAmigo = menu;
    }

    /// <summary>Os itens como o menu de sempre os mostra (também o roteiro de teste da privada os usa).</summary>
    IEnumerable<ToolStripItem> ItensDoMenuAmigo(SideFriend amigo) => ItensNativos(ModeloDoMenuAmigo(amigo));

    /// <summary>O que o menu do amigo tem, nas duas interfaces. Novas ações entram aqui.</summary>
    IReadOnlyList<ItemDeMenu> ModeloDoMenuAmigo(SideFriend amigo)
    {
        var itens = new List<ItemDeMenu>();
        if (amigo.Offline) // está com o app fechado: não dá para assistir, enviar nem convidar (plano 019, etapa 7)
        {
            itens.AddRange(ItensDeAcompanhar(amigo));
            itens.AddRange(ItensDeApelido(amigo));
            itens.Add(ItemDeMenu.Divisoria);
            itens.Add(ItemSilenciar(amigo));
            return itens;
        }
        if (amigo.Live) itens.Add(ItemAssistir(amigo));
        if (ArquivosLigado) itens.Add(new("arquivo", "Enviar arquivo", () => BeginInvoke(() => MostrarArquivos(amigo.Id)))); // spec 020, D9
        itens.Add(ItemConvidar(amigo));
        itens.AddRange(ItensDeAcompanhar(amigo)); // spec 038
        itens.Add(ItemDeMenu.Divisoria);
        itens.AddRange(ItensDeApelido(amigo));
        itens.Add(ItemSilenciar(amigo));
        return itens;
    }

    ItemDeMenu ItemAssistir(SideFriend amigo)
    {
        bool assistindo = _links.Values.Any(l => !l.IAmSender && l.PeerId == amigo.Id);
        // ids diferentes: um "Assistir" escolhido depois de a live já estar aberta não pode fechá-la
        return new(assistindo ? "fechar" : "assistir", assistindo ? "Fechar a live" : "Assistir", () => ToggleWatchFriend(amigo.Id));
    }

    /// <summary>Convidar: o texto e o que acontece dependem da minha live (nenhuma, privada ou pública).</summary>
    ItemDeMenu ItemConvidar(SideFriend amigo)
    {
        if (!(_sender.Running || _fakeLive)) // _fakeLive: a live de mentira dos testes automáticos
            return new("convidarPrivada", "Convidar para uma transmissão privada", () => BeginInvoke(() => OpenGoLive(changing: false, convidarId: amigo.Id)));
        if (!Privada.Ligada)
            return new("publica", "Convidar (sua live é pública: ele já pode assistir)", Desligado: true);
        if (Privada.EstaNaLista(amigo.Id))
            return new("convidado", "Já convidado para a sua transmissão", Desligado: true);
        return new("convidar", "Convidar para a sua transmissão privada", () => _ = ConvidarDoMenuAsync(amigo));
    }

    async Task ConvidarDoMenuAsync(SideFriend amigo)
    {
        string? motivo = await ConvidarAsync(amigo.Id, amigo.Nick);
        Notify(motivo ?? $"Convite enviado para {amigo.Nick}.");
    }

    ItemDeMenu ItemSilenciar(SideFriend amigo)
    {
        bool mudo = AmigosMudos.Contem(amigo.Id);
        return new(mudo ? "reativar" : "silenciar", mudo ? $"Reativar avisos de {amigo.Nick}" : $"Silenciar avisos de {amigo.Nick}", () =>
        {
            bool agoraMudo = AmigosMudos.Alternar(amigo.Id);
            Notify(agoraMudo ? $"Avisos de {amigo.Nick} silenciados. Convites dele continuam chegando." : $"Avisos de {amigo.Nick} reativados.");
        });
    }
}

using Streemu.Net;
using Streemu.Ui.Insignias;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O Perfil da casca web (spec 048, F7; <c>Ui/Web/Ponte.Perfil.cs</c>, <c>Ui/Web/PerfilDaCasca.cs</c>): a categoria Perfil das Configurações mostra o cartão da própria pessoa, o fichário e a lista de amigos com o cartão
/// flutuante de cada um. Aqui ficam só as ligações com a janela (a conta, a sala, os avatares) e o aviso <c>perfil.mudou</c> quando a sala muda; nada de LIVE é tocado: a sala é só lida (<c>_room</c> e <c>_friendAvatars</c>)
/// e o aviso vem de um tique próprio, que só trabalha com a aba Perfil à vista. A escolha da insígnia e da moldura passa pelo mesmo servidor (<c>POST /conta/insignia</c>) do cartão do WinForms.
/// </summary>
public sealed partial class MainForm
{
    PerfilDaCasca? _perfilDaCasca;
    System.Windows.Forms.Timer? _perfilWebTimer;
    string _perfilWebAssinatura = "", _perfilWebEuAssinatura = "";

    PerfilDaCasca PerfilDaCascaWeb => _perfilDaCasca ??= PerfilDaCasca.Criar(new(
        Conta: () => PerfilDaCasca.DaConta(_conta),
        Sala: PessoasDaSalaParaOPerfil,
        MeuApelido: () => Nick,
        Avatar: id => ArteParaAPagina.DoAvatar(id == null ? MyAvatarImage() : _friendAvatars?.ImageOf(id)),
        MeuVisualDaSala: VisualDaSalaOuDeTeste,
        Liberado: () => Insignias07.Ligado,
        Avisar: (quem, id) => { if (_cascaWeb is { EmPe: true } casca && _cascaPaginaPronta) casca.EmitirPerfilMudou(quem, id); },
        Agora: () => DateTime.UtcNow,
        Encerrado: () => IsDisposed));

    FonteDePerfil FonteDePerfilDaCasca()
    {
        if (_perfilWebTimer == null)
        {
            _perfilWebTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            _perfilWebTimer.Tick += (_, _) => TickPerfilWeb();
            _perfilWebTimer.Start();
            Disposed += (_, _) => _perfilWebTimer?.Dispose();
        }
        var p = PerfilDaCascaWeb;
        return new FonteDePerfil(p.Obter, p.Escolher, p.Membros, p.Fichario);
    }

    /// <summary>Quem está no grupo além de mim: online primeiro (a ordem final é da <see cref="PerfilDaCasca"/>). Só lê a sala; uma pessoa em dois grupos aparece uma vez.</summary>
    IReadOnlyList<PessoaDaSala> PessoasDaSalaParaOPerfil()
    {
        if (_room is not { } sala) return [];
        var lista = new List<PessoaDaSala>();
        foreach (var m in sala.Friends) lista.Add(new(m.Id, NomeNaTela(m), m.Visual, true));
        foreach (var a in sala.Ausentes) if (a.Id != sala.MyId && lista.All(p => p.Id != a.Id)) lista.Add(new(a.Id, NomeNaTela(a.Id, a.Nick), a.Visual, false));
        return lista.GroupBy(p => p.Id).Select(g => g.First()).ToList();
    }

    /// <summary>A cada 2 s, só com a aba Perfil à vista na casca: se alguém entrou, saiu, trocou de insígnia, de cor ou de nível (ou o avatar chegou), avisa a página. Barato: uma comparação de texto.</summary>
    void TickPerfilWeb()
    {
        try
        {
            if (_telaNaCasca != "configuracoes" || _paginaNaCasca != "perfil" || _cascaWeb is not { EmPe: true } casca || !_cascaPaginaPronta) return;
            string sala = string.Join("|", PessoasDaSalaParaOPerfil().Select(p =>
                $"{p.Id}:{p.Apelido}:{p.Online}:{p.Visual?.Insignia}:{p.Visual?.Cor}:{p.Visual?.NivelDaMoldura}:{p.Visual?.NivelConta}:{_friendAvatars?.ImageOf(p.Id) != null}"));
            if (sala != _perfilWebAssinatura) { _perfilWebAssinatura = sala; casca.EmitirPerfilMudou("sala"); }
            var eu = VisualDaSalaOuDeTeste();
            string minha = $"{Nick}:{eu?.Insignia}:{eu?.Cor}:{eu?.NivelDaMoldura}:{eu?.NivelConta}:{MyAvatarImage() != null}";
            if (minha != _perfilWebEuAssinatura) { _perfilWebEuAssinatura = minha; casca.EmitirPerfilMudou("eu"); }
        }
        catch { /* o perfil nunca vira janela de erro */ }
    }
}

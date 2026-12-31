using System.Text.Json.Nodes;
using Streemu.Ui.Avatars;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A foto de perfil da conta na janela (spec 058): liga a <see cref="SincroniaDaFoto"/> ao card do Perfil e à sala. O card do Perfil (WinForms) e o Perfil da casca
/// (MainForm.ContaWeb.cs) usam os mesmos métodos: <see cref="EscolherFotoAsync"/>, <see cref="RemoverFotoAsync"/> e <see cref="TentarFotoDeNovoAsync"/>.
/// </summary>
public sealed partial class MainForm
{
    SincroniaDaFoto? _sincroniaDaFoto;
    FotosDoServidor? _fotosDoServidor;
    bool _minhaFotoNaSalaVista, _roteiroDaFotoRodou;
    int _fotosChegadas, _fotosTrocadas, _fotosRemovidas; // o que a sala avisou nesta abertura (relatório)
    string? _minhaFotoNaSala;
    readonly Label _fotoSituacao = new() { AutoSize = true, Margin = new Padding(0, 4, 8, 0) };
    readonly Button _fotoTentar = new() { Text = "Tentar de novo", AutoSize = true, Visible = false };
    FlowLayoutPanel? _fotoLinhaDaSituacao;

    /// <summary>Onde a minha foto fica guardada. Teste automático não grava, salvo o de conta, que usa a pasta do teste (por papel).</summary>
    string? PastaDaMinhaFoto => TestConta ? Path.Combine(TestDir!, "avatar-" + TestRole)
        : Automated || !AppState.Persists ? null : AvatarStore.DefaultDirectory;

    string? PastaDasFotosDosAmigos => PastaDaMinhaFoto is { } pasta ? Path.Combine(pasta, "amigos") : null;

    void CriarSincroniaDaFoto()
    {
        _myAvatar!.PodeDecodificar = () => !FotoAoVivo;
        _sincroniaDaFoto = new SincroniaDaFoto(() => _conta, _state, SalvarConta, _myAvatar!, FotosDaSala, PastaDaMinhaFoto, () => FotoAoVivo);
        _sincroniaDaFoto.Mudou += () => Ui(MostrarSituacaoDaFoto);
        _fotoTentar.Click += (_, _) => _ = TentarFotoDeNovoAsync();
        _contaTimer.Tick += (_, _) => _ = SincronizarFotoAsync();
    }

    /// <summary>O "Enviando..." ou o motivo com "Tentar de novo", embaixo dos botões da foto.</summary>
    Control LinhaDaSituacaoDaFoto()
    {
        _fotoLinhaDaSituacao = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = Padding.Empty, Visible = false };
        _fotoLinhaDaSituacao.Controls.AddRange(new Control[] { _fotoSituacao, _fotoTentar });
        return _fotoLinhaDaSituacao;
    }

    void MostrarSituacaoDaFoto()
    {
        if (_sincroniaDaFoto == null) return;
        _fotoSituacao.Text = _sincroniaDaFoto.Situacao ?? "";
        _fotoTentar.Visible = _sincroniaDaFoto.PodeTentarDeNovo;
        if (_fotoLinhaDaSituacao != null) _fotoLinhaDaSituacao.Visible = _sincroniaDaFoto.Situacao != null;
        AvisarMinhaConta(); // o Perfil da casca mostra a mesma linha
    }

    /// <summary>O baixador das fotos do servidor, criado quando se sabe qual é o servidor.</summary>
    FotosDoServidor? FotosDaSala()
    {
        if (_fotosDoServidor == null && _roomServerUrl is { } url && _friendAvatars != null)
        {
            var http = url.StartsWith("ws", StringComparison.OrdinalIgnoreCase) ? "http" + url[2..] : url;
            _fotosDoServidor = new FotosDoServidor(http, PastaDasFotosDosAmigos, _avatarCache, podeAnimar: () => !FotoAoVivo); // GIF não se decodifica na live
            _friendAvatars.Fotos = _fotosDoServidor;
        }
        return _fotosDoServidor;
    }

    /// <summary>Transmitindo ou assistindo: nada de decodificar GIF nem de enviar ou baixar a foto sozinho.</summary>
    bool FotoAoVivo => _streamId != null || _links.Count > 0 || _assistindoWeb.Count > 0;

    Task SincronizarFotoAsync() => _sincroniaDaFoto?.SincronizarAsync() ?? Task.CompletedTask;

    /// <summary>Escolhe o arquivo como foto da conta. <c>Recusa</c> = não serviu (a frase diz o motivo). Nunca lança. Chamar na thread da interface.</summary>
    async Task<(string? Recusa, string? Aviso)> EscolherFotoAsync(string caminho)
    {
        if (_sincroniaDaFoto == null) return ("A foto ainda não está pronta para trocar. Tente de novo.", null);
        var r = await _sincroniaDaFoto.EscolherAsync(caminho);
        if (r.Recusa != null) Log.Info("O avatar escolhido foi recusado.");
        return r;
    }

    Task TentarFotoDeNovoAsync() => _sincroniaDaFoto?.SincronizarAsync(pelaPessoa: true) ?? Task.CompletedTask;

    Task RemoverFotoAsync() => _sincroniaDaFoto?.RemoverAsync() ?? Task.CompletedTask;

    /// <summary>A escolha pela janela: o motivo da recusa aparece numa mensagem (o nome do arquivo nunca vai para o log: spec 005, AV7).</summary>
    async Task EscolherFotoNaTelaAsync(string caminho)
    {
        var (recusa, aviso) = await EscolherFotoAsync(caminho);
        if (IsDisposed) return;
        if (recusa != null) MessageBox.Show(this, recusa, "Meu avatar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else if (aviso != null) Notify(aviso);
    }

    /// <summary>A sala trouxe o meu <c>vis.foto</c> diferente (troquei ou removi em outro aparelho): confere no servidor.</summary>
    void AcompanharMinhaFoto()
    {
        if (_sincroniaDaFoto?.EsperandoALive == true && !FotoAoVivo) _ = SincronizarFotoAsync(); // a live acabou
        if (_room is not { Connected: true } sala || sala.Find(sala.MyId) is not { } eu) return;
        string? foto = eu.Visual?.Foto;
        if (_minhaFotoNaSalaVista && foto == _minhaFotoNaSala) return;
        _minhaFotoNaSalaVista = true;
        _minhaFotoNaSala = foto;
        _ = SincronizarFotoAsync();
    }

    /// <summary>O <c>vis.foto</c> de cada amigo (online ou ausente) passa a valer no desenho dele.</summary>
    void AplicarFotosDaSala()
    {
        if (_room == null || _friendAvatars == null) return;
        FotosDaSala();
        foreach (var f in _room.Friends.ToList()) DefinirFotoDoAmigo(f.Id, f.Nick, f.Visual?.Foto);
        foreach (var a in _room.Ausentes.ToList()) DefinirFotoDoAmigo(a.Id, a.Nick, a.Visual?.Foto);
    }

    void DefinirFotoDoAmigo(string id, string nick, string? foto)
    {
        var antes = _friendAvatars!.FotoNoServidor(id);
        if (antes == foto) return;
        if (foto == null) _fotosRemovidas++; else if (antes == null) _fotosChegadas++; else _fotosTrocadas++;
        Log.Info(foto == null ? $"Foto de {nick} removida do servidor." : $"Foto de {nick} {(antes == null ? "no servidor" : "trocada no servidor")}.");
        _friendAvatars.DefinirFotoDoServidor(id, foto);
    }

    JsonObject RelatorioDaFoto() => new()
    {
        ["minha"] = _myAvatar?.HasAvatar == true,
        ["chegadas"] = _fotosChegadas, ["trocadas"] = _fotosTrocadas, ["removidas"] = _fotosRemovidas,
        ["servidor_guarda"] = _sincroniaDaFoto?.ServidorGuarda,
        ["minha_no_servidor"] = _conta?.ContaId is { } c && _state.FotosDaConta.GetValueOrDefault(c) is { Length: 32 },
        ["amigos_no_servidor"] = new JsonArray((_room?.Friends ?? []).Where(f => _friendAvatars?.FotoNoServidor(f.Id) != null && _friendAvatars.ImageOf(f.Id) != null)
            .Select(f => (JsonNode)JsonValue.Create(f.Nick)!).ToArray()),
    };

    /// <summary>STREEMU_TEST_FOTO_ROTEIRO (só com STREEMU_TEST_CONTA=1): <c>espera:N;escolher:&lt;arquivo&gt;;remover</c>, depois de entrar na sala.</summary>
    async Task RodarRoteiroDaFotoAsync()
    {
        if (!TestConta || _roteiroDaFotoRodou || Environment.GetEnvironmentVariable("STREEMU_TEST_FOTO_ROTEIRO") is not { Length: > 0 } roteiro) return;
        _roteiroDaFotoRodou = true;
        foreach (var passo in roteiro.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IsDisposed) return;
            if (passo.StartsWith("espera:", StringComparison.Ordinal) && int.TryParse(passo[7..], out int s)) await Task.Delay(TimeSpan.FromSeconds(s));
            else if (passo.StartsWith("escolher:", StringComparison.Ordinal))
                Log.Info((await EscolherFotoAsync(passo[9..])).Recusa is { } recusa ? "Roteiro da foto: recusada. " + recusa : "Roteiro da foto: escolhida.");
            else if (passo == "remover") { await RemoverFotoAsync(); Log.Info("Roteiro da foto: removida."); }
        }
    }
}

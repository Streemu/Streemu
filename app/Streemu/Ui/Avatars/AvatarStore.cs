using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Streemu.Util;

namespace Streemu.Ui.Avatars;

/// <summary>A foto já decodificada e pronta para passar a valer (montada fora da thread da interface).</summary>
public sealed record FotoMontada(AvatarImage Image, byte[]? Grande, byte[]? Mini, byte[] Payload, AvatarFormat Format);

/// <summary>A foto atual só em bytes (nada decodificado), para voltar a ela se o servidor recusar a nova.</summary>
public sealed record FotoGuardada(byte[]? Grande, byte[]? Mini, byte[] Payload, AvatarFormat Format);

/// <summary>
/// A foto do próprio usuário neste PC: a imagem para desenhar, o que vai por P2P aos apps antigos (<see cref="Payload"/>: PNG de 64 px, ou a tira se anima) e os dois arquivos
/// do servidor (<see cref="Grande"/> e <see cref="Mini"/>, spec 058), guardados para a próxima abertura. O arquivo ORIGINAL escolhido nunca é guardado nem enviado.
/// Sem pasta (testes automáticos) tudo fica só na memória.
/// Uso: <c>var r = store.Choose(path); if (r.Error != null) aviso(r.Error);</c>
/// </summary>
public sealed class AvatarStore
{
    public const int ThumbnailMaxBytes = 24 * 1024;
    /// <summary>Lado da minha foto parada na memória (o Perfil desenha a 104 px em 96 dpi).</summary>
    public const int LadoNaTela = 256;
    // foto.g e foto.m são os arquivos do servidor; meu.png/meu.tira continuam sendo gravados (a versão anterior do app, se voltar, os lê); meu.gif é o legado
    const string GrandeName = "foto.g", MiniName = "foto.m", StillName = "meu.png", StripName = "meu.tira", LegacyGifName = "meu.gif";
    static readonly string[] Todos = [GrandeName, MiniName, StillName, StripName, LegacyGifName];

    string? _directory;

    /// <param name="directory">Onde guardar entre aberturas; nulo = só na memória.</param>
    public AvatarStore(string? directory) => _directory = directory;

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Streemu", "avatar");

    public AvatarImage? Image { get; private set; }
    /// <summary>Os bytes que vão para os amigos por P2P (PNG de 64 px, ou a tira); nulo se não há foto.</summary>
    public byte[]? Payload { get; private set; }
    public AvatarFormat PayloadFormat { get; private set; }
    /// <summary>Identifica a imagem (16 hex do SHA-256 do <see cref="Payload"/>): quem já tem esse hash não precisa receber de novo.</summary>
    public string? Hash { get; private set; }
    public byte[]? Grande { get; private set; }
    public byte[]? Mini { get; private set; }
    public bool HasAvatar => Image != null;
    public event Action? Changed;

    /// <summary>Falso durante a live: a versão nítida (um GIF grande custa segundos) espera. <see cref="AfinarAsync"/> tenta de novo.</summary>
    public Func<bool>? PodeDecodificar { get; set; }
    /// <summary>A montagem em fundo em curso (ou já terminada).</summary>
    public Task Afinacao { get; private set; } = Task.CompletedTask;
    /// <summary>Gancho dos testes: chamado a cada decodificação dos arquivos do servidor (a cara, que não pode cair na thread da interface).</summary>
    public static Action? AoMontar { get; set; }
    bool _faltaAfinar, _afinando;

    /// <summary>Lê o arquivo, reduz, guarda e passa a usá-lo. Se falhar, a foto anterior continua valendo. É pesado: a tela usa <c>SincroniaDaFoto</c>, que o faz em fundo.</summary>
    public AvatarLoad Choose(string path)
    {
        var (foto, erro) = DoArquivo(path);
        if (foto == null) return AvatarLoad.Fail(erro!);
        string? problema = Aplicar(foto);
        return new AvatarLoad(foto.Image, null, problema);
    }

    /// <summary>Reduz e decodifica o arquivo escolhido (pode rodar em thread de fundo).</summary>
    public static (FotoMontada? Foto, string? Erro) DoArquivo(string path)
    {
        var p = FotoDePerfil.Preparar(path);
        if (p.Erro != null) return (null, p.Erro);
        var montada = Montar(p.Grande, p.Mini);
        return montada == null ? (null, "Essa imagem não abriu depois de reduzida. Salve de novo ou escolha outra.") : (montada, null);
    }

    /// <summary>Decodifica os arquivos do servidor (ou os recém-preparados). Nulo se não abrem ou passam dos tetos.</summary>
    public static FotoMontada? Montar(byte[] grande, byte[] mini)
    {
        AoMontar?.Invoke();
        var tipoDaMini = AvatarFormatDetector.Detect(mini);
        if (tipoDaMini == AvatarFormat.Unknown || !AvatarDecoder.IsComplete(mini, tipoDaMini)) return null; // cópia estragada
        bool gif = AvatarFormatDetector.Detect(grande) == AvatarFormat.Gif;
        if (grande.Length > (gif ? FotoDePerfil.GifMaxBytes : FotoDePerfil.ParadaMaxBytes)) return null;
        var load = AvatarDecoder.Load(grande, AvatarOrigin.LocalFile, LadoNaTela);
        if (load.Image == null) return null;
        var (payload, format) = BuildPayload(load);
        return new FotoMontada(load.Image, grande, mini, payload, format);
    }

    /// <summary>Passa a usar a foto e grava as cópias. Devolve o motivo se não conseguiu gravar (ela vale até fechar o app).</summary>
    public string? Aplicar(FotoMontada foto)
    {
        Apply(foto);
        return Save(foto);
    }

    /// <summary>Volta ao que era antes (o servidor recusou a nova). Nulo = não havia foto. Só os 64 px são decodificados aqui; o resto vem em fundo.</summary>
    public void Restaurar(FotoGuardada? anterior)
    {
        if (anterior == null || !AplicarLeve(anterior)) { Clear(); return; }
        Save(new FotoMontada(Image!, anterior.Grande, anterior.Mini, anterior.Payload, anterior.Format));
        Afinacao = AfinarAsync();
    }

    public FotoGuardada? Copia() => Payload == null ? null : new(Grande, Mini, Payload, PayloadFormat);

    /// <summary>Mostra já a foto de 64 px; os arquivos grandes ficam só como bytes até <see cref="AfinarAsync"/>.</summary>
    bool AplicarLeve(FotoGuardada foto)
    {
        var image = DecodificarLegado(foto.Payload, foto.Format);
        if (image == null) return false;
        Apply(new FotoMontada(image, foto.Grande, foto.Mini, foto.Payload, foto.Format));
        _faltaAfinar = foto.Grande != null;
        return true;
    }

    /// <summary>Monta a versão nítida em fundo e troca quando ficar pronta. Chamar na thread da interface; não faz nada se não falta ou se há live.</summary>
    public async Task AfinarAsync()
    {
        if (!_faltaAfinar || _afinando || PodeDecodificar?.Invoke() == false) return;
        _afinando = true;
        try
        {
            while (_faltaAfinar && Grande is { } g && Mini is { } m)
            {
                var montada = await Task.Run(() => Montar(g, m));
                if (!ReferenceEquals(Grande, g)) { montada?.Image.Dispose(); continue; } // trocou enquanto montava
                _faltaAfinar = false;
                if (montada != null) { Apply(montada); return; }
                Log.Info("A cópia da foto guardada está estragada; apaguei.");
                Grande = Mini = null;
                if (_directory != null) { TryDelete(Path.Combine(_directory, GrandeName)); TryDelete(Path.Combine(_directory, MiniName)); }
            }
        }
        finally { _afinando = false; }
    }

    /// <summary>Os arquivos para o primeiro envio (spec 058, 4.4). De uma foto escolhida antes do servidor só existem os 64 px guardados.</summary>
    public (byte[] Grande, byte[] Mini)? ParaEnviar()
    {
        if (Grande != null) return (Grande, Mini!);
        if (Image == null) return null;
        var mini = FotoDePerfil.Png(Image.FrameAt(0));
        if (!Image.Animated) return (mini, mini);
        var quadros = new List<int[]>();
        int lado = Image.FrameAt(0).Width, tempo = 0;
        foreach (int ms in Image.DelaysMs)
        {
            using var copia = Image.FrameAt(tempo).Clone(new Rectangle(0, 0, lado, lado), PixelFormat.Format32bppArgb);
            tempo += ms;
            var pixels = new int[lado * lado];
            var trava = copia.LockBits(new Rectangle(0, 0, lado, lado), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(trava.Scan0, pixels, 0, pixels.Length); }
            finally { copia.UnlockBits(trava); }
            quadros.Add(pixels);
        }
        var gif = GifAnimado.Gravar(quadros, Image.DelaysMs, lado, FotoDePerfil.GifMaxBytes);
        return gif == null ? null : (gif, mini);
    }

    /// <summary>Carrega a foto guardada da última vez (se houver e ainda estiver inteira).</summary>
    public void LoadSaved()
    {
        if (_directory == null) return;
        try
        {
            string g = Path.Combine(_directory, GrandeName), m = Path.Combine(_directory, MiniName);
            byte[]? grande = null, mini = null;
            if (File.Exists(g) && File.Exists(m)) { grande = File.ReadAllBytes(g); mini = File.ReadAllBytes(m); }
            foreach (var (name, format) in new[] { (StripName, AvatarFormat.Strip), (LegacyGifName, AvatarFormat.Gif), (StillName, AvatarFormat.Png) })
            {
                string path = Path.Combine(_directory, name);
                if (!File.Exists(path)) continue;
                if (!AplicarLeve(new FotoGuardada(grande, mini, File.ReadAllBytes(path), format))) { Log.Info("O avatar guardado não abriu; ignorado."); continue; }
                Renovar();
                Afinacao = AfinarAsync();
                return;
            }
            // sem a cópia de 64 px: a mini (parada, 128 px) vale até a grande montar
            if (mini != null && AplicarLeve(new FotoGuardada(grande, mini, mini, AvatarFormat.Png))) { Renovar(); Afinacao = AfinarAsync(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Não li o avatar guardado: " + e.GetType().Name); }
    }

    /// <summary>Passa a guardar em outra pasta (outra conta no mesmo PC) e mostra a foto de lá; nada é apagado.</summary>
    public void TrocarPasta(string pasta)
    {
        if (_directory == null || string.Equals(pasta, _directory, StringComparison.OrdinalIgnoreCase)) return;
        _directory = pasta;
        Apply(null);
        LoadSaved();
    }

    public void Clear()
    {
        Apply(null);
        if (_directory == null) return;
        foreach (var name in Todos) TryDelete(Path.Combine(_directory, name));
    }

    static AvatarImage? DecodificarLegado(byte[] bytes, AvatarFormat format)
    {
        var load = format == AvatarFormat.Strip ? AvatarFilmstrip.Decode(bytes) : AvatarDecoder.Load(bytes, AvatarOrigin.LocalFile);
        if (load.Squares != null) foreach (var q in load.Squares) q.Dispose();
        return load.Image;
    }

    // "aparecer" é o que conta para o prazo de 90 dias do avatar guardado (Manutencao.LimparAvatares): quem abre o app com ele não o perde
    void Renovar()
    {
        foreach (var name in Todos)
        {
            string path = Path.Combine(_directory!, name);
            try { if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(1)) File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch { }
        }
    }

    /// <summary>Animado: a tira de quadros de 64 px. Parado: PNG de 64 px (o teto do P2P antigo). Descarta os quadrados usados para montar a tira.</summary>
    static (byte[] Payload, AvatarFormat Format) BuildPayload(AvatarLoad load)
    {
        if (load.Squares is { Length: > 1 } squares)
        {
            try { return (AvatarFilmstrip.Encode(squares, load.Image!.DelaysMs), AvatarFormat.Strip); }
            finally { foreach (var square in squares) square.Dispose(); }
        }
        int lado = AvatarLimits.RenderSize;
        using var pequeno = new Bitmap(lado, lado, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(pequeno))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(load.Image!.FrameAt(0), new Rectangle(0, 0, lado, lado));
        }
        return (FotoDePerfil.Png(pequeno), AvatarFormat.Png);
    }

    void Apply(FotoMontada? foto)
    {
        _faltaAfinar = false;
        Image = foto?.Image;
        Grande = foto?.Grande;
        Mini = foto?.Mini;
        Payload = foto?.Payload;
        PayloadFormat = foto?.Format ?? AvatarFormat.Unknown;
        Hash = Payload == null ? null : AvatarMessage.HashOf(Payload);
        // A imagem anterior não é descartada: a barra, o menu, quem assiste e o chat do Filme ainda podem estar desenhando ela (como no AvatarCache, o coletor libera).
        Changed?.Invoke();
    }

    /// <summary>Guarda as cópias para a próxima abertura. Devolve o motivo se não conseguiu (a foto continua valendo nesta sessão).</summary>
    string? Save(FotoMontada foto)
    {
        if (_directory == null) return null;
        try
        {
            Directory.CreateDirectory(_directory);
            string legado = foto.Format == AvatarFormat.Strip ? StripName : foto.Format == AvatarFormat.Gif ? LegacyGifName : StillName;
            Gravar(Path.Combine(_directory, legado), foto.Payload);
            foreach (var outro in Todos.Where(n => n != legado)) TryDelete(Path.Combine(_directory, outro));
            if (foto.Grande != null)
            {
                Gravar(Path.Combine(_directory, GrandeName), foto.Grande);
                Gravar(Path.Combine(_directory, MiniName), foto.Mini!);
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Info("Não consegui guardar o avatar: " + e.GetType().Name);
            return $"Não consegui guardar a foto para a próxima vez ({e.GetType().Name}); ela vale só até fechar o app.";
        }
    }

    /// <summary>Temporário + mover: um desligamento no meio não deixa uma cópia pela metade no nome de verdade.</summary>
    internal static void Gravar(string arquivo, byte[] bytes)
    {
        var temporario = arquivo + ".tmp";
        File.WriteAllBytes(temporario, bytes);
        File.Move(temporario, arquivo, overwrite: true);
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Não consegui apagar o avatar guardado: " + e.GetType().Name); }
    }
}

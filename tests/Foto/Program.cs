using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui.Avatars;
using Streemu.Util;

// Testes da foto de perfil no app (spec 058). Uso: dotnet run --project tests/Foto [-- <pasta onde deixar os arquivos preparados>]
// Os arquivos preparados são conferidos depois pelo relay/imagem.js (relay/teste-foto-app.mjs). Cada caso imprime "OK    nome" ou "FALHA nome : motivo".

int falhas = 0, total = 0, pulados = 0;
var raiz = Path.Combine(Path.GetTempPath(), "streemu-foto-" + Guid.NewGuid().ToString("N")[..8]);
var saida = args.Length > 0 ? args[0] : Path.Combine(raiz, "saida");
Directory.CreateDirectory(raiz); Directory.CreateDirectory(saida);
void Caso(string nome, Func<Task> f)
{
    total++;
    try { f().GetAwaiter().GetResult(); Console.WriteLine("OK    " + nome); }
    catch (Pulado e) { pulados++; total--; Console.WriteLine($"PULEI {nome} : {e.Message}"); }
    catch (Exception e) { falhas++; Console.WriteLine($"FALHA {nome} : {e.Message}"); }
}
void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }
string Arq(string nome, byte[] bytes) { var p = Path.Combine(raiz, nome); File.WriteAllBytes(p, bytes); return p; }
static async Task Ate(Func<bool> ok, int ms = 5000) { for (int i = 0; i < ms / 20 && !ok(); i++) await Task.Delay(20); if (!ok()) throw new Exception("não aconteceu a tempo"); }

static byte[] Salvar(Image i, ImageFormat f) { using var s = new MemoryStream(); i.Save(s, f); return s.ToArray(); }
static byte[] Cor(int w, int h, Color esquerda, Color direita, ImageFormat f)
{
    using var b = new Bitmap(w, h, PixelFormat.Format24bppRgb);
    using (var g = Graphics.FromImage(b)) { g.Clear(esquerda); using var p = new SolidBrush(direita); g.FillRectangle(p, w / 2, 0, w - w / 2, h); }
    return Salvar(b, f);
}
static byte[] JpegGirado()
{
    using var origem = new Bitmap(new MemoryStream(Cor(4000, 3000, Color.Red, Color.Blue, ImageFormat.Jpeg)));
    var p = (PropertyItem)RuntimeHelpers.GetUninitializedObject(typeof(PropertyItem));
    p.Id = 0x0112; p.Type = 3; p.Len = 2; p.Value = [6, 0];
    origem.SetPropertyItem(p);
    return Salvar(origem, ImageFormat.Jpeg);
}
static byte[] Gif(int lado, int quadros, bool ruido)
{
    var r = new Random(7);
    var lista = new List<int[]>();
    for (int q = 0; q < quadros; q++)
    {
        var px = new int[lado * lado];
        for (int i = 0; i < px.Length; i++) px[i] = unchecked((int)0xFF000000) | (ruido ? r.Next(0x1000000) : q % 2 == 0 ? 0xC02020 : 0x2020C0);
        lista.Add(px);
    }
    return GifAnimado.Gravar(lista, Enumerable.Repeat(80, quadros).ToList(), lado, long.MaxValue)!;
}
static (int W, int H, int Quadros, Color Topo) Ler(byte[] b)
{
    using var i = new Bitmap(new MemoryStream(b));
    int q = i.RawFormat.Guid == ImageFormat.Gif.Guid ? i.GetFrameCount(FrameDimension.Time) : 1;
    return (i.Width, i.Height, q, i.GetPixel(i.Width / 2, 2));
}
FotoPreparada Preparar(string nome, byte[] bytes)
{
    var f = FotoDePerfil.Preparar(Arq(nome, bytes));
    if (f.Erro == null) { File.WriteAllBytes(Path.Combine(saida, nome + ".grande"), f.Grande); File.WriteAllBytes(Path.Combine(saida, nome + ".mini"), f.Mini); }
    return f;
}

var jpegGirado = JpegGirado();
var azul = Cor(300, 300, Color.Blue, Color.Blue, ImageFormat.Png);
var verde = Cor(300, 300, Color.Lime, Color.Lime, ImageFormat.Png);
var gifPequeno = Gif(120, 4, false);

Caso("jpeg-de-12-mp-com-exif-girado", async () =>
{
    var f = Preparar("celular", jpegGirado);
    Exige(f.Erro == null && !f.Animada, "erro: " + f.Erro);
    var g = Ler(f.Grande); var m = Ler(f.Mini);
    Exige((g.W, g.H, m.W, m.H) == (512, 512, 128, 128), $"lados {g.W}x{g.H} e {m.W}x{m.H}");
    Exige(g.Topo.R > 200 && g.Topo.B < 60, "orientação 6: o topo tem de ser o que estava à esquerda (vermelho), veio " + g.Topo);
    Exige(f.Grande.Length <= FotoDePerfil.ParadaMaxBytes && f.Mini.Length <= FotoDePerfil.MiniMaxBytes, "tetos");
    Exige(AvatarFormatDetector.Detect(f.Grande) == AvatarFormat.Jpeg && !Encoding.Latin1.GetString(f.Grande).Contains("Exif"), "JPEG sem EXIF");
    await Task.CompletedTask;
});

Caso("png-com-transparencia-continua-png", async () =>
{
    using var b = new Bitmap(800, 600, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(b)) g.FillEllipse(Brushes.Orange, 100, 0, 600, 600);
    var f = Preparar("transparente", Salvar(b, ImageFormat.Png));
    Exige(f.Erro == null && AvatarFormatDetector.Detect(f.Grande) == AvatarFormat.Png && AvatarFormatDetector.Detect(f.Mini) == AvatarFormat.Png, "PNG: " + f.Erro);
    using var lido = new Bitmap(new MemoryStream(f.Grande));
    Exige(lido.Width == 512 && lido.GetPixel(1, 1).A == 0, "o canto continua transparente");
    await Task.CompletedTask;
});

Caso("foto-pequena-nao-e-ampliada-e-bmp-serve", async () =>
{
    var f = Preparar("pequena", Cor(90, 60, Color.Red, Color.Red, ImageFormat.Bmp));
    Exige(f.Erro == null && Ler(f.Grande).W == 60 && Ler(f.Mini).W == 60, "BMP 90x60 vira 60x60: " + f.Erro);
    await Task.CompletedTask;
});

Caso("gif-pequeno-vai-como-esta", async () =>
{
    var f = Preparar("gif-pequeno", [.. gifPequeno, 1, 2, 3]); // o que sobra depois do fim sai (o servidor recusaria)
    Exige(f.Erro == null && f.Animada && f.Grande.AsSpan().SequenceEqual(gifPequeno), "mesmos bytes até o fim do GIF: " + f.Erro);
    Exige(Ler(f.Mini) is { W: 120 }, "mini parada de 120 px");
    var l = Ler(f.Grande);
    Exige(l.Quadros == 4 && l.Topo.R > 150, $"o GIF do app abre no Windows ({l.Quadros} quadros)");
    await Task.CompletedTask;
});

Caso("gif-de-mais-de-5-mb-e-reduzido-sozinho", async () =>
{
    var grande = Gif(640, 30, true);
    Exige(grande.Length > 10 * 1024 * 1024 && grande.Length < FotoDePerfil.EntradaMaxBytes, "entrada de " + grande.Length);
    var f = Preparar("gif-grande", grande);
    Exige(f.Erro == null && f.Animada && f.Grande.Length <= FotoDePerfil.GifMaxBytes, "reduzido: " + f.Erro);
    var l = Ler(f.Grande);
    Exige(l.W <= 1024 && l.Quadros is >= 2 and <= 600, $"{l.W}px, {l.Quadros} quadros");
    await Task.CompletedTask;
});

Caso("gif-com-lado-acima-do-teto-e-reduzido", async () =>
{
    var f = Preparar("gif-largo", Gif(1100, 3, false));
    Exige(f.Erro == null && f.Animada && Ler(f.Grande).W <= 1024, "lado: " + f.Erro);
    await Task.CompletedTask;
});

Caso("arquivos-que-nao-servem-tem-frase-curta", async () =>
{
    foreach (var (nome, bytes) in new (string, byte[])[]
    {
        ("mentira.jpg", Encoding.UTF8.GetBytes("isto não é uma imagem")), ("cortado.jpg", jpegGirado[..(jpegGirado.Length / 2)]),
        ("vazio.png", []), ("enorme.jpg", new byte[FotoDePerfil.EntradaMaxBytes + 1]),
    })
    {
        var f = Preparar(nome, bytes);
        Exige(f.Erro is { Length: > 10 and < 160 } && !f.Erro.Contains(raiz) && !f.Erro.Contains("KB"), $"{nome}: {f.Erro}");
    }
    using var b = new Bitmap(10000, 5200, PixelFormat.Format1bppIndexed);
    var muitos = Preparar("52mp.png", Salvar(b, ImageFormat.Png));
    Exige(muitos.Erro?.Contains("50 milhões") == true, "52 MP: " + muitos.Erro);
    await Task.CompletedTask;
});

Caso("webp-abre-ou-diz-para-salvar-como-png-ou-jpeg", async () =>
{
    var f = Preparar("um.webp", Convert.FromBase64String("UklGRiIAAABXRUJQVlA4IBYAAAAwAQCdASoBAAEADsD+JaQAA3AAAAAA"));
    if (f.Erro != null)
    {
        Exige(f.Erro.Contains("PNG ou JPEG"), f.Erro);
        throw new Pulado("este PC não tem o codec de WebP (a frase pede PNG ou JPEG)");
    }
    await Task.CompletedTask;
});

Caso("artes-do-app-preparadas", async () =>
{
    var arte = new DirectoryInfo(AppContext.BaseDirectory);
    while (arte != null && !Directory.Exists(Path.Combine(arte.FullName, "app", "Streemu", "Arte"))) arte = arte.Parent;
    foreach (var nome in new[] { "gato.png", "gato-claro.png" })
    {
        var f = Preparar("arte-" + nome, File.ReadAllBytes(Path.Combine(arte!.FullName, "app", "Streemu", "Arte", nome)));
        Exige(f.Erro == null, nome + ": " + f.Erro);
    }
    await Task.CompletedTask;
});

Caso("vis-foto-so-com-32-hex", async () =>
{
    var id = new string('a', 32);
    Exige(VisualPublico.Parse(new JsonObject { ["foto"] = id })?.Foto == id, "só a foto já é um visual");
    foreach (var ruim in new[] { "abc", new string('A', 32), new string('a', 31) + "/", "" })
        Exige(VisualPublico.Parse(new JsonObject { ["foto"] = ruim }) == null, "ignora " + ruim);
    Exige(VisualPublico.Parse(new JsonObject { ["foto"] = 5 }) == null, "tipo errado");
    await Task.CompletedTask;
});

// ------------------------------------------------------------------ conta, envio e sincronia

(SincroniaDaFoto S, AvatarStore Store, AppState Estado) Pc(Servidor servidor, string pasta, AppState? estado = null, string conta = "c-aaaaaaaaaaaa", Func<bool>? aoVivo = null)
{
    var s = estado ?? new AppState();
    s.ContaId = conta; s.DispositivoId = "d-" + conta[2..]; s.ContaSegredoProtegido = Cofre.Proteger("segredo");
    var c = new Conta("https://servidor.teste", s, () => { }, servidor);
    var store = new AvatarStore(pasta);
    store.LoadSaved();
    var fotos = new FotosDoServidor("https://servidor.teste", Path.Combine(pasta, "amigos"), new AvatarCache(), servidor);
    return (new SincroniaDaFoto(() => c, s, () => { }, store, () => fotos, pasta, aoVivo), store, s);
}
string Pasta(string nome) => Path.Combine(raiz, "pc-" + nome);

Caso("servidor-sem-suporte-segue-so-com-p2p-sem-erro", async () =>
{
    var srv = new Servidor { Guarda = false };
    var (s, store, _) = Pc(srv, Pasta("sem"));
    await s.SincronizarAsync();
    var r = await s.EscolherAsync(Arq("a.png", azul));
    Exige(r.Recusa == null && s.Situacao == null && store.Payload != null && srv.Envios == 0, $"recusa={r.Recusa} situação={s.Situacao} envios={srv.Envios}");
    await s.RemoverAsync();
    Exige(!store.HasAvatar && srv.Remocoes == 0 && s.Situacao == null, "remover sem servidor");
    // sem saber ainda se o servidor guarda: o POST responde 404 e nada aparece
    var srv2 = new Servidor { Guarda = false };
    var (s2, store2, _) = Pc(srv2, Pasta("sem2"));
    Exige((await s2.EscolherAsync(Arq("a.png", azul))).Recusa == null && s2.Situacao == null && store2.HasAvatar, "404: " + s2.Situacao);
});

Caso("escolher-envia-e-o-payload-p2p-continua-valendo-para-app-antigo", async () =>
{
    var srv = new Servidor { GravarCorpoEm = Path.Combine(saida, "envio") };
    var (s, store, estado) = Pc(srv, Pasta("envia"));
    var r = await s.EscolherAsync(Arq("celular.jpg", jpegGirado));
    Exige(r.Recusa == null && srv.Envios == 1 && srv.Atual != null && estado.FotosDaConta["c-aaaaaaaaaaaa"] == srv.Atual && estado.FotosPendentes.Count == 0 && s.Situacao == null, "envio: " + r.Recusa + s.Situacao);
    Exige(store.Payload!.Length <= AvatarStore.ThumbnailMaxBytes && store.Image!.FrameAt(0).Width == AvatarStore.LadoNaTela, "miniatura de 64 px para o P2P e imagem maior na tela");
    var antigo = new FriendAvatars(new HttpAvatarDownloader(), new AvatarCache());
    await antigo.ApplyAsync("x", AvatarMessage.Image(store.Payload, store.PayloadFormat, store.Hash!));
    Exige(antigo.ImageOf("x") is { } img && img.FrameAt(0).Width == 64, "o app antigo aceita a miniatura");
    await s.SincronizarAsync();
    Exige(srv.Envios == 1 && srv.Baixadas == 0, "nada a reenviar nem a baixar");
});

Caso("primeiro-envio-uma-vez-so-e-nunca-depois-de-remover", async () =>
{
    var srv = new Servidor();
    var pasta = Pasta("primeiro");
    var antiga = new AvatarStore(pasta);
    Exige(antiga.Choose(Arq("a.png", azul)).Error == null, "escolhida antes de haver conta");
    File.Delete(Path.Combine(pasta, "foto.g")); File.Delete(Path.Combine(pasta, "foto.m")); // como um app anterior deixou: só o meu.png de 64 px
    var (s, store, estado) = Pc(srv, pasta);
    Exige(store.HasAvatar && store.Grande == null, "legado carregado");
    await s.SincronizarAsync();
    await s.SincronizarAsync();
    Exige(srv.Envios == 1 && srv.Atual != null, $"um envio só ({srv.Envios})");
    File.Copy(Path.Combine(pasta, "meu.png"), Path.Combine(saida, "legado.grande"), true); File.Copy(Path.Combine(pasta, "meu.png"), Path.Combine(saida, "legado.mini"), true);
    await s.RemoverAsync();
    Exige(srv.Remocoes == 1 && srv.Atual == null && !store.HasAvatar, "removeu");
    antiga.Choose(Arq("b.png", verde)); // uma versão antiga grava outra depois
    var (s2, _, _) = Pc(srv, pasta, estado);
    await s2.SincronizarAsync();
    Exige(srv.Envios == 1, "não reenvia depois de remover");
});

Caso("foto-removida-em-outro-aparelho-nao-volta-pelo-primeiro-envio", async () =>
{
    var srv = new Servidor();
    var (celular, _, _) = Pc(srv, Pasta("cel2"));
    await celular.EscolherAsync(Arq("a.png", azul));
    await celular.RemoverAsync();
    var (s, store, _) = Pc(srv, Pasta("velho"));
    store.Choose(Arq("b.png", verde)); // o PC tinha uma foto de antes e nunca sincronizou
    await s.SincronizarAsync();
    Exige(srv.Envios == 1 && srv.Atual == null && !store.HasAvatar && s.Situacao == null, $"não envia e a cópia do PC sai (envios={srv.Envios}, tem={store.HasAvatar})");
});

Caso("sem-o-campo-foto-ja-teve-nao-envia-sozinho-e-o-409-e-silencioso", async () =>
{
    var sem = new Servidor { DizSeJaTeve = false };
    var (s, store, _) = Pc(sem, Pasta("semcampo"));
    store.Choose(Arq("a.png", azul));
    await s.SincronizarAsync();
    Exige(sem.Envios == 0 && sem.Recusas == 0, "campo ausente");
    Exige((await s.EscolherAsync(Arq("b.png", verde))).Recusa == null && sem.Envios == 1, "escolhida à mão vai sem o cabeçalho");
    var corrida = new Servidor { OutroChegaAntes = true };
    var (s2, store2, estado2) = Pc(corrida, Pasta("corrida"));
    store2.Choose(Arq("a.png", azul));
    await s2.SincronizarAsync();
    await s2.SincronizarAsync();
    Exige(corrida.Recusas == 1 && corrida.Envios == 0 && s2.Situacao == null && !s2.PodeTentarDeNovo && !store2.HasAvatar && estado2.FotosPendentes.Count == 0, $"409 calado (recusas={corrida.Recusas}, {s2.Situacao})");
});

Caso("servidor-recusa-e-a-foto-anterior-volta", async () =>
{
    var srv = new Servidor();
    var (s, store, _) = Pc(srv, Pasta("recusa"));
    await s.EscolherAsync(Arq("a.png", azul));
    var antes = store.Hash;
    foreach (var (status, erro, frase) in new[] { (403, "foto_bloqueada", "bloqueada"), (429, "muitas_fotos_hora", "daqui a uma hora"), (413, "foto_grande_demais", "grande demais"), (400, "foto_formato", "JPEG") })
    {
        srv.Erro = (status, erro);
        var r = await s.EscolherAsync(Arq("b.png", verde));
        Exige(r.Recusa?.Contains(frase) == true && store.Hash == antes && s.Situacao != null && !s.PodeTentarDeNovo, $"{erro}: {r.Recusa}");
    }
});

Caso("sem-rede-guarda-a-nova-mostra-tentar-de-novo-e-envia-depois", async () =>
{
    var srv = new Servidor();
    var (s, store, estado) = Pc(srv, Pasta("rede"));
    await s.SincronizarAsync();
    srv.Erro = (500, "erro");
    var r = await s.EscolherAsync(Arq("a.png", azul));
    Exige(r.Recusa == null && store.HasAvatar && s.PodeTentarDeNovo && estado.FotosPendentes.GetValueOrDefault("c-aaaaaaaaaaaa")?.StartsWith("enviar:") == true, "pendente: " + s.Situacao);
    srv.Erro = null;
    var (s2, _, _) = Pc(srv, Pasta("rede"), estado); // reabriu o app
    await s2.SincronizarAsync();
    Exige(srv.Envios == 1 && estado.FotosPendentes.Count == 0, "enviou ao tentar de novo");
    srv.TokenVencido = 1;
    Exige((await s2.EscolherAsync(Arq("b.png", verde))).Recusa == null && srv.Envios == 2, "401 renova e tenta uma vez");
    srv.Erro = (500, "erro");
    await s2.RemoverAsync();
    Exige(s2.PodeTentarDeNovo && estado.FotosPendentes.GetValueOrDefault("c-aaaaaaaaaaaa")?.StartsWith("remover:") == true, "remoção pendente");
    srv.Erro = null;
    await s2.SincronizarAsync();
    Exige(srv.Atual == null && estado.FotosPendentes.Count == 0 && s2.Situacao == null, "removeu depois");
});

Caso("troca-e-remocao-em-outro-aparelho-chegam-ao-pc", async () =>
{
    var srv = new Servidor();
    var (s, store, _) = Pc(srv, Pasta("pc"));
    await s.SincronizarAsync();
    var (celular, _, _) = Pc(srv, Pasta("celular"));
    await celular.EscolherAsync(Arq("a.png", azul));
    await s.SincronizarAsync();
    Exige(store.HasAvatar && store.Image!.FrameAt(0).GetPixel(128, 128).B > 200, "a foto do servidor passou a valer");
    var mini = store.Hash;
    await celular.EscolherAsync(Arq("b.png", verde));
    await s.SincronizarAsync();
    Exige(store.Hash != mini && store.Image!.FrameAt(0).GetPixel(128, 128).G > 200, "trocou sozinho (e a mini P2P acompanha)");
    await celular.RemoverAsync();
    await s.SincronizarAsync();
    Exige(!store.HasAvatar && store.Payload == null, "removida: volta à inicial");
    await s.SincronizarAsync();
    Exige(srv.Envios == 2, "o PC não reenvia a que foi removida");
});

Caso("outra-conta-no-mesmo-pc-nao-herda-a-foto", async () =>
{
    var srv = new Servidor();
    var pasta = Pasta("duas");
    var (a, _, estado) = Pc(srv, pasta);
    await a.EscolherAsync(Arq("a.png", azul));
    var idDeA = srv.Atual;
    var outro = new Servidor(); // a conta B não tem foto
    var (b, storeB, _) = Pc(outro, pasta, estado, "c-bbbbbbbbbbbb");
    await b.SincronizarAsync();
    Exige(!storeB.HasAvatar && outro.Envios == 0, $"B herdou a foto (envios={outro.Envios})");
    var (deNovo, storeA, _) = Pc(srv, pasta, estado);
    await deNovo.SincronizarAsync();
    Exige(storeA.HasAvatar && srv.Atual == idDeA && srv.Envios == 1, "A continua com a dela");
});

Caso("amigo-servidor-vence-p2p-troca-em-tempo-real-e-remocao-volta-a-inicial", async () =>
{
    var srv = new Servidor();
    var cache = new AvatarCache();
    var fotos = new FotosDoServidor("https://servidor.teste", Pasta("amigo-cache"), cache, srv);
    var amigos = new FriendAvatars(new HttpAvatarDownloader(), cache) { Fotos = fotos };
    int mudou = 0;
    amigos.Changed += () => Interlocked.Increment(ref mudou);
    var p2p = new AvatarStore(null); p2p.Choose(Arq("v.png", verde));
    await amigos.ApplyAsync("x", AvatarMessage.Image(p2p.Payload!, p2p.PayloadFormat, p2p.Hash!));
    var id1 = srv.Publicar(Cor(128, 128, Color.Blue, Color.Blue, ImageFormat.Png));
    amigos.DefinirFotoDoServidor("x", id1);
    await Ate(() => amigos.ImageOf("x")?.FrameAt(0).Width == 128);
    Exige(amigos.ImageOf("x")!.FrameAt(0).GetPixel(64, 64).B > 200, "a do servidor vence a P2P");
    await Ate(() => File.Exists(Path.Combine(Pasta("amigo-cache"), id1 + ".parada")));
    var id2 = new string('e', 32); // ainda não existe no servidor: falha mantém o que estava na tela
    amigos.DefinirFotoDoServidor("x", id2);
    await Task.Delay(200);
    Exige(amigos.ImageOf("x")?.FrameAt(0).GetPixel(64, 64).B > 200, "falha mantém a anterior");
    var id3 = srv.Publicar(gifPequeno, Cor(120, 120, Color.Red, Color.Red, ImageFormat.Png));
    amigos.DefinirFotoDoServidor("x", id3);
    await Ate(() => amigos.ImageOf("x") is { Animated: true });
    Exige(mudou > 2, "quem desenha é avisado");
    var reaberto = new FotosDoServidor("https://servidor.teste", Pasta("amigo-cache"), new AvatarCache(), new Servidor { Guarda = false });
    reaberto.Pegar(id3);
    await Ate(() => reaberto.Pegar(id3) != null); // reabrir o app usa a cópia do disco
    amigos.DefinirFotoDoServidor("x", null);
    Exige(amigos.ImageOf("x") == null, "removida: inicial, sem ressuscitar a P2P antiga");
});

// ------------------------------------------------------------------ o que as revisões apontaram

Caso("abrir-e-copiar-nao-decodificam-o-gif-na-thread-de-quem-chamou", async () =>
{
    var pasta = Pasta("leve");
    Exige(new AvatarStore(pasta).Choose(Arq("g.gif", gifPequeno)).Error == null, "preparo");
    int minha = Environment.CurrentManagedThreadId, aqui = 0, total = 0;
    AvatarStore.AoMontar = () => { total++; if (Environment.CurrentManagedThreadId == minha) aqui++; };
    try
    {
        var live = true;
        var store = new AvatarStore(pasta) { PodeDecodificar = () => !live };
        store.LoadSaved();
        Exige(store is { HasAvatar: true, Grande: not null } && total == 0, $"na live: só a tira de 64 px (montagens={total})");
        var copia = store.Copia();
        Exige(copia?.Grande != null && total == 0, "a cópia são bytes");
        live = false;
        var afinar = store.AfinarAsync();
        afinar.GetAwaiter().GetResult();
        Exige(total == 1 && aqui == 0 && store.Image!.Animated, $"monta em fundo (montagens={total}, aqui={aqui})");
        store.Restaurar(copia);
        store.Afinacao.GetAwaiter().GetResult();
        Exige(aqui == 0, "voltar à anterior também não");
    }
    finally { AvatarStore.AoMontar = null; }
    await Task.CompletedTask;
});

Caso("escolha-invalida-durante-o-envio-nao-descarta-a-resposta", async () =>
{
    var srv = new Servidor { Segurar = new() };
    var (s, _, estado) = Pc(srv, Pasta("invalida"));
    var envio = s.EscolherAsync(Arq("a.png", azul));
    await Ate(() => srv.Pedidos == 1);
    var conferencia = s.SincronizarAsync(); // espera a vez: não pode enviar de novo
    Exige((await s.EscolherAsync(Arq("ruim.jpg", [1, 2, 3]))).Recusa != null, "recusada no PC");
    srv.Segurar.SetResult();
    await envio; await conferencia;
    Exige(srv.Envios == 1 && s.Situacao == null && estado.FotosDaConta["c-aaaaaaaaaaaa"] == srv.Atual && estado.FotosPendentes.Count == 0, $"envios={srv.Envios}, {s.Situacao}");
});

Caso("antes-de-o-servidor-guardar-nada-se-perde", async () =>
{
    var srv = new Servidor { Guarda = false };
    var (s, store, estado) = Pc(srv, Pasta("antes"));
    await s.EscolherAsync(Arq("a.png", azul));
    await s.RemoverAsync();
    await s.EscolherAsync(Arq("b.png", verde));
    Exige(s.Situacao == null && estado.FotosPendentes.Count == 1, "calado e guardado: " + s.Situacao);
    await s.SincronizarAsync();
    srv.Guarda = true; // o bucket foi ligado
    var (depois, _, _) = Pc(srv, Pasta("antes"), estado);
    await depois.SincronizarAsync();
    Exige(srv.Envios == 1 && estado.FotosPendentes.Count == 0, $"a escolhida subiu (envios={srv.Envios})");
    var outro = new Servidor { Guarda = false };
    var (r, storeR, estadoR) = Pc(outro, Pasta("antes-remove"));
    await r.EscolherAsync(Arq("a.png", azul));
    await r.RemoverAsync();
    outro.Guarda = true;
    await r.SincronizarAsync();
    Exige(outro.Remocoes == 1 && outro.Envios == 0 && !storeR.HasAvatar && estadoR.FotosPendentes.Count == 0, $"a remoção chega e não se desfaz ({outro.Remocoes})");
});

Caso("pedido-antigo-nao-sobrescreve-outro-aparelho-nem-a-moderacao", async () =>
{
    foreach (var (tipo, moderacao) in new[] { ("enviar", false), ("enviar", true), ("remover", false) })
    {
        var srv = new Servidor();
        var (s, store, estado) = Pc(srv, Pasta($"velho-{tipo}-{moderacao}"));
        await s.EscolherAsync(Arq("a.png", azul));
        srv.Erro = (500, "erro");
        if (tipo == "enviar") await s.EscolherAsync(Arq("b.png", verde)); else await s.RemoverAsync();
        srv.Erro = null;
        if (moderacao) srv.Atual = null;
        else { var (celular, _, _) = Pc(srv, Pasta($"cel-{tipo}")); await celular.EscolherAsync(Arq("c.png", Cor(300, 300, Color.Red, Color.Red, ImageFormat.Png))); }
        var idAgora = srv.Atual; int envios = srv.Envios, remocoes = srv.Remocoes;
        await s.SincronizarAsync();
        Exige(srv.Envios == envios && srv.Remocoes == remocoes && srv.Atual == idAgora && estado.FotosPendentes.Count == 0, $"{tipo}: desiste (envios={srv.Envios - envios}, remoções={srv.Remocoes - remocoes})");
        Exige(moderacao ? !store.HasAvatar : store.Image!.FrameAt(0).GetPixel(128, 128).R > 200, tipo + ": passa a valer o que está no servidor");
    }
});

Caso("outra-conta-durante-um-envio-nao-mostra-nem-manda-a-foto-da-primeira", async () =>
{
    var srv = new Servidor { Segurar = new() };
    var pasta = Pasta("troca-conta");
    var estado = new AppState { ContaId = "c-aaaaaaaaaaaa", DispositivoId = "d-aaaaaaaaaaaa", ContaSegredoProtegido = Cofre.Proteger("segredo") };
    var conta = new Conta("https://servidor.teste", estado, () => { }, srv);
    var store = new AvatarStore(pasta);
    var s = new SincroniaDaFoto(() => conta, estado, () => { }, store, () => null, pasta);
    var envio = s.EscolherAsync(Arq("a.png", azul));
    await Ate(() => srv.Pedidos == 1);
    estado.ContaId = "c-bbbbbbbbbbbb";
    var conferencia = s.SincronizarAsync();
    Exige(!store.HasAvatar && store.Payload == null, "a foto de A sai da tela e do P2P na hora");
    srv.Segurar.SetResult();
    await envio; await conferencia;
    Exige(!store.HasAvatar && !estado.FotosDaConta.ContainsKey("c-bbbbbbbbbbbb") && estado.FotosDaConta["c-aaaaaaaaaaaa"] == new string('0', 31) + "1", "o envio de A fica em A");
    // 401 no meio da troca de conta: não repete com o token da outra
    var vencido = new Servidor { TokenVencido = 1 };
    var (v, _, estadoV) = Pc(vencido, Pasta("token"));
    vencido.AoRecusarToken = () => estadoV.ContaId = "c-bbbbbbbbbbbb";
    await v.EscolherAsync(Arq("a.png", azul));
    Exige(vencido.Pedidos == 1 && vencido.Envios == 0, $"pedidos={vencido.Pedidos}");
});

Caso("copia-do-amigo-sai-do-disco-e-o-que-ninguem-usa-vence-em-90-dias", async () =>
{
    var srv = new Servidor();
    var pasta = Pasta("disco");
    var amigosDir = Path.Combine(pasta, "amigos");
    var cache = new AvatarCache();
    var amigos = new FriendAvatars(new HttpAvatarDownloader(), cache) { Fotos = new FotosDoServidor("https://servidor.teste", amigosDir, cache, srv) };
    var id1 = srv.Publicar(azul); var id2 = srv.Publicar(verde);
    bool Tem(string id) => Directory.Exists(amigosDir) && Directory.EnumerateFiles(amigosDir, id + ".*").Any();
    amigos.DefinirFotoDoServidor("x", id1); amigos.DefinirFotoDoServidor("y", id1);
    await Ate(() => File.Exists(Path.Combine(amigosDir, id1 + ".parada")));
    amigos.DefinirFotoDoServidor("x", id2);
    Exige(Tem(id1), "y ainda usa a primeira");
    await Ate(() => File.Exists(Path.Combine(amigosDir, id2 + ".parada")));
    amigos.DefinirFotoDoServidor("y", null);
    Exige(!Tem(id1) && Tem(id2), "ninguém mais usa a primeira");
    amigos.Forget(["x"], saidaCerta: false);
    Exige(Tem(id2), "queda de rede ou uma sala fora não apaga a cópia");
    amigos.DefinirFotoDoServidor("x", id2);
    amigos.Forget(["x"], saidaCerta: true);
    Exige(!Tem(id2), "quem saiu do grupo");
    var velhos = new[] { Path.Combine(amigosDir, "a.m"), Path.Combine(pasta, "conta-c-bbbbbbbbbbbb", "foto.g") };
    foreach (var v in velhos) { Directory.CreateDirectory(Path.GetDirectoryName(v)!); File.WriteAllBytes(v, [1]); File.SetLastWriteTime(v, DateTime.Now.AddDays(-100)); }
    Streemu.Telemetria.Manutencao.LimparAvatares(pasta, DateTime.Now);
    Exige(velhos.All(v => !File.Exists(v)), "a limpeza de 90 dias cobre amigos e conta-*");
});

Caso("copia-estragada-e-baixada-de-novo", async () =>
{
    var srv = new Servidor();
    var (celular, _, _) = Pc(srv, Pasta("estr-cel"));
    await celular.EscolherAsync(Arq("a.png", azul));
    var pasta = Pasta("estr");
    var (s, store, estado) = Pc(srv, pasta);
    Directory.CreateDirectory(Path.Combine(pasta, "amigos"));
    File.WriteAllBytes(Path.Combine(pasta, "amigos", srv.Atual + ".g"), [0xFF, 0xD8, 0xFF, 0]);
    await s.SincronizarAsync();
    Exige(!store.HasAvatar && !File.Exists(Path.Combine(pasta, "amigos", srv.Atual + ".g")), "esquece a estragada");
    await s.SincronizarAsync();
    Exige(store.HasAvatar && estado.FotosDaConta["c-aaaaaaaaaaaa"] == srv.Atual, "a segunda vem certa");
    File.WriteAllBytes(Path.Combine(pasta, "foto.g"), [0xFF, 0xD8, 0xFF, 0]);
    var (de_novo, store2, _) = Pc(srv, pasta, estado);
    await store2.Afinacao;
    await de_novo.SincronizarAsync();
    Exige(store2.Grande is { Length: > 100 }, "a minha estragada também é refeita");
});

Caso("na-live-nada-sai-sozinho-mas-a-escolha-vai", async () =>
{
    var srv = new Servidor();
    var live = true;
    var estado = new AppState { ContaId = "c-aaaaaaaaaaaa", DispositivoId = "d-aaaaaaaaaaaa", ContaSegredoProtegido = Cofre.Proteger("segredo") };
    var conta = new Conta("https://servidor.teste", estado, () => { }, srv);
    var store = new AvatarStore(Pasta("live"));
    store.Choose(Arq("a.png", azul));
    var s = new SincroniaDaFoto(() => conta, estado, () => { }, store, () => null, Pasta("live"), () => live);
    await s.SincronizarAsync();
    Exige(srv.Envios == 0 && s.EsperandoALive, "o primeiro envio espera");
    await s.EscolherAsync(Arq("b.png", verde));
    Exige(srv.Envios == 1, "a escolhida na hora vai");
    live = false;
    await s.SincronizarAsync();
    Exige(!s.EsperandoALive && srv.Envios == 1, "depois da live confere sem reenviar");
});

Caso("imagem-antiga-continua-desenhavel-depois-das-trocas", async () =>
{
    var pasta = Pasta("antiga");
    var store = new AvatarStore(pasta);
    store.Aplicar(AvatarStore.DoArquivo(Arq("g.gif", gifPequeno)).Foto!);
    var reaberto = new AvatarStore(pasta);
    var pode = false;
    reaberto.PodeDecodificar = () => pode; // segura a nítida para pegar a de 64 px
    reaberto.LoadSaved();
    var leve = reaberto.Image!;
    pode = true;
    await reaberto.AfinarAsync();
    Exige(!ReferenceEquals(leve, reaberto.Image), "a nítida trocou a de 64 px");
    _ = leve.FrameAt(0).Width; // imagem descartada lança ArgumentException aqui
    var nitida = reaberto.Image!;
    reaberto.Aplicar(AvatarStore.DoArquivo(Arq("a.png", azul)).Foto!);
    _ = nitida.FrameAt(0).Width;
    var azulNaTela = reaberto.Image!;
    var copia = reaberto.Copia();
    reaberto.Clear();
    _ = azulNaTela.FrameAt(0).Width;
    reaberto.Restaurar(copia);
    var restaurada = reaberto.Image!;
    await reaberto.Afinacao;
    _ = restaurada.FrameAt(0).Width;
    reaberto.Restaurar(null);
    _ = restaurada.FrameAt(0).Width;
});

Caso("duas-trocas-rapidas-a-recusa-volta-para-a-que-subiu", async () =>
{
    var srv = new Servidor();
    var (s, store, estado) = Pc(srv, Pasta("duas"));
    await s.EscolherAsync(Arq("w.png", azul));
    srv.Segurar = new TaskCompletionSource();
    var y = s.EscolherAsync(Arq("y.png", verde));
    await Ate(() => srv.Pedidos == 2);
    var bytesY = store.Grande!;
    var z = s.EscolherAsync(Arq("z.gif", gifPequeno));
    await Ate(() => store.Grande != null && !ReferenceEquals(store.Grande, bytesY));
    srv.Erro = (400, "foto_formato"); // só o Z é recusado: o Y já passou pela conferência de erro
    srv.Segurar.SetResult();
    await y;
    var r = await z;
    Exige(r.Recusa != null && store.Grande!.AsSpan().SequenceEqual(bytesY) && estado.FotosDaConta["c-aaaaaaaaaaaa"] == srv.Atual, "volta para a Y, que é o que os amigos veem");
});

Caso("remover-sem-base-de-outra-abertura-desiste-e-adota", async () =>
{
    var srv = new Servidor();
    srv.Atual = srv.Publicar(azul); srv.JaTeve = true;
    var estado = new AppState();
    estado.FotosPendentes["c-aaaaaaaaaaaa"] = "remover:?";
    estado.FotosDaConta["c-aaaaaaaaaaaa"] = "";
    var (s, store, _) = Pc(srv, Pasta("velha"), estado);
    await s.SincronizarAsync();
    Exige(srv.Remocoes == 0 && store.HasAvatar && estado.FotosPendentes.Count == 0 && estado.FotosDaConta["c-aaaaaaaaaaaa"] == srv.Atual, $"remoções={srv.Remocoes}");
    // nesta execução, a falha de rede não perde a remoção e a base passa a ser o que foi lido
    var outro = new Servidor { Guarda = false };
    var (r, _, estadoR) = Pc(outro, Pasta("velha2"));
    await r.EscolherAsync(Arq("a.png", azul));
    await r.RemoverAsync();
    outro.Guarda = true; outro.Atual = outro.Publicar(verde); outro.Erro = (500, "erro");
    await r.SincronizarAsync();
    Exige(estadoR.FotosPendentes["c-aaaaaaaaaaaa"] == "remover:" + outro.Atual, "base = o que o servidor tinha");
    outro.Erro = null; outro.Atual = outro.Publicar(azul); // outro aparelho trocou antes da nova tentativa
    await r.SincronizarAsync();
    Exige(outro.Remocoes == 0 && estadoR.FotosPendentes.Count == 0, "a remoção antiga cai");
});

Caso("conta-trocada-na-fila-nao-manda-a-foto-da-outra", async () =>
{
    var srv = new Servidor { SegurarLeitura = new TaskCompletionSource() };
    var pasta = Pasta("fila");
    var (s, store, estado) = Pc(srv, pasta);
    store.Choose(Arq("a.png", azul));
    var primeira = s.SincronizarAsync();
    await Ate(() => srv.Leituras == 1);
    var segunda = s.SincronizarAsync(); // fica na fila ainda como a conta A
    estado.ContaId = "c-bbbbbbbbbbbb";
    srv.SegurarLeitura.SetResult();
    await primeira; await segunda;
    Exige(srv.Envios == 0 && !store.HasAvatar, $"a foto de A não sobe como a primeira de B (envios={srv.Envios})");
});

Caso("live-que-comeca-na-fila-ou-na-leitura-adia-o-automatico", async () =>
{
    var srv = new Servidor { SegurarLeitura = new TaskCompletionSource() };
    var live = false;
    var (s, store, _) = Pc(srv, Pasta("live-fila"), aoVivo: () => live);
    store.Choose(Arq("a.png", azul));
    var primeira = s.SincronizarAsync();
    await Ate(() => srv.Leituras == 1);
    var segunda = s.SincronizarAsync();
    live = true;
    srv.SegurarLeitura.SetResult();
    await primeira; await segunda;
    Exige(srv.Envios == 0 && srv.Leituras == 1 && s.EsperandoALive, $"o inicial espera e a da fila nem lê (leituras={srv.Leituras})");
    var adota = new Servidor { SegurarLeitura = new TaskCompletionSource() };
    adota.Atual = adota.Publicar(verde);
    live = false;
    var (a, storeA, _) = Pc(adota, Pasta("live-adota"), aoVivo: () => live);
    var leitura = a.SincronizarAsync();
    await Ate(() => adota.Leituras == 1);
    live = true;
    adota.SegurarLeitura.SetResult();
    await leitura;
    Exige(adota.Baixadas == 0 && !storeA.HasAvatar && a.EsperandoALive, "não baixa com a live no ar");
    await a.SincronizarAsync(pelaPessoa: true);
    Exige(storeA.HasAvatar, "quando a pessoa pede, vai");
});

Caso("gif-como-esta-perde-comentario-e-xmp", async () =>
{
    int fimDaTabela = 13 + 768;
    byte[] comentario = [0x21, 0xFE, 6, .. "Bairro"u8, 0];
    byte[] xmp = [0x21, 0xFF, 11, .. "XMP DataXMP"u8, 5, .. "local"u8, 0];
    byte[] sujo = [.. gifPequeno[..fimDaTabela], .. comentario, .. xmp, .. gifPequeno[fimDaTabela..]];
    var f = Preparar("gif-sujo", sujo);
    Exige(f.Erro == null && f.Grande.AsSpan().SequenceEqual(gifPequeno), "sobra só o GIF: " + f.Erro);
    await Task.CompletedTask;
});

try { Directory.Delete(raiz, true); } catch { }
Console.WriteLine($"{total - falhas}/{total} casos OK, {pulados} pulado(s)");
return falhas == 0 ? 0 : 1;

sealed class Pulado(string motivo) : Exception(motivo);

/// <summary>O relay de mentira: conta, envio, remoção e GET/HEAD das fotos, dentro do HttpClient.</summary>
sealed class Servidor : HttpMessageHandler
{
    public bool Guarda = true;
    /// <summary><c>foto_ja_teve</c>; <see cref="DizSeJaTeve"/> falso = servidor que não manda o campo.</summary>
    public bool JaTeve, DizSeJaTeve = true;
    /// <summary>Outro aparelho envia entre a leitura e o envio deste.</summary>
    public bool OutroChegaAntes;
    public int Recusas;
    public (int, string)? Erro;
    public int Envios, Remocoes, Baixadas, TokenVencido;
    public string? Atual;
    public string? GravarCorpoEm;
    /// <summary>O envio só responde quando isto terminar.</summary>
    public TaskCompletionSource? Segurar;
    public Action? AoRecusarToken;
    public int Pedidos, Leituras;
    /// <summary>O GET /conta só responde quando isto terminar.</summary>
    public TaskCompletionSource? SegurarLeitura;
    readonly Dictionary<string, (byte[] G, byte[] M)> _fotos = new();
    int _n;

    public string Publicar(byte[] g, byte[]? m = null)
    {
        string id = (++_n).ToString("x").PadLeft(32, '0');
        lock (_fotos) _fotos[id] = (g, m ?? g);
        return id;
    }

    static HttpResponseMessage Json(int status, JsonObject o) => new((HttpStatusCode)status) { Content = new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        string p = r.RequestUri!.AbsolutePath;
        if (p == "/conta/renovar") return Json(200, new JsonObject { ["acesso"] = "t", ["expira"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600 });
        if (p.StartsWith("/fotos/", StringComparison.Ordinal))
        {
            var partes = p.Split('/');
            (byte[] G, byte[] M) f;
            lock (_fotos) if (!_fotos.TryGetValue(partes[2], out f)) return new(HttpStatusCode.NotFound);
            var bytes = partes[3] == "g" ? f.G : f.M;
            if (r.Method == HttpMethod.Get) Interlocked.Increment(ref Baixadas);
            var conteudo = new ByteArrayContent(r.Method == HttpMethod.Head ? [] : bytes);
            conteudo.Headers.ContentType = new(AvatarFormatDetector.Detect(bytes) == AvatarFormat.Gif ? "image/gif" : "image/png");
            return new(HttpStatusCode.OK) { Content = conteudo };
        }
        if (p.StartsWith("/conta/foto", StringComparison.Ordinal)) Pedidos++;
        if (TokenVencido > 0 && p.StartsWith("/conta", StringComparison.Ordinal)) { TokenVencido--; AoRecusarToken?.Invoke(); return Json(401, new JsonObject { ["erro"] = "token_recusado" }); }
        if (p == "/conta")
        {
            Leituras++;
            if (SegurarLeitura is { } segura) await segura.Task;
            var j = new JsonObject { ["conta"] = "c", ["grupos"] = new JsonArray() };
            if (Guarda) { j["foto"] = Atual; if (DizSeJaTeve) j["foto_ja_teve"] = JaTeve; }
            return Json(200, j);
        }
        if (p.StartsWith("/conta/foto", StringComparison.Ordinal))
        {
            if (!Guarda) return Json(404, new JsonObject { ["erro"] = "nao_encontrado" });
            if (Erro is var (status, erro)) return Json(status, new JsonObject { ["erro"] = erro });
            if (p.EndsWith("remover", StringComparison.Ordinal)) { Remocoes++; JaTeve = true; Atual = null; return Json(200, new JsonObject { ["foto"] = null }); }
            if (Segurar is { } espera) await espera.Task;
            if (OutroChegaAntes) { OutroChegaAntes = false; JaTeve = true; }
            if (JaTeve && r.Headers.Contains("X-Streemu-Foto-Inicial")) { Recusas++; return Json(409, new JsonObject { ["erro"] = "foto_ja_teve" }); }
            // o corpo como vai na rede: o relay/teste-foto-app.mjs o lê com o mesmo lerEnvio do servidor
            if (GravarCorpoEm != null) { await File.WriteAllBytesAsync(GravarCorpoEm + ".corpo", await r.Content!.ReadAsByteArrayAsync(ct), ct); await File.WriteAllTextAsync(GravarCorpoEm + ".tipo", r.Content!.Headers.ContentType!.ToString(), ct); }
            var form = (MultipartFormDataContent)r.Content!;
            var lista = form.ToList();
            if (string.Join(",", lista.Select(c => c.Headers.ContentDisposition!.Name!.Trim('"') + ":" + c.Headers.ContentDisposition.FileName!.Trim('"'))) != "grande:g,mini:m")
                return Json(400, new JsonObject { ["erro"] = "requisicao_invalida" });
            Atual = Publicar(await lista[0].ReadAsByteArrayAsync(ct), await lista[1].ReadAsByteArrayAsync(ct));
            Envios++;
            JaTeve = true;
            return Json(200, new JsonObject { ["foto"] = Atual });
        }
        return new(HttpStatusCode.NotFound);
    }
}

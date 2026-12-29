using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Insignias;
using Streemu.Util;

// Testes do cliente de conta (spec 019, etapa 5): Streemu.Net.Conta contra um servidor FALSO dentro do HttpClient. Sem rede, sem janela, sem
// Worker e sem tocar no estado salvo (o "salvar" daqui não grava nada). Cada caso imprime "OK    nome" ou "FALHA nome : motivo".

int falhas = 0, total = 0;
void Caso(string nome, Func<Task> f)
{
    total++;
    try { f().GetAwaiter().GetResult(); Console.WriteLine("OK    " + nome); }
    catch (Exception e) { falhas++; Console.WriteLine($"FALHA {nome} : {e.Message}"); }
}
void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

const string Servidor = "https://servidor.teste";
const string SenhaAntiga = "senha-que-nao-existe-mais"; // só para provar que nada do que sai do app a leva

(Conta C, AppState S, Falso F) Novo(Func<DateTimeOffset>? agora = null)
{
    var s = new AppState();
    var f = new Falso();
    return (new Conta(Servidor, s, () => { }, f, agora), s, f);
}

static JsonObject Sessao(string acesso, long expira, string metodo = "google.com") => new()
{
    ["conta"] = "c-abcdefghij12", ["dispositivo"] = "d-abcdefghij12", ["acesso"] = acesso, ["expira"] = expira, ["bilhete"] = "st1.1.xx",
    ["metodo"] = metodo, ["grupos"] = new JsonArray(new JsonObject { ["id"] = "grupo", ["nome"] = "Grupo do Streemu" }),
};
static long Agora() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

/// <summary>Faz o login inteiro e devolve o que o servidor viu.</summary>
async Task<(Conta C, AppState S, Falso F, string Verificador, string Segredo, string Codigo)> Entrar(Func<DateTimeOffset>? agora = null, long? expira = null)
{
    var (c, s, f) = Novo(agora);
    string verificador = "", segredo = "";
    f.Rota = (m, p, corpo) =>
    {
        if (p == "/conta/login/iniciar") return (200, new JsonObject { ["pedido"] = new string('a', 32), ["expira"] = 1 });
        if (p == "/conta/login/retirar") { verificador = corpo!["verificador"]!.GetValue<string>(); segredo = corpo["segredo"]!.GetValue<string>(); return (200, Sessao("sa1.carga.assinatura", expira ?? Agora() + 3600)); }
        return (404, new JsonObject { ["erro"] = "nao_encontrado" });
    };
    var ini = await c.IniciarEntradaAsync();
    Exige(ini.Ok && ini.Url == $"{Servidor}/entrar?pedido={new string('a', 32)}", "iniciar: " + ini.Texto);
    var fim = await c.ConcluirEntradaAsync("123 456", "Fulano");
    Exige(fim.Ok, "concluir: " + fim.Texto);
    return (c, s, f, verificador, segredo, "123456");
}

Caso("entrada-completa-guarda-a-sessao-e-o-segredo-so-cifrado", async () =>
{
    var (c, s, f, verificador, segredo, _) = await Entrar();
    Exige(c.TemConta && s.ContaId == "c-abcdefghij12" && s.DispositivoId == "d-abcdefghij12" && s.ContaMetodo == "google.com", "estado da conta");
    Exige(s.Grupos.Count == 1 && s.Grupos[0].Id == "grupo", "grupos da resposta");
    Exige(s.ContaSegredoProtegido != null && !s.ContaSegredoProtegido.Contains(segredo) && Cofre.Abrir(s.ContaSegredoProtegido) == segredo, "o segredo tem que estar cifrado e abrir de volta");
    Exige(c.Bilhete == "st1.1.xx", "bilhete do dia guardado");
    Exige(await c.AcessoAsync() == "sa1.carga.assinatura", "token de acesso");
    // o verificador nunca vai para o estado
    Exige(!System.Text.Json.JsonSerializer.Serialize(s).Contains(verificador), "o verificador não pode estar no estado");
    // o desafio enviado é o SHA-256 do verificador
    var ini = f.Pedidos.First(p => p.Path == "/conta/login/iniciar").Corpo!;
    Exige(ini["desafio"]!.GetValue<string>() == Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(verificador))).TrimEnd('=').Replace('+', '-').Replace('/', '_'), "desafio = SHA-256 do verificador");
    // o código vai só com os 6 dígitos
    Exige(f.Pedidos.First(p => p.Path == "/conta/login/retirar").Corpo!["codigo"]!.GetValue<string>() == "123456", "código só com dígitos");
});

Caso("senha-do-grupo-nao-vai-em-nenhum-pedido", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Rota = (m, p, corpo) => p == "/conta/renovar" ? (200, Sessao("sa1.novo.x", Agora() + 3600)) : (404, new JsonObject());
    Exige(await c.GarantirAsync() == EstadoSessao.Ok, "renovar");
    await c.ConfigAsync();
    foreach (var p in f.Pedidos)
        Exige(!p.Cabecalhos.ContainsKey("x-streemu-senha"), $"{p.Path}: a senha do grupo acabou (spec 022) e não pode sair em pedido nenhum");
});

Caso("resposta-do-retirar-perdida-e-repeticao-usam-o-mesmo-segredo", async () =>
{
    var (c, s, f) = Novo();
    var segredos = new List<string>();
    int tentativa = 0;
    f.Rota = (m, p, corpo) =>
    {
        if (p == "/conta/login/iniciar") return (200, new JsonObject { ["pedido"] = new string('b', 32) });
        if (p == "/conta/login/retirar") { segredos.Add(corpo!["segredo"]!.GetValue<string>()); return ++tentativa == 1 ? (-1, null!) : (200, Sessao("sa1.x.y", Agora() + 3600)); }
        return (404, new JsonObject());
    };
    Exige((await c.IniciarEntradaAsync()).Ok, "iniciar");
    var r1 = await c.ConcluirEntradaAsync("111111", "");
    Exige(!r1.Ok && r1.Erro == "sem_rede" && !c.TemConta, "primeira tentativa sem resposta: não entrou ainda");
    var r2 = await c.ConcluirEntradaAsync("111111", "");
    Exige(r2.Ok && c.TemConta, "repetir com o mesmo pedido entra");
    Exige(segredos.Count == 2 && segredos[0] == segredos[1], "o servidor tem que ver o MESMO segredo nas duas tentativas (o retirar é idempotente por ele)");
});

Caso("codigo-errado-e-pedido-vencido", async () =>
{
    var (c, s, f) = Novo();
    f.Rota = (m, p, corpo) => p == "/conta/login/iniciar" ? (200, new JsonObject { ["pedido"] = new string('c', 32) })
        : (403, new JsonObject { ["erro"] = "codigo_errado", ["texto"] = "Código errado. Confira os 6 dígitos que apareceram no navegador." });
    Exige((await c.IniciarEntradaAsync()).Ok, "iniciar");
    var r = await c.ConcluirEntradaAsync("000000", "");
    Exige(!r.Ok && r.Erro == "codigo_errado" && r.Texto!.Contains("Código errado") && !c.TemConta, "código errado");
    Exige((await c.ConcluirEntradaAsync("12", "")).Erro == "codigo_errado" && f.Pedidos.Count(p => p.Path == "/conta/login/retirar") == 1, "menos de 6 dígitos nem vai ao servidor");
    f.Rota = (m, p, corpo) => (410, new JsonObject { ["erro"] = "pedido_vencido", ["texto"] = "Este pedido de login venceu ou não existe. Volte ao Streemu e clique em Entrar de novo." });
    var v = await c.ConcluirEntradaAsync("222222", "");
    Exige(v.Erro == "pedido_vencido", "vencido");
    var depois = await c.ConcluirEntradaAsync("222222", "");
    Exige(depois.Erro == "pedido_vencido" && f.Pedidos.Count(p => p.Path == "/conta/login/retirar") == 2, "pedido vencido é esquecido: não chama o servidor de novo");
});

Caso("renovacao-sozinha-quando-faltam-menos-de-10-minutos", async () =>
{
    var relogio = DateTimeOffset.UtcNow;
    var (c, s, f, _, _, _) = await Entrar(agora: () => relogio, expira: DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600);
    int renovou = 0;
    f.Rota = (m, p, corpo) => { renovou++; return (200, Sessao("sa1.renovado.z", relogio.ToUnixTimeSeconds() + 3600)); };
    Exige(await c.AcessoAsync() == "sa1.carga.assinatura" && renovou == 0, "com folga, usa o que tem");
    relogio += TimeSpan.FromMinutes(52); // faltam 8 minutos
    Exige(await c.AcessoAsync() == "sa1.renovado.z" && renovou == 1, "faltando menos de 10 minutos, renova");
    Exige(await c.AcessoAsync(forcar: true) == "sa1.renovado.z" && renovou == 2, "depois de um 401, renova na hora");
});

Caso("servidor-sem-contas-nunca-vira-modo-sem-conta", async () =>
{
    foreach (var (status, corpo, quer) in new (int, JsonObject?, EstadoServidor)[]
    {
        (404, null, EstadoServidor.Indisponivel),                                           // Worker antigo
        (503, new JsonObject { ["erro"] = "servidor_sem_contas" }, EstadoServidor.Indisponivel), // sem CONTA_SEGREDO
        (401, null, EstadoServidor.Indisponivel),
        (200, new JsonObject { ["contas"] = false }, EstadoServidor.Indisponivel),
        (200, new JsonObject { ["contas"] = true, ["obrigatoria"] = false, ["codigo"] = true }, EstadoServidor.Obrigatoria), // "opcional" não existe mais
        (200, new JsonObject { ["contas"] = true, ["obrigatoria"] = true, ["codigo"] = true }, EstadoServidor.Obrigatoria),
    })
    {
        var (c, _, f) = Novo();
        f.Rota = (m, p, b) => (status, corpo);
        var (estado, _) = await c.ConfigAsync();
        Exige(estado == quer, $"{status}: esperava {quer}, veio {estado}");
    }
    var (c2, s2, f2) = Novo();
    f2.Rota = (m, p, b) => (-1, null!);
    Exige((await c2.ConfigAsync()).Estado == EstadoServidor.Indisponivel, "sem rede é Indisponível");
});

Caso("conta-invalida-apaga-e-volta-ao-estado-sem-conta", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => (401, new JsonObject { ["erro"] = "conta_invalida", ["texto"] = "Esta conta ou sessão não vale mais. Entre de novo." });
    Exige(await c.GarantirAsync() == EstadoSessao.Encerrada, "encerrada");
    Exige(!c.TemConta && s.ContaId == null && s.DispositivoId == null && s.ContaSegredoProtegido == null && s.Grupos.Count == 0 && await c.AcessoAsync() == null, "credenciais locais apagadas");
    Exige(Conta.FraseSessaoEncerrada == "Sua sessão foi encerrada. Entre de novo.", "frase combinada");
});

Caso("segredo-que-nao-abre-volta-ao-estado-sem-conta", async () =>
{
    var (c, s, f) = Novo();
    s.DispositivoId = "d-abcdefghij12"; s.ContaId = "c-abcdefghij12"; s.ContaSegredoProtegido = "isto-nao-e-um-segredo-cifrado";
    f.Rota = (m, p, b) => (200, Sessao("sa1.x.y", Agora() + 3600));
    Exige(await c.GarantirAsync() == EstadoSessao.Encerrada && !c.TemConta && f.Pedidos.Count == 0, "sem segredo que abra não há o que mandar ao servidor");
});

Caso("sem-rede-nunca-apaga-a-credencial", async () =>
{
    var relogio = DateTimeOffset.UtcNow;
    var (c, s, f, _, _, _) = await Entrar(agora: () => relogio, expira: DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 700);
    f.Rota = (m, p, b) => (-1, null!);
    relogio += TimeSpan.FromMinutes(5); // faltam menos de 10 minutos, ainda não venceu
    Exige(await c.AcessoAsync() == "sa1.carga.assinatura", "sem rede usa o token que tem até vencer");
    Exige(await c.GarantirAsync() == EstadoSessao.SemRede && c.TemConta && s.ContaSegredoProtegido != null, "GarantirAsync sem rede mantém a credencial");
    relogio += TimeSpan.FromMinutes(30); // venceu
    Exige(await c.AcessoAsync(forcar: true) == null && c.TemConta, "token vencido e sem rede: sem token, mas a credencial fica");
    f.Rota = (m, p, b) => (500, new JsonObject { ["erro"] = "interno" });
    Exige(await c.GarantirAsync() == EstadoSessao.SemRede && c.TemConta, "erro 500 também não apaga");
    f.Rota = (m, p, b) => (200, Sessao("sa1.volta.ok", relogio.ToUnixTimeSeconds() + 3600));
    relogio += TimeSpan.FromMinutes(10);
    Exige(await c.GarantirAsync() == EstadoSessao.Ok && await c.AcessoAsync() == "sa1.volta.ok", "quando a rede volta, renova");
});

Caso("sair-com-o-servidor-fora-apaga-o-local-e-avisa", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => (-1, null!);
    var r = await c.SairAsync();
    Exige(!r.Ok && r.Erro == "servidor_fora" && r.Texto!.Contains("pode continuar valendo"), "avisa que a sessão pode continuar no servidor");
    Exige(!c.TemConta && s.DispositivoId == null && s.ContaSegredoProtegido == null, "o local foi apagado mesmo assim");
    var (c2, s2, f2, _, _, _) = await Entrar();
    f2.Rota = (m, p, b) => (200, new JsonObject { ["ok"] = true });
    Exige((await c2.SairAsync()).Ok && !c2.TemConta && f2.Pedidos.Any(p => p.Path == "/conta/sair"), "sair com o servidor no ar");
});

Caso("segredo-verificador-e-codigo-nunca-aparecem-nos-textos-de-erro", async () =>
{
    var (c, s, f, verificador, segredo, _) = await Entrar();
    var textos = new List<string>();
    void Junta(ResultadoConta r) { if (r.Texto != null) textos.Add(r.Texto); if (r.Erro != null) textos.Add(r.Erro); }
    foreach (var (status, corpo) in new (int, JsonObject?)[] { (-1, null), (500, null), (403, new JsonObject { ["erro"] = "codigo_errado" }), (410, new JsonObject { ["erro"] = "pedido_vencido" }), (429, new JsonObject { ["erro"] = "muitas_tentativas" }), (200, new JsonObject()) })
    {
        var (c2, s2, f2) = Novo();
        f2.Rota = (m, p, b) => p == "/conta/login/iniciar" ? (200, new JsonObject { ["pedido"] = new string('d', 32) }) : (status, corpo!);
        var ini = await c2.IniciarEntradaAsync(); if (ini.Texto != null) textos.Add(ini.Texto);
        Junta(await c2.ConcluirEntradaAsync("987654", ""));
        Junta(await c2.SairAsync());
    }
    foreach (var t in textos)
    {
        Exige(!t.Contains(segredo) && !t.Contains(verificador) && !t.Contains("987654") && !t.Contains("123456"), "texto vazou algo: " + t);
        Exige(!t.Contains("sa1.") && !t.Contains("Bearer") && !t.Contains(SenhaAntiga), "texto com token ou senha: " + t);
    }
    Exige(textos.Count >= 6, "o caso tem que ter exercitado os erros");
});

// ---- etapa 6: vincular o Google, sair de todos os dispositivos e excluir a conta. O app pede o pedido com o token da conta e espera a página terminar.

/// <summary>Servidor falso das ações: o pedido sai com o token no cabeçalho; "estado" responde esperando N vezes e depois concluído.</summary>
Func<string, string, JsonObject?, (int, JsonObject?)> RotaAcao(int esperaVezes, string pedido = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee")
{
    int vezes = 0;
    return (m, p, corpo) =>
    {
        if (p == "/conta/login/iniciar") return (200, new JsonObject { ["pedido"] = pedido, ["expira"] = 1 });
        if (p == "/conta/login/estado") return (200, new JsonObject { ["acao"] = "x", ["estado"] = ++vezes > esperaVezes ? "concluido" : "esperando" });
        return (404, new JsonObject { ["erro"] = "nao_encontrado" });
    };
}

Caso("acao-vincular-pede-com-token-espera-a-pagina-e-guarda-que-o-google-esta-ligado", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    f.Rota = RotaAcao(2);
    f.Pedidos.Clear();
    Exige(!c.GoogleVinculado, "antes: sem Google vinculado");
    var ini = await c.IniciarAcaoAsync(AcaoConta.Vincular);
    Exige(ini.Ok && ini.Url == $"{Servidor}/entrar?pedido={new string('e', 32)}", "iniciar: " + ini.Texto);
    var pedido = f.Pedidos.Single(p => p.Path == "/conta/login/iniciar");
    Exige(pedido.Corpo!["acao"]!.GetValue<string>() == "vincular", "a ação vai com o nome do servidor");
    Exige(pedido.Cabecalhos["authorization"] == "Bearer sa1.carga.assinatura", "o pedido tem que ir com o token da conta (é ele que prende o pedido à conta)");
    Exige(!pedido.Cabecalhos.ContainsKey("x-streemu-senha"), "a senha do grupo não vai nas ações da conta");
    var fim = await c.AguardarAcaoAsync(CancellationToken.None, TimeSpan.FromMilliseconds(5));
    Exige(fim.Ok && c.GoogleVinculado && s.ContaGoogleVinculado, "vinculado");
    Exige(c.TemConta, "vincular não mexe na sessão");
    var estados = f.Pedidos.Where(p => p.Path == "/conta/login/estado").ToList();
    Exige(estados.Count == 3, "perguntou até o servidor dizer concluído (3 vezes, foram " + estados.Count + ")");
    Exige(estados.All(p => !p.Cabecalhos.ContainsKey("authorization") && p.Corpo!["verificador"] != null), "quem pergunta se prova pelo verificador, não pelo token");
});

Caso("acao-sair-de-todos-nao-mexe-na-sessao-deste-pc", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    f.Rota = RotaAcao(0);
    var ini = await c.IniciarAcaoAsync(AcaoConta.SairDeTodos);
    Exige(ini.Ok, "iniciar");
    Exige(f.Pedidos.Last(p => p.Path == "/conta/login/iniciar").Corpo!["acao"]!.GetValue<string>() == "sessoes", "nome 'sessoes'");
    var fim = await c.AguardarAcaoAsync(CancellationToken.None, TimeSpan.FromMilliseconds(5));
    Exige(fim.Ok && c.TemConta && s.ContaSegredoProtegido != null && !c.GoogleVinculado, "este PC continua entrado e nada de Google foi marcado");
});

Caso("acao-excluir-apaga-as-credenciais-locais-so-quando-o-servidor-diz-concluido", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    f.Rota = RotaAcao(2);
    Exige((await c.IniciarAcaoAsync(AcaoConta.Excluir)).Ok, "iniciar");
    Exige(f.Pedidos.Last(p => p.Path == "/conta/login/iniciar").Corpo!["acao"]!.GetValue<string>() == "excluir", "nome 'excluir'");
    Exige(c.TemConta, "esperando a página: as credenciais ainda estão aqui (a pessoa pode desistir)");
    var fim = await c.AguardarAcaoAsync(CancellationToken.None, TimeSpan.FromMilliseconds(5));
    Exige(fim.Ok && !c.TemConta && s.ContaId == null && s.DispositivoId == null && s.ContaSegredoProtegido == null && s.Grupos.Count == 0 && !s.ContaGoogleVinculado, "conta excluída: tudo local apagado");
    Exige(await c.AcessoAsync() == null, "sem token depois de excluir");
});

Caso("acao-pedido-vencido-cancelamento-e-sem-rede", async () =>
{
    // pedido vencido no servidor: erro claro e a conta fica
    var (c, s, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/login/iniciar" ? (200, new JsonObject { ["pedido"] = new string('f', 32) })
        : (410, new JsonObject { ["erro"] = "pedido_vencido", ["texto"] = "Este pedido venceu." });
    Exige((await c.IniciarAcaoAsync(AcaoConta.Excluir)).Ok, "iniciar");
    var v = await c.AguardarAcaoAsync(CancellationToken.None, TimeSpan.FromMilliseconds(5));
    Exige(!v.Ok && v.Erro == "pedido_vencido" && c.TemConta, "vencido: não apaga nada");
    var denovo = await c.AguardarAcaoAsync(CancellationToken.None, TimeSpan.FromMilliseconds(5));
    Exige(denovo.Erro == "pedido_vencido" && f.Pedidos.Count(p => p.Path == "/conta/login/estado") == 1, "pedido esquecido: não pergunta de novo");

    // cancelamento pela pessoa
    f.Rota = RotaAcao(1000);
    Exige((await c.IniciarAcaoAsync(AcaoConta.SairDeTodos)).Ok, "iniciar de novo");
    using var cts = new CancellationTokenSource();
    var espera = c.AguardarAcaoAsync(cts.Token, TimeSpan.FromMilliseconds(5));
    await Task.Delay(40); cts.Cancel();
    Exige((await espera).Erro == "cancelado" && c.TemConta, "cancelar para de esperar e não mexe na conta");

    // sem rede no meio da espera: continua esperando e conclui quando a rede volta
    int chamadas = 0;
    f.Rota = (m, p, b) => p == "/conta/login/iniciar" ? (200, new JsonObject { ["pedido"] = new string('g', 32) })
        : ++chamadas < 3 ? (-1, null!) : (200, new JsonObject { ["estado"] = "concluido" });
    Exige((await c.IniciarAcaoAsync(AcaoConta.Vincular)).Ok, "iniciar com rede");
    Exige((await c.AguardarAcaoAsync(CancellationToken.None, TimeSpan.FromMilliseconds(5))).Ok && chamadas == 3, "sem rede não desiste: espera e conclui");

    // sem rede ao iniciar, ou sem conta: texto claro, nada guardado
    f.Rota = (m, p, b) => (-1, null!);
    var sr = await c.IniciarAcaoAsync(AcaoConta.Vincular);
    Exige(!sr.Ok && sr.Texto!.Contains("internet"), "sem rede ao iniciar");
    var (semConta, _, f2) = Novo();
    var sc = await semConta.IniciarAcaoAsync(AcaoConta.Excluir);
    Exige(!sc.Ok && sc.Texto!.Contains("Entre") && f2.Pedidos.Count == 0, "sem conta nem chama o servidor");

    // conta_invalida ao iniciar (já excluída): apaga o local e diz que a sessão acabou
    var (c3, s3, f3, _, _, _) = await Entrar();
    f3.Rota = (m, p, b) => (401, new JsonObject { ["erro"] = "conta_invalida" });
    var inv = await c3.IniciarAcaoAsync(AcaoConta.SairDeTodos);
    Exige(!inv.Ok && inv.Texto == Conta.FraseSessaoEncerrada && !c3.TemConta, "conta inválida: volta ao estado sem conta");
});

Caso("acao-token-que-venceu-no-meio-renova-e-repete-o-iniciar", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    int iniciar = 0;
    f.Rota = (m, p, b) =>
    {
        if (p == "/conta/renovar") return (200, Sessao("sa1.renovado.ok", Agora() + 3600));
        if (p == "/conta/login/iniciar") return ++iniciar == 1 ? (401, new JsonObject { ["erro"] = "token_recusado" }) : (200, new JsonObject { ["pedido"] = new string('h', 32) });
        return (404, new JsonObject());
    };
    Exige((await c.IniciarAcaoAsync(AcaoConta.Excluir)).Ok && iniciar == 2, "o 401 faz renovar e tentar uma vez mais");
    Exige(f.Pedidos.Last(p => p.Path == "/conta/login/iniciar").Cabecalhos["authorization"] == "Bearer sa1.renovado.ok", "a segunda tentativa usa o token novo");
});

Caso("acao-verificador-token-e-pedido-nunca-aparecem-nos-textos", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    var textos = new List<string>();
    foreach (var (status, corpo) in new (int, JsonObject?)[] { (-1, null), (500, null), (429, new JsonObject { ["erro"] = "servidor_ocupado" }), (401, new JsonObject { ["erro"] = "conta_invalida" }) })
    {
        var (c2, s2, f2, _, _, _) = await Entrar();
        f2.Rota = (m, p, b) => (status, corpo!);
        var r = await c2.IniciarAcaoAsync(AcaoConta.Excluir);
        if (r.Texto != null) textos.Add(r.Texto);
    }
    foreach (var t in textos) Exige(!t.Contains("sa1.") && !t.Contains("Bearer") && !t.Contains(SenhaAntiga) && !t.Contains("pedido="), "texto com token, senha ou pedido: " + t);
    Exige(textos.Count == 4, "os quatro erros precisam ter texto");
});

// ---- grupos (plano 019, etapa 8)

/// <summary>Servidor falso de grupos: guarda a lista de grupos da conta e devolve o que o Worker devolveria.</summary>
Func<string, string, JsonObject?, (int, JsonObject?)> RotaGrupos(List<(string Id, string Nome)> grupos, int status401 = 0)
{
    int contador401 = 0;
    return (m, p, corpo) =>
    {
        if (p == "/conta/renovar")
        {
            var r = Sessao("sa1.carga.assinatura", Agora() + 3600);
            r["grupos"] = new JsonArray(grupos.Select(g => (JsonNode)new JsonObject { ["id"] = g.Id, ["nome"] = g.Nome }).ToArray());
            return (200, r);
        }
        if (status401 > 0 && contador401++ < status401 && p.StartsWith("/grupos")) return (401, new JsonObject { ["erro"] = "token_recusado" });
        if (p == "/grupos" && m == "POST")
        {
            grupos.Add(("ABCD2345", corpo!["nome"]!.GetValue<string>()));
            return (200, new JsonObject { ["id"] = "ABCD2345", ["nome"] = corpo["nome"]!.GetValue<string>(), ["convite"] = "ABCD-2345-EFGH-JKMN" });
        }
        if (p == "/grupos/entrar")
        {
            if (corpo!["convite"]!.GetValue<string>() != "ABCD2345EFGHJKMN") return (404, new JsonObject { ["erro"] = "convite_invalido", ["texto"] = "texto do servidor" });
            grupos.Add(("ABCD2345", "Os Amigos"));
            return (200, new JsonObject { ["id"] = "ABCD2345", ["nome"] = "Os Amigos" });
        }
        if (p == "/grupos/ABCD2345/sair") { grupos.RemoveAll(g => g.Id == "ABCD2345"); return (200, new JsonObject { ["ok"] = true, ["acabou"] = true }); }
        if (p == "/grupos/ABCD2345" && m == "GET")
            return (200, new JsonObject
            {
                ["id"] = "ABCD2345", ["nome"] = "Os Amigos", ["papel"] = "dono", ["convite"] = "ABCD-2345-EFGH-JKMN",
                ["membros"] = new JsonArray(new JsonObject { ["id"] = "c-abcdefghij12", ["apelido"] = "Eu", ["papel"] = "dono" }, new JsonObject { ["id"] = "c-zzzzzzzzzzzz", ["apelido"] = "Ana", ["papel"] = "membro" }),
            });
        if (p == "/grupos/ABCD2345/nome") return (200, new JsonObject { ["ok"] = true, ["nome"] = corpo!["nome"]!.GetValue<string>() });
        if (p == "/grupos/ABCD2345/convite") return (200, new JsonObject { ["convite"] = "WXYZ-2345-EFGH-JKMN" });
        if (p == "/grupos/ABCD2345/remover") return (200, new JsonObject { ["ok"] = true });
        return (404, new JsonObject { ["erro"] = "nao_encontrado" });
    };
}

Caso("grupo-criar-vai-com-token-e-renova-a-lista-de-grupos", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    var grupos = new List<(string, string)> { ("grupo", "Grupo do Streemu") };
    f.Rota = RotaGrupos(grupos);
    f.Pedidos.Clear();
    var r = await c.CriarGrupoAsync("  Os Amigos ", "Fulano");
    Exige(r.Ok && r.Id == "ABCD2345" && r.Convite == "ABCD-2345-EFGH-JKMN", "criar: " + r.Texto);
    var pedido = f.Pedidos.Single(p => p.Path == "/grupos");
    Exige(pedido.Cabecalhos["authorization"] == "Bearer sa1.carga.assinatura", "criar grupo vai com o token");
    Exige(pedido.Corpo!["nome"]!.GetValue<string>() == "Os Amigos" && pedido.Corpo["apelido"]!.GetValue<string>() == "Fulano", "nome sem espaços nas pontas e o apelido");
    Exige(f.Pedidos.Any(p => p.Path == "/conta/renovar"), "depois de criar o token é renovado (o campo g)");
    Exige(s.Grupos.Select(g => g.Id).SequenceEqual(new[] { "grupo", "ABCD2345" }), "a lista local tem o grupo novo");
    Exige(c.LinkDoConvite(r.Convite!) == $"{Servidor}/g/ABCD2345EFGHJKMN", "link do convite: " + c.LinkDoConvite(r.Convite!));
});

Caso("link-do-convite-usa-o-site-quando-o-servidor-diz-qual-e", async () =>
{
    var (c, _, f) = Novo();
    f.Rota = (m, p, b) => (200, new JsonObject { ["contas"] = true, ["obrigatoria"] = true, ["codigo"] = true, ["site"] = "https://www.streemu.com.br" });
    await c.ConfigAsync();
    Exige(c.LinkDoConvite("ABCD-2345-EFGH-JKMN") == "https://www.streemu.com.br/g/ABCD2345EFGHJKMN", "com site: " + c.LinkDoConvite("ABCD-2345-EFGH-JKMN"));
    f.Rota = (m, p, b) => (200, new JsonObject { ["contas"] = true, ["site"] = "http://exemplo.com" }); // só https
    await c.ConfigAsync();
    Exige(c.LinkDoConvite("ABCD2345EFGHJKMN") == $"{Servidor}/g/ABCD2345EFGHJKMN", "site sem https é ignorado: " + c.LinkDoConvite("ABCD2345EFGHJKMN"));
});

Caso("grupo-entrar-por-convite-e-convite-errado-com-frase-do-plano", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    var grupos = new List<(string, string)> { ("grupo", "Grupo do Streemu") };
    f.Rota = RotaGrupos(grupos);
    var ruim = await c.EntrarAsync("ZZZZZZZZZZZZZZZZ", "Fulano");
    Exige(!ruim.Ok && ruim.Erro == "convite_invalido" && ruim.Texto == "Esse convite não vale mais. Peça um novo a quem te convidou.", "frase do convite: " + ruim.Texto);
    Exige(s.Grupos.Count == 1, "convite errado não muda a lista");
    var ok = await c.EntrarAsync("ABCD2345EFGHJKMN", "Fulano");
    Exige(ok.Ok && ok.Nome == "Os Amigos" && s.Grupos.Any(g => g.Id == "ABCD2345"), "entrou: " + ok.Texto);
});

Caso("grupo-sair-ultimo-membro-avisa-que-acabou", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    var grupos = new List<(string, string)> { ("grupo", "Grupo do Streemu"), ("ABCD2345", "Os Amigos") };
    f.Rota = RotaGrupos(grupos);
    var r = await c.SairDoGrupoAsync("ABCD2345");
    Exige(r.Ok && r.Acabou && s.Grupos.Select(g => g.Id).SequenceEqual(new[] { "grupo" }), "saiu e a lista local ficou só com o grupo antigo");
});

Caso("grupo-info-renomear-trocar-convite-e-remover", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    var grupos = new List<(string, string)> { ("grupo", "Grupo do Streemu"), ("ABCD2345", "Os Amigos") };
    f.Rota = RotaGrupos(grupos);
    await c.AcessoAsync(forcar: true);
    var (info, texto) = await c.InfoAsync("ABCD2345");
    Exige(info != null && info.Papel == "dono" && info.Membros.Count == 2 && info.Convite == "ABCD-2345-EFGH-JKMN", "info: " + texto);
    var nome = await c.RenomearAsync("ABCD2345", " Novo nome ");
    Exige(nome.Ok && nome.Nome == "Novo nome" && s.Grupos.First(g => g.Id == "ABCD2345").Nome == "Novo nome", "o nome novo vale já na lista local");
    var convite = await c.TrocarConviteAsync("ABCD2345");
    Exige(convite.Ok && convite.Convite == "WXYZ-2345-EFGH-JKMN", "convite novo");
    var tirar = await c.RemoverAsync("ABCD2345", "c-zzzzzzzzzzzz");
    Exige(tirar.Ok, "remover");
    Exige(f.Pedidos.Single(p => p.Path.EndsWith("/remover")).Corpo!["conta"]!.GetValue<string>() == "c-zzzzzzzzzzzz", "o remover leva a conta do membro");
});

Caso("grupo-token-que-venceu-renova-e-repete-uma-vez", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    var grupos = new List<(string, string)> { ("grupo", "Grupo do Streemu") };
    f.Rota = RotaGrupos(grupos, status401: 1);
    f.Pedidos.Clear();
    var r = await c.CriarGrupoAsync("Os Amigos", "Fulano");
    Exige(r.Ok, "criar depois de um 401: " + r.Texto);
    Exige(f.Pedidos.Count(p => p.Path == "/grupos") == 2, "o pedido foi repetido uma vez só");
});

Caso("grupo-sem-conta-sem-rede-e-sessao-encerrada-dizem-o-que-fazer", async () =>
{
    var (c0, _, _) = Novo();
    var semConta = await c0.CriarGrupoAsync("X", "Y");
    Exige(!semConta.Ok && semConta.Texto == "Entre na sua conta primeiro.", "sem conta: " + semConta.Texto);
    var (c, s, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.carga.assinatura", Agora() + 3600)) : (-1, null);
    var offline = await c.EntrarAsync("ABCD2345EFGHJKMN", "Fulano");
    Exige(!offline.Ok && offline.Texto!.Contains("internet"), "sem rede: " + offline.Texto);
    Exige(c.TemConta, "sem rede nunca apaga a credencial");
    f.Rota = (m, p, b) => p.StartsWith("/grupos") ? (403, new JsonObject { ["erro"] = "conta_invalida" }) : (200, Sessao("sa1.carga.assinatura", Agora() + 3600));
    var morta = await c.CriarGrupoAsync("X", "Y");
    Exige(!morta.Ok && morta.Texto == Conta.FraseSessaoEncerrada && !c.TemConta, "conta_invalida apaga as credenciais locais e manda entrar de novo");
});

Caso("grupo-frases-de-erro-tem-motivo-e-proxima-acao-e-nada-secreto", () =>
{
    foreach (var erro in new[] { "convite_invalido", "grupo_cheio", "muitos_grupos", "muitas_tentativas", "nao_membro", "so_dono", "token_recusado", "servidor_ocupado", "nao_encontrado", "qualquer_outro" })
    {
        var t = Conta.FraseDeGrupo(erro, null);
        Exige(t.Length > 20 && t.EndsWith('.'), $"{erro}: frase curta demais ou sem ponto final: '{t}'");
        Exige(!t.Contains("sa1.") && !t.Contains("Bearer"), $"{erro}: texto com token");
    }
    Exige(Conta.FraseDeGrupo("requisicao_invalida", "Dê um nome ao grupo (até 40 letras).") == "Dê um nome ao grupo (até 40 letras).", "requisição inválida usa o texto do servidor");
    Exige(Conta.FraseDeGrupo("erro_novo", "Texto do servidor.") == "Texto do servidor.", "erro desconhecido usa o texto do servidor");
    return Task.CompletedTask;
});

Caso("link-de-convite-aceita-hifens-minusculas-e-link-https-e-recusa-o-resto", () =>
{
    Exige(AppLink.InviteFrom("streemu://grupo/ABCD2345EFGHJKMN") == "ABCD2345EFGHJKMN", "link simples");
    Exige(AppLink.InviteFrom("streemu://grupo/abcd-2345-efgh-jkmn/") == "ABCD2345EFGHJKMN", "link com hífens e minúsculas");
    Exige(AppLink.InviteFrom("streemu://assistir/ABCD2345EFGHJKMN") == null, "o link de assistir não é convite");
    Exige(AppLink.InviteFrom("streemu://grupo/curto") == null && AppLink.InviteFrom("streemu://grupo/ABCD2345EFGHJKM1") == null, "tamanho errado ou letra fora do alfabeto");
    Exige(AppLink.NormalizeInvite("https://servidor.exemplo/g/ABCD2345EFGHJKMN") == "ABCD2345EFGHJKMN", "link https do convite");
    Exige(AppLink.NormalizeInvite(" ABCD-2345 EFGH-JKMN ") == "ABCD2345EFGHJKMN", "código colado com espaços e hífens");
    Exige(AppLink.NormalizeInvite("") == null && AppLink.NormalizeInvite(null) == null, "vazio");
    return Task.CompletedTask;
});

// ---- link da live (spec 059, F3)

Caso("link-da-live-parser-aceita-hifens-e-minusculas-e-nao-se-confunde-com-os-outros", () =>
{
    const string codigo = "ABCD2345EFGHJKMNPQRS";
    Exige(AppLink.LiveCodeFrom("streemu://live/" + codigo) == codigo, "link simples");
    Exige(AppLink.LiveCodeFrom("streemu://live/abcd-2345-efgh-jkmn-pqrs/") == codigo, "hífens, minúsculas e barra no fim");
    Exige(AppLink.LiveCodeFrom("STREEMU://LIVE/" + codigo) == codigo, "esquema em maiúsculas");
    Exige(AppLink.LiveCodeFrom("streemu://grupo/" + codigo) == null && AppLink.LiveCodeFrom("streemu://assistir/" + codigo) == null, "outro caminho");
    Exige(AppLink.LiveCodeFrom("streemu://live/ABCD2345EFGHJKMN") == null, "16 letras é o tamanho do convite");
    Exige(AppLink.LiveCodeFrom("streemu://live/" + codigo + "A") == null && AppLink.LiveCodeFrom("streemu://live/" + codigo[..19] + "1") == null, "tamanho errado ou letra fora do alfabeto");
    Exige(AppLink.LiveCodeFrom(null) == null && AppLink.LiveCodeFrom(codigo) == null, "nulo e código solto");
    Exige(AppLink.InviteFrom("streemu://live/" + codigo) == null && AppLink.StreamIdFrom("streemu://live/" + codigo) == null && !AppLink.IsDiscordLaunch("streemu://live/" + codigo), "os outros parsers ignoram o link da live");
    Exige(LinkDaLive.GrupoDoCodigo(codigo) == "ABCD2345" && LinkDaLive.GrupoDoCodigo("STREEMU2ABCDEFGHJKMN") == "grupo", "grupo do código, com o grupo antigo");
    return Task.CompletedTask;
});

Caso("link-da-live-botao-e-pergunta", () =>
{
    Exige(LinkDaLive.PodeCopiar(true, true, true, false, true), "tudo certo");
    Exige(!LinkDaLive.PodeCopiar(false, true, true, false, true) && !LinkDaLive.PodeCopiar(true, false, true, false, true), "servidor desligado ou conta sem navegador");
    Exige(!LinkDaLive.PodeCopiar(true, true, false, false, true) && !LinkDaLive.PodeCopiar(true, true, true, true, true) && !LinkDaLive.PodeCopiar(true, true, true, false, false), "fora do ar, privada ou sem grupo");
    var (texto, sim) = LinkDaLive.Pergunta(new("ao_vivo", "Bruno", "Celeste", "Sexta"));
    Exige(sim == "Entrar e assistir" && texto.Contains("Bruno está ao vivo (Celeste)") && texto.Contains("Entrar no grupo Sexta e assistir?") && texto.Contains("seu nome, sua foto e quando você está online") && texto.Contains("endereço IP"), texto);
    var (parou, entrar) = LinkDaLive.Pergunta(new("voltando", "Bruno", "", "Sexta"));
    Exige(entrar == "Entrar no grupo" && parou.Contains("parou agora há pouco") && !parou.Contains("assistir") && parou.Contains("endereço IP"), parou);
    return Task.CompletedTask;
});

Caso("link-da-live-prazos-de-quem-recebe-e-de-quem-transmite", () =>
{
    const long min = 60_000;
    Exige(LinkDaLive.EsperaVale(5 * min, 34 * min) && !LinkDaLive.EsperaVale(5 * min, 35 * min), "o link recebido segura a atualização por 30 minutos, não para sempre");
    Exige(LinkDaLive.ValeDepoisDaLive(null, 99 * min), "live no ar");
    Exige(LinkDaLive.ValeDepoisDaLive(5 * min, 14 * min) && !LinkDaLive.ValeDepoisDaLive(5 * min, 15 * min), "10 minutos depois da live, como no servidor");
    return Task.CompletedTask;
});

Caso("link-da-live-configuracao-liga-e-desliga", async () =>
{
    var (c, _, f) = Novo();
    var corpo = new JsonObject { ["contas"] = true, ["link_live"] = true };
    f.Rota = (m, p, b) => p == "/conta/config" ? (200, (JsonObject)corpo.DeepClone()) : (404, null);
    Exige(!c.LinkDaLiveLigado, "nasce desligado");
    await c.ConfigAsync();
    Exige(c.LinkDaLiveLigado, "link_live: true liga");
    corpo.Remove("link_live");
    await c.ConfigAsync();
    Exige(!c.LinkDaLiveLigado, "sem o campo, desliga");
});

Caso("link-da-live-rota-publica-sem-token-limpa-o-que-vem-da-rede", async () =>
{
    var (c, _, f) = Novo();
    int status = 200; JsonObject? corpo = new() { ["estado"] = "ao_vivo", ["nome"] = "Bru\nno" + new string('x', 200), ["jogo"] = "Celeste", ["grupo"] = "Sexta" };
    f.Rota = (m, p, b) => (status, corpo == null ? null : (JsonObject)corpo.DeepClone());
    var (info, falha) = await c.VerLinkDaLiveAsync("ABCD2345EFGHJKMNPQRS");
    Exige(info != null && falha == null && info.Estado == "ao_vivo" && info.Jogo == "Celeste" && info.Grupo == "Sexta", "resposta lida");
    Exige(info!.Nome.Length <= 25 && !info.Nome.Contains('\n'), "nome curto e sem quebra: " + info.Nome.Length);
    Exige(f.Pedidos[^1] is { Metodo: "GET", Path: "/link-live/ABCD2345EFGHJKMNPQRS" } && !f.Pedidos[^1].Cabecalhos.ContainsKey("authorization"), "rota pública, sem token");
    status = 404; corpo = new() { ["erro"] = "link_invalido", ["texto"] = "x" };
    Exige((await c.VerLinkDaLiveAsync("A")).Texto == LinkDaLive.Acabou, "link_invalido");
    corpo = new() { ["erro"] = "nao_encontrado" };
    Exige((await c.VerLinkDaLiveAsync("A")).Texto == LinkDaLive.Acabou, "link desligado no servidor = link que não vale");
    status = 429; corpo = new() { ["erro"] = "ritmo" };
    Exige((await c.VerLinkDaLiveAsync("A")).Texto!.Contains("um minuto"), "ritmo");
    status = -1;
    Exige((await c.VerLinkDaLiveAsync("A")) is { Info: null, Texto: not null }, "sem rede vira frase");
});

Caso("link-da-live-entrar-criar-e-cancelar", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    const string codigo = "ABCD2345EFGHJKMNPQRS";
    string recusa = "";
    f.Rota = (m, p, b) => p switch
    {
        "/conta/renovar" => (200, Sessao("sa1.novo.token", Agora() + 3600)),
        "/link-live/entrar" when recusa == "" => (200, new JsonObject { ["id"] = "ABCD2345", ["nome"] = "Sexta", ["conta"] = "c-dono", ["sala"] = "stream01" }),
        "/grupos/ABCD2345/link-live" when recusa == "" => (200, new JsonObject { ["link"] = "https://streemu.exemplo/l/" + codigo }),
        "/grupos/ABCD2345/link-live/cancelar" when recusa == "" => (200, new JsonObject { ["ok"] = true }),
        _ => (409, new JsonObject { ["erro"] = recusa, ["texto"] = "Texto do servidor." }),
    };
    Exige(await c.RelerGruposAsync() == EstadoSessao.Ok, "relê os grupos antes de decidir se pergunta");
    var e = await c.EntrarPeloLinkAsync(codigo);
    Exige(e is { Ok: true, GrupoId: "ABCD2345", GrupoNome: "Sexta", Dono: "c-dono", Sala: "stream01" }, "entrou: " + e.Erro);
    Exige(f.Pedidos.Last(p => p.Path == "/link-live/entrar") is { Metodo: "POST" } pedido && (string?)pedido.Corpo!["codigo"] == codigo && pedido.Cabecalhos.ContainsKey("authorization"), "com o token e o código no corpo");
    var criado = await c.CriarLinkDaLiveAsync("ABCD2345");
    Exige(criado.Ok && criado.Link == "https://streemu.exemplo/l/" + codigo, "cria");
    Exige((await c.CancelarLinkDaLiveAsync("ABCD2345")).Ok, "cancela");
    recusa = "muitos_grupos";
    Exige((await c.EntrarPeloLinkAsync(codigo)) is { Ok: false, Erro: "muitos_grupos", Texto: not null }, "10 grupos");
    recusa = "link_invalido";
    Exige((await c.EntrarPeloLinkAsync(codigo)).Texto == LinkDaLive.Acabou, "link morto ao entrar");
    recusa = "sem_live";
    Exige((await c.CriarLinkDaLiveAsync("ABCD2345")).Texto!.Contains("copie o link de novo"), "sem_live com próxima ação");
    recusa = "navegador_desligado";
    Exige((await c.CriarLinkDaLiveAsync("ABCD2345")).Texto!.Contains("convite do grupo"), "navegador_desligado com próxima ação");
});

// A cota do relay (spec 024): o /turn responde 429/503 com `texto` em português; o app mostra esse texto e, sem ele, os textos de antes.
Caso("relay-texto-do-servidor", () =>
{
    const string cota = "O relay de reserva do grupo chegou ao limite do mês. A conexão direta continua funcionando; o relay volta no dia 1.";
    Exige(RelayConfig.TextoDoErro(HttpStatusCode.TooManyRequests, new JsonObject { ["erro"] = "cota_grupo", ["texto"] = cota }.ToJsonString()) == cota, "429 com texto");
    Exige(RelayConfig.TextoDoErro(HttpStatusCode.ServiceUnavailable, new JsonObject { ["erro"] = "relay_pausado", ["texto"] = "pausado" }.ToJsonString()) == "pausado", "503 com texto");
    Exige(RelayConfig.TextoDoErro(HttpStatusCode.Forbidden, new JsonObject { ["erro"] = "sem_grupo", ["texto"] = "Entre num grupo (ou crie um) para usar o relay." }.ToJsonString()) == "Entre num grupo (ou crie um) para usar o relay.", "403 com texto");
    Exige(RelayConfig.TextoDoErro(HttpStatusCode.Unauthorized, "entre na sua conta do Streemu").Contains("não aceitou sua conta"), "401 sem JSON mantém o texto de antes");
    Exige(RelayConfig.TextoDoErro(HttpStatusCode.BadGateway, "a Cloudflare recusou") == "o servidor do grupo respondeu 502: a Cloudflare recusou", "502 sem JSON mantém o texto de antes");
    Exige(RelayConfig.TextoDoErro(HttpStatusCode.TooManyRequests, "{\"erro\":\"ritmo\"}").StartsWith("o servidor do grupo respondeu 429"), "JSON sem texto mantém o de antes");
    Exige(RelayConfig.TextoDoErro(HttpStatusCode.TooManyRequests, "{\"texto\":\"  \"}").StartsWith("o servidor do grupo respondeu 429"), "texto vazio não vale");
    return Task.CompletedTask;
});

// ---- nome da conta (spec 027)

Caso("nome-vem-do-retirar-e-fica-no-estado", async () =>
{
    var (c, s, f) = Novo();
    f.Rota = (m, p, b) => p switch
    {
        "/conta/login/iniciar" => (200, new JsonObject { ["pedido"] = new string('a', 32) }),
        "/conta/login/retirar" => (200, Sessao("sa1.a.b", Agora() + 3600).Also(j => j["nome"] = "Ana")),
        _ => (404, new JsonObject()),
    };
    await c.IniciarEntradaAsync();
    Exige((await c.ConcluirEntradaAsync("123456", "")).Ok, "concluir");
    Exige(c.Nome == "Ana" && c.NomeConhecido && s.ContaNome == "Ana", "o nome do retirar tem que ir para o estado");
});

Caso("nome-do-renovar-servidor-antigo-nao-muda-nada", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    s.ContaNome = "Ana"; // o que já estava guardado
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (404, new JsonObject()); // sem o campo "nome"
    int avisos = 0; c.NomeAdotadoNaMigracao += _ => avisos++;
    Exige(await c.GarantirAsync() == EstadoSessao.Ok, "renovar");
    Exige(c.Nome == "Ana" && !c.NomeConhecido && avisos == 0, "servidor antigo não manda o campo: o nome guardado fica e nada é 'conhecido'");
});

Caso("nome-do-renovar-adotado-na-migracao-avisa-uma-vez", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    Exige(c.Nome == null && !c.NomeConhecido, "o login sem campo deixa a conta sem nome");
    string? nome = null; int avisos = 0; c.NomeAdotadoNaMigracao += n => { nome = n; avisos++; };
    string? mandado = null;
    c.ApelidoAtual = () => "Fulano";
    f.Rota = (m, p, b) => { if (p == "/conta/renovar") { mandado = b!["apelido"]!.GetValue<string>(); return (200, Sessao("sa1.r.x", Agora() + 3600).Also(j => j["nome"] = "Fulano")); } return (404, new JsonObject()); };
    Exige(await c.GarantirAsync() == EstadoSessao.Ok, "renovar 1");
    Exige(mandado == "Fulano", "conta sem nome manda o apelido salvo (migração)");
    Exige(c.Nome == "Fulano" && c.NomeConhecido && s.ContaNome == "Fulano" && avisos == 1 && nome == "Fulano", "o servidor adotou o apelido: guarda e avisa");
    Exige(await c.GarantirAsync() == EstadoSessao.Ok, "renovar 2");
    Exige(mandado == "", "com nome, o apelido não vai mais (vai vazio)");
    Exige(avisos == 1, "o aviso é uma vez só");
});

Caso("nome-do-renovar-nulo-conta-sem-nome-e-conhecida", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600).Also(j => j["nome"] = null)) : (404, new JsonObject());
    int avisos = 0; c.NomeAdotadoNaMigracao += _ => avisos++;
    Exige(await c.GarantirAsync() == EstadoSessao.Ok, "renovar");
    Exige(c.Nome == null && c.NomeConhecido && avisos == 0, "nome nulo com o campo presente = conta sem nome (a tela pede 'Escolha seu nome')");
});

Caso("nome-trocado-em-outro-aparelho-chega-no-renovar", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    s.ContaNome = "Ana";
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600).Also(j => j["nome"] = "Ana Maria")) : (404, new JsonObject());
    int avisos = 0; c.NomeAdotadoNaMigracao += _ => avisos++;
    await c.GarantirAsync();
    Exige(c.Nome == "Ana Maria" && avisos == 0, "troca de nome feita no celular: guarda, sem o aviso da migração");
});

Caso("mudar-nome-200-guarda-e-vai-com-token", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    int mudou = 0; c.Changed += () => mudou++;
    f.Rota = (m, p, b) => p == "/conta/nome" ? (200, new JsonObject { ["nome"] = "Bia" }) : (404, new JsonObject());
    var r = await c.MudarNomeAsync("  Bia  ");
    Exige(r.Ok && c.Nome == "Bia" && s.ContaNome == "Bia" && c.NomeConhecido && mudou == 1, "200 guarda o nome do servidor e avisa a tela");
    var p = f.Pedidos.Last(x => x.Path == "/conta/nome");
    Exige(p.Cabecalhos["authorization"] == "Bearer sa1.carga.assinatura" && p.Corpo!["nome"]!.GetValue<string>() == "Bia", "vai com o token e o nome aparado");
});

Caso("mudar-nome-400-429-e-vazio-nao-mudam-nada-e-tem-texto", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    s.ContaNome = "Ana";
    f.Rota = (m, p, b) => p == "/conta/nome" ? (400, new JsonObject { ["erro"] = "nome_invalido", ["texto"] = "Esse nome não vale. Use até 24 letras." }) : (404, new JsonObject());
    var r = await c.MudarNomeAsync("x*y");
    Exige(!r.Ok && r.Erro == "nome_invalido" && r.Texto == "Esse nome não vale. Use até 24 letras." && c.Nome == "Ana", "400: motivo do servidor e nome intacto");
    f.Rota = (m, p, b) => p == "/conta/nome" ? (429, new JsonObject { ["erro"] = "muitas_trocas", ["texto"] = "Você já trocou o nome muitas vezes hoje. Tente amanhã." }) : (404, new JsonObject());
    r = await c.MudarNomeAsync("Bia");
    Exige(!r.Ok && r.Erro == "muitas_trocas" && !string.IsNullOrEmpty(r.Texto) && c.Nome == "Ana", "429: motivo do servidor e nome intacto");
    int antes = f.Pedidos.Count;
    r = await c.MudarNomeAsync("   ");
    Exige(!r.Ok && r.Erro == "nome_invalido" && !string.IsNullOrEmpty(r.Texto) && f.Pedidos.Count == antes, "vazio nem vai ao servidor");
});

Caso("mudar-nome-401-renova-e-repete-uma-vez", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    int tentativas = 0;
    f.Rota = (m, p, b) =>
    {
        if (p == "/conta/renovar") return (200, Sessao("sa1.renovado.ok", Agora() + 3600));
        if (p == "/conta/nome") return ++tentativas == 1 ? (401, new JsonObject { ["erro"] = "token_recusado" }) : (200, new JsonObject { ["nome"] = "Bia" });
        return (404, new JsonObject());
    };
    Exige((await c.MudarNomeAsync("Bia")).Ok && tentativas == 2 && c.Nome == "Bia", "o 401 renova o token e tenta uma vez mais");
    Exige(f.Pedidos.Last(x => x.Path == "/conta/nome").Cabecalhos["authorization"] == "Bearer sa1.renovado.ok", "a segunda tentativa usa o token novo");
    // 401 que continua: para na segunda tentativa, com o texto do servidor, e não apaga a conta
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r2.x", Agora() + 3600)) : p == "/conta/nome" ? (401, new JsonObject { ["erro"] = "token_recusado", ["texto"] = "Sua sessão não vale mais. Entre de novo." }) : (404, new JsonObject());
    var r = await c.MudarNomeAsync("Caio");
    Exige(!r.Ok && r.Erro == "token_recusado" && r.Texto == "Sua sessão não vale mais. Entre de novo." && c.Nome == "Bia" && c.TemConta, "401 duas vezes: erro com texto, nome e conta intactos");
});

Caso("mudar-nome-conta-invalida-apaga-e-sem-rede-nao-muda-nada", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    s.ContaNome = "Ana";
    f.Rota = (m, p, b) => (-1, null!);
    var r = await c.MudarNomeAsync("Bia");
    Exige(!r.Ok && r.Erro == "sem_rede" && r.Texto!.Contains("internet") && c.Nome == "Ana" && c.TemConta, "sem rede: texto de sem rede, nome e conta intactos");
    f.Rota = (m, p, b) => p == "/conta/nome" ? (403, new JsonObject { ["erro"] = "conta_invalida" }) : (404, new JsonObject());
    r = await c.MudarNomeAsync("Bia");
    Exige(!r.Ok && r.Erro == "conta_invalida" && r.Texto == Conta.FraseSessaoEncerrada && !c.TemConta && c.Nome == null && s.ContaNome == null, "conta_invalida apaga a conta local e o nome");
});

Caso("sair-apaga-o-nome-e-sem-conta-nao-troca", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    s.ContaNome = "Ana"; s.EscolhaDeNomeMostrada = true;
    f.Rota = (m, p, b) => (200, new JsonObject { ["ok"] = true });
    await c.SairAsync();
    Exige(c.Nome == null && !c.NomeConhecido && !s.EscolhaDeNomeMostrada, "sair zera o nome");
    int antes = f.Pedidos.Count;
    var r = await c.MudarNomeAsync("Bia");
    Exige(!r.Ok && f.Pedidos.Count == antes, "sem conta não chama o servidor");
});

Caso("nome-da-sala-so-vale-com-conta-ja-com-nome-e-depois-da-troca-recente", async () =>
{
    var hora = DateTimeOffset.UtcNow;
    var (c, s, f) = Novo(() => hora);
    f.Rota = (m, p, b) => p == "/conta/login/iniciar" ? (200, new JsonObject { ["pedido"] = new string('a', 32) }) : p == "/conta/login/retirar" ? (200, Sessao("sa1.a.b", Agora() + 3600)) : (404, new JsonObject());
    await c.IniciarEntradaAsync(); await c.ConcluirEntradaAsync("123456", "");
    Exige(!c.AdotarNomeDaSala("Qualquer") && c.Nome == null, "conta sem nome: a sala não dá nome (é o apelido do ola)");
    s.ContaNome = "Ana"; hora += TimeSpan.FromMinutes(1);
    int mudou = 0; c.Changed += () => mudou++;
    Exige(c.AdotarNomeDaSala("Ana Maria") && c.Nome == "Ana Maria" && mudou == 1, "conta com nome: a sala difundiu outro nome (troca em outro aparelho)");
    hora += TimeSpan.FromSeconds(20);
    Exige(!c.AdotarNomeDaSala("Ana Maria") && !c.AdotarNomeDaSala("  ") && mudou == 1, "igual ou vazio não muda");
    f.Rota = (m, p, b) => p == "/conta/nome" ? (200, new JsonObject { ["nome"] = "Bia" }) : (404, new JsonObject());
    await c.MudarNomeAsync("Bia");
    Exige(!c.AdotarNomeDaSala("Ana Maria") && c.Nome == "Bia", "logo depois de uma troca minha, a sala ainda pode difundir o nome antigo: não vale");
    hora += TimeSpan.FromSeconds(20);
    Exige(c.AdotarNomeDaSala("Caio") && c.Nome == "Caio", "passado o tempo, vale");
});

// ---------------------------------------------------------------- insígnia e cor do nome (spec 042, 4.3)

Caso("visual-ler-200-traz-itens-e-escolha-com-o-token", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/insignia" && m == "GET"
        ? (200, new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("mumu-convencida", "lilas", "rosa-degrade"), ["insignia"] = "mumu-convencida", ["cor"] = "rosa-degrade", ["esconder"] = true })
        : (404, new JsonObject());
    var r = await c.ObterVisualAsync();
    Exige(r.Ok && r.Falha == FalhaDoVisual.Nenhuma && r.Itens!.SequenceEqual(["mumu-convencida", "lilas", "rosa-degrade"]) && r.Insignia == "mumu-convencida" && r.Cor == "rosa-degrade" && r.Esconder, "200: itens, insígnia, cor e esconder");
    Exige(f.Pedidos.Last().Cabecalhos["authorization"] == "Bearer sa1.carga.assinatura", "vai com o token da conta");
    f.Rota = (m, p, b) => (200, new JsonObject { ["ok"] = true, ["itens"] = new JsonArray(), ["insignia"] = null, ["cor"] = null });
    r = await c.ObterVisualAsync();
    Exige(r.Ok && r.Itens!.Count == 0 && r.Insignia == null && r.Cor == null && !r.Esconder, "conta sem nada: lista vazia, campos nulos e esconder falso");
    f.Rota = (m, p, b) => (200, new JsonObject { ["ok"] = true });
    Exige((await c.ObterVisualAsync()).Falha == FalhaDoVisual.Outra, "200 sem a lista de itens não é uma leitura boa");
});

Caso("visual-escolher-post-leva-o-corpo-e-devolve-o-que-o-servidor-guardou", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/insignia" && m == "POST" ? (200, new JsonObject { ["ok"] = true, ["insignia"] = "mumu-convencida", ["cor"] = null, ["esconder"] = false }) : (404, new JsonObject());
    var r = await c.EscolherVisualAsync(new JsonObject { ["insignia"] = "mumu-convencida", ["esconder"] = false });
    Exige(r.Ok && r.Itens == null && r.Insignia == "mumu-convencida" && r.Cor == null && !r.Esconder, "200: o que o servidor guardou, sem lista de itens");
    var p = f.Pedidos.Last();
    Exige(p.Metodo == "POST" && p.Corpo!["insignia"]!.GetValue<string>() == "mumu-convencida" && !p.Corpo["esconder"]!.GetValue<bool>(), "o corpo vai como veio");
});

Caso("atelie-le-manda-a-acao-e-repassa-a-frase-do-servidor", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    var atelie = new JsonObject { ["retalhos"] = 20, ["catalogo"] = new JsonArray(), ["novos"] = new JsonArray(), ["cartas"] = new JsonObject(), ["nome"] = new JsonObject() };
    f.Rota = (m, p, b) => p == "/conta/insignia" ? (200, new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("a-b"), ["atelie"] = atelie.DeepClone() }) : (404, new JsonObject());
    Exige((await c.ObterVisualAsync()).Atelie is { Retalhos: 20 }, "o GET traz o Ateliê");
    f.Rota = (m, p, b) => (200, new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("a-b") });
    Exige((await c.ObterVisualAsync()).Atelie == null, "relay antigo: sem a chave");
    f.Rota = (m, p, b) => m == "POST" && p == "/conta/atelie" ? (200, new JsonObject { ["ok"] = true, ["atelie"] = atelie.DeepClone() }) : (404, new JsonObject());
    var r = await c.FazerNoAtelieAsync(new JsonObject { ["acao"] = "costurar", ["item"] = "capa-vitral" });
    Exige(r.Ok && r.Atelie is { Retalhos: 20 } && f.Pedidos.Last().Corpo!["item"]!.GetValue<string>() == "capa-vitral", "manda o corpo e lê o Ateliê de volta");
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (409, new JsonObject { ["erro"] = "sem_saldo", ["texto"] = "Faltam 20 retalhos." });
    r = await c.FazerNoAtelieAsync(new JsonObject { ["acao"] = "costurar", ["item"] = "capa-vitral" });
    Exige(!r.Ok && r.Texto == "Faltam 20 retalhos.", "a frase pronta do servidor: " + r.Texto);
    r = await c.FazerNoAtelieAsync(new JsonObject { ["acao"] = "reforcar", ["insignia"] = "mumu-pipoca", ["passo"] = 4 });
    Exige(f.Pedidos.Last().Corpo!["passo"]!.GetValue<int>() == 4, "o passo do reforço vai no corpo");
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (404, new JsonObject());
    Exige((await c.FazerNoAtelieAsync(new JsonObject { ["acao"] = "vistos" })).Falha == FalhaDoVisual.SemRota, "404 sem frase: relay antigo");
});

Caso("fichario-visual-post-leva-tipo-cor-e-nome-e-le-o-que-o-servidor-guardou", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/fichario-visual" && m == "POST" ? (200, new JsonObject { ["ok"] = true, ["visual"] = new JsonObject { ["tipo"] = "tecido", ["cor"] = "cor-do-futuro", ["nome"] = "Meus tesouros" } }) : (404, new JsonObject());
    var r = await c.DefinirFicharioVisualAsync(new VisualDoFichario("tecido", "menta", "Meus tesouros"));
    var p = f.Pedidos.Last();
    Exige(r.Ok && r.Itens == null && r.FicharioVisual == new VisualDoFichario("tecido", null, "Meus tesouros"), "o que o servidor guardou, sem o id que o app não conhece");
    Exige(p.Metodo == "POST" && p.Path == "/conta/fichario-visual" && p.Corpo!["tipo"]!.GetValue<string>() == "tecido" && p.Corpo["cor"]!.GetValue<string>() == "menta" && p.Corpo["nome"]!.GetValue<string>() == "Meus tesouros", "o corpo é { tipo, cor, nome }");
    await c.DefinirFicharioVisualAsync(null);
    var limpo = f.Pedidos.Last();
    Exige(limpo.Corpo!["tipo"] == null && limpo.Corpo["cor"] == null && limpo.Corpo["nome"] == null && limpo.Corpo.ContainsKey("tipo"), "limpar manda os três nulos");
    f.Rota = (m, p2, b) => (200, new JsonObject { ["ok"] = true, ["visual"] = new JsonObject() });
    Exige((await c.DefinirFicharioVisualAsync(new VisualDoFichario())).FicharioVisual == null, "{} = tudo no padrão (nulo)");
    f.Rota = (m, p2, b) => p2 == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (404, new JsonObject());
    Exige((await c.DefinirFicharioVisualAsync(new VisualDoFichario("couro"))).Falha == FalhaDoVisual.SemRota, "404: relay antigo, sem a rota");
    f.Rota = (m, p2, b) => p2 == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (400, new JsonObject { ["erro"] = "fichario_nome_invalido" });
    Exige(!(await c.DefinirFicharioVisualAsync(new VisualDoFichario(null, null, "x"))).Ok, "400: o relay recusou");
    // a leitura própria e o fichário alheio trazem o campo; sem ele (relay antigo) é nulo
    f.Rota = (m, p2, b) => (200, new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("mumu-shiny"), ["visual"] = new JsonObject { ["cor"] = "noite" } });
    Exige((await c.ObterVisualAsync()).FicharioVisual == new VisualDoFichario(null, "noite", null), "GET /conta/insignia traz o visual");
    f.Rota = (m, p2, b) => (200, new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("mumu-shiny") });
    Exige((await c.ObterVisualAsync()).FicharioVisual == null, "relay sem o campo: nulo");
    f.Rota = (m, p2, b) => (200, new JsonObject { ["ok"] = true, ["insignias"] = new JsonArray("a-b"), ["visual"] = new JsonObject { ["tipo"] = "fosco", ["nome"] = "Do Teo" } });
    Exige((await c.ObterFicharioAsync("c-bbbbbbbbbbbb")).Visual == new VisualDoFichario("fosco", null, "Do Teo"), "GET /conta/<id>/fichario traz o visual");
    // as regras do nome (as do relay)
    Exige(VisualDoFichario.NomeValido("  a   b ", out var n) && n == "a b" && VisualDoFichario.NomeValido("   ", out n) && n == null && VisualDoFichario.NomeValido(null, out n) && n == null, "espaços colapsados; só espaços = sem nome");
    Exige(!VisualDoFichario.NomeValido(new string('x', 25), out _) && VisualDoFichario.NomeValido(new string('x', 24), out _) && !VisualDoFichario.NomeValido("a\nb", out _) && !VisualDoFichario.NomeValido("a\u2028b", out _) && !VisualDoFichario.NomeValido("\u00a0", out _), "24 cabem; controle, separador de linha e só NBSP recusados");
    Exige(VisualDoFichario.NomeValido(string.Concat(Enumerable.Repeat("\U0001F338", 24)), out _) && !VisualDoFichario.NomeValido(string.Concat(Enumerable.Repeat("\U0001F338", 25)), out _), "conta por caractere (emoji de 2 chars conta 1)");
});

Caso("fichario-visual-post-leva-bolso-pingente-e-fonte-sempre-nulo-e-voltar-ao-padrao", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => (200, new JsonObject { ["ok"] = true, ["visual"] = new JsonObject() });
    var chaves = new[] { "bolso", "pingente", "fonte" };
    await c.DefinirFicharioVisualAsync(new VisualDoFichario("tecido"));
    var corpo = f.Pedidos.Last().Corpo!;
    Exige(chaves.All(k => corpo.ContainsKey(k) && corpo[k] == null), "não escolhidos vão nulos, nunca ausentes (ausente = o relay mantém o antigo)");
    await c.DefinirFicharioVisualAsync(null);
    corpo = f.Pedidos.Last().Corpo!;
    Exige(chaves.All(k => corpo.ContainsKey(k) && corpo[k] == null), "limpar manda os três nulos");
    await c.DefinirFicharioVisualAsync(new VisualDoFichario("tecido", null, null, "neon", "lua", "conto"));
    corpo = f.Pedidos.Last().Corpo!;
    Exige(corpo["bolso"]!.GetValue<string>() == "neon" && corpo["pingente"]!.GetValue<string>() == "lua" && corpo["fonte"]!.GetValue<string>() == "conto", "escolhidos vão com o valor");
});

Caso("destaque-post-leva-a-lista-e-le-o-que-o-servidor-guardou", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/destaque" && m == "POST" ? (200, new JsonObject { ["ok"] = true, ["destaque"] = new JsonArray("mumu-shiny", "mumu-convencida", "Ruim Id", "mumu-shiny") }) : (404, new JsonObject());
    var r = await c.DefinirDestaqueAsync(["mumu-shiny", "mumu-convencida"]);
    var p = f.Pedidos.Last();
    Exige(r.Ok && r.Itens == null && r.Destaque!.SequenceEqual(["mumu-shiny", "mumu-convencida"]), "o que o servidor guardou, sem repetir nem id torto");
    Exige(p.Metodo == "POST" && p.Path == "/conta/destaque" && p.Corpo!["insignias"]!.AsArray().Select(x => x!.GetValue<string>()).SequenceEqual(["mumu-shiny", "mumu-convencida"]), "o corpo é { insignias: [...] } na ordem");
    f.Rota = (m, p2, b) => (200, new JsonObject { ["ok"] = true, ["destaque"] = new JsonArray() });
    Exige((await c.DefinirDestaqueAsync([])).Destaque == null, "lista vazia = sem escolha (nulo)");
    f.Rota = (m, p2, b) => p2 == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (403, new JsonObject { ["erro"] = "item_indisponivel" });
    Exige((await c.DefinirDestaqueAsync(["mumu-shiny"])).Falha == FalhaDoVisual.ItemIndisponivel, "403: a insígnia não é da conta");
    f.Rota = (m, p2, b) => p2 == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (404, new JsonObject());
    Exige((await c.DefinirDestaqueAsync(["mumu-shiny"])).Falha == FalhaDoVisual.SemRota, "404: relay antigo, sem a rota");
    // a leitura própria e o fichário alheio trazem o campo; sem ele (relay antigo) é nulo
    f.Rota = (m, p2, b) => (200, new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("mumu-shiny"), ["destaque"] = new JsonArray("mumu-shiny") });
    Exige((await c.ObterVisualAsync()).Destaque!.Count == 1, "GET /conta/insignia traz o destaque");
    f.Rota = (m, p2, b) => (200, new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("mumu-shiny") });
    Exige((await c.ObterVisualAsync()).Destaque == null, "relay sem o campo: nulo");
    f.Rota = (m, p2, b) => (200, new JsonObject { ["ok"] = true, ["insignias"] = new JsonArray("a-b", "c-d"), ["destaque"] = new JsonArray("c-d", 7, "a-b") });
    var fich = await c.ObterFicharioAsync("c-abcdefghijkl");
    Exige(fich.Ok && fich.Destaque!.SequenceEqual(["c-d", "a-b"]), "o fichário do amigo traz o destaque na ordem dele, ignorando o que não é id");
    Exige(Conta.DestaqueDoJson(new JsonArray("a", "b", "c", "d")) is { Count: 3 }, "o teto são 3");
});

Caso("fichario-ordem-le-os-tres-estados-e-ignora-tipo-torto", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    async Task<ResultadoVisual> Ler(Action<JsonObject> mexer)
    {
        f.Rota = (m, p, b) => (200, new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("mumu-shiny") }.Also(mexer));
        return await c.ObterVisualAsync();
    }
    var r = await Ler(_ => { });
    Exige(r.Ok && !r.OrdemNaConta && r.Ordem == null, "sem a chave (relay antigo ou conta não liberada)");
    r = await Ler(j => j["ordem"] = null);
    Exige(r.OrdemNaConta && r.Ordem == null, "null: a conta nunca guardou");
    r = await Ler(j => j["ordem"] = new JsonArray());
    Exige(r.OrdemNaConta && r.Ordem is { Count: 0 }, "lista vazia é uma ordem");
    r = await Ler(j => j["ordem"] = new JsonArray("c-d", 7, "Ruim Id", "a-b", "c-d", null));
    Exige(r.OrdemNaConta && r.Ordem!.SequenceEqual(["c-d", "a-b"]), "só ids de insígnia, sem repetir, na ordem");
    r = await Ler(j => j["ordem"] = new JsonArray(Enumerable.Range(0, 600).Select(i => (JsonNode?)JsonValue.Create("i-" + i)).ToArray()));
    Exige(r.Ordem!.Count == 500, "o teto são 500");
    foreach (JsonNode torto in new JsonNode[] { JsonValue.Create("a-b"), JsonValue.Create(3), JsonValue.Create(true), new JsonObject() })
    {
        r = await Ler(j => j["ordem"] = torto.DeepClone());
        Exige(r.Ok && !r.OrdemNaConta && r.Ordem == null, "outro tipo conta como ausente: " + torto.ToJsonString());
    }
});

Caso("fichario-ordem-post-leva-a-lista-e-cada-erro-tem-o-seu-motivo", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/fichario-ordem" && m == "POST" ? (200, new JsonObject { ["ok"] = true, ["ordem"] = new JsonArray("b-b", "a-a") }) : (404, new JsonObject());
    var r = await c.DefinirFicharioOrdemAsync(["b-b", "a-a"]);
    var p = f.Pedidos.Last();
    Exige(r.Ok && r.OrdemNaConta && r.Ordem!.SequenceEqual(["b-b", "a-a"]), "200: o que o servidor guardou");
    Exige(p.Metodo == "POST" && p.Path == "/conta/fichario-ordem" && p.Corpo!.ToJsonString() == "{\"ordem\":[\"b-b\",\"a-a\"]}" && p.Cabecalhos["authorization"].StartsWith("Bearer "), "corpo, caminho e token: " + p.Corpo?.ToJsonString());
    await c.DefinirFicharioOrdemAsync([]);
    Exige(f.Pedidos.Last().Corpo!.ToJsonString() == "{\"ordem\":[]}", "lista vazia limpa");
    foreach (var (status, falha) in new[] { (403, FalhaDoVisual.ItemIndisponivel), (404, FalhaDoVisual.SemRota), (400, FalhaDoVisual.Outra), (429, FalhaDoVisual.Outra) })
    {
        f.Rota = (m, p2, b) => p2 == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (status, new JsonObject { ["erro"] = "x" });
        Exige((await c.DefinirFicharioOrdemAsync(["a-a"])).Falha == falha, $"{status}: {falha}");
    }
});

Caso("visual-erros-cada-motivo-tem-o-seu", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (403, new JsonObject { ["erro"] = "item_indisponivel" });
    var r = await c.EscolherVisualAsync(new JsonObject { ["cor"] = "rosa-degrade" });
    Exige(!r.Ok && r.Falha == FalhaDoVisual.ItemIndisponivel && !string.IsNullOrEmpty(r.Texto), "403: item indisponível");
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (404, new JsonObject { ["erro"] = "nao_encontrado" });
    Exige((await c.ObterVisualAsync()).Falha == FalhaDoVisual.SemRota && (await c.EscolherVisualAsync(new JsonObject { ["cor"] = null })).Falha == FalhaDoVisual.SemRota, "404 na leitura e na escolha: servidor sem a rota");
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (400, new JsonObject { ["erro"] = "requisicao_invalida" });
    Exige((await c.EscolherVisualAsync(new JsonObject())).Falha == FalhaDoVisual.Outra, "400: outro");
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (500, null!);
    Exige((await c.ObterVisualAsync()).Falha == FalhaDoVisual.Outra, "500 sem corpo: outro");
    f.Rota = (m, p, b) => (-1, null!);
    r = await c.ObterVisualAsync();
    Exige(r.Falha == FalhaDoVisual.SemRede && c.TemConta, "sem rede: nada se apaga");
});

Caso("visual-401-renova-uma-vez-e-continua-401-e-sessao-sem-apagar-a-conta", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    int tentativas = 0;
    f.Rota = (m, p, b) =>
    {
        if (p == "/conta/renovar") return (200, Sessao("sa1.renovado.ok", Agora() + 3600));
        if (p == "/conta/insignia") return ++tentativas == 1 ? (401, new JsonObject { ["erro"] = "token_recusado" }) : (200, new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("lilas") });
        return (404, new JsonObject());
    };
    var r = await c.ObterVisualAsync();
    Exige(r.Ok && tentativas == 2 && f.Pedidos.Last(x => x.Path == "/conta/insignia").Cabecalhos["authorization"] == "Bearer sa1.renovado.ok", "o 401 renova o token e repete uma vez");
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r2.x", Agora() + 3600)) : (401, new JsonObject { ["erro"] = "token_recusado" });
    r = await c.ObterVisualAsync();
    Exige(r.Falha == FalhaDoVisual.Sessao && c.TemConta, "401 que continua: sessão, e a conta fica");
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r3.x", Agora() + 3600)) : (401, new JsonObject { ["erro"] = "conta_invalida" });
    r = await c.EscolherVisualAsync(new JsonObject { ["esconder"] = true });
    Exige(r.Falha == FalhaDoVisual.Sessao && r.Texto == Conta.FraseSessaoEncerrada && !c.TemConta, "conta_invalida apaga a conta local, como na troca de nome");
});

Caso("visual-sem-conta-nao-chama-o-servidor", async () =>
{
    var (c, _, f) = Novo();
    var r = await c.ObterVisualAsync();
    Exige(r.Falha == FalhaDoVisual.Sessao && f.Pedidos.Count == 0, "sem conta: sessão, sem pedido");
});

Caso("visual-insignias07-campo-presente-ausente-ou-falso", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    JsonObject Resposta(JsonNode? chave, bool incluir)
    {
        var o = new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("lilas"), ["insignia"] = null, ["cor"] = null, ["esconder"] = false };
        if (incluir) o["insignias07"] = chave;
        return o;
    }
    f.Rota = (m, p, b) => (200, Resposta(JsonValue.Create(true), true));
    var r = await c.ObterVisualAsync();
    Exige(r.Ok && r.Insignias07, "insignias07: true liga");
    f.Rota = (m, p, b) => (200, Resposta(null, false));
    r = await c.ObterVisualAsync();
    Exige(r.Ok && !r.Insignias07, "campo ausente (servidor antigo ou conta fora da lista): desligado");
    f.Rota = (m, p, b) => (200, Resposta(JsonValue.Create(false), true));
    Exige(!(await c.ObterVisualAsync()).Insignias07, "false: desligado");
    f.Rota = (m, p, b) => (200, Resposta(JsonValue.Create("true"), true));
    Exige(!(await c.ObterVisualAsync()).Insignias07, "texto no lugar do booleano não liga");
    f.Rota = (m, p, b) => (200, Resposta(null, true));
    Exige(!(await c.ObterVisualAsync()).Insignias07, "nulo: desligado");
    f.Rota = (m, p, b) => (404, new JsonObject());
    Exige(!(await c.ObterVisualAsync()).Insignias07, "erro: desligado");
    var estado = new EstadoDoVisual(["lilas"], null, null, false);
    Exige(!estado.Insignias07 && (estado with { Insignias07 = true }).Insignias07, "EstadoDoVisual leva o campo, falso por padrão");
});

Caso("visual-interface-web-campo-presente-ausente-ou-falso", async () =>
{
    // a chave por conta da interface web (spec 048, F2) vem na mesma resposta do insignias07 e se lê igual: só `true` liga; o servidor só passa a mandar o campo na F5
    var (c, _, f, _, _, _) = await Entrar();
    JsonObject Resposta(JsonNode? chave, bool incluir)
    {
        var o = new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("lilas"), ["insignia"] = null, ["cor"] = null, ["esconder"] = false, ["insignias07"] = true };
        if (incluir) o["interfaceWeb"] = chave;
        return o;
    }
    f.Rota = (m, p, b) => (200, Resposta(JsonValue.Create(true), true));
    var r = await c.ObterVisualAsync();
    Exige(r.Ok && r.InterfaceWeb && r.Insignias07, "interfaceWeb: true liga, sem mexer no insignias07");
    f.Rota = (m, p, b) => (200, Resposta(null, false));
    r = await c.ObterVisualAsync();
    Exige(r.Ok && !r.InterfaceWeb && r.Insignias07, "campo ausente (servidor de hoje): desligado");
    f.Rota = (m, p, b) => (200, Resposta(JsonValue.Create(false), true));
    Exige(!(await c.ObterVisualAsync()).InterfaceWeb, "false: desligado");
    f.Rota = (m, p, b) => (200, Resposta(JsonValue.Create("true"), true));
    Exige(!(await c.ObterVisualAsync()).InterfaceWeb, "texto no lugar do booleano não liga");
    f.Rota = (m, p, b) => (200, Resposta(JsonValue.Create(1), true));
    Exige(!(await c.ObterVisualAsync()).InterfaceWeb, "número no lugar do booleano não liga");
    f.Rota = (m, p, b) => (200, Resposta(null, true));
    Exige(!(await c.ObterVisualAsync()).InterfaceWeb, "nulo: desligado");
    f.Rota = (m, p, b) => (404, new JsonObject());
    Exige(!(await c.ObterVisualAsync()).InterfaceWeb, "erro: desligado");
});

Caso("visual-interface-nova-campo-presente-ausente-ou-torto", async () =>
{
    // spec 053, 4.2: interfaceNova {convite, aceita}; ausente (relay antigo, ou conta sem convite e sem escolha) = os dois falsos; só `true` booleano vale em cada campo
    var (c, _, f, _, _, _) = await Entrar();
    JsonObject Resposta(JsonNode? interfaceNova, bool incluir)
    {
        var o = new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("lilas"), ["insignia"] = null, ["cor"] = null, ["esconder"] = false };
        if (incluir) o["interfaceNova"] = interfaceNova;
        return o;
    }
    f.Rota = (m, p, b) => (200, Resposta(new JsonObject { ["convite"] = true, ["aceita"] = false }, true));
    var r = await c.ObterVisualAsync();
    Exige(r.Ok && r.InterfaceNova == new InterfaceNovaDaConta(true, false), "convite sem escolha");
    f.Rota = (m, p, b) => (200, Resposta(new JsonObject { ["convite"] = false, ["aceita"] = true }, true));
    Exige((await c.ObterVisualAsync()).InterfaceNova == new InterfaceNovaDaConta(false, true), "aceita");
    f.Rota = (m, p, b) => (200, Resposta(new JsonObject { ["convite"] = false, ["aceita"] = false, ["escolheu"] = true }, true));
    Exige((await c.ObterVisualAsync()).InterfaceNova == new InterfaceNovaDaConta(false, false, true), "recusou: escolheu, para a opção de religar");
    f.Rota = (m, p, b) => (200, Resposta(null, false));
    r = await c.ObterVisualAsync();
    Exige(r.Ok && r.InterfaceNova == default && !r.InterfaceNova.Convite && !r.InterfaceNova.Aceita, "campo ausente: os dois falsos");
    f.Rota = (m, p, b) => (200, Resposta(JsonValue.Create(true), true));
    Exige((await c.ObterVisualAsync()).InterfaceNova == default, "valor que não é objeto: os dois falsos");
    f.Rota = (m, p, b) => (200, Resposta(new JsonObject { ["convite"] = "true", ["aceita"] = 1 }, true));
    Exige((await c.ObterVisualAsync()).InterfaceNova == default, "texto e número no lugar do booleano não ligam");
    f.Rota = (m, p, b) => (200, Resposta(new JsonObject { ["aceita"] = true }, true));
    Exige((await c.ObterVisualAsync()).InterfaceNova == new InterfaceNovaDaConta(false, true), "um campo só: o outro é falso");
    f.Rota = (m, p, b) => (404, new JsonObject());
    Exige((await c.ObterVisualAsync()).InterfaceNova == default, "erro: os dois falsos");
});

Caso("interface-nova-post-leva-nova-e-le-o-que-o-servidor-guardou", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/interface" && m == "POST" ? (200, new JsonObject { ["ok"] = true, ["interfaceNova"] = new JsonObject { ["convite"] = false, ["aceita"] = b!["nova"]!.GetValue<bool>() } }) : (404, new JsonObject());
    var r = await c.DefinirInterfaceNovaAsync(true);
    var p = f.Pedidos.Last();
    Exige(r.Ok && r.Itens == null && r.InterfaceNova == new InterfaceNovaDaConta(false, true), "aceitar: o que o servidor guardou");
    Exige(p.Metodo == "POST" && p.Path == "/conta/interface" && p.Corpo!["nova"]!.GetValue<bool>() && p.Corpo.Count == 1, "o corpo é só { nova: true }");
    r = await c.DefinirInterfaceNovaAsync(false);
    Exige(r.Ok && r.InterfaceNova == new InterfaceNovaDaConta(false, false) && !f.Pedidos.Last().Corpo!["nova"]!.GetValue<bool>(), "recusar (ou 'Agora não') manda false");
    Exige(f.Pedidos.Last().Corpo!.Count == 1, "desligar em Configurações não leva convite");
    await c.DefinirInterfaceNovaAsync(false, peloConvite: true);
    Exige(f.Pedidos.Last().Corpo!.ToJsonString() == "{\"nova\":false,\"convite\":true}", "a recusa do cartão diz que veio dele: " + f.Pedidos.Last().Corpo!.ToJsonString());
    await c.DefinirInterfaceNovaAsync(true, peloConvite: true);
    Exige(f.Pedidos.Last().Corpo!.Count == 1, "aceitar pelo cartão segue { nova: true }");
    // erros em português, com o motivo e o que fazer; nunca token
    f.Rota = (m, p2, b) => p2 == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (404, new JsonObject { ["erro"] = "nao_encontrado" });
    r = await c.DefinirInterfaceNovaAsync(true);
    Exige(!r.Ok && r.Falha == FalhaDoVisual.SemRota && r.Texto!.Contains("não está convidada") && r.InterfaceNova == default, "404: conta sem convite");
    f.Rota = (m, p2, b) => p2 == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (400, new JsonObject { ["erro"] = "requisicao_invalida" });
    r = await c.DefinirInterfaceNovaAsync(true);
    Exige(!r.Ok && r.Falha == FalhaDoVisual.Outra && r.Texto!.Contains("Tente de novo"), "400: tente de novo");
    f.Rota = (m, p2, b) => p2 == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (500, new JsonObject());
    r = await c.DefinirInterfaceNovaAsync(false);
    Exige(!r.Ok && r.Falha == FalhaDoVisual.Outra && r.Texto != null && !r.Texto.Contains("sa1."), "500: falha com texto, sem token");
});

Caso("visual-progresso-de-nivel-so-com-xp_conta-valido", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    JsonObject Resposta(Action<JsonObject> muda)
    {
        var o = new JsonObject { ["ok"] = true, ["itens"] = new JsonArray("lilas"), ["insignia"] = null, ["cor"] = null, ["esconder"] = false, ["nivel_conta"] = 5, ["fracao_conta"] = 0.12, ["xp_conta"] = new JsonObject { ["atual"] = 5, ["proximo"] = 40, ["total"] = 130 } };
        muda(o);
        return o;
    }
    f.Rota = (m, p, b) => (200, Resposta(_ => { }));
    var r = await c.ObterVisualAsync();
    Exige(r.Ok && r.Progresso == new ProgressoDeNivel(5, 5, 40, 130), "xp_conta e nivel_conta viram o progresso");
    Exige(r.Progresso!.Texto == "Nível 5 · 5/40 XP" && r.Progresso.Faltam == 35 && Math.Abs(r.Progresso.Fracao - 0.125) < 1e-9, "texto curto, quanto falta e a fração");
    f.Rota = (m, p, b) => (200, Resposta(o => o.Remove("xp_conta")));
    Exige((await c.ObterVisualAsync()).Progresso == null, "sem xp_conta (servidor antigo ou conta sem a chave): sem progresso, e a leitura segue boa");
    f.Rota = (m, p, b) => (200, Resposta(o => o.Remove("nivel_conta")));
    Exige((await c.ObterVisualAsync()).Progresso == null, "xp_conta sem nivel_conta na resposta: sem progresso (o nível vem só de lá)");
    f.Rota = (m, p, b) => (200, Resposta(o => { o["nivel_conta"] = 9; }));
    Exige((await c.ObterVisualAsync()).Progresso?.Nivel == 9, "o nível é o nivel_conta da mesma resposta");
    f.Rota = (m, p, b) => (200, Resposta(o => o["xp_conta"] = new JsonObject { ["atual"] = "5", ["proximo"] = 40, ["total"] = 130 }));
    Exige((await c.ObterVisualAsync()).Progresso == null, "número como texto: sem progresso");
    f.Rota = (m, p, b) => (200, Resposta(o => o["xp_conta"] = new JsonObject { ["atual"] = 5, ["proximo"] = 0, ["total"] = 130 }));
    Exige((await c.ObterVisualAsync()).Progresso == null, "custo zero: sem progresso (nada de dividir por zero)");
    f.Rota = (m, p, b) => (200, Resposta(o => o["xp_conta"] = new JsonObject { ["atual"] = -1, ["proximo"] = 40, ["total"] = 130 }));
    Exige((await c.ObterVisualAsync()).Progresso == null, "XP negativo: sem progresso");
    f.Rota = (m, p, b) => (200, Resposta(o => o["xp_conta"] = new JsonObject { ["atual"] = 40, ["proximo"] = 40, ["total"] = 130 }));
    var cortado = (await c.ObterVisualAsync()).Progresso;
    Exige(cortado != null && cortado.Atual == 39 && cortado.Fracao < 1 && cortado.Faltam == 1, "atual no custo: corta para antes do fim (a barra só fecha quando o nível sobe)");
    f.Rota = (m, p, b) => (200, Resposta(o => o["xp_conta"] = "texto"));
    Exige((await c.ObterVisualAsync()).Progresso == null, "xp_conta que não é objeto: sem progresso");
    // a escolha (POST) devolve só o que o servidor guardou: nunca o XP
    f.Rota = (m, p, b) => (200, Resposta(_ => { }));
    var e = await c.EscolherVisualAsync(new JsonObject { ["cor"] = "lilas" });
    Exige(e.Ok && e.Progresso == null, "o POST não lê o xp_conta");
});

Caso("visual-curva-da-vitrine-bate-com-a-do-relay", () =>
{
    // os valores de relay/teste-uso.mjs (spec 044, 4.4): 24, 32, 40 ... 136, 144, 144...; 1344 min no nível 16; 1 XP = 1 minuto
    Exige(ProgressoDeNivel.CustoDoNivel(1) == 24 && ProgressoDeNivel.CustoDoNivel(2) == 32 && ProgressoDeNivel.CustoDoNivel(10) == 96 && ProgressoDeNivel.CustoDoNivel(16) == 144 && ProgressoDeNivel.CustoDoNivel(40) == 144, "custo por nível");
    Exige(ProgressoDeNivel.MinutosDoNivel(0) == 0 && ProgressoDeNivel.MinutosDoNivel(1) == 24 && ProgressoDeNivel.MinutosDoNivel(5) == 200 && ProgressoDeNivel.MinutosDoNivel(10) == 600 && ProgressoDeNivel.MinutosDoNivel(16) == 1344 && ProgressoDeNivel.MinutosDoNivel(19) == 1776, "minutos acumulados");
    Exige(ProgressoDeNivel.DeTeste(5, 5) == new ProgressoDeNivel(5, 5, 64, 205), "205 min = nível 5 com 5 de 64 (a mesma curva do relay)");
    Exige(ProgressoDeNivel.DeTeste(7, 9999).Atual == ProgressoDeNivel.DeTeste(7, 0).Proximo - 1, "XP acima do custo é cortado");
    return Task.CompletedTask;
});

Caso("insignias07-ponto-unico-liga-desliga-e-avisa-so-quando-muda", async () =>
{
    await Task.Yield();
    int avisos = 0;
    void Ouvir() => avisos++;
    Insignias07.Mudou += Ouvir;
    try
    {
        Insignias07.Zerar();
        avisos = 0;
        bool forcado = Insignias07.Ligado; // STREEMU_TEST_INSIGNIAS07=1 no ambiente liga sem o servidor: então o resto do caso não se aplica
        if (forcado) return;
        Insignias07.DefinirDoServidor(true);
        Exige(Insignias07.Ligado && avisos == 1, "o servidor liberou: liga e avisa uma vez");
        Insignias07.DefinirDoServidor(true);
        Exige(Insignias07.Ligado && avisos == 1, "mesmo valor de novo não avisa");
        Insignias07.Zerar();
        Exige(!Insignias07.Ligado && avisos == 2, "trocou de conta ou saiu: desliga e avisa");
        Insignias07.Zerar();
        Exige(avisos == 2, "zerar de novo não avisa");
    }
    finally { Insignias07.Zerar(); Insignias07.Mudou -= Ouvir; }
});

// ---------------------------------------------------------------- ids do aparelho (spec 029, seção 8.2)

static bool Hex16(string? v) => v is { Length: 16 } && v.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
static string Sha16(string texto) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(texto)))[..16].ToLowerInvariant();
const string PcDeTeste = "0123456789abcdef", HwDeTeste = "fedcba9876543210";

Caso("ids-da-telemetria-nao-mudaram-com-o-refator", () =>
{
    // valores de referência calculados aqui, com a fórmula antiga (spec 009): se o Ids.cs mudar o resultado, o servidor deixa de ligar os relatórios antigos
    Exige(Streemu.Telemetria.Ids.HashPc(("3f2a9c1e-aaaa-bbbb-cccc-0123456789ab", true)) == Sha16("streemu-pc:3f2a9c1e-aaaa-bbbb-cccc-0123456789ab"), "Ids.Pc com MachineGuid");
    Exige(Streemu.Telemetria.Ids.HashPc(("abcdefabcdefabcd", false)) == "abcdefabcdefabcd", "Ids.Pc do fallback aleatório é o próprio valor salvo, sem novo hash");
    var partes = new[] { "Win32_ComputerSystemProduct=UUID-DE-TESTE-1234", "Win32_BaseBoard=SERIAL-DA-PLACA", "Win32_BIOS=SERIAL-DA-BIOS" };
    Exige(Streemu.Telemetria.Ids.HashHw(partes) == Sha16("streemu-hw:" + string.Join("|", partes)), "Ids.Hardware()");
    Exige(Streemu.Telemetria.Ids.HashHw(partes.Take(1).ToArray()) == null && Streemu.Telemetria.Ids.HashHw(null) == null, "menos de duas partes: nulo");
    // o Ids.Pc real continua sendo o hash do mesmo MachineGuid (ou do arquivo, sem ele) pela fórmula antiga
    var fonte = Streemu.Telemetria.Ids.FontePc();
    Exige(Streemu.Telemetria.Ids.Pc == (fonte.EhMachineGuid ? Sha16("streemu-pc:" + fonte.Texto) : fonte.Texto), "Ids.Pc real = fórmula antiga sobre a fonte");
    return Task.CompletedTask;
});

Caso("ids-da-conta-tem-prefixo-proprio-e-nao-cruzam-com-os-da-telemetria", () =>
{
    var fonte = Streemu.Telemetria.Ids.FontePc();
    string pc = IdsConta.Pc ?? "";
    Exige(Hex16(pc), "pc da conta: 16 hex minúsculos");
    Exige(pc == Sha16("streemu-conta-pc:" + fonte.Texto), "pc da conta = SHA-256 de 'streemu-conta-pc:' + a mesma fonte do Ids.Pc");
    Exige(pc != Streemu.Telemetria.Ids.Pc, "o pc da conta não pode ser o da telemetria");
    Exige(Streemu.Telemetria.Ids.HashPcConta(("00000000-1111", true)) == Sha16("streemu-conta-pc:00000000-1111"), "fórmula do pc");
    Exige(Streemu.Telemetria.Ids.HashPcConta(("abcdefabcdefabcd", false)) == Sha16("streemu-conta-pc:abcdefabcdefabcd"), "no fallback aleatório, a conta usa o mesmo valor salvo (estável)");
    var partes = new[] { "Win32_ComputerSystemProduct=UUID-DE-TESTE-1234", "Win32_BaseBoard=SERIAL-DA-PLACA" };
    string? hw = Streemu.Telemetria.Ids.HashHwConta(partes);
    Exige(hw == Sha16("streemu-conta-hw:" + string.Join("|", partes)) && hw != Streemu.Telemetria.Ids.HashHw(partes), "hw da conta: prefixo próprio, diferente do da telemetria");
    Exige(Streemu.Telemetria.Ids.HashHwConta(partes.Take(1).ToArray()) == null, "sem partes suficientes o hw da conta é nulo");
    Exige(IdsConta.Atuais().Pc == pc, "Atuais() devolve o pc");
    return Task.CompletedTask;
});

Caso("ids-iniciar-da-entrada-e-da-acao-levam-pc-e-hw-so-quando-existem", async () =>
{
    // 1) entrada, sem hw pronto: só o pc
    var (c, _, f) = Novo();
    string? hw = null;
    c.IdsDoAparelho = () => (PcDeTeste, hw);
    f.Rota = (m, p, b) => p == "/conta/login/iniciar" ? (200, new JsonObject { ["pedido"] = new string('a', 32) }) : (404, new JsonObject());
    Exige((await c.IniciarEntradaAsync()).Ok, "iniciar sem hw");
    var corpo = f.Pedidos.Last(p => p.Path == "/conta/login/iniciar").Corpo!;
    Exige(corpo["pc"]?.GetValue<string>() == PcDeTeste, "pc vai no iniciar da entrada");
    Exige(!corpo.ContainsKey("hw"), "sem hw pronto o campo não vai (nem nulo, nem vazio)");
    Exige(corpo["acao"]!.GetValue<string>() == "entrar" && corpo.ContainsKey("desafio"), "o resto do corpo não mudou");
    // 2) hw pronto: os dois
    hw = HwDeTeste;
    Exige((await c.IniciarEntradaAsync()).Ok, "iniciar com hw");
    corpo = f.Pedidos.Last(p => p.Path == "/conta/login/iniciar").Corpo!;
    Exige(corpo["pc"]?.GetValue<string>() == PcDeTeste && corpo["hw"]?.GetValue<string>() == HwDeTeste, "com hw pronto, os dois vão");
    // 3) ação com token
    var (c2, _, f2, _, _, _) = await Entrar();
    c2.IdsDoAparelho = () => (PcDeTeste, HwDeTeste);
    f2.Rota = RotaAcao(2);
    f2.Pedidos.Clear();
    Exige((await c2.IniciarAcaoAsync(AcaoConta.SairDeTodos)).Ok, "iniciar da ação");
    corpo = f2.Pedidos.Single(p => p.Path == "/conta/login/iniciar").Corpo!;
    Exige(corpo["pc"]?.GetValue<string>() == PcDeTeste && corpo["hw"]?.GetValue<string>() == HwDeTeste && corpo["acao"]!.GetValue<string>() == "sessoes", "a ação também leva pc e hw");
    // 4) valor fora do formato nunca sai: nulo, vazio, maiúsculo, curto
    foreach (var ruim in new string?[] { null, "", "ABCDEF0123456789", "abc", "ghijklmnopqrstuv" })
    {
        var (c3, _, f3) = Novo();
        c3.IdsDoAparelho = () => (ruim, ruim);
        f3.Rota = (m, p, b) => p == "/conta/login/iniciar" ? (200, new JsonObject { ["pedido"] = new string('a', 32) }) : (404, new JsonObject());
        await c3.IniciarEntradaAsync();
        var b3 = f3.Pedidos.Last().Corpo!;
        Exige(!b3.ContainsKey("pc") && !b3.ContainsKey("hw"), $"id fora do formato ('{ruim}') não vai");
    }
});

Caso("ids-sem-delegado-nada-vai-e-o-renovar-leva-pc-e-hw-quando-prontos", async () =>
{
    var (c, s, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/conta/renovar" ? (200, Sessao("sa1.r.x", Agora() + 3600)) : (404, new JsonObject());
    f.Pedidos.Clear();
    Exige(await c.GarantirAsync() == EstadoSessao.Ok, "renovar sem delegado");
    var sem = f.Pedidos.Single(p => p.Path == "/conta/renovar").Corpo!;
    Exige(!sem.ContainsKey("pc") && !sem.ContainsKey("hw"), "sem delegado, nenhum id");
    Exige(sem.ContainsKey("dispositivo") && sem.ContainsKey("segredo") && sem.ContainsKey("apelido"), "o corpo antigo continua inteiro");
    // pc sem hw (WMI ainda rodando)
    string? hw = null;
    c.IdsDoAparelho = () => (PcDeTeste, hw);
    f.Pedidos.Clear();
    Exige(await c.GarantirAsync() == EstadoSessao.Ok, "renovar com pc");
    var meio = f.Pedidos.Single(p => p.Path == "/conta/renovar").Corpo!;
    Exige(meio["pc"]?.GetValue<string>() == PcDeTeste && !meio.ContainsKey("hw"), "renovar com pc e sem hw");
    // o hw fica pronto: segue na renovação seguinte
    hw = HwDeTeste;
    f.Pedidos.Clear();
    Exige(await c.GarantirAsync() == EstadoSessao.Ok, "renovar com hw");
    var cheio = f.Pedidos.Single(p => p.Path == "/conta/renovar").Corpo!;
    Exige(cheio["pc"]?.GetValue<string>() == PcDeTeste && cheio["hw"]?.GetValue<string>() == HwDeTeste, "renovar com pc e hw");
    // os ids não vão para o estado salvo
    var estadoJson = System.Text.Json.JsonSerializer.Serialize(s);
    Exige(!estadoJson.Contains(PcDeTeste) && !estadoJson.Contains(HwDeTeste), "pc e hw não podem estar no estado salvo");
});

// ------------------------------------------------------------------ denúncia (spec 029, E3): regras puras, imagem e envio

var alvoDeTeste = new DenunciaAlvo("abcd2345", "sala-xyz", "Bruno");

Caso("denuncia-categorias-viram-os-codigos-do-servidor", () =>
{
    var quer = new[] { "abuso_infantil", "odio", "golpe", "assedio", "outro" };
    Exige(Denuncia.Categorias.Select(c => c.Codigo).SequenceEqual(quer), "códigos e ordem das categorias");
    Exige(Denuncia.Categorias.Select(c => c.Rotulo).SequenceEqual(new[] { "Segurança de menores", "Ódio ou discriminação", "Golpe ou fraude", "Assédio ou ameaça", "Outro" }), "rótulos da janela");
    Exige(Denuncia.Codigo(CategoriaDenuncia.Assedio) == "assedio" && Denuncia.Codigo(CategoriaDenuncia.Odio) == "odio", "Codigo()");
    return Task.CompletedTask;
});

Caso("denuncia-corpo-tem-so-o-combinado", () =>
{
    var simples = Denuncia.MontarCorpo(alvoDeTeste, CategoriaDenuncia.Golpe, "   ", null);
    Exige(simples.Count == 3 && simples["grupo"]!.GetValue<string>() == "abcd2345" && simples["live"]!.GetValue<string>() == "sala-xyz" && simples["categoria"]!.GetValue<string>() == "golpe",
        "sem texto e sem imagem o corpo é só grupo, live e categoria: " + simples.ToJsonString());
    var longo = new string('a', 700) + " fim";
    var cheio = Denuncia.MontarCorpo(alvoDeTeste, CategoriaDenuncia.Outro, "  " + longo + "  ", new byte[] { 0xFF, 0xD8, 0xFF, 1, 2, 3 });
    Exige(cheio["texto"]!.GetValue<string>().Length == 500, "o texto passa de 500: corta em 500");
    Exige(cheio["captura"]!.GetValue<string>() == Convert.ToBase64String(new byte[] { 0xFF, 0xD8, 0xFF, 1, 2, 3 }), "a captura vai em base64");
    Exige(cheio.Count == 5, "campos a mais no corpo");
    // um emoji (par substituto) na posição 500 não pode ser cortado ao meio
    var emoji = Denuncia.MontarCorpo(alvoDeTeste, CategoriaDenuncia.Outro, new string('a', 499) + "\U0001F600", null)["texto"]!.GetValue<string>();
    Exige(emoji.Length == 499 && !char.IsHighSurrogate(emoji[^1]), "par substituto cortado ao meio");
    return Task.CompletedTask;
});

Caso("denuncia-abuso-infantil-nunca-leva-imagem", () =>
{
    var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 9, 9, 9 };
    var corpo = Denuncia.MontarCorpo(alvoDeTeste, CategoriaDenuncia.AbusoInfantil, "texto", jpeg);
    Exige(!corpo.ContainsKey("captura") && corpo["categoria"]!.GetValue<string>() == "abuso_infantil" && corpo.ContainsKey("texto"), "abuso infantil não leva imagem, mesmo que ela venha");
    Exige(!Denuncia.PodeAnexarImagem(CategoriaDenuncia.AbusoInfantil) && Denuncia.PodeAnexarImagem(CategoriaDenuncia.Odio) && Denuncia.PodeAnexarImagem(null), "PodeAnexarImagem");
    return Task.CompletedTask;
});

Caso("denuncia-jpeg-respeita-1280-px-e-300-kb", () =>
{
    // ruído colorido de 3000 x 2000: o pior caso para o peso do JPEG
    using var grande = new Bitmap(3000, 2000, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
    var rng = new Random(7);
    var linha = new byte[3000 * 3];
    var dados = grande.LockBits(new Rectangle(0, 0, 3000, 2000), System.Drawing.Imaging.ImageLockMode.WriteOnly, grande.PixelFormat);
    for (int y = 0; y < 2000; y++) { rng.NextBytes(linha); System.Runtime.InteropServices.Marshal.Copy(linha, 0, dados.Scan0 + y * dados.Stride, linha.Length); }
    grande.UnlockBits(dados);
    var jpeg = DenunciaCaptura.ParaJpeg(grande);
    Exige(jpeg != null, "não coube nem na menor medida");
    Exige(jpeg!.Length <= 300 * 1024, $"JPEG com {jpeg.Length} bytes passa de 300 KB");
    Exige(jpeg[0] == 0xFF && jpeg[1] == 0xD8 && jpeg[2] == 0xFF, "não começa com FF D8 FF (o servidor descartaria)");
    using var lido = Image.FromStream(new MemoryStream(jpeg));
    Exige(lido.Width <= 1280, $"largura {lido.Width} passa de 1280");
    Exige(Math.Abs((double)lido.Height / lido.Width - 2000.0 / 3000) < 0.01, "a proporção mudou");
    // imagem leve e pequena: nada de aumentar nem de perder o tamanho
    using var pequena = new Bitmap(640, 360); using (var g = Graphics.FromImage(pequena)) g.Clear(Color.SteelBlue);
    var leve = DenunciaCaptura.ParaJpeg(pequena);
    using var leveLida = Image.FromStream(new MemoryStream(leve!));
    Exige(leveLida.Width == 640 && leve!.Length < 300 * 1024, "imagem pequena mudou de tamanho");
    // o teto de largura é parâmetro: 1280 num quadro de 1920 x 1080 vira 1280 x 720
    using var fullhd = new Bitmap(1920, 1080); using (var g = Graphics.FromImage(fullhd)) g.Clear(Color.DarkSlateGray);
    using var fullhdLida = Image.FromStream(new MemoryStream(DenunciaCaptura.ParaJpeg(fullhd)!));
    Exige(fullhdLida.Width == 1280 && fullhdLida.Height == 720, $"1920x1080 virou {fullhdLida.Width}x{fullhdLida.Height}");
    // preto não vale como imagem
    using var preta = new Bitmap(400, 300); using (var g = Graphics.FromImage(preta)) g.Clear(Color.Black);
    Exige(DenunciaCaptura.Escura(preta) && !DenunciaCaptura.Escura(fullhd), "detecção de imagem preta");
    return Task.CompletedTask;
});

Caso("denuncia-envio-vai-com-o-token-e-o-corpo-combinado", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Pedidos.Clear();
    f.Rota = (m, p, corpo) => p == "/denuncia" ? (200, new JsonObject { ["ok"] = true }) : (404, new JsonObject());
    var corpo = Denuncia.MontarCorpo(alvoDeTeste, CategoriaDenuncia.Odio, "texto", new byte[] { 0xFF, 0xD8, 0xFF, 1 });
    await c.DenunciarAsync(corpo, TimeSpan.Zero);
    var p = f.Pedidos.Single();
    Exige(p.Metodo == "POST" && p.Path == "/denuncia", "método e caminho");
    Exige(p.Cabecalhos["authorization"] == "Bearer sa1.carga.assinatura", "token de acesso da conta");
    Exige(p.Corpo!.ToJsonString() == corpo.ToJsonString(), "corpo diferente do montado");
});

Caso("denuncia-rede-ruim-tenta-uma-vez-so-e-sem-barulho", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    var corpo = Denuncia.MontarCorpo(alvoDeTeste, CategoriaDenuncia.Outro, null, null);
    // cai na primeira, passa na segunda
    int n = 0;
    f.Pedidos.Clear();
    f.Rota = (m, p, b) => p == "/denuncia" ? (++n == 1 ? (-1, null!) : (200, new JsonObject { ["ok"] = true })) : (404, new JsonObject());
    await c.DenunciarAsync(corpo, TimeSpan.Zero);
    Exige(f.Pedidos.Count(p => p.Path == "/denuncia") == 2, "uma nova tentativa depois da queda");
    // cai sempre: uma tentativa e uma repetição, nada mais
    f.Pedidos.Clear();
    f.Rota = (m, p, b) => p == "/denuncia" ? (-1, null!) : (404, new JsonObject());
    await c.DenunciarAsync(corpo, TimeSpan.Zero);
    Exige(f.Pedidos.Count(p => p.Path == "/denuncia") == 2, "só uma repetição, não um laço");
    // resposta de erro do servidor não se repete (a resposta nem importa)
    f.Pedidos.Clear();
    f.Rota = (m, p, b) => p == "/denuncia" ? (500, new JsonObject()) : (404, new JsonObject());
    await c.DenunciarAsync(corpo, TimeSpan.Zero);
    Exige(f.Pedidos.Count(p => p.Path == "/denuncia") == 1, "500 não repete");
});

Caso("denuncia-401-renova-o-token-e-tenta-uma-vez", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    int n = 0;
    f.Pedidos.Clear();
    f.Rota = (m, p, b) =>
    {
        if (p == "/conta/renovar") return (200, Sessao("sa1.novo.token", Agora() + 3600));
        if (p == "/denuncia") return (++n == 1 ? 401 : 200, new JsonObject());
        return (404, new JsonObject());
    };
    await c.DenunciarAsync(Denuncia.MontarCorpo(alvoDeTeste, CategoriaDenuncia.Outro, null, null), TimeSpan.Zero);
    var envios = f.Pedidos.Where(p => p.Path == "/denuncia").ToList();
    Exige(envios.Count == 2 && envios[0].Cabecalhos["authorization"] == "Bearer sa1.carga.assinatura" && envios[1].Cabecalhos["authorization"] == "Bearer sa1.novo.token", "depois do 401, o segundo envio usa o token renovado");
});

Caso("denuncia-nada-no-log", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    var linhas = new List<string>();
    void Ouvir(string l) { lock (linhas) linhas.Add(l); }
    Log.Line += Ouvir;
    try
    {
        var corpo = Denuncia.MontarCorpo(alvoDeTeste, CategoriaDenuncia.AbusoInfantil, "texto secreto", null);
        foreach (var rota in new Func<string, string, JsonObject?, (int, JsonObject?)>[]
        {
            (m, p, b) => (200, new JsonObject { ["ok"] = true }),   // normal
            (m, p, b) => (-1, null),                                 // rede caída nas duas tentativas
            (m, p, b) => (500, new JsonObject()),                    // servidor com erro
        })
        {
            f.Rota = rota!;
            await c.DenunciarAsync(corpo, TimeSpan.Zero);
        }
    }
    finally { Log.Line -= Ouvir; }
    Exige(linhas.Count == 0, "o envio da denúncia escreveu no log: " + string.Join(" | ", linhas));
});

// ------------------------------------------------------------------ recados da aba da Mumu (spec 031, T3): a regra do selo "NOVO" da barra

Caso("mumu-selo-aparece-com-recado-nao-visto-e-some-depois-de-visto", async () =>
{
    await Task.CompletedTask;
    var lista = RecadoDaMumu.LerLista("""{"recados":[{"id":"20261127-1000","texto":"Oi","data":"2026-11-27"},{"id":"20261120-0900","texto":"Antigo","data":"2026-11-20"}]}""");
    Exige(lista.Count == 2 && lista[0].Id == "20261127-1000", "o mais novo vem primeiro");
    Exige(RecadoDaMumu.TemNovo(lista, null), "quem nunca viu nenhum recado vê o selo");
    Exige(RecadoDaMumu.TemNovo(lista, "20261120-0900"), "viu só o antigo: o mais novo acende o selo");
    Exige(!RecadoDaMumu.TemNovo(lista, "20261127-1000"), "viu o mais novo: o selo some");
    Exige(!RecadoDaMumu.TemNovo([], null) && !RecadoDaMumu.TemNovo([], "20261127-1000"), "sem recado (ou retirado), nunca há selo");
    // o que o app guarda no estado volta igual: o selo sobrevive a fechar e abrir o app sem rede
    var guardado = RecadoDaMumu.LerLista(RecadoDaMumu.Guardar(lista));
    Exige(RecadoDaMumu.TemNovo(guardado, null) && !RecadoDaMumu.TemNovo(guardado, "20261127-1000"), "a lista guardada dá a mesma resposta");
    // recado novo depois de visto o anterior: o selo volta
    var maisNovo = RecadoDaMumu.LerLista("""{"recados":[{"id":"20261128-0800","texto":"Novo"},{"id":"20261127-1000","texto":"Oi"}]}""");
    Exige(RecadoDaMumu.TemNovo(maisNovo, "20261127-1000"), "recado publicado depois do último visto acende o selo de novo");
});

Caso("mumu-recado-de-teste-usa-o-formato-do-servidor", async () =>
{
    await Task.CompletedTask;
    Exige(RecadoDaMumu.VariavelDeTeste == "STREEMU_MUMU_RECADO_TESTE", "nome da variável documentada");
    // o formato antigo (um recado só) também vale na variável, como na rota
    var so = RecadoDaMumu.LerLista("""{"recado":{"id":"20261127-1000","texto":"Oi"}}""");
    Exige(so.Count == 1 && RecadoDaMumu.TemNovo(so, null), "um recado só, como o Worker antigo");
    Exige(RecadoDaMumu.LerLista("""{"recados":[],"recado":null}""").Count == 0, "lista vazia");
});

// ------------------------------------------------------------------ feedback da aba da Mumu (spec 031, D5): corpo, privacidade e envio

Caso("feedback-corpo-anonimo-so-tem-texto-versao-e-comNome-falso", async () =>
{
    await Task.CompletedTask;
    var c = FeedbackDaMumu.MontarCorpo("  O som estourou ontem.  ", false, "0.6.0")!;
    Exige(c.Select(kv => kv.Key).OrderBy(x => x).SequenceEqual(new[] { "comNome", "texto", "versao" }), "só texto, versao e comNome: " + c.ToJsonString());
    Exige(c["texto"]!.GetValue<string>() == "O som estourou ontem." && c["versao"]!.GetValue<string>() == "0.6.0" && c["comNome"]!.GetValue<bool>() == false, "valores do corpo anônimo");
    var com = FeedbackDaMumu.MontarCorpo("Adorei", true, "0.6.0")!;
    Exige(com["comNome"]!.GetValue<bool>() && com.Count == 3, "com nome: só a marca, o app não manda id nem nome (o servidor tira do token)");
    Exige(FeedbackDaMumu.MontarCorpo("   ", true, "0.6.0") == null && FeedbackDaMumu.MontarCorpo(null, false, "0.6.0") == null, "texto vazio não gera corpo");
});

Caso("feedback-texto-nunca-leva-ip-pc-usuario-nem-caminho", async () =>
{
    await Task.CompletedTask;
    var pc = Environment.MachineName;
    var perfil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    var texto = $"Meu IP é 203.0.113.45, o PC {pc} cai em {perfil}\\Videos\\x e em D:\\Filmes\\Serie\\ep1.mkv; token sa1.abc.def";
    var limpo = FeedbackDaMumu.MontarCorpo(texto, true, "0.6.0")!["texto"]!.GetValue<string>();
    Exige(!limpo.Contains("203.0.113.45") && limpo.Contains("203.0.x.x"), "IP inteiro não sai: " + limpo);
    if (pc.Length >= 3) Exige(!limpo.Contains(pc, StringComparison.OrdinalIgnoreCase), "nome do PC não sai: " + limpo);
    Exige(!limpo.Contains(perfil, StringComparison.OrdinalIgnoreCase) && !limpo.Contains("Filmes") && !limpo.Contains("sa1.abc"), "perfil, caminho e token não saem: " + limpo);
});

Caso("feedback-limite-de-1000-sem-cortar-par-substituto", async () =>
{
    await Task.CompletedTask;
    var longo = new string('a', 1500);
    Exige(FeedbackDaMumu.LimparTexto(longo)!.Length == FeedbackDaMumu.TextoMax, "corta em 1000");
    var emoji = FeedbackDaMumu.LimparTexto(new string('a', 999) + "😀")!;
    Exige(emoji.Length == 999 && !char.IsHighSurrogate(emoji[^1]), "não deixa meio emoji no fim");
});

Caso("feedback-envio-vai-com-o-token-e-o-corpo-combinado", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Pedidos.Clear();
    f.Rota = (m, p, corpo) => p == "/feedback" ? (200, new JsonObject { ["ok"] = true }) : (404, new JsonObject());
    var r = await c.EnviarFeedbackAsync("Muito bom", true, "0.6.0");
    Exige(r.Ok && r.Texto == FeedbackDaMumu.Enviado, "200 é sucesso com a frase de agradecimento");
    var p = f.Pedidos.Single();
    Exige(p.Metodo == "POST" && p.Path == "/feedback" && p.Cabecalhos["authorization"] == "Bearer sa1.carga.assinatura", "método, caminho e token");
    Exige(p.Corpo!.ToJsonString() == FeedbackDaMumu.MontarCorpo("Muito bom", true, "0.6.0")!.ToJsonString(), "corpo igual ao montado");
    f.Pedidos.Clear();
    r = await c.EnviarFeedbackAsync("   ", false, "0.6.0");
    Exige(!r.Ok && r.Erro == "texto_vazio" && f.Pedidos.Count == 0, "vazio nem vai ao servidor");
});

Caso("feedback-falhas-tem-motivo-e-proxima-acao-sem-janela", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    f.Rota = (m, p, b) => p == "/feedback" ? (429, new JsonObject { ["erro"] = "ritmo", ["texto"] = "Você já mandou 5 recados hoje. Tente de novo amanhã." }) : (404, new JsonObject());
    var r = await c.EnviarFeedbackAsync("x", false, "0.6.0");
    Exige(!r.Ok && r.Erro == "ritmo" && r.Texto == "Você já mandou 5 recados hoje. Tente de novo amanhã.", "429 traz o motivo do servidor");
    f.Rota = (m, p, b) => p == "/feedback" ? (500, new JsonObject()) : (404, new JsonObject());
    r = await c.EnviarFeedbackAsync("x", false, "0.6.0");
    Exige(!r.Ok && r.Texto!.Contains("tente de novo", StringComparison.OrdinalIgnoreCase), "500: frase com a próxima ação");
    f.Rota = (m, p, b) => p == "/feedback" ? (-1, null!) : (404, new JsonObject());
    r = await c.EnviarFeedbackAsync("x", false, "0.6.0");
    Exige(!r.Ok && r.Erro == "sem_rede" && !string.IsNullOrEmpty(r.Texto), "sem rede: frase pronta");
});

Caso("feedback-401-renova-o-token-e-nada-do-texto-vai-ao-log", async () =>
{
    var (c, _, f, _, _, _) = await Entrar();
    int n = 0;
    f.Pedidos.Clear();
    f.Rota = (m, p, b) =>
    {
        if (p == "/conta/renovar") return (200, Sessao("sa1.novo.token", Agora() + 3600));
        if (p == "/feedback") return (++n == 1 ? 401 : 200, new JsonObject { ["ok"] = true });
        return (404, new JsonObject());
    };
    var linhas = new List<string>();
    void Ouvir(string l) { lock (linhas) linhas.Add(l); }
    Log.Line += Ouvir;
    try
    {
        var r = await c.EnviarFeedbackAsync("segredo-do-texto-12345", false, "0.6.0");
        Exige(r.Ok, "depois do 401 o segundo envio passa");
        f.Rota = (m, p, b) => (-1, null!);
        await c.EnviarFeedbackAsync("segredo-do-texto-12345", false, "0.6.0");
    }
    finally { Log.Line -= Ouvir; }
    var envios = f.Pedidos.Where(p => p.Path == "/feedback").ToList();
    Exige(envios[0].Cabecalhos["authorization"] == "Bearer sa1.carga.assinatura" && envios[1].Cabecalhos["authorization"] == "Bearer sa1.novo.token", "token renovado no segundo envio");
    Exige(!linhas.Any(l => l.Contains("segredo-do-texto")), "o texto da pessoa não pode ir para o log");
});

Console.WriteLine($"casos: {falhas} falha(s) em {total}");
return falhas == 0 ? 0 : 1;

/// <summary>Servidor falso dentro do HttpClient. <see cref="Rota"/> devolve (status, corpo); status -1 = a conexão cai sem resposta.</summary>
sealed class Falso : HttpMessageHandler
{
    public sealed record Pedido(string Metodo, string Path, JsonObject? Corpo, Dictionary<string, string> Cabecalhos);
    public readonly List<Pedido> Pedidos = new();
    public Func<string, string, JsonObject?, (int Status, JsonObject? Corpo)> Rota = (m, p, c) => (404, null);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        string texto = req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct);
        JsonObject? corpo = null; try { corpo = JsonNode.Parse(texto) as JsonObject; } catch { }
        var cab = req.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value));
        Pedidos.Add(new(req.Method.Method, req.RequestUri!.AbsolutePath, corpo, cab));
        var (status, resp) = Rota(req.Method.Method, req.RequestUri.AbsolutePath, corpo);
        if (status < 0) throw new HttpRequestException("conexão caiu");
        var r = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(resp?.ToJsonString() ?? "não é json", Encoding.UTF8, "application/json") };
        return r;
    }
}

static class Ext { public static JsonObject Also(this JsonObject j, Action<JsonObject> a) { a(j); return j; } }

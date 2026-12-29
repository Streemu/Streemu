using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu.Filme;
using Streemu.Net;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// Comandos do sandbox de dev (scripts/sandbox.ps1 filme|rede &lt;nome&gt; ...): só existem na instância aberta com STREEMU_TEST_SANDBOX=1 (RunSandboxAsync). O script grava
/// &lt;pasta de teste&gt;\comando.json ({id, cmd, arg}); esta instância o lê, executa e grava comando-resposta.json com UMA linha JSON. Não há regra nova de filme aqui:
/// tudo passa pela mesma Sessao, pelo mesmo envio e pelo mesmo player que o Cinema usa (AbrirFilme, EscolherAsync, AssistirStreamAsync).
/// </summary>
public sealed partial class MainForm
{
    // vigia da posição de quem assiste: quanto tempo o mpv ficou sem andar com o filme tocando (o "buraco"), medido a cada volta do laço de comandos.
    // _sbSaltoMax: o maior trecho de filme que a posição pulou à frente além do tempo que passou (o filme perdido numa queda); _sbTela: a tela medida (outra tela zera a medida)
    double? _sbPosAntes;
    double _sbSaltoMax;
    long _sbAndouEm = Environment.TickCount64, _sbAmostraEm = Environment.TickCount64, _sbBuracoMs, _sbBuracoMax;
    StreamTela? _sbTela;

    /// <summary>Laço dos comandos (só no sandbox). Roda na thread da tela, como qualquer clique, e nunca derruba o app.</summary>
    async Task SandboxComandosAsync()
    {
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_SANDBOX_FORA") == "1") SandboxForaDaTela(); // pc <nome> -ForaDaTela
        SandboxDevolverFoco(); // MainForm.SandboxPalco.cs
        string pasta = TestDir!, arqCmd = Path.Combine(pasta, "comando.json"), arqResp = Path.Combine(pasta, "comando-resposta.json");
        while (!IsDisposed)
        {
            try { await Task.Delay(250); } catch { return; }
            try
            {
                SandboxAmostrar();
                if (!File.Exists(arqCmd)) continue;
                JsonObject? cmd;
                try { cmd = JsonNode.Parse(File.ReadAllText(arqCmd, System.Text.Encoding.UTF8)) as JsonObject; File.Delete(arqCmd); }
                catch { continue; } // o script ainda está gravando: tenta na próxima volta
                if (cmd == null) continue;
                JsonObject resp;
                try { resp = await SandboxExecutarAsync(cmd["cmd"]?.GetValue<string>() ?? "", cmd["arg"]?.GetValue<string>()); }
                catch (Exception e) { resp = new JsonObject { ["erro"] = e.GetType().Name + ": " + e.Message }; }
                resp["id"] = cmd["id"]?.DeepClone();
                string tmp = arqResp + ".tmp";
                File.WriteAllText(tmp, resp.ToJsonString(), new System.Text.UTF8Encoding(false));
                File.Move(tmp, arqResp, true);
            }
            catch (Exception e) { Log.Info("Sandbox: comando falhou: " + e.Message); }
        }
    }

    /// <summary>
    /// Janela normal (o palco só existe com ela "à vista"), em coordenadas à esquerda de todos os monitores e sem tomar o foco: o palco e os players vão junto.
    /// </summary>
    void SandboxForaDaTela()
    {
        var p = new Util.Native.WINDOWPLACEMENT { length = System.Runtime.InteropServices.Marshal.SizeOf<Util.Native.WINDOWPLACEMENT>() };
        if (!Util.Native.GetWindowPlacement(Handle, ref p)) { Log.Info("Sandbox: nao li a posicao da janela."); return; }
        var v = SystemInformation.VirtualScreen;
        int x = v.Left - 1500, y = Math.Max(v.Top, 0) + 40;
        p.showCmd = 4; // SW_SHOWNOACTIVATE
        // o Windows puxa de volta para um monitor o retângulo "normal" que ficar inteiro fora dele: restaura transparente e só então move (SetWindowPos não puxa)
        double opacidade = Opacity;
        Opacity = 0;
        Util.Native.SetWindowPlacement(Handle, ref p);
        Util.Native.SetWindowPos(Handle, IntPtr.Zero, x, y, 1400, 860, 0x0004 | 0x0010); // SWP_NOZORDER | SWP_NOACTIVATE
        // numa tela com escala alta (4K a 300%) o tamanho mínimo faz a janela passar dos 1400 px e entrar no monitor: afasta pelo tamanho que ela ficou
        if (Bounds.Right > v.Left) { x = v.Left - Bounds.Width - 100; Util.Native.SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010); } // SWP_NOSIZE
        Opacity = opacidade;
        Log.Info($"Sandbox: janela fora da tela em {x},{y}, {Bounds.Width}x{Bounds.Height} (nunca ativada).");
    }

    void SandboxAmostrar()
    {
        long agora = Environment.TickCount64;
        if (_streamTela is not { IsDisposed: false } t) { _sbPosAntes = null; _sbAndouEm = _sbAmostraEm = agora; _sbBuracoMs = 0; return; }
        if (!ReferenceEquals(t, _sbTela)) { _sbTela = t; _sbPosAntes = null; _sbBuracoMax = 0; _sbSaltoMax = 0; _sbAndouEm = _sbAmostraEm = agora; _sbBuracoMs = 0; } // tela nova, medida nova
        if (t.PosicaoMpv is { } p)
        {
            if (_sbPosAntes is { } antes && t.Tocando) _sbSaltoMax = Math.Max(_sbSaltoMax, p - antes - (agora - _sbAmostraEm) / 1000.0);
            if (_sbPosAntes is not { } a2 || Math.Abs(p - a2) > 0.02 || !t.Tocando) { _sbAndouEm = agora; _sbBuracoMs = 0; }
            else _sbBuracoMs = agora - _sbAndouEm;
            _sbPosAntes = p; _sbAmostraEm = agora;
        }
        // posição nula com a tela viva (época nova zera o time-pos, StreamTela.cs) e o anfitrião tocando: continua parado desde o último avanço, não recomeça a contagem
        else if (_sbPosAntes != null && t.Tocando) _sbBuracoMs = agora - _sbAndouEm;
        else { _sbAndouEm = agora; _sbBuracoMs = 0; }
        _sbBuracoMax = Math.Max(_sbBuracoMax, _sbBuracoMs);
    }

    async Task<JsonObject> SandboxExecutarAsync(string cmd, string? arg)
    {
        // o argumento de `emotes` leva o nome do emote, que não vai para log; o de `link` pode levar o código do link da live (credencial), só o subcomando vai
        string noLog = cmd == "emotes" ? "" : cmd == "link" ? (arg ?? "").Split('|')[0] : arg ?? "";
        Log.Info($"Sandbox: comando '{cmd}'{(noLog.Length == 0 ? "" : " " + noLog)}.");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        switch (cmd)
        {
            case "estado": break;
            case "rede":
                if (!InjecaoDeRede.Definir(arg == "off")) return new JsonObject { ["erro"] = "corte de rede indisponivel nesta instancia" };
                Log.Info("Sandbox: rede " + (InjecaoDeRede.Cortada ? "CORTADA" : "religada") + ".");
                if (arg == "off") { _sbBuracoMax = 0; _sbSaltoMax = 0; } // cada corte tem a sua medida
                break;
            case "live-iniciar": return await SandboxLiveIniciarAsync(arg); // MainForm.SandboxLive.cs
            case "live-parar": return await SandboxLivePararAsync();
            case "live-estado": return SandboxEstadoLive();
            case "fechar": // `sandbox.ps1 parar|fechar`: a mesma saida do "Sair" da bandeja, depois de responder
                BeginInvoke(ExitApp);
                return new JsonObject { ["fechando"] = true };
            case "palco": return await SandboxPalcoAsync(arg); // MainForm.SandboxPalco.cs
            case "reacoes": return await SandboxReacoesAsync(arg); // MainForm.SandboxReacoes.cs
            case "emotes": return await SandboxEmotesAsync(arg); // MainForm.SandboxEmotes.cs
            case "link": return await SandboxLinkAsync(arg);
            case "assistir-live": return await SandboxAssistirLiveAsync(arg);
            case "assistir-estado": return SandboxEstadoAssistir();
            case "assistir-parar": return await SandboxPararAssistirAsync(arg);
            case "rede-estado": return SandboxEstadoRede(); // o que o `sandbox.ps1 rede <nome> lenta|normal|estado` junta com o estado do TURN local
            case "abrir": // anfitrião: abre o arquivo como no botão do Cinema; a abertura liga a transmissão sozinha
            {
                if (string.IsNullOrEmpty(arg) || !File.Exists(arg)) return new JsonObject { ["erro"] = "arquivo nao existe: " + arg };
                await EsperarAsync(() => _salaDeConta && _room is { Connected: true }, 60);
                var form = AbrirFilme();
                await form.EscolherAsync(arg);
                var ate = System.Diagnostics.Stopwatch.StartNew();
                while (Transmissao.Ligando && ate.Elapsed.TotalSeconds < 30) await Task.Delay(100);
                // fica tocando sem esperar ninguém: quem entra depois assiste de onde o filme estiver (o "começar quando todos estiverem prontos" do Cinema vale para pessoas, aqui não há mão no botão)
                if (form.Sessao is { Anfitriao: true } s0 && Transmissao.EnvioAtual != null) { s0.EsperarTodos = false; s0.Tocar(0); }
                else return ErroComAviso("nao virou anfitriao com transmissao" + (Transmissao.Ligando ? " (ainda ligando apos 30 s)" : ""));
                break;
            }
            case "assistir": // espectador: o "Assistir agora" do card do filme aberto (arg = nome do anfitrião, opcional)
            {
                var ate = System.Diagnostics.Stopwatch.StartNew();
                JsonObject? anuncio = null;
                while (anuncio == null && ate.Elapsed.TotalSeconds < 60)
                {
                    anuncio = _filmeAbertos.Values.OrderByDescending(v => v.Visto).Select(v => v.Msg).FirstOrDefault(m =>
                        m["stream"]?.GetValue<bool>() == true && (string.IsNullOrEmpty(arg) || string.Equals(_room?.Find(m["de"]?.GetValue<string>() ?? "")?.Nick, arg, StringComparison.OrdinalIgnoreCase)));
                    if (anuncio == null) await Task.Delay(300);
                }
                if (anuncio == null) return new JsonObject { ["erro"] = "nenhum filme aberto com transmissao" + (string.IsNullOrEmpty(arg) ? "" : " de " + arg) + " em 60 s" };
                _ = AbrirFilme(); // a tela do filme tem de existir (o botão do card vive nela)
                await AssistirStreamAsync(anuncio, teste: true);
                var viu = System.Diagnostics.Stopwatch.StartNew();
                while (_streamTela?.PosicaoMpv is not > 0.0 && viu.Elapsed.TotalSeconds < 40) await Task.Delay(150);
                if (_streamTela?.PosicaoMpv is not > 0.0) return ErroComAviso("sem imagem em 40 s" + (_sbTela?.MotivoFechou is { } mf ? " (" + mf + ")" : ""));
                break;
            }
            case "tocar":
                if (_filmeForm?.Sessao is { Anfitriao: true } h) { h.EsperarTodos = false; h.Tocar(double.TryParse(arg, System.Globalization.NumberStyles.Float, ci, out var p0) ? p0 : null); }
                else if (_streamTela is { } e1) e1.PedirParaTeste("tocar", double.TryParse(arg, System.Globalization.NumberStyles.Float, ci, out var p1) ? p1 : null);
                else return new JsonObject { ["erro"] = "sem filme aberto" };
                await Task.Delay(500);
                break;
            case "pausar":
                if (_filmeForm?.Sessao is { Anfitriao: true } h2) h2.Pausar();
                else if (_streamTela is { } e2) e2.PedirParaTeste("pausar", null);
                else return new JsonObject { ["erro"] = "sem filme aberto" };
                await Task.Delay(500);
                break;
            case "pular":
                if (!double.TryParse(arg, System.Globalization.NumberStyles.Float, ci, out var alvo)) return new JsonObject { ["erro"] = "uso: filme <nome> pular <segundos>" };
                if (_filmeForm?.Sessao is { Anfitriao: true } h3) h3.Ir(alvo);
                else if (_streamTela is { } e3) e3.PedirParaTeste("ir", alvo);
                else return new JsonObject { ["erro"] = "sem filme aberto" };
                await Task.Delay(500);
                break;
            case "sair":
                if (_streamTela is { IsDisposed: false } st) st.Close();
                if (_filmeForm is { IsDisposed: false } f) { f.Fechar(); await Task.Delay(500); _filmeJanelaTeste?.Close(); }
                break;
            default: return new JsonObject { ["erro"] = "comando desconhecido: " + cmd };
        }
        return SandboxEstadoFilme();
    }

    // ------------------------------------------------------------------ link da live (spec 059, F4; `sandbox.ps1 link`)

    /// <summary>
    /// arg = "sub|resto". <c>criar</c> e <c>cancelar</c> (resto = nome do grupo, vazio = o único) são de quem transmite: o mesmo pedido do clique, sem a área de transferência
    /// (de quem usa o PC). <c>abrir</c> (resto = o streemu://live/...) entrega o link pelo mesmo <c>OnArgs</c> que recebe o que a instância única repassa; <c>sim</c> e
    /// <c>nao</c> clicam no botão da pergunta, na página. O código só sai na resposta do <c>criar</c>, que o script guarda sem mostrar.
    /// </summary>
    async Task<JsonObject> SandboxLinkAsync(string? arg)
    {
        var partes = (arg ?? "estado").Split('|', 2);
        string sub = partes[0], resto = partes.Length > 1 ? partes[1] : "";
        if (_conta is not { TemConta: true } conta) return new JsonObject { ["erro"] = "sem conta" };
        switch (sub)
        {
            case "estado": break;
            case "criar":
            case "cancelar":
            {
                await EsperarAsync(() => _salaDeConta && _room is { Connected: true }, 60);
                var grupos = conta.Grupos.ToList();
                var g = resto.Length == 0 ? (grupos.Count == 1 ? grupos[0] : null) : grupos.FirstOrDefault(x => x.Nome == resto);
                if (g == null) return new JsonObject { ["erro"] = $"grupo nao encontrado (a conta tem {grupos.Count}: passe o nome)" };
                if (sub == "cancelar")
                {
                    _groupStatus.Text = "";
                    await CancelarMeuLinkAsync(g.Id);
                    string aviso = _groupStatus.Text;
                    return aviso.StartsWith("Link cancelado", StringComparison.Ordinal) ? new JsonObject { ["ok"] = true, ["aviso"] = aviso } : new JsonObject { ["erro"] = "nao cancelou: " + aviso };
                }
                if (!PodeCopiarLinkDaLive)
                    return new JsonObject { ["erro"] = $"o botao de copiar o link nao vale agora (servidor ligou={conta.LinkDaLiveLigado}, navegador={NavegadorLigado}, ao vivo={_streamId != null && _sender.Running}, privada={Privada.Ligada})" };
                var r = await conta.CriarLinkDaLiveAsync(g.Id);
                if (!r.Ok) return new JsonObject { ["erro"] = $"nao criou ({r.Erro}): {r.Texto}" };
                _contaDosMeusLinks = conta.ContaId; // como no clique: o cancelar da bandeja depois da live vale para ele
                _meusLinks[g.Id] = g.Nome;
                return new JsonObject { ["ok"] = true, ["grupo"] = g.Nome, ["link"] = r.Link };
            }
            case "abrir":
                if (AppLink.LiveCodeFrom(resto) == null) return new JsonObject { ["erro"] = "o argumento nao e um link da live" };
                // sem a pergunta da pagina o app usaria a caixa do Windows, que cai num monitor de verdade e toma o foco
                if (!MenuNaPagina) return new JsonObject { ["erro"] = "abra essa instancia com -Web (a pergunta e da pagina)" };
                Janela().ForaDaTelaParaTeste = true; // se a pergunta for para a janela de pagina, ela abre fora da tela e sem foco
                _groupStatus.Text = "";
                OnArgs([resto]);
                SandboxDevolverFoco(); // ReceberLinkDaLive chama ShowMain, que pede o foco
                await SandboxEsperarLinkAsync();
                break;
            case "sim":
            case "nao":
            {
                var (casca, pergunta) = await SandboxPerguntaDoLinkAsync();
                if (casca == null || pergunta == null) return new JsonObject { ["erro"] = "nao ha pergunta do link aberta" };
                string botao = sub == "sim" ? "entrar" : "nao";
                string clique = await casca.ExecutarAsync($"(()=>{{const b=document.querySelector('.dlg [data-botao=\"{botao}\"]');if(!b)return'sem botao';b.click();return'ok'}})()");
                if (clique != "\"ok\"") return new JsonObject { ["erro"] = "nao cliquei na pergunta: " + clique };
                await SandboxEsperarLinkAsync(responder: true);
                break;
            }
            default: return new JsonObject { ["erro"] = $"link: '{sub}' nao existe (criar, cancelar, abrir, sim, nao, estado)" };
        }
        return await SandboxEstadoLinkAsync();
    }

    /// <summary>Espera o link recebido parar na pergunta ou acabar (entrou, recusou ou deu erro). Depois de responder, só o fim conta.</summary>
    async Task SandboxEsperarLinkAsync(bool responder = false)
    {
        var ate = System.Diagnostics.Stopwatch.StartNew();
        while (ate.Elapsed.TotalSeconds < 45 && (_abrindoLinkDaLive || _linkLivePendente != null))
        {
            if (!responder && (await SandboxPerguntaDoLinkAsync()).Pergunta != null) return;
            await Task.Delay(200);
        }
    }

    /// <summary>A pergunta do link na tela (na casca ou na janela de página), lida do DOM; nulo = não há.</summary>
    async Task<(Ui.Web.CascaWeb? Casca, JsonObject? Pergunta)> SandboxPerguntaDoLinkAsync()
    {
        foreach (var casca in new[] { _cascaWeb, _janelaDePagina?.Casca })
        {
            if (casca is not { EmPe: true }) continue;
            string r = await casca.ExecutarAsync("""
                (()=>{const c=[...document.querySelectorAll('.dlg')].find(c=>c.querySelector('.dlg-titulo')?.textContent==='Assistir a uma live');if(!c)return null;
                return{titulo:c.querySelector('.dlg-titulo').textContent,texto:c.querySelector('.dlg-texto')?.textContent,botoes:[...c.querySelectorAll('[data-botao]')].map(b=>b.textContent)}})()
                """);
            if (r.Length > 0 && JsonNode.Parse(r) is JsonObject o) return (casca, o);
        }
        return (null, null);
    }

    /// <summary>A pergunta, os avisos (os da página e o da barra de status) e os grupos desta conta como o servidor os vê agora.</summary>
    async Task<JsonObject> SandboxEstadoLinkAsync()
    {
        var pergunta = (await SandboxPerguntaDoLinkAsync()).Pergunta;
        var avisos = new JsonArray();
        foreach (var casca in new[] { _cascaWeb, _janelaDePagina?.Casca })
        {
            if (casca is not { EmPe: true }) continue;
            string r = await casca.ExecutarAsync("[...document.querySelectorAll('.aviso-flutuante')].map(e=>e.textContent)");
            if (r.Length > 0 && JsonNode.Parse(r) is JsonArray a) foreach (var t in a) avisos.Add(t?.GetValue<string>());
        }
        string status = _groupStatus.Text;
        var sessao = _conta is { } c ? await c.RelerGruposAsync() : EstadoSessao.SemConta;
        return new JsonObject
        {
            ["pessoa"] = TestRole, ["pergunta"] = pergunta, ["avisos"] = avisos, ["status"] = status, ["processando"] = _abrindoLinkDaLive || _linkLivePendente != null,
            ["sessao"] = sessao.ToString(), ["grupos"] = new JsonArray((_conta?.Grupos.ToList() ?? []).Select(g => (JsonNode?)g.Id).ToArray()),
        };
    }

    /// <summary>Uma linha da rede desta instância: o corte, se ela só fala pelo relay e cada ligação (filme e live) com o caminho que o túnel usa agora.</summary>
    JsonObject SandboxEstadoRede()
    {
        var ligacoes = new JsonArray();
        void Add(string tipo, IEnumerable<PeerLink> links)
        {
            foreach (var l in links.ToList())
            {
                var t = l.Tunnel;
                string? caminho = t.Target is { } c ? c.Kind switch { CandKind.Direct => "direto", CandKind.PeerRelay => "relay-do-amigo", _ => "meu-relay" } : null;
                long viaRelay = t.Counters["pacotes_pelo_meu_relay"]?.GetValue<long>() ?? 0;
                ligacoes.Add(new JsonObject
                {
                    ["amigo"] = l.PeerNick, ["tipo"] = tipo, ["estado"] = t.State.ToString(), ["caminho"] = caminho, ["confirmado"] = t.TargetValidated,
                    ["rtt_ms"] = t.RttMs < 0 ? null : Math.Round(t.RttMs, 1), ["pacotes_pelo_relay"] = viaRelay,
                });
            }
        }
        Add("filme", _filmeLinks.Values);
        Add("live", _links.Values);
        return new JsonObject
        {
            ["pessoa"] = TestRole, ["rede_cortada"] = InjecaoDeRede.Cortada, ["sala"] = _room is { Connected: true }, ["so_relay"] = InjecaoDeRede.SoRelay, ["ligacoes"] = ligacoes,
        };
    }

    /// <summary>Resposta de erro com o último aviso que o app mostrou (o do status da sala), para o script dizer por que não deu.</summary>
    JsonObject ErroComAviso(string erro)
    {
        string aviso = _groupStatus.Text;
        return new JsonObject { ["erro"] = string.IsNullOrWhiteSpace(aviso) ? erro : erro + "; ultimo aviso: " + aviso };
    }

    /// <summary>Uma linha de estado do filme desta instância (o que o `sandbox.ps1 filme &lt;nome&gt; estado` devolve).</summary>
    JsonObject SandboxEstadoFilme()
    {
        var r = new JsonObject { ["pessoa"] = TestRole, ["rede_cortada"] = InjecaoDeRede.Cortada, ["sala"] = _room is { Connected: true } };
        if (_filmeForm?.Sessao is { Anfitriao: true } s)
        {
            r["papel"] = "anfitriao"; r["filme"] = s.Filme; r["tocando"] = s.Tocando; r["posicao"] = Math.Round(s.Posicao, 2);
            r["espectadores"] = Transmissao.Espectadores; r["epoca"] = Transmissao.EnvioAtual?.Epoca;
            r["amigos"] = string.Join(",", s.Amigos.Select(kv => $"{s.NomeDe(kv.Key)}={kv.Value}"));
        }
        else if (_streamTela is { IsDisposed: false } t)
        {
            r["papel"] = "espectador"; r["sessao"] = _streamSid; r["anfitriao"] = _filmeLinks.TryGetValue(_streamSid ?? "", out var lk) ? lk.PeerNick : null; r["filme"] = t.FilmeAtual;
            r["tocando"] = t.Tocando && !t.ParadoCache; r["posicao"] = t.PosicaoMpv is null ? null : Math.Round(t.PosicaoFilme, 2); r["epoca"] = t.EpocaAtual;
            r["atraso_ms"] = double.IsNaN(t.UltimoErroMs) ? null : Math.Round(t.UltimoErroMs, 0);
            // parado_ms: sem avançar agora; buraco_max_ms: o maior desde que abriu a tela ou desde o último `rede off`; salto_max_s: o maior trecho de filme pulado à frente
            // (posição nova - posição anterior - tempo passado) desde então, ou seja, o que se perdeu na queda; um `pular` com o filme tocando também conta
            r["parado_ms"] = _sbBuracoMs; r["buraco_max_ms"] = _sbBuracoMax; r["salto_max_s"] = Math.Round(_sbSaltoMax, 1);
            // motivo_fim: a tela está viva mas já tem motivo (o espectador desistiu do anfitrião ou o app vai fechá-la); vem junto de tocando=false, que sem isto parece uma pausa
            if (t.MotivoFechou != null) r["motivo_fim"] = t.MotivoFechou;
            r["cache_s"] = double.IsNaN(t.CacheS) ? null : Math.Round(t.CacheS, 1); r["travadas"] = t.Travadas; r["epocas_sem_tocar"] = t.EpocasSemTocar; r["reaberturas"] = t.Reaberturas; r["reconexoes"] = t.Reconexoes; r["reconexoes_por_tras"] = t.ReconexoesPorTras;
        }
        else
        {
            r["papel"] = "nenhum"; r["tocando"] = false;
            if (_sbTela != null) r["motivo_fechou"] = _sbTela.MotivoFechou; // Fechou zera _streamTela: a última tela medida guarda o motivo
        }
        return r;
    }
}

using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui.ReacoesNaTela;
using Streemu.Ui.Web;

namespace Streemu;

// Comando `reacoes` do sandbox de dev (specs 041 e 056): os mesmos métodos que a página chama, ou a própria página (`pagina`). Só roda por SandboxExecutarAsync.
public sealed partial class MainForm
{
    /// <summary>arg = "sub|resto" (`sandbox.ps1 reacoes &lt;pessoa&gt; sub [resto]`); em <c>reagir</c> e <c>pagina</c> o resto é "dono,texto".</summary>
    async Task<JsonObject> SandboxReacoesAsync(string? arg)
    {
        var partes = (arg ?? "estado").Split('|', 2);
        string resto = partes.Length > 1 ? partes[1] : "";
        var (dono, texto) = resto.Split(',', 2) is [var d, var t] ? (d, t) : (resto, "");
        IntPtr frente = GetForegroundWindow(), foco = GetFocus();
        try
        {
            switch (partes[0])
            {
                case "estado": break;
                case "reagir":
                    if (SandboxLigacoesDe(dono).FirstOrDefault() is not { } link) return new JsonObject { ["erro"] = $"nao assisto a live de '{dono}'" };
                    ReagirNaLive(link, texto);
                    break;
                case "queda": // o Enter 3,2 s depois de a rede cair e antes dos 8 s em que a ligação se dá por perdida: tem de ser recusado, para o texto ficar no campo
                    if (SandboxLigacoesDe(dono).FirstOrDefault() is not { } mudo) return new JsonObject { ["erro"] = $"nao assisto a live de '{dono}'" };
                    if (!InjecaoDeRede.Definir(true)) return new JsonObject { ["erro"] = "corte de rede indisponivel nesta instancia" };
                    try { await Task.Delay(3200); ReagirNaLive(mudo, texto); }
                    finally { InjecaoDeRede.Definir(false); }
                    break;
                case "rajada": // "dono,quantas": de uma vez, para o limite recusar
                    if (SandboxLigacoesDe(dono).FirstOrDefault() is not { } alvo) return new JsonObject { ["erro"] = $"nao assisto a live de '{dono}'" };
                    for (int i = 1; i <= int.Parse(texto); i++) ReagirNaLive(alvo, $"msg {i}");
                    break;
                case "pagina": // o caminho inteiro de quem usa: o botão da barra, o campo e o Enter, na própria página
                {
                    if (_cascaWeb == null) return new JsonObject { ["erro"] = "sem casca" };
                    string r = await _cascaWeb.ExecutarAsync($$"""
                        (()=>{const b=[...document.querySelectorAll('.pl-barra')].find(b=>b.offsetWidth&&b.querySelector('.pl-nome')?.textContent.trim().toLowerCase()==={{JsonSerializer.Serialize(dono.ToLowerInvariant())}});
                        if(!b)return'sem barra';const abrir=[...b.querySelectorAll('button')].find(x=>x.offsetWidth&&/^Reagir/.test(x.getAttribute('aria-label')||''));
                        const campo=b.querySelector('.pl-reagir-campo');if(!campo)return'sem campo';if(!campo.offsetWidth){if(!abrir)return'sem botao';abrir.click();}
                        campo.value={{JsonSerializer.Serialize(texto)}};campo.dispatchEvent(new Event('input',{bubbles:true}));campo.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}));return'ok'})()
                        """);
                    if (r != "\"ok\"") return new JsonObject { ["erro"] = "a pagina nao mandou: " + r };
                    break;
                }
                case "menu": // "dono,emote": o botão da Mumu na barra, a janela do menu (fora da tela, sem foco) e o clique no emote dentro dela
                {
                    if (_cascaWeb == null || !MenuNaPagina || !await Janela().PrepararAsync()) return new JsonObject { ["erro"] = "sem a janela de pagina" };
                    var janela = Janela();
                    janela.ForaDaTelaParaTeste = true;
                    try
                    {
                        string r = await _cascaWeb.ExecutarAsync($$"""
                            (()=>{const b=[...document.querySelectorAll('.pl-barra')].find(b=>b.offsetWidth&&b.querySelector('.pl-nome')?.textContent.trim().toLowerCase()==={{JsonSerializer.Serialize(dono.ToLowerInvariant())}});
                            if(!b)return'sem barra';const campo=b.querySelector('.pl-reagir-campo');if(!campo)return'sem campo';
                            if(!campo.offsetWidth){const abrir=[...b.querySelectorAll('button')].find(x=>x.offsetWidth&&/^Reagir/.test(x.getAttribute('aria-label')||''));if(!abrir)return'sem botao';abrir.click();}
                            campo.value='';b.querySelector('.pl-emotes').click();return'ok'})()
                            """);
                        if (r != "\"ok\"") return new JsonObject { ["erro"] = "a pagina nao abriu o menu: " + r };
                        for (int i = 0; i < 50 && !janela.Visible; i++) await Task.Delay(100);
                        await Task.Delay(700); // as tiras carregam e os emotes comecam a se mexer
                        string andando = await janela.Casca!.ExecutarAsync("[...document.querySelectorAll('.emt-item')].length+'/'+document.querySelectorAll('.emt-item img.andando').length");
                        string escolheu = await janela.Casca!.ExecutarAsync($"(()=>{{const e=document.querySelector('.emt-item[data-emote={JsonSerializer.Serialize(texto)}]');if(!e)return'sem emote';e.click();return'ok'}})()");
                        await Task.Delay(600);
                        var depois = SandboxEstadoReacoes(GetForegroundWindow() == frente, GetFocus() == foco);
                        depois["menu"] = new JsonObject { ["emotes"] = andando.Trim('"'), ["escolheu"] = escolheu.Trim('"'), ["aberto"] = janela.Visible, ["abriu_em_ms"] = (int)janela.UltimaAberturaMs };
                        return depois;
                    }
                    finally { janela.ForaDaTelaParaTeste = false; }
                }
                case "host": EnviarReacaoDoHost(resto); break;
                case "permitir": PermitirReacoes(resto != "nao"); break;
                case "mostrar": MostrarReacoesNaMinhaTela(resto != "nao"); break;
                case "silenciar": case "ouvir":
                {
                    if (_room?.Members.FirstOrDefault(m => string.Equals(m.Nick, resto, StringComparison.OrdinalIgnoreCase)) is not { } quem) return new JsonObject { ["erro"] = $"'{resto}' nao esta na sala" };
                    if (partes[0] == "silenciar") _reacoesDoHost.Silenciar(quem.Id); else _reacoesDoHost.Dessilenciar(quem.Id);
                    break;
                }
                case "pinturas": // "dono,texto" manda para a live dele; vazio só mede. Conta os desenhos de 1 s sobre os vídeos e sobre o meu jogo, já com a entrada terminada
                {
                    if (dono != "")
                    {
                        if (SandboxLigacoesDe(dono).FirstOrDefault() is not { } daLive) return new JsonObject { ["erro"] = $"nao assisto a live de '{dono}'" };
                        ReagirNaLive(daLive, texto);
                        await Task.Delay(900);
                    }
                    var antes = SandboxEstadoReacoes(true, true);
                    await Task.Delay(1000);
                    var depois = SandboxEstadoReacoes(GetForegroundWindow() == frente, GetFocus() == foco);
                    int NoJogo(JsonObject e) => (int?)e["no_jogo"]?["pinturas"] ?? 0;
                    depois["pinturas_no_jogo_em_1s"] = NoJogo(depois) - NoJogo(antes);
                    int Soma(JsonObject e) => e["lives"]!.AsArray().Sum(l => (int)l!["pinturas"]!);
                    depois["pinturas_em_1s"] = Soma(depois) - Soma(antes);
                    int Quadros(JsonObject e) => e["lives"]!.AsArray().Sum(l => (int)l!["quadros"]!);
                    depois["quadros_em_1s"] = Quadros(depois) - Quadros(antes); // só os desenhos em que um emote mudou de quadro
                    return depois;
                }
                case "exemplo": MostrarExemploDeReacoes(); break;
                case "foto":
                {
                    using var foto = _reacoesNoJogo?.Foto();
                    if (foto == null) return new JsonObject { ["erro"] = "nada desenhado sobre o jogo agora" };
                    foto.Save(resto, ImageFormat.Png);
                    break;
                }
                default: return new JsonObject { ["erro"] = $"reacoes: '{partes[0]}' nao existe" };
            }
        }
        catch (RecusaDaPonte r) { return new JsonObject { ["erro"] = "recusa: " + r.Frase }; }
        await Task.Delay(250); // o primeiro desenho
        return SandboxEstadoReacoes(GetForegroundWindow() == frente, GetFocus() == foco);
    }

    /// <summary>O mouse no meio da janela acha o que está atrás dela.</summary>
    static bool? SandboxAtravessa(JanelaDeReacoes j)
    {
        if (!j.AVista) return null;
        var r = j.RetanguloNaTela;
        return WindowFromPoint(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)) != j.Handle;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr janela, out uint afinidade);
    /// <summary>O controle com o teclado nesta thread, mesmo com o app atrás de outro programa.</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetFocus();

    JsonObject SandboxEstadoReacoes(bool mesmaFrente, bool mesmoFoco)
    {
        var palco = PalcoDaCasca?.SituacaoDasReacoes() ?? [];
        var situacao = PalcoSituacao();
        var lives = new JsonArray();
        foreach (var l in _links.Values.Where(l => !l.IAmSender))
        {
            string nome = _room?.Find(l.PeerId) is { } m ? NomeNaTela(m) : l.PeerNick;
            var s = situacao.FirstOrDefault(s => string.Equals(s.Nome, nome, StringComparison.OrdinalIgnoreCase));
            var j = palco.FirstOrDefault(p => p.Id == s?.Id);
            lives.Add(new JsonObject
            {
                ["dono"] = l.PeerNick, ["pode"] = _reacoesPorLigacao.TryGetValue(l.SessionId, out var r) && r.Pode, ["novo"] = _ligacaoDaNovidade == l.SessionId, ["a_vista"] = j.Quantas, ["pinturas"] = j.Pinturas, ["quadros"] = j.Quadros, ["janela"] = Ret(j.NaTela),
                ["emotes"] = new JsonArray([.. (j.Emotes ?? []).Select(e => (JsonNode)JsonValue.Create(e)!)]),
                ["video"] = s == null ? null : Ret(s.NaTela),
                ["dentro_do_video"] = s != null && !j.NaTela.IsEmpty && s.NaTela.Contains(j.NaTela),
                ["sobre_o_app"] = j.Janela != IntPtr.Zero && SandboxAcima(j.Janela, Handle),
                // com outro programa à frente do app (`palco <p> atras`), nem as mensagens nem o app podem passar por cima dele
                ["abaixo_da_intrusa"] = j.Janela != IntPtr.Zero && _sandboxIntrusa != IntPtr.Zero ? SandboxAcima(_sandboxIntrusa, j.Janela) && SandboxAcima(_sandboxIntrusa, Handle) : null,
            });
        }
        return new JsonObject
        {
            ["pessoa"] = TestRole, ["mesma_frente"] = mesmaFrente, ["mesmo_foco"] = mesmoFoco, ["estado"] = EstadoDasReacoes(), ["aceitas"] = _reacoesDoHost.Aceitas, ["recusadas"] = _reacoesDoHost.Recusadas, ["lives"] = lives, ["apresentadas"] = _state.ReacoesApresentadas, ["animar_emotes"] = AnimarEmotes,
            ["no_jogo"] = _reacoesNoJogo is { } n ? new JsonObject { ["a_vista"] = n.NaPilha, ["pinturas"] = n.Pinturas, ["janela"] = Ret(n.AVista ? n.RetanguloNaTela : Rectangle.Empty), ["trabalhando"] = n.Trabalhando, ["motivo"] = n.Motivo, ["fora_da_captura"] = GetWindowDisplayAffinity(n.Handle, out uint a) && a == 0x11, ["clique_atravessa"] = SandboxAtravessa(n) } : null,
        };
    }
}

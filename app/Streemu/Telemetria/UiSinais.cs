using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Streemu.Telemetria;

/// <summary>
/// Sinais da interface para a telemetria (plano das Configurações, F0): em que tela a pessoa está, o tempo de abrir uma página, os objetos
/// GDI/USER do processo e a origem das exceções da thread da tela. Existe porque o relato "a interface trava, quase sempre nas Configurações"
/// não podia ser confirmado: o app não sabia dizer a tela.
/// Regra 9: só números e nomes de uma lista fechada (o <c>SideView</c> da barra e as categorias das Configurações, em minúsculas e sem acento);
/// nunca título de janela, texto da pessoa, mensagem de exceção nem caminho de arquivo. Nada aqui lê controle WinForms: a tela atual é um campo
/// <c>volatile</c> que a thread da interface escreve e o <see cref="Vigia"/> (outra thread) só lê. Nada de WMI e nenhum timer novo.
/// </summary>
public static class UiSinais
{
    /// <summary>Quem grava o evento (a sessão da telemetria). Nulo antes de a telemetria ligar e nos testes: então nada é gravado, mas o campo da tela continua certo.</summary>
    public static Action<string, JsonObject>? Emitir { get; set; }

    /// <summary>Tela e categoria juntas, imutável: quem lê de outra thread (o Vigia) pega as duas de uma vez, sem ver uma metade nova e outra velha.</summary>
    public sealed record Vista(string Tela, string Pagina);

    static volatile Vista _vista = new("inicio", "");
    public const int MaxTelasPorMinuto = 30;
    static long _janelaDesde; // só a thread da interface escreve estes três
    static int _naJanela;
    static int _suprimidos;

    /// <summary>A vista à frente (tela = valor do <c>SideView</c> em minúsculas; página = categoria das Configurações, ou vazio). Uma leitura de campo, de qualquer thread.</summary>
    public static Vista Atual => _vista;
    public static string TelaAtual => _vista.Tela;
    public static string PaginaAtual => _vista.Pagina;

    /// <summary>Quantas trocas o teto cortou e ainda não foram contadas num evento (só para os testes).</summary>
    public static int SuprimidosPendentes => _suprimidos;

    /// <summary>O app está fechando a telemetria: nada mais é gravado (nenhum <c>tela</c> depois do <c>sessao_fim</c>).</summary>
    public static void Desligar() => Emitir = null;

    /// <summary>As categorias das Configurações como entram na telemetria. Nome que não está aqui vira "outra": nunca texto livre.</summary>
    public static string NomeDaPagina(string categoria) => categoria switch
    {
        "Perfil" => "perfil", "Aparência" => "aparencia", "Assistir" => "assistir", "Notificações" => "notificacoes",
        "Conexão" => "conexao", "Sistema" => "sistema", "Diagnóstico" => "diagnostico", _ => "outra",
    };

    /// <summary>As abas das Configurações na interface web (047, seção 4), como a página as chama. O <c>firewall</c> não é aba (é o botão de Sistema). É a lista fechada que a ponte aceita em <c>config.categoria</c>.</summary>
    public static readonly IReadOnlyList<string> PaginasWeb = ["perfil", "aparencia", "live", "assistir", "avisos", "sistema", "diagnostico"];

    /// <summary>A aba da web como entra na telemetria (mesmo vocabulário de <see cref="NomeDaPagina"/>; <c>live</c> é valor novo, porque a web separou Live de Aparência). Fora da lista vira "outra": nunca texto livre.</summary>
    public static string NomeDaPaginaWeb(string aba) => aba switch
    {
        "perfil" => "perfil", "aparencia" => "aparencia", "live" => "live", "assistir" => "assistir", "avisos" => "notificacoes",
        "sistema" => "sistema", "diagnostico" => "diagnostico", _ => "outra",
    };

    /// <summary>
    /// A tela (e, nas Configurações, a categoria) mudou. Só grava o evento <c>tela</c> quando algo mudou de fato. Chamado pela thread da interface.
    /// </summary>
    public static void Mudou(string tela, string pagina)
    {
        var antes = _vista;
        if (tela == antes.Tela && pagina == antes.Pagina) return;
        _vista = new Vista(tela, pagina); // o campo (lido pelo Vigia) sempre fica certo
        if (Emitir == null) return; // sem quem grave (antes de ligar ou fechando): não gasta o teto nem o contador de suprimidos
        // clique rápido entre telas não vira rajada de eventos: no máximo MaxTelasPorMinuto por minuto; o excedente não é gravado, mas é contado
        // e o próximo evento que sair leva "suprimidos": N
        long agora = Stopwatch.GetTimestamp();
        if (agora - _janelaDesde > Stopwatch.Frequency * 60) { _janelaDesde = agora; _naJanela = 0; }
        if (++_naJanela > MaxTelasPorMinuto) { _suprimidos++; return; }
        try
        {
            var o = new JsonObject { ["tela"] = tela };
            if (pagina.Length > 0) o["pagina"] = pagina;
            if (_suprimidos > 0) { o["suprimidos"] = _suprimidos; _suprimidos = 0; }
            Emitir?.Invoke("tela", o);
        }
        catch { /* telemetria nunca derruba a interface */ }
    }

    /// <summary>Quando a telemetria liga (depois da janela já ter uma tela): grava o evento <c>tela</c> com o que está à vista agora, para a linha do tempo não começar vazia.</summary>
    public static void Anunciar()
    {
        try
        {
            var v = _vista;
            var o = new JsonObject { ["tela"] = v.Tela };
            if (v.Pagina.Length > 0) o["pagina"] = v.Pagina;
            Emitir?.Invoke("tela", o);
        }
        catch { }
    }

    /// <summary>Abrir uma página levou <paramref name="ms"/> ms. Só vale a pena gravar o que passa do limite: abrir rápido é o normal e não precisa de evento.</summary>
    public const int LimiteAbrirMs = 50;

    /// <summary>
    /// Tempo de montar as Configurações (<c>montagem</c>, uma vez por sessão) ou de abrir uma categoria. Grava <c>abrir_pagina</c> com <c>pagina</c> e <c>ms</c>
    /// inteiro quando passa de <see cref="LimiteAbrirMs"/> (a montagem grava sempre: é uma só). Chamado pela thread da interface.
    /// </summary>
    public static void AbriuPagina(string pagina, double ms, bool web = false)
    {
        try
        {
            if (ms < LimiteAbrirMs && pagina != "montagem") return;
            var dados = new JsonObject { ["pagina"] = pagina, ["ms"] = (int)Math.Round(ms) };
            if (web) dados["interface"] = "web"; // separa a troca medida na página (clique até a pintura) da do WinForms (clique até o layout); sem o campo = WinForms
            Emitir?.Invoke("abrir_pagina", dados);
        }
        catch { }
    }

    // ---------- exceções da thread da tela ----------

    static int _errosUi;
    static int _errosUiGravados;
    /// <summary>Quantos eventos <c>erro_ui</c> uma sessão grava no máximo: uma exceção que repete a cada pintura não pode encher o disco nem o envio.</summary>
    public const int TetoErrosUi = 20;

    /// <summary>Exceções da thread da tela desde a última leitura (e zera). Vai no <c>telemetria_custo</c>.</summary>
    internal static int LerErrosUi() => Interlocked.Exchange(ref _errosUi, 0);

    /// <summary>
    /// O <c>Application.ThreadException</c> chegou: grava <c>erro_ui</c> só com o tipo da exceção e a classe e o método do primeiro quadro da pilha
    /// (lidos da própria pilha, nunca da mensagem), mais a tela à vista. Nunca lança, nunca abre janela.
    /// </summary>
    public static void ErroUi(Exception e)
    {
        try
        {
            Interlocked.Increment(ref _errosUi);
            var emitir = Emitir;
            if (emitir == null) return; // telemetria desligada ou ainda não ligou: não gasta o teto nem monta a pilha
            if (Interlocked.Increment(ref _errosUiGravados) > TetoErrosUi) return;
            var (classe, metodo) = PrimeiroQuadro(e);
            var v = _vista;
            var o = new JsonObject { ["tipo_excecao"] = NomeDoTipo(e.GetType()), ["tela"] = v.Tela };
            if (classe.Length > 0) o["classe"] = classe;
            if (metodo.Length > 0) o["metodo"] = metodo;
            if (v.Pagina.Length > 0) o["pagina"] = v.Pagina;
            emitir("erro_ui", o);
        }
        catch { }
    }

    static int _errosTarefa;
    static int _errosTarefaGravados;

    /// <summary>Exceções de tarefa não observadas desde a última leitura (e zera). Vai no <c>telemetria_custo</c> como <c>erros_tarefa</c>, separado do <c>erros_ui</c>.</summary>
    internal static int LerErrosTarefa() => Interlocked.Exchange(ref _errosTarefa, 0);

    /// <summary>
    /// Exceção de tarefa que ninguém observou (<c>TaskScheduler.UnobservedTaskException</c>): desempacota a primeira interna (sem interna, a própria),
    /// grava <c>erro_ui</c> com <c>origem: "tarefa"</c> (o da <c>ThreadException</c> não leva <c>origem</c>) e devolve a desempacotada para o log.
    /// Conta em <c>erros_tarefa</c>, nunca em <c>erros_ui</c>; o teto de 20 eventos por sessão é próprio (tarefa não gasta o da tela). Nunca lança, nem com nulo.
    /// </summary>
    public static Exception? ErroTarefa(AggregateException? e)
    {
        try
        {
            if (e == null) return null;
            Exception alvo = e.InnerExceptions.Count > 0 ? e.InnerExceptions[0] : e;
            Interlocked.Increment(ref _errosTarefa);
            var emitir = Emitir;
            if (emitir != null && Interlocked.Increment(ref _errosTarefaGravados) <= TetoErrosUi)
            {
                var (classe, metodo) = PrimeiroQuadro(alvo);
                var v = _vista;
                var o = new JsonObject { ["tipo_excecao"] = NomeDoTipo(alvo.GetType()), ["origem"] = "tarefa", ["tela"] = v.Tela };
                if (classe.Length > 0) o["classe"] = classe;
                if (metodo.Length > 0) o["metodo"] = metodo;
                if (v.Pagina.Length > 0) o["pagina"] = v.Pagina;
                emitir("erro_ui", o);
            }
            return alvo;
        }
        catch { return e; }
    }

    /// <summary>Classe e método do primeiro quadro da pilha da exceção (onde ela nasceu). Vazio se a pilha não existe.</summary>
    public static (string Classe, string Metodo) PrimeiroQuadro(Exception e)
    {
        try
        {
            var metodo = new StackTrace(e, fNeedFileInfo: false).GetFrame(0)?.GetMethod();
            if (metodo == null) return ("", "");
            return (metodo.DeclaringType is { } t ? NomeDoTipo(t) : "", metodo.Name);
        }
        catch { return ("", ""); }
    }

    static string NomeDoTipo(Type t)
    {
        string n = t.FullName ?? t.Name;
        return n.Length > 120 ? n[..120] : n;
    }

    // ---------- objetos GDI/USER e memória do processo ----------

    /// <summary>
    /// Objetos GDI e USER do processo (agora e o pico da sessão) e a memória residente, em MB. <c>GetGuiResources</c> e o contador do processo são leituras
    /// baratas do kernel, sem WMI. Vai no <c>telemetria_custo</c>, a cada 5 min.
    /// </summary>
    public static JsonObject Recursos()
    {
        var o = new JsonObject();
        try
        {
            var h = new IntPtr(-1); // o "processo atual" do Windows: sem criar objeto Process
            o["gdi"] = Util.Native.GetGuiResources(h, Util.Native.GR_GDIOBJECTS);
            o["gdi_max"] = Util.Native.GetGuiResources(h, Util.Native.GR_GDIOBJECTS_PEAK);
            o["user"] = Util.Native.GetGuiResources(h, Util.Native.GR_USEROBJECTS);
            o["user_max"] = Util.Native.GetGuiResources(h, Util.Native.GR_USEROBJECTS_PEAK);
            o["ws_mb"] = (int)(Environment.WorkingSet / 1048576);
            o["erros_ui"] = LerErrosUi();
            o["erros_tarefa"] = LerErrosTarefa();
        }
        catch { }
        return o;
    }
}

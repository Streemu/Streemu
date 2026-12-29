using System.Text.Json.Nodes;

namespace Streemu.Net;

/// <summary>
/// O que o resto do app precisa de uma sala do grupo (spec 019): uma conexão com conta (<see cref="GroupRoom"/>) ou várias juntas (<see cref="SalaUnida"/>).
/// Desde a spec 022 a sala antiga (com a senha do grupo) não existe mais. Os arquivos de <c>MainForm.*.cs</c> falam só com esta interface.
/// </summary>
public interface ISala : IDisposable
{
    string MyId { get; }
    bool Connected { get; }
    /// <summary>Verdadeiro só quando todas as salas estão conectadas e já mandaram a lista desta conexão: aí quem não aparece saiu mesmo do grupo.</summary>
    bool ListaRecebida => false;
    /// <summary>Última situação da sala, em português, para mostrar na tela.</summary>
    string Status { get; }
    /// <summary>Quem está online agora (com a folga que evita a lista piscar). NÃO inclui quem está offline: ver <see cref="Ausentes"/>.</summary>
    IReadOnlyList<Member> Members { get; }
    IEnumerable<Member> Friends { get; }
    /// <summary>Membros guardados do grupo que não estão conectados. Sempre vazia na sala antiga, que não guarda membros.</summary>
    IReadOnlyList<Ausente> Ausentes { get; }
    /// <summary>Atividades recentes do grupo, da mais nova para a mais antiga (no máximo 50; plano 019, etapa 9). Vazia na sala antiga, que não guarda nada.</summary>
    IReadOnlyList<Atividade> Atividades => Array.Empty<Atividade>();
    /// <summary>A lista de <see cref="Atividades"/> mudou (chegou a lista inicial ou uma atividade nova).</summary>
    event Action? AtividadesMudaram { add { } remove { } }
    /// <summary>Conta ao servidor uma atividade que só o app sabe: <c>assistindo</c> (com o <paramref name="alvo"/>, a conta de quem transmite) ou <c>filme</c>. Não faz nada na sala antiga.</summary>
    void EnviarAtividade(string tipo, string? alvo = null) { }
    /// <summary>Declara ao servidor a minha transmissão privada (o id da stream) ou, com <c>null</c>, que ela acabou. Só o servidor sabe: não é difundido ao grupo (spec 029, emenda A, 17.3.1). Não faz nada na sala antiga.</summary>
    void DeclararPrivada(string? id) { }
    /// <summary>O convidado abriu o player da privada da conta <paramref name="alvo"/>: conta ao servidor, que só aceita com convite entregue. Não faz nada na sala antiga.</summary>
    void EnviarAssistindoPrivada(string alvo, string id) { }
    /// <summary>Manda ao servidor o pulso de uso da conta (<see cref="PulsoDeUso"/>, spec 042, 7.7). Sem fila: sala desconectada não manda e não guarda. Não faz nada na sala antiga.</summary>
    Task EnviarUso(JsonObject pulso) => Task.CompletedTask;
    bool IsPresent(string id);
    Member? Find(string id);
    Member? FindByStream(string streamId);
    void SetNick(string nick);
    /// <summary>Repete o <c>ola</c> (e o estado da live) na conexão aberta: a chave do navegador chega depois da sala (<see cref="GroupRoom.AnunciarDeNovo"/>).</summary>
    void AnunciarDeNovo();
    void SetLive(LiveInfo? live);
    Task SendTo(string id, JsonObject msg);
    /// <summary>Manda só à conexão <paramref name="cx"/> (nulo: a qualquer uma, pela mesma sala) da conta <paramref name="id"/> (o <c>cx</c> do <c>de</c>; <see cref="GroupRoom.ChaveDoCx"/>). Salas falsas de teste caem no <see cref="SendTo"/>.</summary>
    Task SendToConexao(string id, string? cx, JsonObject msg) => SendTo(id, msg);
    Task SendTelemetryNow(IEnumerable<string> ids);

    event Action? Changed;
    /// <summary>Mensagem de um amigo: (id, apelido, mensagem).</summary>
    event Action<string, string, JsonObject>? Message;
    /// <summary>A sala não achou o destinatário (ele fechou o app): (id, mensagem que não foi entregue).</summary>
    event Action<string, JsonObject?>? Undeliverable;
    /// <summary>Alguém marcou um problema numa live em que estou, ou o admin pediu: enviar a telemetria já (spec 009).</summary>
    event Action? TelemetryNow;
    /// <summary>A sala com conta acabou para esta pessoa e NÃO reconecta: "removido" (o dono tirou do grupo), "sessao" (a sessão foi encerrada) ou
    /// "saiu" (saiu do grupo). A sala antiga nunca dispara isto.</summary>
    event Action<string>? Encerrada;
    /// <summary>O servidor mandou parar a MINHA transmissão (spec 029, E5; o texto não traz motivo). Pode chegar de novo, e uma vez por grupo. Padrão vazio: salas falsas de teste não precisam dele.</summary>
    event Action? EncerrarLive { add { } remove { } }
    /// <summary>O servidor avisa que a live desta conta (o id) acabou, para quem assiste fechar o player (spec 029, E5). Chega a todos do grupo, inclusive a quem não assiste.</summary>
    event Action<string>? LiveEncerrada { add { } remove { } }
    /// <summary>Os emotes do grupo mudaram: a versão nova (spec 061). Padrão vazio, como os de cima.</summary>
    event Action<int>? EmotesMudaram { add { } remove { } }
}

/// <summary>Membro do grupo que não está conectado agora (só a sala com conta sabe quem são). <paramref name="Visual"/>: a insígnia continua aparecendo, esmaecida, com a pessoa offline (spec 042, 6).</summary>
public sealed record Ausente(string Id, string Nick, VisualPublico? Visual = null);

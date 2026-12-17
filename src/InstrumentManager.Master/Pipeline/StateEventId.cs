using InstrumentManager.Messaging;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// EventId determinístico do <c>instrument.state</c> republicado: UUID v5 do instrumento e da versão.
/// Republicar a mesma versão dá o mesmo id, e a outbox não grava a segunda linha.
/// </summary>
public static class StateEventId
{
    // Namespace fixo do state republicado. Trocar o valor muda todos os ids e quebra a deduplicação.
    private static readonly Guid Namespace = new("0193c6a2-5d1e-7b4f-9a20-6e3f1c8d2b58");

    public static string For(Guid instrumentId, long version) =>
        NameBasedEventId.Create(Namespace, $"{instrumentId}\n{version}");
}

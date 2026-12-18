using InstrumentManager.Contracts;

namespace InstrumentManager.Master.Pipeline;

public static class OutboxTopics
{
    public static string For(string type) => type switch
    {
        EventTypes.InstrumentCreated or EventTypes.InstrumentUpdated or EventTypes.InstrumentStatusChanged =>
            Topics.InstrumentEvents,
        EventTypes.InstrumentState => Topics.InstrumentState,
        EventTypes.DqConflictDetected or EventTypes.DqResolved or EventTypes.DqShadowDivergenceDetected => Topics.Dq,
        _ => throw new InvalidOperationException($"Tipo '{type}' não tem tópico."),
    };
}

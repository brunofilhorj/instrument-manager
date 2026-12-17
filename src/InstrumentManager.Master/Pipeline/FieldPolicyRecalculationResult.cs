namespace InstrumentManager.Master.Pipeline;

/// <summary>Instrumentos recalculados numa rodada e quantos deles publicaram evento (o resultado mudou).</summary>
public sealed record FieldPolicyRecalculationResult(int Recalculated, int Published)
{
    public static FieldPolicyRecalculationResult None { get; } = new(0, 0);
}

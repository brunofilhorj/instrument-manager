namespace InstrumentManager.Domain.Registry;

/// <summary>Etapa atingida quando a issue fica aberta por <see cref="After"/>; avisa os destinatários (papel ou usuário).</summary>
public sealed record EscalationStep
{
    public EscalationStep(EscalationStage stage, TimeSpan after, IReadOnlyList<string> recipients)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        if (after <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(after), after, "Prazo da etapa deve ser positivo.");
        if (recipients.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Destinatário vazio.", nameof(recipients));

        Stage = stage;
        After = after;
        Recipients = recipients;
    }

    public EscalationStage Stage { get; }

    public TimeSpan After { get; }

    public IReadOnlyList<string> Recipients { get; }
}

using System.Threading.Channels;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Gancho do Registry.Client para a política de campo: cada versão nova acorda o recálculo. Avisos seguidos
/// viram um só, porque a rodada lê a versão em uso, não a do aviso.
/// </summary>
public sealed class FieldPolicyChangeSignal : IRegistryConfigObserver<FieldPolicySet>
{
    private readonly Channel<bool> _changes = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void OnChanged(RegistryConfigChange<FieldPolicySet> change) => _changes.Writer.TryWrite(true);

    /// <summary>Espera o próximo aviso, ou devolve na hora se já houver um pendente.</summary>
    public async Task WaitAsync(CancellationToken cancellationToken) =>
        await _changes.Reader.ReadAsync(cancellationToken);
}

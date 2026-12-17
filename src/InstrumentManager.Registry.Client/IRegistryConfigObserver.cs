namespace InstrumentManager.Registry.Client;

/// <summary>
/// Gancho para o host reagir a uma versão nova de um item do Registry, sem um segundo consumidor do
/// <c>im.admin.v1</c>. É avisado depois que <see cref="IRegistryConfig{T}.Current"/> já mostra a versão nova,
/// venha ela da carga da subida, da retentativa ou do evento. Roda dentro da atualização do item: deve só
/// sinalizar e voltar logo; trabalho demorado vai para um serviço de fundo do host.
/// </summary>
public interface IRegistryConfigObserver<T>
    where T : class
{
    void OnChanged(RegistryConfigChange<T> change);
}

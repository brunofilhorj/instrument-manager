namespace InstrumentManager.Admin.Api.Registry;

/// <summary>Atores que não são pessoas, gravados como autor ou na auditoria.</summary>
public static class RegistryActors
{
    /// <summary>Autor da carga inicial com os padrões do código.</summary>
    public const string Defaults = "system:registry-defaults";

    /// <summary>Quem ativa uma versão aprovada quando a vigência chega.</summary>
    public const string Scheduler = "system:registry-scheduler";
}

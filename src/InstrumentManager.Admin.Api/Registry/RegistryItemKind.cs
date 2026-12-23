namespace InstrumentManager.Admin.Api.Registry;

/// <summary>Tipos de configuração guardados no Registry (decisão 10 do design da Fase 1; 9 e 11 do design da Fase 2.1).</summary>
public enum RegistryItemKind
{
    SourceProfile,
    FieldPolicySet,
    CurationSla,
    RetentionPolicy,
    EnrichmentType,
    EnrichmentPolicy,
}

namespace InstrumentManager.Auth;

/// <summary>Políticas de autorização aplicadas nos endpoints das três APIs.</summary>
public static class AuthPolicies
{
    /// <summary>Qualquer chamada autenticada com audiência interna.</summary>
    public const string Internal = "Internal";

    /// <summary>Consulta do cadastro e leitura da configuração ativa (Registry.Client).</summary>
    public const string Read = "Read";

    /// <summary>Fila, decisão e relatório de curadoria.</summary>
    public const string Curate = "Curate";

    /// <summary>Propor e enviar versão do Registry.</summary>
    public const string ProposeRegistry = "ProposeRegistry";

    /// <summary>Aprovar ou rejeitar versão do Registry.</summary>
    public const string ApproveRegistry = "ApproveRegistry";

    /// <summary>Diário de eventos da Admin.Api (tela Eventos).</summary>
    public const string ReadEvents = "ReadEvents";

    /// <summary>Leitura operacional do Registry (admin, approver e o cliente de serviço).</summary>
    public const string ReadRegistry = "ReadRegistry";

    /// <summary>Relatório Shadow, usado na curadoria e no perfil da fonte.</summary>
    public const string ReadShadow = "ReadShadow";
}

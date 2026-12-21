using Microsoft.AspNetCore.Authorization;

namespace InstrumentManager.Auth;

/// <summary>A chamada precisa trazer a audiência <c>internal</c>. Parceiro fica de fora das APIs internas.</summary>
public sealed class InternalAudienceRequirement : IAuthorizationRequirement;

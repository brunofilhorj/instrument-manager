using System.Text.Json.Nodes;
using InstrumentManager.Auth;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace InstrumentManager.ApiDocs;

/// <summary>
/// Descreve o corpo do emissor local, com um exemplo pronto por usuário. O endpoint lê o corpo à mão
/// (JSON ou formulário), então o gerador não o descobre e a interface enviaria a chamada vazia.
/// </summary>
internal sealed class LocalTokenRequestTransformer : IOpenApiOperationTransformer
{
    private static readonly string[] Users =
        [LocalUsers.Admin, LocalUsers.Approver, LocalUsers.Curator, LocalUsers.Reader, LocalUsers.Partner];

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.OperationId != LocalTokenEndpoints.OperationName)
            return Task.CompletedTask;

        operation.RequestBody = new OpenApiRequestBody
        {
            Required = true,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["application/json"] = new()
                {
                    Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Required = new HashSet<string> { "user" },
                        Properties = new Dictionary<string, IOpenApiSchema>
                        {
                            ["user"] = new OpenApiSchema
                            {
                                Type = JsonSchemaType.String,
                                Enum = [.. Users.Select(user => JsonValue.Create(user))],
                            },
                        },
                    },
                    Examples = Users.ToDictionary(
                        user => user,
                        IOpenApiExample (user) => new OpenApiExample { Value = new JsonObject { ["user"] = user } }),
                },
            },
        };
        return Task.CompletedTask;
    }
}

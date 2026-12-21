using InstrumentManager.Quality.Notifications;

namespace InstrumentManager.Quality.Endpoints;

/// <summary>Falha esperada da central de notificações. Audiência ausente é 400; id desconhecido é 404.</summary>
public static class NotificationProblems
{
    public const string CodeExtension = "code";

    public static IResult For(NotificationError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Results.Problem(
            detail: error.Message,
            statusCode: error.Code == NotificationError.NotFoundCode
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { [CodeExtension] = error.Code });
    }
}

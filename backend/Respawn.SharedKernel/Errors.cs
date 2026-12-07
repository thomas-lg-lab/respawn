namespace Respawn.SharedKernel;

/// <summary>The one error format of the API, whichever module answers: {"error": {"code", "message"}}.</summary>
public sealed record ErrorResponse(ErrorBody Error)
{
    public ErrorResponse(ApiError error)
        : this(new ErrorBody(error.Code, error.Message))
    {
    }
}

/// <summary>A stable code a client can act on, and an English message for logs and direct callers.</summary>
public sealed record ErrorBody(string Code, string Message);

/// <summary>A refusal the API answers: its status, its code and its message. Each one is declared once, as a static
/// field of the module or the host that answers it; the README's table of codes is checked against those fields
/// (one made anywhere else would go unchecked). A class, not a record: no <c>with</c> to change a declared one's
/// status or code.</summary>
public sealed class ApiError(int status, string code, string message)
{
    public int Status { get; } = status;

    public string Code { get; } = code;

    public string Message { get; } = message;

    /// <summary>The same refusal saying more than its declared message (which fields, which length).</summary>
    public ApiError Saying(string message) => new(Status, Code, message);
}

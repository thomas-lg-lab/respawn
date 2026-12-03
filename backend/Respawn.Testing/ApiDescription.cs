using System.Text.Json;

namespace Respawn.Testing;

/// <summary>The description the API serves, read the way the tests check it: the statuses of a route,
/// the fields of a schema, the words of an enum.</summary>
internal sealed class ApiDescription(JsonElement document)
{
    public JsonElement Document { get; } = document;

    public JsonElement Paths => Document.GetProperty("paths");

    public JsonElement Schemas => Document.GetProperty("components").GetProperty("schemas");

    public static async Task<ApiDescription> ReadAsync(HttpClient client) =>
        new(await client.GetAsync("/api/v1/openapi.json").JsonAsync());

    /// <summary>A route of the description, by its path and its method in lower case.</summary>
    public JsonElement Operation(string path, string method = "get") => Paths.GetProperty(path).GetProperty(method);

    /// <summary>The statuses a route answers, in order.</summary>
    public string[] Statuses(string path, string method = "get") =>
        [.. Operation(path, method).GetProperty("responses").EnumerateObject().Select(response => response.Name).Order(StringComparer.Ordinal)];

    /// <summary>The schema a route answers with a status, by its name.</summary>
    public string? Answer(string path, string status, string method = "get") =>
        Operation(path, method).GetProperty("responses").GetProperty(status).GetProperty("content").GetProperty("application/json")
            .GetProperty("schema").GetProperty("$ref").GetString()?.Split('/')[^1];

    /// <summary>The names of a route's parameters, in their order.</summary>
    public string[] Parameters(string path, string method = "get") =>
        [.. Operation(path, method).GetProperty("parameters").EnumerateArray().Select(parameter => parameter.GetProperty("name").GetString()!)];

    /// <summary>The fields of a schema, in their order, as the wire spells them.</summary>
    public string[] Fields(string schema) =>
        [.. Schemas.GetProperty(schema).GetProperty("properties").EnumerateObject().Select(field => field.Name)];

    /// <summary>A field of a schema.</summary>
    public JsonElement Field(string schema, string field) =>
        Schemas.GetProperty(schema).GetProperty("properties").GetProperty(field);

    /// <summary>The format a field is said to have (<c>date</c>, <c>date-time</c>...), or null.</summary>
    public string? Format(string schema, string field) =>
        Field(schema, field).TryGetProperty("format", out var format) ? format.GetString() : null;

    /// <summary>The words a field may hold, in their order.</summary>
    public string[] Words(string schema, string field) =>
        [.. Field(schema, field).GetProperty("enum").EnumerateArray().Select(word => word.GetString() ?? "")];

    /// <summary>Every route of the description, as "METHOD /path".</summary>
    public IEnumerable<(string Method, string Path, JsonElement Operation)> Operations() =>
        from path in Paths.EnumerateObject()
        from operation in path.Value.EnumerateObject()
        where operation.Value.ValueKind == JsonValueKind.Object && operation.Value.TryGetProperty("responses", out _)
        select (operation.Name.ToUpperInvariant(), path.Name, operation.Value);
}

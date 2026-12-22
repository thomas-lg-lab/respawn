namespace Respawn.SharedKernel;

/// <summary>
/// Marks a route that answers a browser session only, never a token of the public API, even though it only reads:
/// one that starts linking an account to another site, or that lists or makes the tokens themselves. A token is
/// refused there as on a route that writes (403 <c>read_only_token</c>).
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class SessionOnlyAttribute : Attribute;

using System;

namespace System.Security.Claims;

public static class ClaimTypes
{
    const string Prefix = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/";
    public const string Name = Prefix + "name";
    public const string NameIdentifier = Prefix + "nameidentifier";
    public const string Role = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";
}

public sealed class Claim
{
    public Claim(string type, string value)
    {
        Type = type ?? throw new ArgumentNullException(nameof(type));
        Value = value ?? throw new ArgumentNullException(nameof(value));
    }

    public string Type { get; }
    public string Value { get; }
}

public sealed class ClaimsIdentity
{
    readonly Claim[] _claims;
    public ClaimsIdentity() : this(Array.Empty<Claim>(), null) { }

    public ClaimsIdentity(Claim[] claims, string authenticationType)
    {
        _claims = claims ?? throw new ArgumentNullException(nameof(claims));
        AuthenticationType = authenticationType;
    }

    public string AuthenticationType { get; }
    public bool IsAuthenticated => !string.IsNullOrEmpty(AuthenticationType);
    public string Name => FindFirst(ClaimTypes.Name)?.Value;
    public ReadOnlySpan<Claim> Claims => _claims;

    public Claim FindFirst(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        foreach (var claim in _claims)
            if (claim.Type.Equals(type, StringComparison.OrdinalIgnoreCase)) return claim;
        return null;
    }

    public bool HasClaim(string type, string value)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(value);
        foreach (var claim in _claims)
            if (claim.Type.Equals(type, StringComparison.OrdinalIgnoreCase) && claim.Value == value) return true;
        return false;
    }
}

/// <summary>A single identity valid for the current request.</summary>
public sealed class ClaimsPrincipal
{
    internal static readonly ClaimsPrincipal Anonymous = new(new ClaimsIdentity());

    public ClaimsPrincipal(ClaimsIdentity identity) =>
        Identity = identity ?? throw new ArgumentNullException(nameof(identity));

    public ClaimsIdentity Identity { get; }
    public ReadOnlySpan<Claim> Claims => Identity.Claims;
    public Claim FindFirst(string type) => Identity.FindFirst(type);
    public bool HasClaim(string type, string value) => Identity.HasClaim(type, value);
    public bool IsInRole(string role) => HasClaim(ClaimTypes.Role, role);
}

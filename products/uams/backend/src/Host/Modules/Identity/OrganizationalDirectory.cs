namespace Uams.Host.Modules.Identity;

public enum OrganizationalAuthStatus
{
    NotConfigured,
    Authenticated,
    InvalidCredentials,
    NotFound,
    Disabled,
    Expired
}

public sealed record OrganizationalDirectoryUser(string Username, string DisplayName, bool IsActive, DateTime? ExpiresAtUtc);
public sealed record OrganizationalAuthResult(OrganizationalAuthStatus Status, OrganizationalDirectoryUser? User = null);

public interface IOrganizationalDirectory
{
    Task<OrganizationalAuthResult> AuthenticateAsync(string username, string password, CancellationToken ct = default);
    Task<OrganizationalAuthResult> LookupAsync(string username, CancellationToken ct = default);
}

/// <summary>
/// Default adapter used until the organization supplies federation/LDAPS connection settings.
/// Production never simulates a successful organizational login.
/// </summary>
public sealed class NotConfiguredOrganizationalDirectory : IOrganizationalDirectory
{
    public Task<OrganizationalAuthResult> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
        Task.FromResult(new OrganizationalAuthResult(OrganizationalAuthStatus.NotConfigured));

    public Task<OrganizationalAuthResult> LookupAsync(string username, CancellationToken ct = default) =>
        Task.FromResult(new OrganizationalAuthResult(OrganizationalAuthStatus.NotConfigured));
}

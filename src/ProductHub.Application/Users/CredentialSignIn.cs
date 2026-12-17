namespace ProductHub.Application.Users;

public sealed record SignedInAccount(Guid Id, string Email, string DisplayName, string Role);

public interface IAccountCredentials
{
    Task<SignedInAccount?> VerifyAsync(string normalizedEmail, string password, CancellationToken ct);
}

public sealed class CredentialSignIn(IAccountCredentials accounts)
{
    public Task<SignedInAccount?> VerifyAsync(string email, string password, CancellationToken ct) =>
        accounts.VerifyAsync(email.Trim().ToLowerInvariant(), password, ct);
}

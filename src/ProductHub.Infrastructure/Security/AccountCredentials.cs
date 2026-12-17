using Microsoft.EntityFrameworkCore;
using ProductHub.Application.Users;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Infrastructure.Security;

internal sealed class AccountCredentials(ProductHubDbContext db) : IAccountCredentials
{
    public async Task<SignedInAccount?> VerifyAsync(string normalizedEmail, string password, CancellationToken ct)
    {
        var user = await db.AppUsers.AsNoTracking().SingleOrDefaultAsync(x => x.Email == normalizedEmail, ct);
        return user is null || !PasswordService.Verify(password, user.PasswordHash)
            ? null
            : new(user.Id, user.Email, user.DisplayName, user.Role.ToString());
    }
}

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Authentication;

/// <summary>
/// Validates authenticated account security claims
/// against fresh persisted account state.
///
/// This guard does not replace area authorization
/// or transaction coordination.
/// </summary>
internal static class LiveAccountGuard
{
    public static async Task<Guid> RequireAsync(
        ClaimsPrincipal principal,
        AppDbContext db,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (principal.Identity?.IsAuthenticated != true)
        {
            throw AppException.Unauthorized(
                "Authentication is required.");
        }

        var rawUserId =
            principal.FindFirstValue(
                JwtRegisteredClaimNames.Sub)
            ?? principal.FindFirstValue(
                ClaimTypes.NameIdentifier);

        var rawRole =
            principal.FindFirstValue(ClaimTypes.Role)
            ?? principal.FindFirstValue("role");

        var rawTokenVersion =
            principal.FindFirstValue("token_version");

        if (!Guid.TryParse(rawUserId, out var userId)
            || userId == Guid.Empty
            || !UserRoleParsing.TryParse(
                rawRole, out var role)
            || !int.TryParse(
                rawTokenVersion, out var tokenVersion))
        {
            throw AppException.Unauthorized(
                "Authenticated security claims are invalid.");
        }

        var account = await db.AppUsers
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new
            {
                user.IsActive,
                user.Role,
                user.TokenVersion
            })
            .SingleOrDefaultAsync(ct);

        if (account is null
            || !account.IsActive
            || account.Role != role
            || !string.Equals(
                rawRole,
                account.Role.ToString(),
                StringComparison.Ordinal)
            || account.TokenVersion != tokenVersion)
        {
            throw AppException.Unauthorized(
                "Access token has been revoked.");
        }

        return userId;
    }
}

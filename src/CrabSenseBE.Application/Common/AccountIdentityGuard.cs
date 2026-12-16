using System.ComponentModel.DataAnnotations;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Validates account identifiers consistently across
/// registration and account profile mutations.
/// </summary>
internal sealed class AccountIdentityGuard
{
    // Accept local numbers and international numbers. Keep the leading zero or +.
    public static string? NormalizePhone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var number = value.Trim().Replace(" ", "").Replace("-", "").Replace(".", "");
        if (!System.Text.RegularExpressions.Regex.IsMatch(number,
                @"\A(?:0[1-9][0-9]{8,9}|\+84[1-9][0-9]{8,9}|\+(?!84)[1-9][0-9]{7,14})\z"))
            throw AppException.BadRequest("Invalid phone number. Example: 0912345678 or +84912345678.");
        return number;
    }

    private readonly IUnitOfWork _uow;

    public AccountIdentityGuard(IUnitOfWork uow)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));
    }

    /// <summary>
    /// Normalizes a username without changing its stored casing.
    /// </summary>
    public static string NormalizeUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            throw AppException.BadRequest(
                "Username is required.");
        }

        return username.Trim();
    }

    /// <summary>
    /// Normalizes and validates an email address.
    /// </summary>
    public static string NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw AppException.BadRequest(
                "Email is required.");
        }

        var normalizedEmail =
            email.Trim().ToLowerInvariant();

        if (!new EmailAddressAttribute()
                .IsValid(normalizedEmail))
        {
            throw AppException.BadRequest(
                "Invalid email format.");
        }

        return normalizedEmail;
    }

    /// <summary>
    /// Rejects identifiers already used as another
    /// account's username or email address.
    ///
    /// Inactive accounts retain their identifiers.
    /// </summary>
    public async Task RequireAvailableIdentifierAsync(
        string identifier,
        Guid? excludedUserId,
        CancellationToken ct = default)
    {
        var normalizedIdentifier =
            identifier.Trim().ToLowerInvariant();

        var exists = await _uow.Users.AnyAsync(
            user =>
                user.Id != excludedUserId
                && (
                    user.Username.Trim().ToLower()
                        == normalizedIdentifier
                    || user.Email.Trim().ToLower()
                        == normalizedIdentifier
                ),
            ct);

        if (exists)
        {
            throw AppException.Conflict(
                "Username or email is already in use.");
        }
    }
}

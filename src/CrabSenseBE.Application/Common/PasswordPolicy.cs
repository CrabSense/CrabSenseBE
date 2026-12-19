namespace CrabSenseBE.Application.Common;

internal static class PasswordPolicy
{
    internal static void ValidateReplacement(string? password)
    {
        if (password is null || password.Trim().Length < 8)
            throw AppException.BadRequest("The new password must contain at least 8 characters.");

        // BCrypt processes at most 72 UTF-8 bytes.
        if (System.Text.Encoding.UTF8.GetByteCount(password) > 72)
            throw AppException.BadRequest("The new password must be at most 72 UTF-8 bytes.");
    }
}

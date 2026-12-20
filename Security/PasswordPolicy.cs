using System;
using System.Linq;

namespace EnterpriseContentOrganizerAPI.Security
{
    /// <summary>Shared password rules for account creation and password changes.
    /// Requires at least 8 characters, uppercase, lowercase, digit and symbol.
    /// </summary>
    public static class PasswordPolicy
    {
        public static bool IsValid(string password)
        {
            if (string.IsNullOrEmpty(password) || password.Length < 8) return false;
            return password.Any(char.IsUpper)
                && password.Any(char.IsLower)
                && password.Any(char.IsDigit)
                && password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c));
        }

        public const string RequirementMessage =
            "Password must be at least 8 characters and include an uppercase letter, a lowercase letter, a number and a special character.";
    }
}

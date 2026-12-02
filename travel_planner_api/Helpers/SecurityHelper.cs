using System.Security.Cryptography;
using System.Text;

namespace TravelPlannerAPI.Helpers
{
    public static class SecurityHelper
    {
        // Explicit marker distinguishes enhanced BCrypt from standard BCrypt hashes.
        private const string BcryptPrefix = "bcrypt-sha384:";

        public static string HashPassword(string password)
        {
            return BcryptPrefix + BCrypt.Net.BCrypt.EnhancedHashPassword(password, workFactor: 12);
        }

        public static bool IsLegacyHash(string hash) =>
            hash.Length == 64 && hash.All(Uri.IsHexDigit);

        public static bool VerifyPassword(string password, string hash)
        {
            if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(hash)) return false;
            if (IsLegacyHash(hash))
            {
                var actual = SHA256.HashData(Encoding.UTF8.GetBytes(password));
                return CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(hash));
            }
            try
            {
                return hash.StartsWith(BcryptPrefix, StringComparison.Ordinal)
                    ? BCrypt.Net.BCrypt.EnhancedVerify(password, hash[BcryptPrefix.Length..])
                    : BCrypt.Net.BCrypt.Verify(password, hash);
            }
            catch (BCrypt.Net.SaltParseException) { return false; }
            catch (ArgumentException) { return false; }
        }
    }
}

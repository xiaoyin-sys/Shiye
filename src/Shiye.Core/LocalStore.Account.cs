using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Shiye.Core;

public sealed partial class LocalStore
{
    private const int PasswordRounds = 600_000;

    public bool HasAccount => Username is not null;

    public string? Username
    {
        get
        {
            lock (_gate)
            {
                using var cmd = Command("SELECT username FROM account");
                return cmd.ExecuteScalar() as string;
            }
        }
    }

    public void Register(string username, string password, bool remember)
    {
        username = Clean(username, "账号", 32);
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 8 or > 128)
            throw new ArgumentException("密码需要 8 至 128 个字符，不能全为空格。");

        lock (_gate)
        {
            if (HasAccount)
                throw new InvalidOperationException("本机已有账号，请直接登录。");

            var salt = RandomNumberGenerator.GetBytes(16);
            var hash = HashPassword(password, salt, PasswordRounds);
            var session = CreateSession(remember, salt);
            using var cmd = Command("""
                INSERT INTO account(id, username, salt, rounds, password_hash, session_blob, session_hash)
                VALUES (1, $username, $salt, $rounds, $hash, $blob, $sessionHash)
                """, ("$username", username), ("$salt", salt), ("$rounds", PasswordRounds),
                ("$hash", hash), ("$blob", session.Blob), ("$sessionHash", session.Hash));

            // The fixed primary key also rejects simultaneous registrations from two processes.
            try
            {
                cmd.ExecuteNonQuery();
                _authenticated = true;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                throw new InvalidOperationException("本机已有账号，请直接登录。", ex);
            }
        }
    }

    public bool Login(string username, string password, bool remember)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(username) || password is null or { Length: < 8 or > 128 })
                return false;

            using var cmd = Command("SELECT username, salt, rounds, password_hash FROM account");
            using var row = cmd.ExecuteReader();
            if (!row.Read() || !string.Equals(username.Trim(), row.GetString(0), StringComparison.Ordinal))
                return false;

            var salt = (byte[])row[1];
            var hash = HashPassword(password, salt, row.GetInt32(2));
            if (!CryptographicOperations.FixedTimeEquals(hash, (byte[])row[3]))
                return false;

            row.Close();
            var session = CreateSession(remember, salt);
            using var update = Command("UPDATE account SET session_blob = $blob, session_hash = $hash",
                ("$blob", session.Blob), ("$hash", session.Hash));
            update.ExecuteNonQuery();
            _authenticated = true;
            return true;
        }
    }

    public bool TryResume()
    {
        lock (_gate)
        {
            using var cmd = Command("SELECT salt, session_blob, session_hash FROM account");
            using var row = cmd.ExecuteReader();
            if (!row.Read() || row.IsDBNull(1) || row.IsDBNull(2))
                return false;

            byte[]? token = null;
            try
            {
                token = ProtectedData.Unprotect((byte[])row[1], (byte[])row[0], DataProtectionScope.CurrentUser);
                if (CryptographicOperations.FixedTimeEquals(SHA256.HashData(token), (byte[])row[2]))
                {
                    _authenticated = true;
                    return true;
                }
            }
            catch (CryptographicException)
            {
                // A damaged token or a different Windows profile requires password login.
            }
            finally
            {
                if (token != null)
                    CryptographicOperations.ZeroMemory(token);
            }
            row.Close();
            Logout();
            return false;
        }
    }

    public void Logout()
    {
        lock (_gate)
        {
            using var cmd = Command("UPDATE account SET session_blob = NULL, session_hash = NULL");
            cmd.ExecuteNonQuery();
            _authenticated = false;
        }
    }

    private static byte[] HashPassword(string password, byte[] salt, int rounds) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, rounds, HashAlgorithmName.SHA256, 32);

    // DPAPI wraps a random session credential bound to the current Windows user and this account.
    // Passwords and password-derived material are never used as reusable session tokens.
    private static (byte[]? Blob, byte[]? Hash) CreateSession(bool remember, byte[] salt)
    {
        if (!remember)
            return (null, null);

        var token = RandomNumberGenerator.GetBytes(32);
        try
        {
            return (ProtectedData.Protect(token, salt, DataProtectionScope.CurrentUser), SHA256.HashData(token));
        }
        catch (CryptographicException ex)
        {
            throw new InvalidOperationException("Windows 无法保护登录凭据，请取消「记住登录」后重试。", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(token);
        }
    }
}

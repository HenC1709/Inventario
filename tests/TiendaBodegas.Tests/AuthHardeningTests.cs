using System.IO;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Security regression tests for AUD-017 verifying OWASP 600k PBKDF2 defaults + legacy verification,
/// constant-work dummy hashing without double PBKDF2, password complexity enforcement, and
/// persistent 5-attempt / 15-minute login lockout across restarts.
/// </summary>
public class AuthHardeningTests : IDisposable
{
    private readonly string _tempDirectory;

    public AuthHardeningTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowAud017Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void Pbkdf2PasswordHasher_DefaultsTo600kIterations_AndVerifiesLegacy210kHashes()
    {
        var modernHasher = new Pbkdf2PasswordHasher();
        var modernHash = modernHasher.Hash("StockFlow2026!");
        Assert.StartsWith("PBKDF2$600000$", modernHash, StringComparison.Ordinal);
        Assert.True(modernHasher.Verify("StockFlow2026!", modernHash));
        Assert.False(modernHasher.Verify("WrongPass2026!", modernHash));

        // Legacy 210k hashes stored in existing databases must continue verifying cleanly.
        var legacyHasher = new Pbkdf2PasswordHasher(210_000);
        var legacyHash = legacyHasher.Hash("ClaveLegacy1");
        Assert.StartsWith("PBKDF2$210000$", legacyHash, StringComparison.Ordinal);
        Assert.True(modernHasher.Verify("ClaveLegacy1", legacyHash));
    }

    [Theory]
    [InlineData("")]
    [InlineData("        ")]
    [InlineData("   a1   ")]
    [InlineData("123456")]
    [InlineData("12345678")]
    [InlineData("abcdefgh")]
    [InlineData("emp123")]
    [InlineData("aaaaaaa1")]
    public void RegisterInitialAdministrator_RejectsWeakOrBlankPasswords(string weakPassword)
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var users = new SqliteUserRepository(context);
        var auth = new AuthManager(users, new Pbkdf2PasswordHasher(10_000), _tempDirectory);

        Assert.Throws<InvalidOperationException>(() =>
            auth.RegisterInitialAdministrator("admin", "Empleador", weakPassword));
    }

    [Fact]
    public void Login_NonExistentUser_PerformsSingleConstantWorkVerifyWithoutCallingHash()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var users = new SqliteUserRepository(context);
        var spyHasher = new CountingHasher();
        var auth = new AuthManager(users, spyHasher, _tempDirectory);

        var hashesBeforeLogin = spyHasher.HashCalls;
        var verifiesBeforeLogin = spyHasher.VerifyCalls;

        Assert.Throws<InvalidOperationException>(() => auth.Login("usuario_inexistente", "Cualquier1"));

        Assert.Equal(hashesBeforeLogin, spyHasher.HashCalls);
        Assert.Equal(verifiesBeforeLogin + 1, spyHasher.VerifyCalls);
    }

    [Fact]
    public void Login_LocksOutAccountAfterFiveFailures_PersistsAcrossRestart_AndUnlocksAfter15MinutesOrAdminReset()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var users = new SqliteUserRepository(context);
        var hasher = new Pbkdf2PasswordHasher(10_000);
        var currentUtc = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

        var auth = new AuthManager(users, hasher, _tempDirectory, () => currentUtc);
        auth.RegisterInitialAdministrator("admin", "Empleador", "AdminClave1");
        var seller = auth.CreateUser("cajero", "Cajero Uno", "Cajero123", UserRole.Seller);
        auth.Logout();

        // 4 consecutive failures stay unlocked with generic message
        for (var i = 0; i < 4; i++)
        {
            var ex = Assert.Throws<InvalidOperationException>(() => auth.Login("cajero", "MalaClave9"));
            Assert.Equal("Usuario o contraseña incorrectos.", ex.Message);
        }

        // 5th consecutive failure triggers 15-minute persisted lockout
        var lockEx = Assert.Throws<InvalidOperationException>(() => auth.Login("cajero", "MalaClave9"));
        Assert.Contains("bloqueada", lockEx.Message, StringComparison.OrdinalIgnoreCase);

        // Restarted AuthManager against the same SQLite DB must keep rejecting even the valid password
        var restartedAuth = new AuthManager(users, hasher, _tempDirectory, () => currentUtc);
        var stillLockedEx = Assert.Throws<InvalidOperationException>(() => restartedAuth.Login("cajero", "Cajero123"));
        Assert.Contains("bloqueada", stillLockedEx.Message, StringComparison.OrdinalIgnoreCase);

        // Admin resetting the seller's password clears the lockout immediately
        restartedAuth.Login("admin", "AdminClave1");
        restartedAuth.ResetPassword(seller.Id, "NuevaClave9");
        restartedAuth.Logout();
        var unlockedSeller = restartedAuth.Login("cajero", "NuevaClave9");
        Assert.Equal(seller.Id, unlockedSeller.Id);
        restartedAuth.Logout();

        // Lock again and verify natural expiration after 15 minutes
        for (var i = 0; i < 5; i++)
            Assert.Throws<InvalidOperationException>(() => restartedAuth.Login("cajero", "MalaClave9"));

        currentUtc = currentUtc.AddMinutes(15).AddSeconds(1);
        var recovered = restartedAuth.Login("cajero", "NuevaClave9");
        Assert.Equal(0, recovered.FailedLoginAttempts);
        Assert.Null(recovered.LoginLockedUntilUtc);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class CountingHasher : IPasswordHasher
    {
        private readonly Pbkdf2PasswordHasher _inner = new(1_000);
        public int HashCalls { get; private set; }
        public int VerifyCalls { get; private set; }

        public string Hash(string password)
        {
            HashCalls++;
            return _inner.Hash(password);
        }

        public bool Verify(string password, string storedHash)
        {
            VerifyCalls++;
            return _inner.Verify(password, storedHash);
        }
    }
}

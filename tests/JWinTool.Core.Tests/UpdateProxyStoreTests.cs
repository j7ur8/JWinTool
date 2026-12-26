using System.Security.Cryptography;

using JWinTool.Core.Updates;

namespace JWinTool.Core.Tests;

public class UpdateProxyStoreTests
{
    private const string SettingsPath = "AppData/Roaming/JWinTool/update-proxy.json";

    /// <summary>
    /// A reversible stand-in so the tests do not depend on the logged-in
    /// Windows profile; the real store uses DPAPI.
    /// </summary>
    private sealed class FakeProtector : IUpdateProxyProtector
    {
        public string Protect(string plaintext) => "p:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plaintext));

        public string Unprotect(string protectedValue) =>
            protectedValue.StartsWith("p:", StringComparison.Ordinal)
                ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(protectedValue[2..]))
                : throw new CryptographicException("not protected by this test");
    }

    private static UpdateProxyStore Store(ScratchStore scratch) => new(scratch.Context, new FakeProtector());

    private static UpdateProxy Proxy(string scheme = "http") =>
        new(scheme, "127.0.0.1", 7890, "", "");

    [Fact]
    public void LivesUnderTheAppDataFolder()
    {
        using var scratch = new ScratchStore();

        Assert.Equal(Path.Combine(scratch.AppData, "JWinTool", "update-proxy.json"), Store(scratch).FilePath);
    }

    [Fact]
    public void NoFileMeansNoProxy()
    {
        using var scratch = new ScratchStore();

        Assert.Null(Store(scratch).Load());
    }

    [Fact]
    public void RoundTripsAProxyWithoutCredentials()
    {
        using var scratch = new ScratchStore();
        var store = Store(scratch);

        store.Save(Proxy("socks5"));
        var loaded = store.Load();

        Assert.Equal(new UpdateProxy("socks5", "127.0.0.1", 7890, "", ""), loaded);
    }

    [Fact]
    public void RoundTripsACredentialedProxy()
    {
        using var scratch = new ScratchStore();
        var store = Store(scratch);

        store.Save(new UpdateProxy("http", "proxy.example.com", 3128, "alice", "s3cret"));
        var loaded = store.Load();

        Assert.Equal("alice", loaded!.Username);
        Assert.Equal("s3cret", loaded.Password);
    }

    [Fact]
    public void ThePasswordIsNotWrittenInPlaintext()
    {
        using var scratch = new ScratchStore();

        Store(scratch).Save(new UpdateProxy("http", "proxy.example.com", 3128, "alice", "s3cret"));
        var content = scratch.Read(SettingsPath);

        Assert.DoesNotContain("s3cret", content, StringComparison.Ordinal);
        Assert.Contains("protectedPassword", content, StringComparison.Ordinal);
        Assert.Contains("p:", content, StringComparison.Ordinal);
    }

    [Fact]
    public void SavingNullRemovesTheFile()
    {
        using var scratch = new ScratchStore();
        var store = Store(scratch);

        store.Save(Proxy());
        Assert.True(File.Exists(Path.Combine(scratch.AppData, "JWinTool", "update-proxy.json")));
        store.Save(null);

        Assert.False(File.Exists(Path.Combine(scratch.AppData, "JWinTool", "update-proxy.json")));
        Assert.Null(store.Load());
    }

    [Fact]
    public void SavingNullWhenThereIsNoFileIsFine()
    {
        using var scratch = new ScratchStore();

        Store(scratch).Save(null);
    }

    [Fact]
    public void CorruptJsonIsAnErrorRatherThanADirectConnection()
    {
        using var scratch = new ScratchStore();
        scratch.Write(SettingsPath, "{ not json");

        var error = Assert.Throws<UpdateProxyException>(() => Store(scratch).Load());
        Assert.Contains("update-proxy.json", error.Message);
        Assert.Null(error.InnerException as UpdateProxyException);
    }

    [Fact]
    public void AnEmptyFileIsAnErrorRatherThanADirectConnection()
    {
        using var scratch = new ScratchStore();
        scratch.Write(SettingsPath, "");

        Assert.Throws<UpdateProxyException>(() => Store(scratch).Load());
    }

    [Fact]
    public void AnIncompleteSettingIsAnError()
    {
        using var scratch = new ScratchStore();
        scratch.Write(SettingsPath, """{"scheme":"http","host":"","port":7890}""");

        Assert.Throws<UpdateProxyException>(() => Store(scratch).Load());
    }

    [Fact]
    public void AUsernameWithoutAProtectedPasswordIsAnError()
    {
        using var scratch = new ScratchStore();
        scratch.Write(SettingsPath, """{"scheme":"http","host":"proxy.example.com","port":3128,"username":"alice"}""");

        Assert.Throws<UpdateProxyException>(() => Store(scratch).Load());
    }

    [Fact]
    public void APasswordThatCannotBeDecryptedIsAnError()
    {
        using var scratch = new ScratchStore();
        scratch.Write(
            SettingsPath,
            """{"scheme":"http","host":"proxy.example.com","port":3128,"username":"alice","protectedPassword":"Zm9yZWlnbg=="}""");

        Assert.Throws<UpdateProxyException>(() => Store(scratch).Load());
    }

    [Fact]
    public void TheRealProtectorRoundTripsAndNeverEqualsThePlaintext()
    {
        var protector = new DpapiUpdateProxyProtector();
        var protectedValue = protector.Protect("s3cret");

        Assert.NotEqual("s3cret", protectedValue);
        Assert.Equal("s3cret", protector.Unprotect(protectedValue));
    }
}

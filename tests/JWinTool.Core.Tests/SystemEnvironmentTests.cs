using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class SystemEnvironmentTests
{
    [Fact]
    public void ReadsBackWhatItWroteToTheUserEnvironment()
    {
        // Write targets HKCU\Environment, so Read has to read that store and not
        // the process block this run inherited — otherwise an applied profile
        // reads back as unset in every process that did not apply it.
        var name = "JWINTOOL_SELFTEST_" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        try
        {
            Assert.Null(SystemEnvironment.Read(name));

            SystemEnvironment.Write(name, "http://127.0.0.1:7890");
            Assert.Equal("http://127.0.0.1:7890", SystemEnvironment.Read(name));

            SystemEnvironment.Write(name, null);
            Assert.Null(SystemEnvironment.Read(name));
        }
        finally
        {
            SystemEnvironment.Write(name, null);
        }
    }
}

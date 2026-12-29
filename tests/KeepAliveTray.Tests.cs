using System;
using System.IO;
using KeepAliveTray;

public static class KeepAliveTrayTests
{
    private static int _passed;

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new Exception("ASSERT FAILED: " + msg);
        _passed++;
    }

    private static void TestQuoteAndNetworkHelpers()
    {
        Assert(NativeMethods.QuoteArg("simple") == "simple", "plain arg");
        Assert(NativeMethods.QuoteArg("a b") == "\"a b\"", "space arg");
        Assert(NativeMethods.QuoteArg("C:\\Program Files\\Test\\") == "\"C:\\Program Files\\Test\\\\\"", "trailing backslash");
        Assert(NativeMethods.QuoteArg("say \"hi\"") == "\"say \\\"hi\\\"\"", "embedded quotes");
        Assert(NativeMethods.BuildArguments(new[] { "--port", "18765", "--dir", "C:\\My Dir\\" }) == "--port 18765 --dir \"C:\\My Dir\\\\\"", "build arguments");

        string merged = RuntimeResolver.MergeNoProxyBypassList("127.0.0.1, example.local;LOCALHOST,corp.internal");
        Assert(merged == "localhost,127.0.0.1,::1,example.local,corp.internal", "merge no_proxy: " + merged);

        Assert(RuntimeResolver.TryNormalizeProxyUrl("127.0.0.1:7897", 18765) == "http://127.0.0.1:7897", "normalize bare host:port");
        Assert(RuntimeResolver.TryNormalizeProxyUrl("127.0.0.1:18765", 18765) == null, "reject self port");
        Assert(RuntimeResolver.TryNormalizeProxyUrl("socks5://127.0.0.1:10808", 18765) == "socks5://127.0.0.1:10808", "normalize socks5");
        Assert(RuntimeResolver.TryNormalizeProxyUrl("direct", 18765) == null, "direct returns null");
        Assert(RuntimeResolver.TryNormalizeProxyUrl("none", 18765) == null, "none returns null");
    }

    private static void TestConfigPersistence()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "h2-cfg-test-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var cfg = new AppConfig();
            cfg.Port = 18888;
            cfg.PingSec = 15;
            cfg.Upstream = "http://127.0.0.1:7897";
            cfg.Theme = "dark-slate";
            cfg.InjectUpstreamEnv = false;
            cfg.AutoExitWithAgy = false;
            cfg.AutoExitGraceSec = 25;
            Assert(cfg.Save(tmp), "save config");

            var loaded = AppConfig.Load(tmp, 0);
            Assert(loaded.Port == 18888 && loaded.PingSec == 15 && loaded.Upstream == "http://127.0.0.1:7897", "core fields roundtrip");
            Assert(loaded.Theme == "dark-slate" && !loaded.InjectUpstreamEnv, "ui fields roundtrip");
            Assert(!loaded.AutoExitWithAgy && loaded.AutoExitGraceSec == 25, "auto-exit fields roundtrip");

            var overridden = AppConfig.Load(tmp, 19999);
            Assert(overridden.Port == 19999, "cli port override");
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    private static void TestLaunchOptionsParsing()
    {
        var o1 = LaunchOptions.Parse(new[] { "--no-launch", "--panel", "--port", "18880", "--instance-suffix", "demo" });
        Assert(o1.NoAutoLaunch && o1.OpenPanel && o1.Port == 18880 && o1.InstanceSuffix == "demo", "parse long flags");

        var o2 = LaunchOptions.Parse(new[] { "-NoAutoLaunch", "-OpenPanel", "-Port", "18881", "--watch-process", "PING", "--watch-updater", "waitfor", "--auto-exit-grace", "5" });
        Assert(o2.NoAutoLaunch && o2.OpenPanel && o2.Port == 18881, "parse legacy ps flags");
        Assert(o2.WatchProcessName == "PING" && o2.WatchUpdaterProcessName == "waitfor" && o2.AutoExitGraceSec == 5, "parse auto-exit watch flags");
    }

    public static int Main()
    {
        TestQuoteAndNetworkHelpers();
        TestConfigPersistence();
        TestLaunchOptionsParsing();
        Console.WriteLine("CSHARP_TESTS_PASSED assertions=" + _passed);
        return 0;
    }
}

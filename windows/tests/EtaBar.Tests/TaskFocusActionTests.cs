using System.Diagnostics;
using EtaBar.Core;
using Xunit;
using TaskStatus = EtaBar.Core.TaskStatus;

namespace EtaBar.Tests;

public sealed class TaskFocusActionTests
{
    [Fact]
    public void ResolvesT3DataDirReadsMetadataAndValidatesEncodedUrls()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"eta-bar-t3-focus-{Guid.NewGuid():N}");
        var customData = Path.Combine(tempRoot, "custom-data");
        Directory.CreateDirectory(customData);

        try
        {
            File.WriteAllText(Path.Combine(customData, "environment-id"), "env-uuid-123\n");
            File.WriteAllText(Path.Combine(customData, "server-runtime.json"), "{\"origin\":\"http://127.0.0.1:3773\"}\n");

            Assert.Equal(
                customData,
                TaskFocusAction.ResolveT3DataDirectory(
                    new Dictionary<string, string?> { ["T3_DATA_DIR"] = customData },
                    tempRoot));

            var t3Home = Path.Combine(tempRoot, "t3home");
            Assert.Equal(
                Path.Combine(t3Home, "userdata"),
                TaskFocusAction.ResolveT3DataDirectory(
                    new Dictionary<string, string?> { ["T3CODE_HOME"] = t3Home },
                    tempRoot));

            Assert.Equal(
                Path.Combine(tempRoot, ".t3", "userdata"),
                TaskFocusAction.ResolveT3DataDirectory(
                    new Dictionary<string, string?>(),
                    tempRoot));

            var envId = TaskFocusAction.ReadT3EnvironmentId(customData);
            var origin = TaskFocusAction.ReadT3LoopbackOrigin(customData);
            Assert.Equal("env-uuid-123", envId);
            Assert.Equal("http://127.0.0.1:3773/", origin?.AbsoluteUri);

            var deepLink = TaskFocusAction.BuildT3ThreadDeepLink("mcp:launch:abc123", envId!);
            Assert.Equal("t3code://threads/env-uuid-123/mcp%3Alaunch%3Aabc123", deepLink?.AbsoluteUri);

            var webUrl = TaskFocusAction.BuildT3WebThreadUrl("thread-uuid-99", envId!, origin!);
            Assert.Equal("http://127.0.0.1:3773/env-uuid-123/thread-uuid-99", webUrl?.AbsoluteUri);

            // IPv6 loopback accepted
            File.WriteAllText(Path.Combine(customData, "server-runtime.json"), "{\"origin\":\"http://[::1]:3773\"}\n");
            Assert.NotNull(TaskFocusAction.ReadT3LoopbackOrigin(customData));

            // Non-loopback origin rejected
            File.WriteAllText(Path.Combine(customData, "server-runtime.json"), "{\"origin\":\"https://example.com:3773\"}\n");
            Assert.Null(TaskFocusAction.ReadT3LoopbackOrigin(customData));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void OpenActionFallsBackToCwdAndProcessActivationCleanly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"eta-bar-cwd-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string? openedDir = null;
            var task = new TaskSnapshot
            {
                Id = "t-cwd",
                Title = "build-api",
                Agent = "unknown-agent",
                Status = TaskStatus.Working,
                Cwd = tempDir
            };

            var ok = TaskFocusAction.Open(
                task,
                openUrl: _ => false,
                activateProcess: _ => false,
                openDirectory: dir => { openedDir = dir; return true; },
                hasCustomUriSchemeHandler: _ => false);

            Assert.True(ok);
            Assert.Equal(tempDir, openedDir);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RespectsOpenTargetPreferenceForT3Threads()
    {
        var tempData = Path.Combine(Path.GetTempPath(), $"eta-bar-pref-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempData);
        try
        {
            File.WriteAllText(Path.Combine(tempData, "environment-id"), "env-1\n");
            File.WriteAllText(Path.Combine(tempData, "server-runtime.json"), "{\"origin\":\"http://127.0.0.1:3773\"}\n");

            var task = new TaskSnapshot
            {
                Id = "t-pref",
                Source = TaskSource.T3,
                Title = "refactor",
                Status = TaskStatus.Working,
                ThreadId = "thread-42"
            };

            // Auto: deep link first
            Uri? opened = null;
            Assert.True(TaskFocusAction.Open(
                task,
                openUrl: uri => { opened = uri; return true; },
                activateProcess: _ => false,
                openDirectory: _ => false,
                hasCustomUriSchemeHandler: _ => true,
                preference: OpenTargetPreference.Auto,
                t3DataDirectory: tempData));
            Assert.Equal("t3code://threads/env-1/thread-42", opened?.AbsoluteUri);

            // DesktopApp: does not fall back to local web when deep link fails
            opened = null;
            Assert.False(TaskFocusAction.Open(
                task,
                openUrl: uri => { opened = uri; return true; },
                activateProcess: _ => false,
                openDirectory: _ => false,
                hasCustomUriSchemeHandler: _ => false,
                preference: OpenTargetPreference.DesktopApp,
                t3DataDirectory: tempData));
            Assert.Null(opened);

            // LocalWeb: prefers loopback HTTP URL over deep link
            opened = null;
            Assert.True(TaskFocusAction.Open(
                task,
                openUrl: uri => { opened = uri; return true; },
                activateProcess: _ => false,
                openDirectory: _ => false,
                hasCustomUriSchemeHandler: _ => true,
                preference: OpenTargetPreference.LocalWeb,
                t3DataDirectory: tempData));
            Assert.Equal("http://127.0.0.1:3773/env-1/thread-42", opened?.AbsoluteUri);
        }
        finally
        {
            try { Directory.Delete(tempData, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RejectsUncDeviceAndRelativeCwdWithoutTouchingFilesystemProbes()
    {
        var invalidCwds = new string?[]
        {
            null,
            "",
            "   ",
            @"\\server\share\proj",
            "//server/share/proj",
            @"\\?\C:\MockProfiles\example-dev\proj",
            @"\\.\C:\MockProfiles\example-dev\proj",
            @"relative\proj",
            "C:relative",
            @"\root-relative"
        };

        foreach (var cwd in invalidCwds)
        {
            var probeCalls = 0;
            var openCalls = 0;
            var task = new TaskSnapshot
            {
                Id = "t-invalid-cwd",
                Title = "bad-cwd",
                Agent = "unknown-agent",
                Status = TaskStatus.Working,
                Cwd = cwd
            };

            var ok = TaskFocusAction.Open(
                task,
                openUrl: _ => false,
                activateProcess: _ => false,
                openDirectory: _ => { openCalls++; return true; },
                hasCustomUriSchemeHandler: _ => false,
                directoryExists: _ => { probeCalls++; return true; },
                fileExists: _ => { probeCalls++; return false; },
                isNetworkDrive: _ => { probeCalls++; return false; },
                isReparsePoint: _ => { probeCalls++; return false; });

            Assert.False(ok);
            Assert.Equal(0, probeCalls);
            Assert.Equal(0, openCalls);
        }
    }

    [Fact]
    public void RejectsFilesNetworkDrivesAndReparsePointsWhileOpeningLocalDirectoryOnce()
    {
        const string localDir = @"C:\MockProfiles\example-dev\workspace";
        const string fileTarget = @"C:\MockProfiles\example-dev\payload.exe";
        const string networkDir = @"Z:\shared\workspace";
        const string reparseDir = @"C:\MockProfiles\example-dev\junction-dir";

        // File target -> 0 opener calls
        var openCount = 0;
        Assert.False(TaskFocusAction.Open(
            new TaskSnapshot { Id = "t-file", Title = "file", Agent = "unknown", Status = TaskStatus.Working, Cwd = fileTarget },
            openUrl: _ => false,
            activateProcess: _ => false,
            openDirectory: _ => { openCount++; return true; },
            hasCustomUriSchemeHandler: _ => false,
            directoryExists: _ => false,
            fileExists: p => string.Equals(p, fileTarget, StringComparison.OrdinalIgnoreCase),
            isNetworkDrive: _ => false,
            isReparsePoint: _ => false));
        Assert.Equal(0, openCount);

        // Network drive -> 0 opener calls
        openCount = 0;
        Assert.False(TaskFocusAction.Open(
            new TaskSnapshot { Id = "t-net", Title = "net", Agent = "unknown", Status = TaskStatus.Working, Cwd = networkDir },
            openUrl: _ => false,
            activateProcess: _ => false,
            openDirectory: _ => { openCount++; return true; },
            hasCustomUriSchemeHandler: _ => false,
            directoryExists: _ => true,
            fileExists: _ => false,
            isNetworkDrive: p => string.Equals(p, networkDir, StringComparison.OrdinalIgnoreCase),
            isReparsePoint: _ => false));
        Assert.Equal(0, openCount);

        // Reparse point -> 0 opener calls
        openCount = 0;
        Assert.False(TaskFocusAction.Open(
            new TaskSnapshot { Id = "t-reparse", Title = "reparse", Agent = "unknown", Status = TaskStatus.Working, Cwd = reparseDir },
            openUrl: _ => false,
            activateProcess: _ => false,
            openDirectory: _ => { openCount++; return true; },
            hasCustomUriSchemeHandler: _ => false,
            directoryExists: _ => true,
            fileExists: _ => false,
            isNetworkDrive: _ => false,
            isReparsePoint: p => string.Equals(p, reparseDir, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(0, openCount);

        // Ordinary local directory -> opens exactly once
        string? openedPath = null;
        openCount = 0;
        Assert.True(TaskFocusAction.Open(
            new TaskSnapshot { Id = "t-local", Title = "local", Agent = "unknown", Status = TaskStatus.Working, Cwd = localDir },
            openUrl: _ => false,
            activateProcess: _ => false,
            openDirectory: dir => { openedPath = dir; openCount++; return true; },
            hasCustomUriSchemeHandler: _ => false,
            directoryExists: p => string.Equals(p, localDir, StringComparison.OrdinalIgnoreCase),
            fileExists: _ => false,
            isNetworkDrive: _ => false,
            isReparsePoint: _ => false));
        Assert.Equal(1, openCount);
        Assert.Equal(localDir, openedPath);
    }

    [Fact]
    public void EnforcesPureLoopbackOriginsAndValidPathSegments()
    {
        // Valid pure loopback origins
        Assert.True(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://127.0.0.1:3773")));
        Assert.True(TaskFocusAction.IsLoopbackHttpUri(new Uri("https://localhost:3773/")));
        Assert.True(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://[::1]:3773")));

        // Malformed / impure origins rejected
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("ftp://127.0.0.1:3773")));
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("https://example.com:3773")));
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://127.0.0.1:3773/admin")));
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://user@127.0.0.1:3773")));
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://user:pass@localhost:3773/")));
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://127.0.0.1:3773/?token=abc")));
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://127.0.0.1:3773/#frag")));
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://127.0.0.1:3773/?")));
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://127.0.0.1:3773/#")));
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://127.0.0.1:3773/foo/..")));
        Assert.False(TaskFocusAction.IsLoopbackHttpUri(new Uri("http://127.0.0.1:3773//")));

        var validOrigin = new Uri("http://127.0.0.1:3773");

        // Reject empty, whitespace, and dot segments
        Assert.Null(TaskFocusAction.BuildT3ThreadDeepLink("", "env-1"));
        Assert.Null(TaskFocusAction.BuildT3ThreadDeepLink("   ", "env-1"));
        Assert.Null(TaskFocusAction.BuildT3ThreadDeepLink(".", "env-1"));
        Assert.Null(TaskFocusAction.BuildT3ThreadDeepLink("..", "env-1"));
        Assert.Null(TaskFocusAction.BuildT3ThreadDeepLink("thread-1", "."));
        Assert.Null(TaskFocusAction.BuildT3ThreadDeepLink("thread-1", ".."));
        Assert.Null(TaskFocusAction.BuildT3ThreadDeepLink("thread-1", ""));
        Assert.Null(TaskFocusAction.BuildT3ThreadDeepLink("thread-1", "env-1", "javascript"));

        Assert.Null(TaskFocusAction.BuildT3WebThreadUrl("", "env-1", validOrigin));
        Assert.Null(TaskFocusAction.BuildT3WebThreadUrl(".", "env-1", validOrigin));
        Assert.Null(TaskFocusAction.BuildT3WebThreadUrl("..", "env-1", validOrigin));
        Assert.Null(TaskFocusAction.BuildT3WebThreadUrl("thread-1", ".", validOrigin));
        Assert.Null(TaskFocusAction.BuildT3WebThreadUrl("thread-1", "..", validOrigin));
        Assert.Null(TaskFocusAction.BuildT3WebThreadUrl("thread-1", "env-1", new Uri("http://127.0.0.1:3773/sub")));

        // Special characters stay safely encoded within a single segment
        var encodedWeb = TaskFocusAction.BuildT3WebThreadUrl("a/b?c#d", "env-1", validOrigin);
        Assert.NotNull(encodedWeb);
        Assert.Equal("http://127.0.0.1:3773/env-1/a%2Fb%3Fc%23d", encodedWeb!.AbsoluteUri);
        Assert.Equal(string.Empty, encodedWeb.Query);
        Assert.Equal(string.Empty, encodedWeb.Fragment);
        Assert.Equal(3, encodedWeb.Segments.Length);

        var encodedDeep = TaskFocusAction.BuildT3ThreadDeepLink("a/b?c#d", "env-1");
        Assert.NotNull(encodedDeep);
        Assert.Equal("t3code://threads/env-1/a%2Fb%3Fc%23d", encodedDeep!.AbsoluteUri);
        Assert.Equal(3, encodedDeep.Segments.Length);
    }

    [Fact]
    public void ChecksReparsePointsBeforeFileOrDirectoryExistenceProbes()
    {
        const string candidateDir = @"C:\MockProfiles\example-dev\junction-dir\sub";
        var fileProbeCalls = 0;
        var dirProbeCalls = 0;

        var ok = TaskFocusAction.TryResolveSafeLocalDirectory(
            candidateDir,
            out _,
            directoryExists: _ => { dirProbeCalls++; return true; },
            fileExists: _ => { fileProbeCalls++; return false; },
            isNetworkDrive: _ => false,
            isReparsePoint: _ => true);

        Assert.False(ok);
        Assert.Equal(0, fileProbeCalls);
        Assert.Equal(0, dirProbeCalls);
    }

    [Fact]
    public void RejectsRealWindowsDirectoryJunctionAndNestedDescendant()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), $"eta-bar-junction-test-{Guid.NewGuid():N}");
        var realDir = Path.Combine(tempRoot, "real");
        var subDir = Path.Combine(realDir, "sub");
        var junctionDir = Path.Combine(tempRoot, "junction");
        Directory.CreateDirectory(subDir);

        try
        {
            var cmdExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            using var mklink = Process.Start(new ProcessStartInfo
            {
                FileName = cmdExe,
                Arguments = $"/d /s /c \"mklink /J \"{junctionDir}\" \"{realDir}\"\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            Assert.NotNull(mklink);
            mklink!.WaitForExit();
            Assert.Equal(0, mklink.ExitCode);

            Assert.True(TaskFocusAction.TryResolveSafeLocalDirectory(subDir, out var resolvedReal));
            Assert.Equal(Path.GetFullPath(subDir), resolvedReal);

            Assert.False(TaskFocusAction.TryResolveSafeLocalDirectory(junctionDir, out _));
            Assert.False(TaskFocusAction.TryResolveSafeLocalDirectory(Path.Combine(junctionDir, "sub"), out _));
        }
        finally
        {
            if (Directory.Exists(junctionDir))
            {
                try { Directory.Delete(junctionDir, recursive: false); } catch { }
            }
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }
    }
}

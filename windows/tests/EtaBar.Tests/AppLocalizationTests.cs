using System.Text.Json;
using EtaBar.Core;
using Xunit;
using TaskStatus = EtaBar.Core.TaskStatus;

namespace EtaBar.Tests;

public sealed class AppLocalizationTests
{
    [Theory]
    [InlineData(AppLanguage.English, "zh-CN", ResolvedLanguage.English)]
    [InlineData(AppLanguage.English, "en-US", ResolvedLanguage.English)]
    [InlineData(AppLanguage.SimplifiedChinese, "en-US", ResolvedLanguage.SimplifiedChinese)]
    [InlineData(AppLanguage.SimplifiedChinese, "zh-CN", ResolvedLanguage.SimplifiedChinese)]
    [InlineData(AppLanguage.System, "zh-CN", ResolvedLanguage.SimplifiedChinese)]
    [InlineData(AppLanguage.System, "zh-Hans", ResolvedLanguage.SimplifiedChinese)]
    [InlineData(AppLanguage.System, "zh-TW", ResolvedLanguage.SimplifiedChinese)]
    [InlineData(AppLanguage.System, "en-US", ResolvedLanguage.English)]
    [InlineData(AppLanguage.System, "ja-JP", ResolvedLanguage.English)]
    [InlineData(AppLanguage.System, "", ResolvedLanguage.English)]
    public void ResolvesAppLanguageDeterministically(
        AppLanguage preference,
        string cultureName,
        ResolvedLanguage expected)
    {
        Assert.Equal(expected, AppLanguageResolver.Resolve(preference, cultureName));
    }

    [Fact]
    public void SerializesAppLanguageWireTokensCleanly()
    {
        Assert.Equal("\"system\"", JsonSerializer.Serialize(AppLanguage.System));
        Assert.Equal("\"en\"", JsonSerializer.Serialize(AppLanguage.English));
        Assert.Equal("\"zh-Hans\"", JsonSerializer.Serialize(AppLanguage.SimplifiedChinese));

        Assert.Equal(AppLanguage.System, JsonSerializer.Deserialize<AppLanguage>("\"system\""));
        Assert.Equal(AppLanguage.English, JsonSerializer.Deserialize<AppLanguage>("\"en\""));
        Assert.Equal(AppLanguage.SimplifiedChinese, JsonSerializer.Deserialize<AppLanguage>("\"zh-Hans\""));
        Assert.Equal(AppLanguage.System, JsonSerializer.Deserialize<AppLanguage>("\"unknown\""));
    }

    [Fact]
    public void LanguageSelectorKeepsEnglishAndSimplifiedChineseInNativeScript()
    {
        Assert.Equal("Follow System", L10n.LanguageSegmentLabel(AppLanguage.System, ResolvedLanguage.English));
        Assert.Equal("跟随系统", L10n.LanguageSegmentLabel(AppLanguage.System, ResolvedLanguage.SimplifiedChinese));

        Assert.Equal("English", L10n.LanguageSegmentLabel(AppLanguage.English, ResolvedLanguage.English));
        Assert.Equal("English", L10n.LanguageSegmentLabel(AppLanguage.English, ResolvedLanguage.SimplifiedChinese));

        Assert.Equal("简体中文", L10n.LanguageSegmentLabel(AppLanguage.SimplifiedChinese, ResolvedLanguage.English));
        Assert.Equal("简体中文", L10n.LanguageSegmentLabel(AppLanguage.SimplifiedChinese, ResolvedLanguage.SimplifiedChinese));
    }

    [Fact]
    public void FormatsChineseAndEnglishStalledCompactAndRelativeReadouts()
    {
        var baseTime = DemoFixtures.ReferenceNowDate;

        var stalledTask = new TaskSnapshot
        {
            Id = "s-1",
            Title = "e2e",
            Status = TaskStatus.Working,
            Stalled = true,
            StalledForMs = 20_000,
            Eta = new EtaEstimate { Label = "stalled", Confidence = EtaConfidence.Stalled }
        };

        Assert.Equal("Stalled <1m", stalledTask.GetStalledReadout(baseTime, baseTime, ResolvedLanguage.English));
        Assert.Equal("停滞 <1m", stalledTask.GetStalledReadout(baseTime, baseTime, ResolvedLanguage.SimplifiedChinese));

        Assert.Equal("停滞 4m", stalledTask.GetStalledReadout(baseTime.AddMinutes(4), baseTime, ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("停滞 1h", stalledTask.GetStalledReadout(baseTime.AddMinutes(60), baseTime, ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("停滞 2h15m", stalledTask.GetStalledReadout(baseTime.AddMinutes(135), baseTime, ResolvedLanguage.SimplifiedChinese));

        // Compact readouts in Simplified Chinese
        Assert.Equal("待确认", new TaskSnapshot { Status = TaskStatus.WaitingUser }.GetCompactReadout(null, null, ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("失败", new TaskSnapshot { Status = TaskStatus.Failed }.GetCompactReadout(null, null, ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("已中止", new TaskSnapshot { Status = TaskStatus.Interrupted }.GetCompactReadout(null, null, ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("已完成", new TaskSnapshot { Status = TaskStatus.Done }.GetCompactReadout(null, null, ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("等待中", new TaskSnapshot { Status = TaskStatus.WaitingBackground }.GetCompactReadout(null, null, ResolvedLanguage.SimplifiedChinese));

        Assert.Equal("估算中", new TaskSnapshot { Status = TaskStatus.Working, Eta = new EtaEstimate { Label = "estimating" } }.GetCompactReadout(null, null, ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("等待中", new TaskSnapshot { Status = TaskStatus.Working, Eta = new EtaEstimate { Label = "waiting" } }.GetCompactReadout(null, null, ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("已完成", new TaskSnapshot { Status = TaskStatus.Working, Eta = new EtaEstimate { Label = "done" } }.GetCompactReadout(null, null, ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("停滞", new TaskSnapshot { Status = TaskStatus.Working, Eta = new EtaEstimate { Label = "stalled" } }.GetCompactReadout(null, null, ResolvedLanguage.SimplifiedChinese));

        // Coarse ETA bands remain untouched
        foreach (var band in new[] { "<1m", "~3-6m", "~20-40m", "~1-2h", "~12h+" })
        {
            var working = new TaskSnapshot
            {
                Status = TaskStatus.Working,
                Eta = new EtaEstimate { Label = band }
            };
            Assert.Equal(band, working.GetCompactReadout(null, null, ResolvedLanguage.SimplifiedChinese));
            Assert.Equal(band, working.GetLocalizedEtaLabel(ResolvedLanguage.SimplifiedChinese));
        }

        // Waiting reason fallback
        var waitingNoStage = new TaskSnapshot { Status = TaskStatus.WaitingUser, Stage = null };
        Assert.Equal("Needs approval", waitingNoStage.GetWaitingReason(ResolvedLanguage.English));
        Assert.Equal("需要确认", waitingNoStage.GetWaitingReason(ResolvedLanguage.SimplifiedChinese));

        // Relative age labels
        var updated = baseTime;
        TaskSnapshot MakeAgeTask(DateTimeOffset at) => new()
        {
            Status = TaskStatus.Done,
            UpdatedAt = SnapshotDateParser.FormatIso8601(at)
        };

        Assert.Equal("刚刚", MakeAgeTask(updated).GetRelativeAgeLabel(updated.AddSeconds(2), ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("12秒前", MakeAgeTask(updated).GetRelativeAgeLabel(updated.AddSeconds(12), ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("5分钟前", MakeAgeTask(updated).GetRelativeAgeLabel(updated.AddMinutes(5), ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("2小时前", MakeAgeTask(updated).GetRelativeAgeLabel(updated.AddHours(2), ResolvedLanguage.SimplifiedChinese));
    }

    [Fact]
    public void SubagentFallbackReadoutsLocalizeWhilePreservingWireLabels()
    {
        var estimatingSub = new SubagentSnapshot { Status = TaskStatus.Working };
        Assert.Equal("estimating", estimatingSub.RightReadout);
        Assert.Equal("估算中", estimatingSub.GetRightReadout(ResolvedLanguage.SimplifiedChinese));

        var waitingSub = new SubagentSnapshot { Status = TaskStatus.WaitingUser };
        Assert.Equal("waiting", waitingSub.RightReadout);
        Assert.Equal("待确认", waitingSub.GetRightReadout(ResolvedLanguage.SimplifiedChinese));

        var failedSub = new SubagentSnapshot { Status = TaskStatus.Failed };
        Assert.Equal("failed", failedSub.RightReadout);
        Assert.Equal("失败", failedSub.GetRightReadout(ResolvedLanguage.SimplifiedChinese));

        var stoppedSub = new SubagentSnapshot { Status = TaskStatus.Interrupted };
        Assert.Equal("stopped", stoppedSub.RightReadout);
        Assert.Equal("已中止", stoppedSub.GetRightReadout(ResolvedLanguage.SimplifiedChinese));
    }
}

using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Platforms;
using BowlBuster.Sweeps;

namespace BowlBuster.Tests.Sweeps;

public class SweepQueryTests
{
    private static readonly CrashWindow Window = CrashWindow.Event;

    private static readonly RuleCatalog Catalog = RuleCatalog.Load(Path.Combine(AppContext.BaseDirectory, "catalog"), PlatformProfile.XboxNtscU);

    private static readonly StoredRuling Platform = new()
    {
        Place = new StoredPlace { Region = "live", Type = "PLAT/Mechanism", ObjectName = "GOOFY_PLAT_01", Name = "motion.kind", Size = 4 },
        Written = "4.1f",
        Write = "whole",
        Rule = "a.rule",
        Outcome = "stopped",
    };

    private sealed record Given : Ruling;

    private static bool Selects(SweepQuery query, StoredRuling? stored = null, params Effect[] effects) =>
        query.Selector(Catalog)(stored ?? Platform, new Given { Effects = effects });

    public static TheoryData<SweepQuery, bool> Queries => new()
    {
        { new SweepQuery { Field = "PLAT.motion.kind" }, true },
        { new SweepQuery { Field = "PLAT/Mechanism.motion.kind" }, true },
        { new SweepQuery { Field = "PLAT/ExtendRetract.motion.kind" }, false },
        { new SweepQuery { Field = "PLAT.lookup.unfindable" }, false },
        { new SweepQuery { Field = "PLAT.motion.kind", Written = "zero" }, false },
        { new SweepQuery { Field = "PLAT.motion.kind", Written = "4.1f" }, true },
        { new SweepQuery { ObjectName = "goofy_plat_01" }, true },
        { new SweepQuery { ObjectName = "GOOFY_PLAT" }, false },
        { new SweepQuery { Rule = "a.rule" }, true },
        { new SweepQuery { Rule = "a.rule/stopped" }, true },
        { new SweepQuery { Rule = "a.rule/other" }, false },
        { new SweepQuery { Effect = "stream-shift" }, false },
    };

    [Theory]
    [MemberData(nameof(Queries))]
    public void Selector_EverythingAsked_MustHold(SweepQuery query, bool expected)
    {
        ArgumentNullException.ThrowIfNull(query);
        Assert.Equal(expected, Selects(query));
    }

    [Fact]
    public void Selector_AnEffect_IsFoundAtAnyTime() =>
        Assert.True(Selects(new SweepQuery { Effect = "stream-shift" }, null, Effect.None, new Effect("stream-shift", EffectTime.Reset)));

    [Fact]
    public void Selector_TheRenderPath_HasNoField() =>
        Assert.False(Selects(new SweepQuery { Field = "PLAT.motion.kind" }, new StoredRuling { Rule = "render.bucket", Outcome = "culled" }));

    [Fact]
    public void RulesOut_EachFilter_LeavesOutItsOwn()
    {
        Ruling crash = new Given { Crash = Window };
        Ruling suspect = new Given { Unknown = new UnknownResult("suspected-crash", new OutcomeKey("a", "b"), Window) };
        Ruling unknown = new Given { Unknown = new UnknownResult("no-rule", new FieldKey("live", "PLAT", "count")) };
        Ruling[] rulings = [crash, suspect, unknown, new Given()];

        Assert.Equal([true, true, false, false], rulings.Select(new SweepQuery { NoSuspectedCrash = true }.RulesOut));
        Assert.Equal([false, false, true, false], rulings.Select(new SweepQuery { NoUnknowns = true }.RulesOut));
        Assert.Equal([false, false, false, false], rulings.Select(new SweepQuery().RulesOut));
    }

    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData("no-such-effect", null, null, null)]
    [InlineData("none", null, null, null)]
    [InlineData(null, "no.such.rule", null, null)]
    [InlineData(null, "render.bucket/no-such-outcome", null, null)]
    [InlineData(null, null, "PLAT", null)]
    [InlineData(null, null, "PLAT.no-such-field", null)]
    [InlineData(null, null, "NONE.motion.kind", null)]
    [InlineData(null, null, "PLAT.motion.kind", "4.2f")]
    public void Problems_SomethingTheCatalogLacks_IsOne(string? effect, string? rule, string? field, string? written) =>
        Assert.Single(new SweepQuery { Effect = effect, Rule = rule, Field = field, Written = written }.Problems(Catalog));

    [Theory]
    [InlineData("stream-shift", null, null)]
    [InlineData(null, "render.bucket", null)]
    [InlineData(null, null, "PLAT.motion.kind")]
    [InlineData(null, null, "PLAT.+0x24")]
    public void Problems_WhatTheCatalogHas_IsNone(string? effect, string? rule, string? field) =>
        Assert.Empty(new SweepQuery { Effect = effect, Rule = rule, Field = field }.Problems(Catalog));
}

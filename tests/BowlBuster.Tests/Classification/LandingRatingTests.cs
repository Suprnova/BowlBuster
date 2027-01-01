using BowlBuster.Catalog;
using BowlBuster.Classification;

namespace BowlBuster.Tests.Classification;

public class LandingRatingTests
{
    private static readonly RenderClassification Returns = new() { Effects = [Effect.None] };
    private static readonly UnknownResult NoRule = Unknown("no-rule");
    private static readonly UnknownResult SuspectedCrash = Unknown("suspected-crash");

    private static UnknownResult Unknown(string reason) => new(reason, new CallerKey(TextFixture.OtherCaller));

    private static FieldClassification Field(params Effect[] effects) => TextFixture.OnLift("driver") with { Effects = effects };

    private static LandingClassification Landing(RenderClassification render, params FieldClassification[] fields) => new(TextFixture.Landing(), render, fields);

    [Theory]
    [InlineData(EffectTime.Now, LandingRating.Unsafe)]
    [InlineData(EffectTime.Event, LandingRating.Unsafe)]
    [InlineData(EffectTime.Exit, LandingRating.Unsafe)]
    [InlineData(EffectTime.View, LandingRating.Unsafe)]
    [InlineData(EffectTime.Reset, LandingRating.Clean)]
    public void Rating_AnEffect_IsUnsafeUnlessItWaitsForAReset(EffectTime at, LandingRating expected) =>
        Assert.Equal(expected, Landing(Returns, Field(new Effect("events-ignored", at))).Rating);

    [Fact]
    public void Rating_NoEffect_IsClean() => Assert.Equal(LandingRating.Clean, Landing(Returns, Field(Effect.None)).Rating);

    [Fact]
    public void Rating_ACrash_IsUnsafe() => Assert.Equal(LandingRating.Unsafe, Landing(Returns with { Crash = CrashWindow.View }).Rating);

    [Fact]
    public void Rating_ASuspectedCrash_IsUnsafe() => Assert.Equal(LandingRating.Unsafe, Landing(Returns with { Unknown = SuspectedCrash }).Rating);

    [Fact]
    public void Rating_AnyOtherUnknown_IsUnknown() => Assert.Equal(LandingRating.Unknown, Landing(Returns, Field() with { Unknown = NoRule }).Rating);

    [Fact]
    public void Rating_SeveralRulings_IsTheWorst() =>
        Assert.Equal(LandingRating.Unsafe, Landing(Returns with { Unknown = NoRule }, Field(new Effect("events-ignored", EffectTime.Now)), Field()).Rating);

    [Fact]
    public void Rating_AnObjectALookupSlotLoses_Counts() =>
        Assert.Equal(LandingRating.Unsafe, Landing(Returns, Field() with { Affected = [Field(new Effect("lookup-drop", EffectTime.Now))] }).Rating);

    [Theory]
    [InlineData("stream-shift", true)]
    [InlineData("enabled-changed", false)]
    public void ShiftsSave_ByEffect_IsAStreamShift(string kind, bool expected) =>
        Assert.Equal(expected, Landing(Returns, Field(new Effect(kind, EffectTime.Reset))).ShiftsSave);
}

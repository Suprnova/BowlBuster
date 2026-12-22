using BowlBuster.Catalog;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Globalization;

namespace BowlBuster.Classification;

/// <summary>
/// Classifies landings by the catalog's rules: what the render path does with the stale instance, and what each field
/// the write touches does in the game, or what isn't known about it.
/// </summary>
/// <remarks>
/// <para>
/// A field whose value equals its known, stable original is unchanged before any rule runs. Otherwise the candidates are
/// the rules that claim the field on a type in its object's chain: first those for the object by name, most specific
/// type first, then those for every object, most specific first. A rule's outcomes are tried in order: one with a false
/// condition is skipped; one with no false condition and a condition that can't be evaluated stops the rule with that
/// unknown, since a later outcome may only apply once this one is ruled out; the first with every condition true
/// applies. A rule none of whose outcomes match hands the field to the next candidate when it inherits. The render
/// path is classified the same way, once per landing, by the <c>render</c> region's rules.
/// </para>
/// <para>
/// A crash is rated only when a harness run shows it; a crash an outcome derives, however fully traced, is a suspect.
/// A rule's result records the conditions its outcome tested, then the one it covers and those it shows.
/// </para>
/// <para>
/// A write to the lookup table is classified on the objects whose lookups it changes, each on
/// <see cref="CatalogNames.LookupUnfindable"/> or <see cref="CatalogNames.LookupInvalid"/>. A write over an entry's ID
/// loses the entry's object, and a zero there also cuts off every later entry, up to the next empty slot, whose probe
/// starts at or before it. A write over an entry's pointer loses the object when it leaves zero and makes its lookups
/// return an invalid pointer otherwise, unless the same landing writes the entry's ID, when no lookup reaches the
/// pointer. An empty slot changes nothing.
/// </para>
/// </remarks>
public sealed partial class Classifier
{
    private const string NoRule = "no-rule";

    private readonly RuleCatalog catalog;
    private readonly PredicateSet predicates;
    private readonly string platform;

    /// <summary>
    /// Builds a classifier.
    /// </summary>
    /// <param name="catalog">The catalog, loaded for <paramref name="profile"/>.</param>
    /// <param name="profile">The platform the landings are on.</param>
    /// <param name="predicates">The predicates, or <see langword="null"/> for <see cref="PredicateSet.Library"/>.</param>
    public Classifier(RuleCatalog catalog, PlatformProfile profile, PredicateSet? predicates = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(profile);
        this.catalog = catalog;
        this.predicates = predicates ?? PredicateSet.Library;
        platform = profile.Platform;
    }

    /// <summary>
    /// Classifies every field a landing touches.
    /// </summary>
    /// <param name="landing">The landing.</param>
    /// <param name="scene">The tag of the scene of the load the landing is in.</param>
    /// <returns>The classification.</returns>
    public LandingClassification Classify(Landing landing, string scene)
    {
        ArgumentNullException.ThrowIfNull(landing);
        ArgumentNullException.ThrowIfNull(scene);

        RenderClassification render = new Evaluation(this, new ConditionContext(landing, platform, scene)).ByRules(new RenderClassification(), RenderClaim);

        FieldContext[] fields = [.. landing.Fields.Select(field => new FieldContext(landing, field, FieldTargets.Of(field, landing.Memory, catalog), platform, scene))];
        FieldContext[] lookups = [.. fields.Where(static field => field.Target is LookupTarget)];

        return new(landing, render, [.. fields.Select(field => Classify(field, lookups))]);
    }

    private FieldClassification Classify(FieldContext context, IReadOnlyList<FieldContext> lookups)
    {
        FieldClassification result = new(context.Field, context.Target, context.Written, context.Write) { Value = context.Value, Original = context.Original };

        if (context.Original.Bytes is { } original && context.Value.Bytes is { } value && original.SequenceEqual(value))
            return result with { Verdict = EngineVerdict.Unchanged, Effects = [Effect.None] };

        return context.Target switch
        {
            RuleTarget target => ByRules(result, context, target),
            VerdictTarget { Verdict: EngineVerdict.Volatile } => Unknown(result, EngineVerdict.Volatile, Unavailable.VolatileOriginal.ReasonName(), new CallerKey(context.Field.Region.Block?.Request.Caller ?? 0)),
            VerdictTarget verdict => result with { Verdict = verdict.Verdict, Effects = [Effect.None] },
            UnknownRegionTarget unknown => Unknown(result, EngineVerdict.UnknownRegion, "unknown-region", new CallerKey(unknown.Caller)),
            UnnamedFieldTarget unnamed => Unknown(result, EngineVerdict.UnnamedField, "unnamed-field", new FieldKey(unnamed.Owner.Region, unnamed.Owner.Type, Offset(unnamed.Offset))),
            UnreadDiscriminatorTarget unread => Unread(result, unread),
            LookupTarget lookup => Lookup(result, context, lookup.Entry, lookups),
            _ => throw new ArgumentOutOfRangeException(nameof(context)),
        };
    }

    private FieldClassification ByRules(FieldClassification result, FieldContext context, RuleTarget target) =>
        new Evaluation(this, context).ByRules(result, new Claim(target.Owner.Region, target.Owner.Chain, target.Owner.ObjectName, target.Field));

    private static FieldClassification Unread(FieldClassification result, UnreadDiscriminatorTarget unread) =>
        Unknown(result, EngineVerdict.UnreadDiscriminator, Unavailable.NoOriginalBytes.ReasonName(), new FieldKey(unread.Owner.Region, unread.Owner.Type, unread.Field));

    private static FieldClassification Unknown(FieldClassification result, EngineVerdict verdict, string reason, UnknownKey key) =>
        result with { Verdict = verdict, Unknown = new UnknownResult(reason, key) };

    private static readonly Claim RenderClaim = new(CatalogChecks.Render, [CatalogChecks.Render], null, "");

    internal static string Offset(uint offset) => string.Create(CultureInfo.InvariantCulture, $"+0x{offset:X}");

    /// <summary>
    /// What a rule claims: a field of an object, or the render path, which is the render region's landings with no field.
    /// </summary>
    private sealed record Claim(string Region, IReadOnlyList<string> Chain, string? ObjectName, string Field)
    {
        public bool IsClaimedBy(string region, CatalogType type, IReadOnlyList<string> fields) =>
            region == Region && Chain.Contains(type.Name) && (Field is "" ? fields.Count is 0 : fields.Contains(Field));
    }

    /// <summary>
    /// One field's, or the render path's, way through its candidate rules, evaluating each condition at most once.
    /// </summary>
    private sealed class Evaluation(Classifier classifier, ConditionContext context)
    {
        private readonly Dictionary<string, ConditionValue> values = new(StringComparer.Ordinal);

        public T ByRules<T>(T result, Claim claim)
            where T : Ruling => (T)ByRules((Ruling)result, claim);

        private Ruling ByRules(Ruling result, Claim claim)
        {
            FieldKey field = new(claim.Region, claim.Chain[^1], claim.Field);
            result = result with { Hypotheses = Hypotheses(claim) };

            foreach (Rule rule in Candidates(claim))
            {
                foreach (Outcome outcome in rule.Outcomes)
                {
                    List<KeyValuePair<string, ConditionValue>> tested = [];
                    bool? matches = true;

                    foreach ((string name, IReadOnlyList<string> listed) in outcome.When)
                    {
                        ConditionValue value = Evaluate(name);
                        tested.Add(new(name, value));
                        bool? isListed = value.IsAnyOf(listed);
                        if (isListed is false)
                        {
                            matches = false;
                            break;
                        }

                        if (isListed is null) matches = null;
                    }

                    if (matches is false) continue;

                    if (matches is null)
                    {
                        (string name, ConditionValue unavailable) = tested.First(static condition => condition.Value.Reason is not null);
                        UnknownKey key = unavailable.Reason is Unavailable.NoPredicate ? new PredicateKey(name, context.Platform) : field;
                        return result with { Rule = rule, Conditions = Recorded(rule, tested), Unknown = new UnknownResult(unavailable.Reason!.Value.ReasonName(), key) };
                    }

                    return Apply(result with { Rule = rule, Outcome = outcome, Conditions = Recorded(rule, tested) }, rule, outcome);
                }

                if (!rule.Inherits) break;
            }

            return result with { Verdict = EngineVerdict.NoRule, Unknown = new UnknownResult(NoRule, field) };
        }

        private List<KeyValuePair<string, ConditionValue>> Recorded(Rule rule, List<KeyValuePair<string, ConditionValue>> tested)
        {
            string[] recorded = [.. rule.Covers is { } covered ? [covered] : Array.Empty<string>(), .. rule.Shows];

            foreach (string name in recorded.Where(name => !tested.Exists(condition => condition.Key == name)))
                tested.Add(new(name, Evaluate(name)));

            return tested;
        }

        private static Ruling Apply(Ruling result, Rule rule, Outcome outcome)
        {
            OutcomeKey key = new(rule.Id, outcome.Id);
            UnknownResult? unknown = outcome.Unknown is { } reason ? new UnknownResult(reason, key, outcome.Suspect) : null;
            CrashWindow? crash = outcome.Crash;

            if (crash is not null && outcome.Status is not OutcomeStatus.Observed)
            {
                unknown ??= new UnknownResult(RuleReader.SuspectedCrash, key, crash);
                crash = null;
            }

            return result with { Effects = outcome.Effects, Crash = crash, Unknown = unknown, Status = outcome.Status, Traced = outcome.Traced };
        }

        private IEnumerable<Rule> Candidates(Claim claim)
        {
            Rule[] claiming = [.. classifier.catalog.Rules.Where(rule => claim.IsClaimedBy(rule.Region, rule.Type, rule.Fields))];
            Dictionary<string, int> depths = claim.Chain.Index().ToDictionary(static type => type.Item, static type => type.Index, StringComparer.Ordinal);
            int Depth(Rule rule) => depths[rule.Type.Name];

            return claiming.Where(rule => rule.ObjectName is not null && rule.ObjectName == claim.ObjectName).OrderByDescending(Depth)
                .Concat(claiming.Where(static rule => rule.ObjectName is null).OrderByDescending(Depth));
        }

        private IReadOnlyList<Hypothesis> Hypotheses(Claim claim) =>
            [.. classifier.catalog.Hypotheses.Where(hypothesis => claim.IsClaimedBy(hypothesis.Region, hypothesis.Type, hypothesis.Fields)
                && (hypothesis.ObjectName is null || hypothesis.ObjectName == claim.ObjectName)
                && hypothesis.When.All(condition => Evaluate(condition.Key).IsAnyOf(condition.Value) is true))];

        private ConditionValue Evaluate(string name)
        {
            if (!values.TryGetValue(name, out ConditionValue value)) values[name] = value = classifier.predicates.Evaluate(name, context);
            return value;
        }
    }
}

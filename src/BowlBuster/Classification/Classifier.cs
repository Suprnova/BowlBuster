using BowlBuster.Catalog;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Globalization;

namespace BowlBuster.Classification;

/// <summary>
/// Classifies landings by the catalog's rules: what each field the write touches does in the game, or what isn't known
/// about it.
/// </summary>
/// <remarks>
/// <para>
/// A field whose value equals its known, stable original is unchanged before any rule runs. Otherwise the candidates are
/// the rules that claim the field on a type in its object's chain: first those for the object by name, most specific
/// type first, then those for every object, most specific first. A rule's outcomes are tried in order: one with a false
/// condition is skipped; one with no false condition and a condition that can't be evaluated stops the rule with that
/// unknown, since a later outcome may only apply once this one is ruled out; the first with every condition true
/// applies. A rule none of whose outcomes match hands the field to the next candidate when it inherits.
/// </para>
/// <para>
/// A crash is rated only when a harness run shows it; a crash an outcome derives, however fully traced, is a suspect.
/// A rule's result records the conditions its outcome tested, then the one it covers and those it shows.
/// </para>
/// </remarks>
public sealed class Classifier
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

        return new(landing, [.. landing.Fields.Select(field =>
            Classify(new FieldContext(landing, field, FieldTargets.Of(field, landing.Memory, catalog), platform, scene)))]);
    }

    private FieldClassification Classify(FieldContext context)
    {
        FieldClassification result = new(context.Field, context.Target, context.Written, context.Write) { Value = context.Value, Original = context.Original };

        if (context.Original.Bytes is { } original && context.Value.Bytes is { } value && original.SequenceEqual(value))
            return result with { Verdict = EngineVerdict.Unchanged, Effects = [Effect.None] };

        return context.Target switch
        {
            RuleTarget target => new Evaluation(this, context).ByRules(result, target),
            VerdictTarget { Verdict: EngineVerdict.Volatile } => Unknown(result, EngineVerdict.Volatile, Unavailable.VolatileOriginal.ReasonName(), new CallerKey(context.Field.Region.Block?.Request.Caller ?? 0)),
            VerdictTarget verdict => result with { Verdict = verdict.Verdict, Effects = [Effect.None] },
            UnknownRegionTarget unknown => Unknown(result, EngineVerdict.UnknownRegion, "unknown-region", new CallerKey(unknown.Caller)),
            UnnamedFieldTarget unnamed => Unknown(result, EngineVerdict.UnnamedField, "unnamed-field", new FieldKey(unnamed.Owner.Region, unnamed.Owner.Type, Offset(unnamed.Offset))),
            UnreadDiscriminatorTarget unread => Unknown(result, EngineVerdict.UnreadDiscriminator, Unavailable.NoOriginalBytes.ReasonName(), new FieldKey(unread.Owner.Region, unread.Owner.Type, unread.Field)),
            LookupTarget => Unknown(result, EngineVerdict.NoRule, NoRule, new FieldKey("lookup", "lookup", CatalogNames.Entry)),
            _ => throw new ArgumentOutOfRangeException(nameof(context)),
        };
    }

    private static FieldClassification Unknown(FieldClassification result, EngineVerdict verdict, string reason, UnknownKey key) =>
        result with { Verdict = verdict, Unknown = new UnknownResult(reason, key) };

    private static string Offset(uint offset) => string.Create(CultureInfo.InvariantCulture, $"+0x{offset:X}");

    /// <summary>
    /// One field's way through its candidate rules, evaluating each condition at most once.
    /// </summary>
    private sealed class Evaluation(Classifier classifier, FieldContext context)
    {
        private readonly Dictionary<string, ConditionValue> values = new(StringComparer.Ordinal);

        public FieldClassification ByRules(FieldClassification result, RuleTarget target)
        {
            FieldOwner owner = target.Owner;
            result = result with { Hypotheses = Hypotheses(target) };

            foreach (Rule rule in Candidates(target))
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
                        UnknownKey key = unavailable.Reason is Unavailable.NoPredicate
                            ? new PredicateKey(name, context.Platform)
                            : new FieldKey(owner.Region, owner.Type, target.Field);
                        return result with { Rule = rule, Conditions = Recorded(rule, tested), Unknown = new UnknownResult(unavailable.Reason!.Value.ReasonName(), key) };
                    }

                    return Apply(result with { Rule = rule, Outcome = outcome, Conditions = Recorded(rule, tested) }, rule, outcome);
                }

                if (!rule.Inherits) break;
            }

            return result with { Verdict = EngineVerdict.NoRule, Unknown = new UnknownResult(NoRule, new FieldKey(owner.Region, owner.Type, target.Field)) };
        }

        private List<KeyValuePair<string, ConditionValue>> Recorded(Rule rule, List<KeyValuePair<string, ConditionValue>> tested)
        {
            string[] recorded = [.. rule.Covers is { } covered ? [covered] : Array.Empty<string>(), .. rule.Shows];

            foreach (string name in recorded.Where(name => !tested.Exists(condition => condition.Key == name)))
                tested.Add(new(name, Evaluate(name)));

            return tested;
        }

        private static FieldClassification Apply(FieldClassification result, Rule rule, Outcome outcome)
        {
            OutcomeKey key = new(rule.Id, outcome.Id);
            UnknownResult? unknown = outcome.Unknown is { } reason ? new UnknownResult(reason, key, outcome.Suspect) : null;
            CrashWindow? crash = outcome.Crash;

            if (crash is not null && outcome.Status is not OutcomeStatus.Observed)
            {
                unknown ??= new UnknownResult("suspected-crash", key, crash);
                crash = null;
            }

            return result with { Effects = outcome.Effects, Crash = crash, Unknown = unknown, Status = outcome.Status, Traced = outcome.Traced };
        }

        private IEnumerable<Rule> Candidates(RuleTarget target)
        {
            FieldOwner owner = target.Owner;
            Rule[] claiming = [.. classifier.catalog.Rules.Where(rule =>
                rule.Region == owner.Region && rule.Fields.Contains(target.Field) && owner.Chain.Contains(rule.Type.Name))];
            Dictionary<string, int> depths = owner.Chain.Index().ToDictionary(static type => type.Item, static type => type.Index, StringComparer.Ordinal);
            int Depth(Rule rule) => depths[rule.Type.Name];

            return claiming.Where(rule => rule.ObjectName is not null && rule.ObjectName == owner.ObjectName).OrderByDescending(Depth)
                .Concat(claiming.Where(static rule => rule.ObjectName is null).OrderByDescending(Depth));
        }

        private IReadOnlyList<Hypothesis> Hypotheses(RuleTarget target)
        {
            FieldOwner owner = target.Owner;
            return [.. classifier.catalog.Hypotheses.Where(hypothesis => hypothesis.Region == owner.Region
                && owner.Chain.Contains(hypothesis.Type.Name)
                && hypothesis.Fields.Contains(target.Field)
                && (hypothesis.ObjectName is null || hypothesis.ObjectName == owner.ObjectName)
                && hypothesis.When.All(condition => Evaluate(condition.Key).IsAnyOf(condition.Value) is true))];
        }

        private ConditionValue Evaluate(string name)
        {
            if (!values.TryGetValue(name, out ConditionValue value)) values[name] = value = classifier.predicates.Evaluate(name, context);
            return value;
        }
    }
}

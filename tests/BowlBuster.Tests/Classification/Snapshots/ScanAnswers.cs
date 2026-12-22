using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Platforms;

namespace BowlBuster.Tests.Classification.Snapshots;

/// <summary>
/// The library's predicates, with those that scan a whole scene answered from a fixture or noted for one.
/// </summary>
internal static class ScanAnswers
{
    private static readonly string[] Scans = ["entity.update", "menu.role", "object.events", "ring.controlled"];

    /// <summary>The predicates, with the scans answered from a fixture.</summary>
    public static PredicateSet Replay(IReadOnlyList<FixtureAnswer> answers) => With((name, context) =>
    {
        (uint field, uint? id) = Asked(context);
        FixtureAnswer answer = answers.FirstOrDefault(answer => answer.Predicate == name && answer.Field == field && answer.Id == id)
            ?? throw new InvalidOperationException($"The fixture has no answer for '{name}' on the field at 0x{field:X8}. Record it again.");
        return answer.Value is { } value ? ConditionValue.Of(value) : ConditionValue.Missing(answer.Reason!.Value);
    });

    /// <summary>The predicates, with each scan's answer noted.</summary>
    /// <param name="answers">Receives the answers.</param>
    /// <param name="scan">Runs a scan, whose reads don't belong in a fixture.</param>
    public static PredicateSet Record(ICollection<FixtureAnswer> answers, Func<Func<ConditionValue>, ConditionValue> scan) => With((name, context) =>
    {
        ConditionValue value = scan(() => PredicateSet.Library.Evaluate(name, context));
        (uint field, uint? id) = Asked(context);
        answers.Add(new(name, field, id, value.Value, value.Reason));
        return value;
    });

    private static PredicateSet With(Func<string, ConditionContext, ConditionValue> scan) => new(
        Predicates.All.Select(declared => new Predicate(declared.Name, Scans.Contains(declared.Name) ? scan : PredicateSet.Library.Evaluate)));

    private static (uint Field, uint? Id) Asked(ConditionContext context)
    {
        FieldContext field = (FieldContext)context;
        return (field.Field.Address, (field.Target as RuleTarget)?.Owner.Id);
    }

    private sealed class Predicate(string name, Func<string, ConditionContext, ConditionValue> evaluate) : IPredicate
    {
        public string Name => name;

        public string Platform => PlatformProfile.XboxNtscU.Platform;

        public ConditionValue Evaluate(ConditionContext context) => evaluate(name, context);
    }
}

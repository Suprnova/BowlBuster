using BowlBuster.Classification;
using Kind = BowlBuster.Classification.MenuRoles.Kind;

namespace BowlBuster.Tests.Classification;

public class MenuRolesTests
{
    private const uint World = 1;
    private const uint IconsAll = 2;
    private const uint PadsAll = 3;
    private const uint Evaluates = 4;
    private const uint Slot = 5;
    private const uint Check = 6;
    private const uint Icon = 7;
    private const uint Pad = 8;
    private const uint Warp = 9;
    private const uint States = 10;
    private const uint State = 11;

    private readonly Dictionary<uint, Kind> kinds = new()
    {
        [World] = Kind.Element,
        [IconsAll] = Kind.Group,
        [PadsAll] = Kind.Group,
        [Evaluates] = Kind.Group,
        [Slot] = Kind.Element,
        [Check] = Kind.Conditional,
        [Icon] = Kind.Group,
        [Pad] = Kind.Counter,
        [Warp] = Kind.Counter,
        [States] = Kind.Group,
        [State] = Kind.Counter,
    };

    private readonly List<SceneLink> links =
    [
        new(World, 94, 4, IconsAll),
        new(IconsAll, 4, 672, PadsAll),
        new(World, 94, 671, Evaluates),
        new(Slot, 94, 60, Check),
        new(Check, 61, 402, Warp),
        new(Check, 62, 672, Warp),
        new(Icon, 3, 402, Pad),
        new(Icon, 3, 672, Warp),
    ];

    private readonly Dictionary<uint, IReadOnlyList<uint>> groups = new() { [PadsAll] = [Pad], [States] = [State], [Icon] = [World] };

    private MenuRole? RoleOf(uint id) => new MenuRoles(kinds, links, groups).Read().TryGetValue(id, out MenuRole role) ? role : null;

    [Theory]
    [InlineData(IconsAll, MenuRole.IconGroupAll)]
    [InlineData(PadsAll, MenuRole.PadCountersAll)]
    [InlineData(Evaluates, MenuRole.EvalGroup)]
    [InlineData(Check, MenuRole.WarpVisibleCond)]
    [InlineData(Icon, MenuRole.IconGroup)]
    [InlineData(State, MenuRole.TaskCounter)]
    internal void Read_AMenusLinks_GivesEachObjectItsRole(uint id, MenuRole expected) => Assert.Equal(expected, RoleOf(id));

    [Theory]
    [InlineData(World)]
    [InlineData(Pad)]
    [InlineData(Warp)]
    [InlineData(States)]
    public void Read_AnObjectWithoutARole_LeavesItOut(uint id) => Assert.Null(RoleOf(id));

    [Fact]
    public void Read_AnIconThatTurnsTheWarpOn_HasNoRole()
    {
        links[^1] = new(Icon, 3, 402, Warp);

        Assert.Null(RoleOf(Icon));
    }

    [Fact]
    public void Read_AGroupSomethingElseReachesToo_HasNoRole()
    {
        links.Add(new(Slot, 63, 671, Evaluates));

        Assert.Null(RoleOf(Evaluates));
    }

    [Fact]
    public void Read_CountersALinkedGroupHolds_HaveNoRole()
    {
        links.Add(new(World, 94, 3, States));

        Assert.Null(RoleOf(State));
    }

    [Fact]
    public void Read_CountersOfAMixedGroup_HaveNoRole()
    {
        groups[States] = [State, World];

        Assert.Null(RoleOf(State));
    }

    [Fact]
    public void Read_LinksToObjectsTheSceneLacks_AreIgnored()
    {
        links.Add(new(World, 94, 671, 0x5678));

        Assert.Equal(MenuRole.EvalGroup, RoleOf(Evaluates));
    }
}

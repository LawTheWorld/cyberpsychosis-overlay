using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Library;
using Xunit;

namespace Cyberpsychosis.Tests;

/// <summary>UI 2.0 Effects library: display groups and the filter predicate.</summary>
public class EffectLibraryGroupTests
{
    [Fact]
    public void EveryRegisteredEffect_HasExactlyOneNamedGroup()
    {
        var ids = EffectRegistry.CreateDefault().All.Select(d => d.Metadata.Id).ToList();
        Assert.Equal(48, ids.Count);
        Assert.All(ids, id => Assert.NotEqual(EffectGroup.Other, EffectLibraryGroups.GroupOf(id)));
        // No stale ids in the map (every mapped id is registered) and no duplicates.
        Assert.Empty(EffectLibraryGroups.MappedIds.Except(ids));
        Assert.Equal(ids.Count, EffectLibraryGroups.MappedIds.Count);
    }

    [Fact]
    public void UnknownEffect_FallsIntoOther_SoItIsNeverHidden()
    {
        Assert.Equal(EffectGroup.Other, EffectLibraryGroups.GroupOf("future-effect"));
        Assert.True(EffectLibraryGroups.Matches("future-effect", "Future", "X99", "", true, false, null, null, EffectStatusFilter.All));
        Assert.True(EffectLibraryGroups.Matches("future-effect", "Future", "X99", "", true, false, null, EffectGroup.Other, EffectStatusFilter.All));
    }

    [Theory]
    [InlineData(EffectStatusFilter.All, true, false, true)]
    [InlineData(EffectStatusFilter.Enabled, false, false, false)]
    [InlineData(EffectStatusFilter.Enabled, true, false, true)]
    [InlineData(EffectStatusFilter.Disabled, true, false, false)]
    [InlineData(EffectStatusFilter.Disabled, false, false, true)]
    [InlineData(EffectStatusFilter.Favorites, true, false, false)]
    [InlineData(EffectStatusFilter.Favorites, false, true, true)]
    public void StatusFilter(EffectStatusFilter status, bool enabled, bool favorite, bool expected) =>
        Assert.Equal(expected, EffectLibraryGroups.Matches("rgb-desync", "RGB Desynchronization", "C1", "Channel split", enabled, favorite, "", null, status));

    [Theory]
    [InlineData("rgb", true)]
    [InlineData("C1", true)]
    [InlineData("channel", true)]
    [InlineData("optical", true)] // group name
    [InlineData("tearing", false)]
    public void Search_CoversNameCodeDescriptionAndGroup(string search, bool expected) =>
        Assert.Equal(expected, EffectLibraryGroups.Matches("rgb-desync", "RGB Desynchronization", "C1", "Channel split", true, false, search, null, EffectStatusFilter.All));

    [Fact]
    public void GroupFilter_ExcludesOtherGroups()
    {
        Assert.False(EffectLibraryGroups.Matches("rgb-desync", "RGB", "C1", "", true, false, null, EffectGroup.FrameManipulation, EffectStatusFilter.All));
        Assert.True(EffectLibraryGroups.Matches("rgb-desync", "RGB", "C1", "", true, false, null, EffectGroup.OpticalCorruption, EffectStatusFilter.All));
    }
}

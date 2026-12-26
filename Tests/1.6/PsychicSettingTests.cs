using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using RimWorld;
using Verse;
using Xunit;

namespace OverlordWarcasket.Tests;

// The psychic settings (PsychicSetting): what the summary says the full set leaves a baseliner
// at; the rule that a piece lists the stat only while its row is off zero, its entry coming back
// where it stood; and the shipped offsets, read off the XML since the WarcasketDef type pulls in
// VFEP, which the test output never carries. Last, the private cache of a def's detailed
// description a settings write clears by name, on the game's 1.6 assembly: a rename there would
// otherwise only show as a warning in a player's log.
public class PsychicSettingTests
{
    private const string DefsFolder = "1.6/Defs/ThingDefs_Misc";

    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OverlordWarcasket.sln")))
                return dir.FullName;
        }
        throw new InvalidOperationException("OverlordWarcasket.sln not found above the test output folder");
    }

    // The shipped -50%, the total that deafens, one past it, none and a bonus.
    [Theory]
    [InlineData(-50f, 50f)]
    [InlineData(-100f, 0f)]
    [InlineData(-300f, 0f)]
    [InlineData(0f, 100f)]
    [InlineData(40f, 140f)]
    public void Net_AddsTheSetToABaselinerAndStopsAtZero(float total, float expected)
    {
        Assert.Equal(expected, PsychicSetting.Net(total), 3);
    }

    [Fact]
    public void Write_SetsTheEntryThePieceHas()
    {
        var psychic = new StatDef();
        List<StatModifier> offsets = Offsets((new StatDef(), 8f), (psychic, -0.5f), (new StatDef(), 0.5f));

        PsychicSetting.Write(offsets, psychic, 0.25f, 1);

        Assert.Equal([8f, 0.25f, 0.5f], offsets.Select(offset => offset.value));
    }

    // A zero entry would show as "+0%" on the info card. Moved off zero again, the entry is
    // back where the XML had it.
    [Fact]
    public void Write_DropsTheEntryAtZeroAndPutsItBackInPlace()
    {
        var psychic = new StatDef();
        List<StatModifier> offsets = Offsets((new StatDef(), 8f), (psychic, -0.5f), (new StatDef(), 0.5f));

        PsychicSetting.Write(offsets, psychic, 0f, 1);
        Assert.Equal([8f, 0.5f], offsets.Select(offset => offset.value));

        PsychicSetting.Write(offsets, psychic, -0.5f, 1);
        Assert.Equal([8f, -0.5f, 0.5f], offsets.Select(offset => offset.value));
        Assert.Same(psychic, offsets[1].stat);
    }

    // The shoulders and the helmet ship no entry: an untouched row leaves the list alone, and a
    // moved one adds its entry last.
    [Fact]
    public void Write_AddsAnEntryLastToAPieceThatShipsNone()
    {
        var psychic = new StatDef();
        List<StatModifier> offsets = Offsets((new StatDef(), 12f));

        PsychicSetting.Write(offsets, psychic, 0f, int.MaxValue);
        Assert.Equal([12f], offsets.Select(offset => offset.value));

        PsychicSetting.Write(offsets, psychic, 0.2f, int.MaxValue);
        Assert.Equal([12f, 0.2f], offsets.Select(offset => offset.value));
    }

    // The full set must leave a baseliner able to take a mechlink (the helmet def's header),
    // and each shipped offset is a stop of its row, so a moved slider can come back to it.
    [Fact]
    public void TheShippedSet_LeavesABaselinerSensitiveOnSliderStops()
    {
        float[] percents = new[] { "Warcasket_Overlord.xml", "WarcasketShoulders_Overlord.xml", "WarcasketHelmet_Overlord.xml" }
            .Select(ShippedPercent)
            .ToArray();

        Assert.True(PsychicSetting.Net(percents.Sum()) > 0f);
        foreach (float percent in percents)
            Assert.Equal(percent, Tunable.Snap(percent, -PsychicSetting.Range, PsychicSetting.Range, PsychicSetting.Step, 1f), 3);
    }

    [Fact]
    public void Vanilla_HasTheDescriptionCache()
    {
        FieldInfo field = typeof(ThingDef).GetField(
            PsychicSetting.DescriptionCacheFieldName, BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(field);
        Assert.Equal(typeof(string), field.FieldType);
    }

    // A piece's shipped offset in percent, zero where it declares none.
    private static float ShippedPercent(string file)
    {
        XElement entry = XDocument.Load(Path.Combine(RepoRoot, DefsFolder, file))
            .Descendants("equippedStatOffsets").Single().Element("PsychicSensitivity");
        return entry == null ? 0f : (float)entry * 100f;
    }

    private static List<StatModifier> Offsets(params (StatDef stat, float value)[] entries) =>
        entries.Select(entry => new StatModifier { stat = entry.stat, value = entry.value }).ToList();
}

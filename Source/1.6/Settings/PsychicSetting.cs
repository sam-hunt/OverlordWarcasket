using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace OverlordWarcasket;

// What each piece of the set does to its wearer's psychic sensitivity as the settings window
// offers it: one slider a piece, stored and shown in percent and written onto the
// PsychicSensitivity entry of that piece def's equippedStatOffsets. The section is Hemophage
// Warcasket's (its Settings_Psychic.cs), with two differences: only the armor ships an entry
// here, so a piece without one is a piece at zero and keeps its row, and the summary speaks of
// the mechlink where that one speaks of the sanguophage.
//
// Until the player moves a row it is the def's, read by LoadDefaults on every fresh load before
// Apply writes anything, so the defs and their headers stay the record (the helmet's says why
// it ships none) and another mod's XML patch moves the defaults too. A row at its default
// writes the number that was read, not one that went through the slider's percent. Every row
// runs as far above zero as below it, from a piece that deafens a baseliner alone to one that
// doubles their sensitivity.
//
// A piece lists the stat only while its row is off zero (Write): the info card and the detailed
// description print every entry of the list, a zero one as "+0%", which the shoulders and the
// helmet would otherwise show every player who never opened the section. An entry comes back
// where the XML had it, or last where the XML had none.
//
// The summary gives the full set's total, signed as an offset since a bare percentage after
// "by" reads as a multiplier, and what it leaves a baseliner at. At zero it adds what that costs
// a mechanitor to be: CompUseEffect_InstallImplant refuses a mechlink to a psychically deaf
// pawn. Installing is the only thing about a mechanitor that reads the stat, so one who has a
// mechlink keeps it and their mechs at any sensitivity. The header's icon follows the total
// too, on the four genes of Biotech's psychic ability spectrum: the psychically deaf gene's at
// a baseliner's 0% or under, the psychically dull gene's short of 100%, the psy-sensitive
// gene's from there up, and the super psy-sensitive gene's from the 140% that gene gives. Each
// is read off its gene def at draw time: a vanilla texture, which a play-data reload leaves
// alone, on a def that reload replaces.
//
// What a write reaches (decompile-verified on 1.6 and on 1.7.5041):
//   - StatWorker.StatOffsetFromGear reads the worn piece's def list on every call, so the
//     pilot's stat follows the write at once. Pawn_PsychicEntropyTracker, which the mechlink's
//     check asks, keeps the stat for the tick it was asked in, so it follows on the next tick,
//     which a paused game waits for.
//   - ThingDef.DescriptionDetailed lists the offsets of an apparel def and keeps the text in
//     the private descriptionDetailedCached, which nothing clears. It is the piece's
//     description in trade, transfer and quest tooltips, so Apply clears it by reflection
//     (PsychicSettingTests holds the field's name to the 1.6 assembly).
public sealed class PsychicSetting
{
    private const string ArmorDefName = "OLWC_Warcasket_Overlord";

    private const string DeafGeneDefName = "PsychicAbility_Deaf";
    private const string DullGeneDefName = "PsychicAbility_Dull";
    private const string SensitiveGeneDefName = "PsychicAbility_Enhanced";
    private const string SuperSensitiveGeneDefName = "PsychicAbility_Extreme";

    // The super psy-sensitive gene's own offset, in percent: the total its icon starts at.
    private const int SuperSensitiveTotal = 40;

    // ThingDef's private cache of DescriptionDetailed, a string.
    public const string DescriptionCacheFieldName = "descriptionDetailedCached";

    // Percent either way, in steps the shipped offsets are stops of.
    public const float Range = 100f;
    public const float Step = 5f;

    private const float PercentScale = 100f;

    private static bool descriptionCacheSought;
    private static FieldInfo descriptionCache;

    private readonly Piece[] pieces =
    [
        new("PsychicArmor", ArmorDefName),
        new("PsychicShoulders", CommandRange.ShouldersDefName),
        new("PsychicHelmet", CommandRange.HelmetDefName),
    ];

    // False while no piece's def was found; the section is skipped. A single missing piece
    // loses its row.
    public bool Available => Array.Exists(pieces, piece => piece.Found);

    // The header's icon for the total, by what it leaves of a baseliner's 100%.
    public Texture2D Icon
    {
        get
        {
            int total = Total;
            string gene = total <= -PercentScale ? DeafGeneDefName
                : total < 0 ? DullGeneDefName
                : total < SuperSensitiveTotal ? SensitiveGeneDefName
                : SuperSensitiveGeneDefName;
            return DefDatabase<GeneDef>.GetNamedSilentFail(gene)?.Icon;
        }
    }

    // The sum of the pieces' offsets, the full set's, in whole percent.
    private int Total
    {
        get
        {
            float sum = 0f;
            foreach (Piece piece in pieces)
            {
                if (piece.Found)
                    sum += piece.slider.Value;
            }
            return Mathf.RoundToInt(sum);
        }
    }

    public void Reset()
    {
        foreach (Piece piece in pieces)
            piece.slider.Reset();
    }

    public void ExposeData()
    {
        foreach (Piece piece in pieces)
            piece.slider.ExposeData();
    }

    // Off defs fresh from XML: the settings' LoadDefaultsFromDefs, which Startup runs before the
    // first Apply of every load.
    public void LoadDefaults()
    {
        foreach (Piece piece in pieces)
            piece.Load();
    }

    public void Apply()
    {
        foreach (Piece piece in pieces)
            piece.Apply();
    }

    public string Summary()
    {
        int total = Total;
        if (total == 0)
            return "OLWC_PsychicSummaryNone".Translate();
        float baseliner = Net(total);
        string summary = "OLWC_PsychicSummary".Translate(SignedPercent(total), Mathf.RoundToInt(baseliner) + "%");
        return baseliner > 0f ? summary : summary + " " + "OLWC_PsychicSummaryDeaf".Translate();
    }

    public void DoRows(Listing_Standard listing)
    {
        foreach (Piece piece in pieces)
        {
            if (piece.Found)
                piece.slider.DoRow(listing);
        }
    }

    // The psychic sensitivity, in percent, a set whose offsets sum to the given percent leaves
    // a baseliner: on top of the stat's base of 100% and never under its minimum of 0%. Pure,
    // for the tests.
    public static float Net(float total) => Mathf.Max(0f, 100f + total);

    // Makes the list give the stat this offset: its entry set, or added at the index where it
    // has none, and no entry at all for an offset of zero. Pure, for the tests.
    public static void Write(List<StatModifier> offsets, StatDef stat, float value, int index)
    {
        StatModifier entry = offsets.Find(offset => offset.stat == stat);
        if (value == 0f)
            offsets.Remove(entry);
        else if (entry != null)
            entry.value = value;
        else
            offsets.Insert(Mathf.Min(index, offsets.Count), new StatModifier { stat = stat, value = value });
    }

    // An offset in percent with its sign, and none on zero: "+25%", "-50%", "0%".
    private static string SignedPercent(float v) => Mathf.RoundToInt(v).ToStringWithSign() + "%";

    private static void ClearDescriptionCache(ThingDef def)
    {
        if (!descriptionCacheSought)
        {
            descriptionCacheSought = true;
            descriptionCache = AccessTools.Field(typeof(ThingDef), DescriptionCacheFieldName);
            if (descriptionCache == null)
            {
                Log.Warning("[Overlord Warcasket] ThingDef." + DescriptionCacheFieldName + " was not found, so a piece's description "
                    + "will keep the psychic sensitivity it was first shown with until the game is restarted.");
            }
        }
        descriptionCache?.SetValue(def, null);
    }

    // One piece's row and the def it writes: the offset the def held as loaded, zero for none,
    // and where in its list that entry stood, past the end for none.
    private sealed class Piece(string key, string defName)
    {
        public readonly Tunable slider = new(key, -Range, Range, Step, SignedPercent);
        private ThingDef def;
        private float asLoaded;
        private int index;

        public bool Found => def != null;

        public void Load()
        {
            def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (def == null)
                return;
            def.equippedStatOffsets ??= [];
            int found = def.equippedStatOffsets.FindIndex(offset => offset.stat == StatDefOf.PsychicSensitivity);
            asLoaded = found < 0 ? 0f : def.equippedStatOffsets[found].value;
            index = found < 0 ? int.MaxValue : found;
            slider.DefaultValue = asLoaded * PercentScale;
        }

        public void Apply()
        {
            if (def == null)
                return;
            float value = slider.Value == slider.DefaultValue ? asLoaded : slider.Value / PercentScale;
            Write(def.equippedStatOffsets, StatDefOf.PsychicSensitivity, value, index);
            ClearDescriptionCache(def);
        }
    }
}

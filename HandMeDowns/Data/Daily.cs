using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

/// <summary>The game state the daily reminders look at, read on the UI thread.</summary>
public sealed record DailyState(JobKind? Job, int Leves, bool InGrandCompany, IReadOnlySet<uint> Buffs, Func<uint, int> Count, DateTime UtcNow);

/// <summary>Reminders for EXP the player would otherwise miss: manuals, food, leve allowances and supply missions.</summary>
public static class Daily
{
    /// <summary>Grand Company supply and provisioning missions reset at this hour, in UTC.</summary>
    public const int SupplyResetHourUtc = 20;

    /// <summary>Leve allowances stop building up at this many.</summary>
    public const int LeveAllowanceCap = 100;

    /// <summary>Food buff: eating any food adds EXP to crafting and gathering.</summary>
    public const uint WellFedBuff = 48;

    /// <summary>Crafting manuals (item ids). The first one the player holds is named in the reminder.</summary>
    public static readonly uint[] CraftingManuals = { 4632, 4634, 12667, 14950, 26554 };

    /// <summary>Buffs a crafting manual gives while it is read.</summary>
    public static readonly uint[] CraftingManualBuffs = { 45, 368, 1082 };

    /// <summary>Gathering manuals (item ids).</summary>
    public static readonly uint[] GatheringManuals = { 4633, 4635, 12668, 14949, 26553 };

    /// <summary>Buffs a gathering manual gives while it is read.</summary>
    public static readonly uint[] GatheringManualBuffs = { 46, 367, 1081 };

    /// <summary>Time until the next supply reset. Always between one second and 24 hours.</summary>
    public static TimeSpan UntilSupplyReset(DateTime utcNow)
    {
        var reset = utcNow.Date.AddHours(SupplyResetHourUtc);
        if (reset <= utcNow)
            reset = reset.AddDays(1);
        return reset - utcNow;
    }

    /// <summary>The reminders to show, at most one per kind, in this order.</summary>
    public static List<string> Hints(DailyState s, Func<uint, string> itemName)
    {
        var hints = new List<string>();

        var manuals = s.Job switch
        {
            JobKind.Crafter => CraftingManuals,
            JobKind.Gatherer or JobKind.Fisher => GatheringManuals,
            _ => Array.Empty<uint>(),
        };
        var manualBuffs = s.Job == JobKind.Crafter ? CraftingManualBuffs : GatheringManualBuffs;

        // Only nudge when no manual of this kind is already working and the bags hold one to read.
        var reading = manualBuffs.Any(b => s.Buffs.Contains(b));
        if (manuals.Length > 0 && !reading)
        {
            foreach (var item in manuals)
            {
                if (s.Count(item) > 0)
                {
                    hints.Add($"You have a {itemName(item)} in your bags. Read it for more EXP.");
                    break;
                }
            }
        }

        if (s.Job != null && !s.Buffs.Contains(WellFedBuff))
            hints.Add("Eat any food: it adds 3% EXP.");

        // Allowances are capped, so warn before the player hits the cap and wastes new ones.
        if (s.Leves >= LeveAllowanceCap - 10)
            hints.Add($"You have {s.Leves} of {LeveAllowanceCap} leve allowances. Use some on your lowest job before they stop building up.");

        var untilReset = UntilSupplyReset(s.UtcNow);
        if (s.InGrandCompany && untilReset < TimeSpan.FromHours(3))
            hints.Add($"Grand Company supply missions reset in {(int)untilReset.TotalHours}h{untilReset.Minutes:00}m. Hand in what you can.");

        return hints;
    }
}

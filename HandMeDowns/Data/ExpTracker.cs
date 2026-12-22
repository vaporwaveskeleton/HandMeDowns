using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace HandMeDowns.Data;

/// <summary>
/// Watches the current DoH/DoL job's EXP and learns how much one craft/gather is worth,
/// so plans can say "about 7 more crafts" instead of guessing.
/// </summary>
public sealed class ExpTracker : IDisposable
{
    private readonly IFramework framework;
    private readonly IPlayerState player;
    private readonly ICondition condition;
    private readonly IDataManager dataManager;
    private readonly Configuration config;
    private readonly Func<GameData?> data;

    private readonly object sampleLock = new();
    private uint lastJob;
    private int lastLevel;
    private int lastExp = -1;
    private DateTime nextPoll = DateTime.MinValue;
    private DateTime nextSave = DateTime.MaxValue;
    private DateTime lastWorking = DateTime.MinValue;

    public ExpTracker(IFramework framework, IPlayerState player, ICondition condition, IDataManager dataManager, Configuration config, Func<GameData?> data)
    {
        this.framework = framework;
        this.player = player;
        this.condition = condition;
        this.dataManager = dataManager;
        this.config = config;
        this.data = data;
        this.framework.Update += this.OnUpdate;
    }

    /// <summary>Most recent gain seen, for the status line.</summary>
    public (uint Job, int Exp, float Fraction)? LastGain { get; private set; }

    public void Dispose()
    {
        this.framework.Update -= this.OnUpdate;
        if (this.nextSave != DateTime.MaxValue)
            this.config.Save();
    }

    public int Level(uint classJobId)
    {
        if (!this.player.IsLoaded || !this.dataManager.GetExcelSheet<ClassJob>().TryGetRow(classJobId, out var cj))
            return 0;
        return this.player.GetClassJobLevel(cj);
    }

    public int Exp(uint classJobId)
    {
        if (!this.player.IsLoaded || !this.dataManager.GetExcelSheet<ClassJob>().TryGetRow(classJobId, out var cj))
            return 0;
        return this.player.GetClassJobExperience(cj);
    }

    public uint CurrentJob => this.player.IsLoaded ? this.player.ClassJob.RowId : 0;

    /// <summary>Average fraction of a level gained per action near the given level, or null if unknown.</summary>
    public double? AverageFraction(uint classJobId, int level)
    {
        ExpSample[] samples;
        lock (this.sampleLock)
        {
            if (!this.config.ExpSamples.TryGetValue(classJobId, out var list) || list.Count == 0)
                return null;
            samples = list.ToArray(); // roadmap reads this from a background thread
        }

        // Same level is best; widen the window until we find something.
        foreach (var window in new[] { 0, 2, 5 })
        {
            var near = samples.Where(s => Math.Abs(s.Level - level) <= window).ToList();
            if (near.Count >= 2 || (window == 5 && near.Count > 0))
                return near.Average(s => s.Fraction);
        }

        return null;
    }

    public int SampleCount(uint classJobId)
    {
        lock (this.sampleLock)
            return this.config.ExpSamples.TryGetValue(classJobId, out var s) ? s.Count : 0;
    }

    public void Forget(uint classJobId)
    {
        lock (this.sampleLock)
            this.config.ExpSamples.Remove(classJobId);
        this.config.Save();
    }

    private void OnUpdate(IFramework fw)
    {
        var now = DateTime.UtcNow;
        if (now >= this.nextSave)
        {
            this.nextSave = DateTime.MaxValue;
            this.config.Save();
        }

        // Only gains that happen while (or right after) crafting/gathering count as samples,
        // so quest, leve and delivery rewards don't skew the estimates.
        if (this.condition[ConditionFlag.Crafting] || this.condition[ConditionFlag.Gathering] || this.condition[ConditionFlag.Fishing])
            this.lastWorking = now;

        if (now < this.nextPoll)
            return;
        this.nextPoll = now.AddMilliseconds(500);

        var gd = this.data();
        if (gd is not { IsLoaded: true } || !this.player.IsLoaded)
        {
            this.lastExp = -1;
            return;
        }

        var job = this.player.ClassJob.RowId;
        if (gd.JobById(job) == null)
        {
            this.lastExp = -1;
            return;
        }

        var level = this.Level(job);
        var exp = this.Exp(job);

        if (job != this.lastJob || this.lastExp < 0)
        {
            this.lastJob = job;
            this.lastLevel = level;
            this.lastExp = exp;
            return;
        }

        int gained;
        if (level == this.lastLevel)
            gained = exp - this.lastExp;
        else if (level == this.lastLevel + 1)
            gained = (gd.ExpForLevel(this.lastLevel) - this.lastExp) + exp;
        else
            gained = 0; // multi-level jump (quest turn-in etc.) - not a normal action

        if (gained > 0)
        {
            var levelExp = gd.ExpForLevel(this.lastLevel);
            if (levelExp > 0)
            {
                var fraction = gained / (float)levelExp;

                var fromWork = (now - this.lastWorking).TotalSeconds < 3;
                if (fromWork && fraction < 0.9f)
                    this.Record(job, this.lastLevel, fraction);

                this.LastGain = (job, gained, fraction);
            }
        }

        this.lastLevel = level;
        this.lastExp = exp;
    }

    private void Record(uint job, int level, float fraction)
    {
        lock (this.sampleLock)
        {
            if (!this.config.ExpSamples.TryGetValue(job, out var list))
                this.config.ExpSamples[job] = list = new List<ExpSample>();
            list.Add(new ExpSample { Level = level, Fraction = fraction });
            while (list.Count > this.config.MaxSamplesPerJob)
                list.RemoveAt(0);
        }

        // Debounce disk writes.
        if (this.nextSave == DateTime.MaxValue)
            this.nextSave = DateTime.UtcNow.AddSeconds(10);
    }
}

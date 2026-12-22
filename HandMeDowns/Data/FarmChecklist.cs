using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

/// <summary>One item on the farming checklist.</summary>
[Serializable]
public sealed class FarmTask
{
    public uint ItemId { get; set; }

    /// <summary>Farm until this many are in the bags.</summary>
    public int Target { get; set; }

    public bool Done { get; set; }

    /// <summary>
    /// The target was met once. It isn't checked again after that, so using the items up doesn't
    /// put the task back, and unticking one by hand sticks.
    /// </summary>
    public bool Reached { get; set; }
}

/// <summary>Items the player chose to farm, ticked off as they land in the bags.</summary>
public sealed class FarmChecklist
{
    private readonly List<FarmTask> tasks;
    private readonly Func<uint, int> count;

    public FarmChecklist(List<FarmTask> tasks, Func<uint, int> count)
    {
        this.tasks = tasks;
        this.count = count;
    }

    public IReadOnlyList<FarmTask> Tasks => this.tasks;

    public bool Contains(uint itemId) => this.tasks.Any(t => t.ItemId == itemId && !t.Done);

    /// <summary>Adds an item, or changes the target if it's already there.</summary>
    public void Set(uint itemId, int target)
    {
        var task = this.tasks.FirstOrDefault(t => t.ItemId == itemId);
        if (task == null)
            this.tasks.Add(task = new FarmTask { ItemId = itemId });
        task.Target = Math.Max(1, target);
        task.Done = task.Reached = this.count(itemId) >= task.Target;
    }

    public void Remove(uint itemId) => this.tasks.RemoveAll(t => t.ItemId == itemId);

    public void RemoveDone() => this.tasks.RemoveAll(t => t.Done);

    public void Clear() => this.tasks.Clear();

    /// <summary>Ticks off items that have reached their target. Returns the items ticked off just now (empty if none).</summary>
    public List<uint> Update()
    {
        var reached = new List<uint>();
        foreach (var t in this.tasks.Where(t => !t.Reached && this.count(t.ItemId) >= t.Target))
        {
            // One the player already ticked by hand is no news.
            if (!t.Done)
                reached.Add(t.ItemId);
            t.Reached = t.Done = true;
        }

        return reached;
    }

    public List<(uint ItemId, int Amount)> Remaining() =>
        this.tasks.Where(t => !t.Done).Select(t => (t.ItemId, Math.Max(1, t.Target - this.count(t.ItemId)))).ToList();
}

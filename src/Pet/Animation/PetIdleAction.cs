using System;
using System.Collections.Generic;

// An appearance owns its action list. Selection never falls back to another pose.
internal sealed class PetIdleAction
{
    internal readonly string Id, Label;
    private readonly Func<PetIdleClip> load;
    private PetIdleClip clip;
    internal PetIdleClip Clip { get { return clip ?? (clip = load()); } }
    internal void ReleaseClip() { clip = null; }

    internal PetIdleAction(string id, string label, Func<PetIdleClip> load)
    {
        Id = id; Label = label;
        this.load = load;
    }

    internal static PetIdleAction Pick(IList<PetIdleAction> actions, Random random, PetIdleAction previous)
    {
        if (actions.Count == 0) return null;
        int skip = actions.Count > 1 ? actions.IndexOf(previous) : -1;
        int index = random.Next(actions.Count - (skip >= 0 ? 1 : 0));
        if (skip >= 0 && index >= skip) index++;
        return actions[index];
    }
}

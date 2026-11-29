using System;
using System.Collections.Generic;
using System.Linq;
using Keen.Game2.Simulation.GameSystems.Encounters;

namespace KemikRecovery;

internal readonly record struct ContractCounts(int Completed, int Accepted, int Finished, int Failed, int Focused)
{
    internal static readonly ContractCounts Done = new(1, 0, 0, 0, 0);
}

// Y51 stores failures in different types in the save and the replicated model.
// Both expose observable lists. Edit the existing lists so their subscribers see each change.
internal sealed record ContractEntries<TFailure>(IList<ContractId> Completed, IList<ContractId> Accepted,
    IList<ContractId> Finished, IList<TFailure> Failed, Func<TFailure, ContractId> FailedId, IList<ContractId> Focused)
{
    internal ContractCounts Read(ContractId id) => new(
        Completed.Count(c => c == id), Accepted.Count(c => c == id), Finished.Count(c => c == id),
        Failed.Count(f => FailedId(f) == id), Focused.Count(c => c == id));

    internal void Complete(ContractId id)
    {
        RemoveMatching(Focused, c => c == id);
        RemoveMatching(Accepted, c => c == id);
        RemoveMatching(Finished, c => c == id);
        RemoveMatching(Failed, f => FailedId(f) == id);

        int first = Completed.IndexOf(id);
        if (first < 0) Completed.Add(id);
        else RemoveMatching(Completed, c => c == id, first + 1);
    }

    private static void RemoveMatching<T>(IList<T> entries, Predicate<T> matches, int start = 0)
    {
        for (int i = entries.Count - 1; i >= start; i--)
            if (matches(entries[i])) entries.RemoveAt(i);
    }
}

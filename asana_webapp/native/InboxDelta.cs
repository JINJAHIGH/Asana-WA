using System;
using System.Collections.Generic;

// One instance per inbox. Story paths are opaque identities, not ordered IDs.
internal sealed class InboxDelta
{
    const int HistoryLimit = 4096;
    readonly Dictionary<string, LinkedListNode<string>> seen =
        new Dictionary<string, LinkedListNode<string>>(StringComparer.Ordinal);
    readonly LinkedList<string> recent = new LinkedList<string>();
    HashSet<string> front = new HashSet<string>(StringComparer.Ordinal);
    bool observed;

    bool Remember(string key)
    {
        LinkedListNode<string> node;
        if (seen.TryGetValue(key, out node)) {
            recent.Remove(node);
            recent.AddLast(node);
            return false;
        }
        seen.Add(key, recent.AddLast(key));
        // The last accepted front can outlive the history during a long scroll.
        return !front.Contains(key);
    }

    // Set confirmedNew only if independent evidence covers the entire unseen
    // prefix. This allows a replacement with no overlap, including an empty inbox
    // becoming populated. The first snapshot itself is always a silent baseline.
    internal List<string> Observe(IList<string> newestFirst, bool confirmedNew = false)
    {
        var added = new List<string>();
        if (newestFirst == null) return added;

        var current = new HashSet<string>(StringComparer.Ordinal);
        string firstKnown = null;
        foreach (string key in newestFirst) {
            if (String.IsNullOrWhiteSpace(key) || !current.Add(key)) continue;
            // Remember even historical rows, but only collect the unseen prefix.
            bool fresh = Remember(key);
            if (firstKnown != null) continue;
            if (fresh) added.Add(key);
            else firstKnown = key;
        }

        // Touch the complete snapshot before pruning so an incoming row cannot
        // evict a still-visible row that appears later in this same snapshot.
        while (recent.Count > HistoryLimit) {
            seen.Remove(recent.First.Value);
            recent.RemoveFirst();
        }

        bool anchored = firstKnown != null && front.Contains(firstKnown);
        if (!observed || (!anchored && !confirmedNew)) added.Clear();
        observed = true;

        // A partial first render can gain older rows before the next arrival.
        // Refresh on overlap, keeping the last front across unrelated history pages.
        if (front.Count == 0 || anchored || added.Count != 0) front = current;
        added.Reverse();
        return added;
    }

    internal void Reset()
    {
        seen.Clear();
        recent.Clear();
        front.Clear();
        observed = false;
    }
}

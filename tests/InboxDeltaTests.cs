using System;
using System.Collections.Generic;

internal static class InboxDeltaTests
{
    static void Expect(string scenario, List<string> actual, params string[] expected)
    {
        if (actual.Count != expected.Length)
            throw new Exception(scenario + ": expected " + expected.Length + " entries, got " + actual.Count);
        for (int i = 0; i < expected.Length; ++i)
            if (actual[i] != expected[i]) throw new Exception(scenario + ": wrong entry at " + i);
    }

    internal static void Verify()
    {
        const string a = "/task/1/story/900", b = "/task/2/story/500", c = "/task/3/story/300";
        const string d = "/task/1/story/17", e = "/task/1/story/11", f = "/task/1/story/12";
        const string old = "/task/5/story/950", older = "/task/7/story/999";
        var delta = new InboxDelta();
        Expect("missing snapshot", delta.Observe(null));
        Expect("initial baseline", delta.Observe(new[] { a, b, c }, true));
        Expect("identical snapshot", delta.Observe(new[] { a, b, c }));
        Expect("reorder and history", delta.Observe(new[] { c, a, old, b }));
        Expect("known history moved to top", delta.Observe(new[] { old, c, a, b }));
        Expect("partial overlap and nonmonotonic IDs",
            delta.Observe(new[] { e, null, d, d, b, c }), d, e);
        Expect("transient empty page", delta.Observe(new string[0]));
        Expect("duplicate delivery", delta.Observe(new[] { e, d, b }, true));
        Expect("new story on same task", delta.Observe(new[] { f, e, d }), f);

        delta.Reset();
        Expect("partial initial render", delta.Observe(new[] { a }));
        Expect("older rows finish loading", delta.Observe(new[] { a, b, c }));
        Expect("original head disappeared", delta.Observe(new[] { d, b, c }), d);
        Expect("next arrival after hydration", delta.Observe(new[] { e, d, b, c }), e);

        delta.Reset();
        Expect("reset establishes a new baseline", delta.Observe(new[] { a, b }));
        Expect("unrelated page with larger IDs", delta.Observe(new[] { older, old }));
        Expect("scroll back through history", delta.Observe(new[] { c, older, old }));
        Expect("return to live list", delta.Observe(new[] { d, a, b }), d);
        Expect("confirmed replacement", delta.Observe(new[] { f, e }, true), e, f);
        Expect("known rows after replacement", delta.Observe(new[] { a, b, f }, true));

        delta.Reset();
        Expect("empty inbox", delta.Observe(new string[0]));
        Expect("late initial load", delta.Observe(new[] { a, b }));
        delta.Reset();
        Expect("empty inbox again", delta.Observe(new string[0]));
        Expect("confirmed first arrival", delta.Observe(new[] { b }, true), b);
        Expect("normal update after first arrival", delta.Observe(new[] { a, b }), a);

        delta.Reset();
        Expect("long-running inbox", delta.Observe(new[] { a }));
        string latest = null;
        for (int i = 0; i < 4200; ++i) {
            latest = "/task/99/story/" + i;
            Expect("new story during history eviction", delta.Observe(new[] { latest, a }), latest);
        }
        Expect("visible story remains known beyond history limit", delta.Observe(new[] { a, latest }));
        Expect("recently evicted from view, still known", delta.Observe(new[] { "/task/99/story/4198", a }));
    }
}

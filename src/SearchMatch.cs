using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TimberbornBetterToolbar
{
    // How well a search fits a button. Plain C# (no Unity) so it can be tested outside the game.
    internal static class SearchMatch
    {
        internal const int None = 3;

        // 0: the button's own name starts with the search; 1: its name holds it; 2: one of the other names does.
        internal static int Rank(string query, string name, IEnumerable<string> others)
        {
            if (name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)) return 0;
            if (Holds(name, query)) return 1;
            return others.Any(other => Holds(other, query)) ? 2 : None;
        }

        // "FlowerBoxes" as a player would type it: "Flower Boxes".
        internal static string Words(string id) => Regex.Replace(id, "(?<=[a-z])(?=[A-Z])", " ");

        private static bool Holds(string text, string query) => text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace TimberbornBetterToolbar
{
    // How one filter of the strip is drawn: shown, dimmed (not in the clicked filter) or crossed (hidden).
    internal enum FilterState { Shown, Dimmed, Crossed }

    // Filter state of the open group. Plain C# (no Unity) so it can be tested outside the game.
    internal sealed class GroupFilter
    {
        private readonly HashSet<string> _hidden = new HashSet<string>(StringComparer.Ordinal);

        // The clicked filter, or null: only its buildings show.
        internal string Only { get; private set; }

        internal bool Active => Only != null || _hidden.Count > 0;

        // A click shows only this filter and clears the right-click hides.
        internal void Click(string tag)
        {
            Only = tag;
            _hidden.Clear();
        }

        internal void ShowAll()
        {
            Only = null;
            _hidden.Clear();
        }

        // Returns false, and changes nothing, when hiding would leave no building shown.
        internal bool ToggleHide(string tag, IReadOnlyList<IReadOnlyCollection<string>> buildings)
        {
            if (_hidden.Remove(tag)) return true;
            _hidden.Add(tag);
            if (buildings != null && buildings.Any(b => Shows(b))) return true;
            _hidden.Remove(tag);
            return false;
        }

        // A building shows when it has the clicked filter (if any) and none of its filters is hidden.
        internal bool Shows(IReadOnlyCollection<string> tags)
        {
            var list = tags ?? Array.Empty<string>();
            return (Only == null || list.Contains(Only)) && !list.Any(tag => _hidden.Contains(tag));
        }

        internal FilterState State(string tag)
        {
            if (_hidden.Contains(tag)) return FilterState.Crossed;
            return Only == null || Only == tag ? FilterState.Shown : FilterState.Dimmed;
        }
    }
}

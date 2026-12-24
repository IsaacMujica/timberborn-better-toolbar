using System;
using System.Collections.Generic;

namespace TimberbornBetterToolbar
{
    // A rectangle in one plane: left, top, width, height. Plain numbers, so the rules can be tested without the game.
    public readonly struct DropBox
    {
        public DropBox(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            W = width;
            H = height;
        }

        public float X { get; }
        public float Y { get; }
        public float W { get; }
        public float H { get; }
    }

    public static class DropGeometry
    {
        // The box a release at (x, y) lands beside: the row nearest in height (its boxes overlap vertically with it), then the
        // box nearest in that row. after: the point is right of that box's centre. Returns -1 when there are no boxes.
        public static int NearestSlot(IReadOnlyList<DropBox> boxes, float x, float y, out bool after)
        {
            after = false;
            if (boxes.Count == 0) return -1;
            int near = 0;
            float nearHeight = float.MaxValue;
            for (int i = 0; i < boxes.Count; i++)
            {
                float gap = Gap(y, boxes[i].Y, boxes[i].Y + boxes[i].H);
                if (gap < nearHeight) { nearHeight = gap; near = i; }
            }
            var row = boxes[near];
            int chosen = near;
            float nearWidth = float.MaxValue;
            for (int i = 0; i < boxes.Count; i++)
            {
                var b = boxes[i];
                if (b.Y > row.Y + row.H || b.Y + b.H < row.Y) continue; // another row
                float gap = Gap(x, b.X, b.X + b.W);
                if (gap < nearWidth) { nearWidth = gap; chosen = i; }
            }
            var box = boxes[chosen];
            after = x > box.X + box.W / 2;
            return chosen;
        }

        // Distance from v to the span lo..hi; 0 inside it.
        private static float Gap(float v, float lo, float hi) => v < lo ? lo - v : v > hi ? v - hi : 0;
    }
}

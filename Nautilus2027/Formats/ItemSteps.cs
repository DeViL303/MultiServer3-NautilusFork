#nullable disable
using System;

namespace Nautilus2027.Formats
{
    /// <summary>One thing that happened to an item on its way to the avatar.</summary>
    internal sealed class ItemStep
    {
        public enum Is { Working, Unpacked, Worn, Failed }
        public string Id, Name, Text;
        public DateTime At = DateTime.Now;
        public double? Part;        // how much of a download is in, 0-1. These come many times a second and aren't kept in the list
        public Is State;
    }

    /// <summary>Where downloading (HomeItems) and putting on the avatar (AvatarModel) say what they are doing; the Avatar tab shows it.</summary>
    internal static class ItemSteps
    {
        /// <summary>Raised on whichever thread does the work.</summary>
        public static event Action<ItemStep> Said;

        public static void Say(string id, string text, ItemStep.Is state = ItemStep.Is.Working, double? part = null)
        {
            var s = new ItemStep { Id = id.ToUpperInvariant(), Name = AvatarClothing.Find(id)?.Name ?? HomeCatalogue.Find(id)?.Name ?? id, Text = text, State = state, Part = part };
            if (part == null && state != ItemStep.Is.Failed) DebugLog.Write("Avatar items", $"{id} ({s.Name}): {text}");
            try { Said?.Invoke(s); } catch (Exception ex) { DebugLog.Error("Avatar items", id, ex); }
        }

        public static string Size(long n) => n >= 1048576 ? $"{n / 1048576.0:0.0} MB" : $"{Math.Max(1, n / 1024)} KB";
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Hud
{
    /// <summary>One line of the task widget.</summary>
    public struct TaskLine
    {
        public string Text;
        /// <summary>What is written behind it: "3 / 9", "40%". May be empty.</summary>
        public string Value;
        /// <summary>0 to 1 draws a little bar under it, below 0 = no bar.</summary>
        public float Progress;
        public bool Done;

        public TaskLine(string text, bool done, string value = "", float progress = -1f)
        {
            Text = text; Done = done; Value = value; Progress = progress;
        }
    }

    /// <summary>
    /// Something that has tasks for the player. Add it to <see cref="TaskBoard"/> while it is enabled; <see cref="GameHud"/>
    /// shows the first list that isn't finished.
    /// </summary>
    public interface ITaskList
    {
        string TaskTitle { get; }
        /// <summary>The lowest one comes first.</summary>
        int TaskOrder { get; }
        /// <summary>No lines = nothing to show now.</summary>
        void GetTasks(List<TaskLine> lines);
    }

    public static class TaskBoard
    {
        private static readonly List<ITaskList> Lists = new();
        public static IReadOnlyList<ITaskList> All => Lists;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Lists.Clear();

        public static void Add(ITaskList list)
        {
            if (Lists.Contains(list)) return;
            Lists.Add(list);
            Lists.Sort((a, b) => a.TaskOrder.CompareTo(b.TaskOrder));
        }

        public static void Remove(ITaskList list) => Lists.Remove(list);
    }
}

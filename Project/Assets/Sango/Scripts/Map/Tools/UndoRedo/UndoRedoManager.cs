using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sango.Tools.UndoRedo
{
    /// <summary>命令独占的数据大小估计，不计编辑器、地图和其他共享资源。</summary>
    public interface IHistoryCost
    {
        long HistoryBytes { get; }
    }

    /// <summary>
    /// 按时间顺序只存一份历史。游标左侧已应用，右侧可重做。
    /// 裁剪和分支必须调用 Destroy，让地图外的模型、贴图等也能被回收。
    /// </summary>
    public class UndoRedoManager
    {
        readonly List<IUndoableCommand> commands = new List<IUndoableCommand>();
        int maxCount = Application.isMobilePlatform ? 40 : 100;
        long maxBytes = (Application.isMobilePlatform ? 32L : 128L) * 1024 * 1024;

        public event Action<IUndoableCommand> CommandAdded;
        public event Action HistoryChanged;
        public int Count => commands.Count;
        public int AppliedCount { get; private set; }
        public long HistoryBytes { get; private set; }
        public bool CanUndo => AppliedCount > 0;
        public bool CanRedo => AppliedCount < Count;
        public IUndoableCommand this[int index] => commands[index];

        public int MaxHistoryCount
        {
            get => maxCount;
            set
            {
                maxCount = Math.Max(0, value);
                if (Trim()) HistoryChanged?.Invoke();
            }
        }

        public long MaxHistoryBytes
        {
            get => maxBytes;
            set
            {
                maxBytes = Math.Max(0, value);
                if (Trim()) HistoryChanged?.Invoke();
            }
        }

        // 兼容旧查询接口。历史窗口直接用索引访问，不再为每一次操作分配临时栈。
        public Stack<IUndoableCommand> UndoStack
        {
            get
            {
                var result = new Stack<IUndoableCommand>(AppliedCount);
                for (int i = 0; i < AppliedCount; i++) result.Push(commands[i]);
                return result;
            }
        }

        public Stack<IUndoableCommand> RedoStack
        {
            get
            {
                var result = new Stack<IUndoableCommand>(Count - AppliedCount);
                for (int i = Count - 1; i >= AppliedCount; i--) result.Push(commands[i]);
                return result;
            }
        }

        static long Cost(IUndoableCommand command) =>
            command is IHistoryCost cost ? Math.Max(0L, cost.HistoryBytes) : 0L;

        void Release(int index)
        {
            var command = commands[index];
            HistoryBytes -= Cost(command);
            command.Destroy();
        }

        void DiscardRedo()
        {
            if (!CanRedo) return;
            for (int i = AppliedCount; i < Count; i++) Release(i);
            commands.RemoveRange(AppliedCount, Count - AppliedCount);
        }

        // 保留可连续回放的一段。预算为正时允许最近的单笔超限，避免大笔画无法撤销。
        bool Trim()
        {
            int left = 0, right = Count;
            int minimum = maxCount > 0 && maxBytes > 0 ? 1 : 0;
            while (right - left > minimum &&
                   (right - left > maxCount || HistoryBytes > maxBytes || maxBytes == 0))
            {
                if (AppliedCount - left > right - AppliedCount)
                    Release(left++);
                else
                    Release(--right);
            }
            if (left == 0 && right == Count) return false;
            if (right < Count) commands.RemoveRange(right, Count - right);
            if (left > 0) commands.RemoveRange(0, left);
            AppliedCount -= left;
            return true;
        }

        public void AddCommand(IUndoableCommand command, bool execute = false)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (execute) command.Execute();
            DiscardRedo();
            commands.Add(command);
            HistoryBytes += Cost(command);
            AppliedCount++;
            Trim();
            if (CanUndo) CommandAdded?.Invoke(command);
            HistoryChanged?.Invoke();
        }

        public bool Undo()
        {
            return MoveTo(AppliedCount - 1);
        }

        public bool Redo()
        {
            return MoveTo(AppliedCount + 1);
        }

        internal bool MoveTo(int position)
        {
            int start = AppliedCount;
            if (position < 0 || position > Count || position == start) return false;
            try
            {
                while (AppliedCount > position)
                {
                    commands[AppliedCount - 1].Undo();
                    AppliedCount--;
                }
                while (AppliedCount < position)
                {
                    commands[AppliedCount].Redo();
                    AppliedCount++;
                }
                return true;
            }
            finally
            {
                // 跳转多个步骤只通知一次，某步失败时保留已经完成的进度。
                if (start != AppliedCount) HistoryChanged?.Invoke();
            }
        }

        public void ClearHistory()
        {
            for (int i = AppliedCount - 1; i >= 0; i--) Release(i);
            for (int i = AppliedCount; i < Count; i++) Release(i);
            commands.Clear();
            AppliedCount = 0;
            HistoryBytes = 0;
            HistoryChanged?.Invoke();
        }

        public string GetNextUndoDescription() => CanUndo ? commands[AppliedCount - 1].Description : "无法撤销";
        public string GetNextRedoDescription() => CanRedo ? commands[AppliedCount].Description : "无法重做";
    }
}

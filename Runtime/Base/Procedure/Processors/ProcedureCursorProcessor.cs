using UnityEngine;

namespace XFramework
{
    /// <summary>
    /// 流程鼠标状态处理器
    /// </summary>
    public class ProcedureCursorProcessor : IProcedureProcessor
    {
        public void OnRefreshProcedureState(ProcedureRefreshContext context)
        {
            var cursorAttr = context.SubContext?.CursorAttr ?? context.ParentContext?.CursorAttr;
            for (int i = 0; i < context.ParallelBranches.Count; i++)
            {
                var branch = context.ParallelBranches[i];
                cursorAttr = branch.SubContext?.CursorAttr ?? branch.ParentContext?.CursorAttr ?? cursorAttr;
            }

            cursorAttr = context.OverlayContext?.CursorAttr ?? cursorAttr;

            if (cursorAttr == null)
            {
                GameCursor.ClearState(GameCursor.SourceProcedure);
                return;
            }

            GameCursor.SetState(
                GameCursor.SourceProcedure,
                cursorAttr.Visible,
                cursorAttr.LockMode,
                cursorAttr.Visible ? GameCursor.PriorityProcedureVisible : GameCursor.PriorityProcedureHidden);
        }
    }
}

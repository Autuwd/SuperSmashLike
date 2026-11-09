using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SuperSmashLike.UI
{
    // 【做什么】按屏幕/画布上的实际位置寻找方向上的下一个 Selectable
    // 【为什么】设置页的 Tab 在一行、控件在下方，若用 List 顺序做导航：
    //   ① 从上排 Tab 按↓会走到下一个 Tab，而不是进入子页；
    //   ② 从三个并排方案按钮按↓会走到同排按钮；
    //   ③ 想走到下一行只能一直按→（线性列表的下一项）。
    //   几何导航按视觉位置选最近项，方向键行为与画面一致。
    internal static class MenuLayoutNavigation
    {
        private const float MinAxisDelta = 2f;
        private const float CrossAxisWeight = 0.6f;

        public static Selectable FindNext(
            IReadOnlyList<Selectable> items,
            Selectable current,
            int dx,
            int dy,
            Predicate<Selectable> filter = null)
        {
            if (items == null || current == null || (dx == 0 && dy == 0))
                return null;

            Vector2 origin = CenterOf(current);
            Selectable best = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null || item == current) continue;
                if (!item.gameObject.activeInHierarchy || !item.IsInteractable()) continue;
                if (filter != null && !filter(item)) continue;

                Vector2 delta = CenterOf(item) - origin;

                // 只接受目标方向上的候选；同排/同列的按钮不会被误判为“下/右”。
                if (dy > 0 && delta.y >= -MinAxisDelta) continue;
                if (dy < 0 && delta.y <= MinAxisDelta) continue;
                if (dx > 0 && delta.x <= MinAxisDelta) continue;
                if (dx < 0 && delta.x >= -MinAxisDelta) continue;

                float primary = dy != 0 ? Mathf.Abs(delta.y) : Mathf.Abs(delta.x);
                float cross = dy != 0 ? Mathf.Abs(delta.x) : Mathf.Abs(delta.y);
                float score = primary + cross * CrossAxisWeight;

                if (score < bestScore)
                {
                    bestScore = score;
                    best = item;
                }
            }

            return best;
        }

        public static Vector2 CenterOf(Selectable selectable)
        {
            var rt = selectable != null ? selectable.transform as RectTransform : null;
            if (rt == null) return Vector2.zero;
            return (Vector2)rt.TransformPoint(rt.rect.center);
        }
    }
}

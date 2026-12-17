using System;
using System.Collections.Generic;
using UnityEngine;

namespace MapGame.TextRpg
{
    [Serializable]
    public sealed class ItemTagLevel
    {
        public string tag;
        [Min(1)] public int level = 1;
    }

    [CreateAssetMenu(menuName = "Text RPG/Item", fileName = "New Item")]
    public sealed class RpgItem : ScriptableObject
    {
        [Tooltip("저장 파일에서 사용하는 고유 ID입니다. 출시 후에는 변경하지 마세요.")]
        public string persistentId;
        public string displayName = "아이템";
        [TextArea] public string description;
        public Sprite icon;
        [Min(0), Tooltip("가방에서 자신에게 사용했을 때 회복하는 체력입니다. 0이면 직접 사용할 수 없습니다.")]
        public int selfHeal;
        [Tooltip("사건 반응을 판정하는 내부 속성입니다. 플레이어 가방에는 표시하지 않습니다.")]
        public List<ItemTagLevel> tags = new List<ItemTagLevel>();

        internal static string NormalizeTag(string tag) => tag == null ? "" : tag.Trim();

        public int GetTagLevel(string tag)
        {
            string key = NormalizeTag(tag);
            if (key.Length == 0 || tags == null) return 0;
            int level = 0;
            foreach (ItemTagLevel entry in tags)
                if (entry != null && string.Equals(NormalizeTag(entry.tag), key, StringComparison.OrdinalIgnoreCase))
                    level = Math.Max(level, entry.level);
            return level;
        }

        public bool IsValid(out string error)
        {
            if (selfHeal < 0) { error = "직접 사용 회복량은 0 이상이어야 합니다."; return false; }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (tags != null)
                foreach (ItemTagLevel entry in tags)
                    if (entry == null || NormalizeTag(entry.tag).Length == 0 || entry.level < 1 || !seen.Add(NormalizeTag(entry.tag)))
                    { error = "아이템의 내부 속성 이름·레벨과 중복 지정을 확인하세요."; return false; }
            error = null;
            return true;
        }
    }
}

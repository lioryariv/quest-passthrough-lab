using UnityEngine;

namespace QuestVisionStream.Utils
{
    public static class ResolutionUtils
    {
        public static Vector2Int ComputeStreamResolution(int sourceWidth, int sourceHeight, int maxWidth = 0, int maxHeight = 0)
        {
            var width = maxWidth > 0 ? Mathf.Min(maxWidth, sourceWidth) : sourceWidth;
            var height = maxHeight > 0 ? Mathf.Min(maxHeight, sourceHeight) : sourceHeight;

            var aspect = sourceHeight > 0 ? (float)sourceWidth / sourceHeight : 1f;
            if (height > 0 && width / (float)height > aspect)
            {
                width = Mathf.RoundToInt(height * aspect);
            }
            else
            {
                height = Mathf.RoundToInt(width / aspect);
            }
            return new Vector2Int(Mathf.Max(1, width), Mathf.Max(1, height));
        }
    }
}

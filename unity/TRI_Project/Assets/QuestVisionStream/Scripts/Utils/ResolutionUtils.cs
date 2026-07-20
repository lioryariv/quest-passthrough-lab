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
            // Video encoders commonly require even-sized YUV planes. Keeping this
            // invariant here prevents a one-pixel rounding error from breaking capture.
            return new Vector2Int(ToEvenAtLeastTwo(width), ToEvenAtLeastTwo(height));
        }

        private static int ToEvenAtLeastTwo(int value)
        {
            return Mathf.Max(2, value & ~1);
        }
    }
}

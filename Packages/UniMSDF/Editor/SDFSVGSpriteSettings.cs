using System;
using UnityEngine;

namespace UniMSDF {
    [Serializable]
    public sealed class SDFSVGSpriteSettings {
        public bool createSprite;
        [Min(0.0001f)] public float pixelsPerUnit = 100f;
        public SpriteMeshType meshType = SpriteMeshType.Tight;
        [Range(0, 32)] public int extrude = 1;
        public SpriteAlignment alignment = SpriteAlignment.Center;
        public Vector2 customPivot = new Vector2(0.5f, 0.5f);
        public Vector4 border;
        public bool generateFallbackPhysicsShape = true;
    }

    public static class SDFSVGSpriteFactory {
        public static Sprite Create(Texture2D texture, Rect viewportRect, string name, SDFSVGSpriteSettings settings) {
            if (texture == null) throw new ArgumentNullException(nameof(texture));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return Create(texture, viewportRect, name, settings, settings.pixelsPerUnit);
        }

        internal static Sprite Create(
            Texture2D texture, Rect viewportRect, string name, SDFSVGSpriteSettings settings, float pixelsPerUnit) {
            if (texture == null) throw new ArgumentNullException(nameof(texture));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            Validate(texture, viewportRect, settings);
            if (!float.IsFinite(pixelsPerUnit) || pixelsPerUnit <= 0f)
                throw new ArgumentOutOfRangeException(nameof(pixelsPerUnit), "Effective sprite pixels per unit must be finite and positive.");

            var sprite = Sprite.Create(
                texture,
                viewportRect,
                GetPivot(settings.alignment, settings.customPivot),
                pixelsPerUnit,
                (uint)settings.extrude,
                settings.meshType,
                settings.border,
                settings.generateFallbackPhysicsShape);
            sprite.name = name;
            return sprite;
        }

        public static Vector2 GetPivot(SpriteAlignment alignment, Vector2 customPivot) => alignment switch {
            SpriteAlignment.Center => new Vector2(0.5f, 0.5f),
            SpriteAlignment.TopLeft => new Vector2(0f, 1f),
            SpriteAlignment.TopCenter => new Vector2(0.5f, 1f),
            SpriteAlignment.TopRight => new Vector2(1f, 1f),
            SpriteAlignment.LeftCenter => new Vector2(0f, 0.5f),
            SpriteAlignment.RightCenter => new Vector2(1f, 0.5f),
            SpriteAlignment.BottomLeft => new Vector2(0f, 0f),
            SpriteAlignment.BottomCenter => new Vector2(0.5f, 0f),
            SpriteAlignment.BottomRight => new Vector2(1f, 0f),
            SpriteAlignment.Custom => customPivot,
            _ => new Vector2(0.5f, 0.5f),
        };

        private static void Validate(Texture2D texture, Rect viewportRect, SDFSVGSpriteSettings settings) {
            if (!float.IsFinite(settings.pixelsPerUnit) || settings.pixelsPerUnit <= 0f)
                throw new ArgumentOutOfRangeException(nameof(settings.pixelsPerUnit), "Sprite pixels per unit must be finite and positive.");
            if (settings.extrude < 0 || settings.extrude > 32)
                throw new ArgumentOutOfRangeException(nameof(settings.extrude), "Sprite extrude must be between 0 and 32.");
            Vector2 pivot = GetPivot(settings.alignment, settings.customPivot);
            if (!float.IsFinite(pivot.x) || !float.IsFinite(pivot.y) ||
                pivot.x < 0f || pivot.x > 1f || pivot.y < 0f || pivot.y > 1f)
                throw new ArgumentOutOfRangeException(nameof(settings.customPivot), "Sprite pivot must use finite normalized values from 0 to 1.");
            if (viewportRect.width <= 0f || viewportRect.height <= 0f ||
                viewportRect.xMin < 0f || viewportRect.yMin < 0f ||
                viewportRect.xMax > texture.width || viewportRect.yMax > texture.height)
                throw new ArgumentOutOfRangeException(nameof(viewportRect), "Sprite viewport rect must be positive and inside the texture.");
            float left = settings.border.x;
            float bottom = settings.border.y;
            float right = settings.border.z;
            float top = settings.border.w;
            if (!float.IsFinite(left) || !float.IsFinite(bottom) ||
                !float.IsFinite(right) || !float.IsFinite(top) ||
                left < 0f || bottom < 0f || right < 0f || top < 0f ||
                left + right > viewportRect.width ||
                bottom + top > viewportRect.height)
                throw new ArgumentOutOfRangeException(nameof(settings.border), "Sprite border must be finite, non-negative, and fit inside the cropped viewport.");
        }
    }
}

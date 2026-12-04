# UniMSDF

UniMSDF generates signed distance-field textures from SVG assets in managed C#. The package is self-contained and does not load, call, or distribute native binaries.

## Importing

- `.sdf.svg` defaults to SDF generation.
- `.psdf.svg` defaults to PSDF generation.
- `.msdf.svg` defaults to MSDF generation.
- `.mtsdf.svg` defaults to MTSDF generation.
- The importer inspector keeps a Generation Mode dropdown initialized from the filename; it can be overridden with SDF, PSDF, MSDF, or MTSDF.
- By default, UniMSDF registers as an importer for `.svg` assets.

### SVG importer conflicts

If another package also provides an importer for `.svg`, Unity may report an importer conflict. To leave ordinary `.svg` assets to that package while retaining UniMSDF support for the specially named files, add this scripting define symbol:

```text
UNIMSDF_DISABLE_DEFAULT_SVG_IMPORTER
```

Add the symbol in **Edit > Project Settings > Player > Other Settings > Script Compilation > Scripting Define Symbols** for the affected build target. Unity recompiles the editor scripts after the change. When the symbol is defined, UniMSDF registers only `.sdf.svg`, `.psdf.svg`, `.msdf.svg`, and `.mtsdf.svg`; ordinary `.svg` files continue to use the project's other SVG importer.

If Unity continues to show an affected asset with the previous importer after recompilation, right-click the asset and choose **Reimport**.

The shared generator defaults follow the reference msdfgen defaults where the
importer has an equivalent: scale `1`, signed-distance range `-1..1`, overlap
support enabled, edge-priority error correction with edge checks, Simple edge
coloring, a `3`-radian corner threshold, and seed `0`. The default range is in
SVG source units, so it matches the reference CLI's two-pixel range at the
default scale of `1`; changing the scale does not automatically rescale this
source-unit range.

The importer preserves the SVG viewport without power-of-two padding by
default and does not generate mipmaps. The Mipmap Filter dropdown offers None,
Box, and Kaiser; Box and Kaiser generate each lower mip from the complete source
frame using the selected downsampling filter. Unlike the CLI's default `64x64` output
canvas, the importer sizes its texture from the SVG viewport. Platform max-size
limits, format/compression profiles, and Sprite sub-assets are Unity-specific
features rather than direct msdfgen CLI settings.

When mipmaps are enabled, **Ignore Mipmap Limit** can exempt the texture from
Unity's global and group mipmap limits. **Mipmap Limit Group** selects an
existing project group; None uses the global limit. By default, textures respect
the global limit and have no group. A missing saved group is retained and uses
the global limit until that group exists. Disabling mipmaps or ignoring limits
does not erase the saved group. These settings are shared across platforms and
do not replace each platform's maximum texture size.

Unity's public API does not provide mipmap streaming or streaming priority for
these generated textures, so streaming cannot be enabled in this importer.

## Sprite output

Enable **Create Sprite** to import one Sprite sub-asset alongside the Texture2D. The Texture2D remains the main imported object.

The Sprite is always cropped to the original SVG viewport. Power-of-two padding and platform max-size canvas space are excluded from its texture rect.

Single-sprite controls match the public settings available to custom ScriptedImporters:

- Pixels Per Unit
- Full Rect or Tight mesh
- Extrude Edges
- Center, edge/corner, or custom pivot
- Border (left, bottom, right, top)
- Generate Physics Shape

Pixels Per Unit is stored independently from platform max size. With None or
padding sizing, the generated sprite uses the configured PPU, so a
platform-specific smaller texture may display at a different world size.
With power-of-two stretch, the generated sprite instead scales its PPU by the
geometric mean of the final horizontal and vertical stretch factors, including
any platform max-size reduction. The configured PPU remains unchanged. This
preserves both dimensions for uniform scaling and balances the size change for
unequal scaling, but cannot undo the resulting aspect-ratio distortion.

## Platform texture settings

Texture representation is configured with Default, Standalone, Android, and iPhone platform tabs.

- Platform tabs can override Default; disabled overrides inherit Default values.
- Each profile supports maximum size, Bilinear or Mitchell resizing, format, compression mode, compressor quality, and Crunch where supported.
- New imports use automatic formats, which preserve every logical SDF channel and omit unused alpha for MSDF where supported. Standalone, Android, and iPhone use target-appropriate compression.
- Automatic 16-bit UNorm and 32-bit float options describe the uncompressed source precision per channel; compression, if enabled, determines the final storage. The legacy Automatic Truecolor setting behaves like Automatic and appears as Automatic.
- The format dropdown only offers formats that preserve the selected mode and work on the selected platform. Default formats must work on all supported platforms; multi-selection offers formats compatible with every selected mode.
- An incompatible previously saved format is retained but ignored: the importer warns and uses Automatic until a compatible format is selected. If compression cannot be applied, including due to texture dimensions or mipmaps, the importer warns and keeps the uncompressed texture.
- The default max-size limit is 2048 pixels; it only changes output when an SVG exceeds that size.

## Texture output

Distance data is linear; do not apply sRGB conversion while sampling it.

| Mode | Logical channels | Reconstruction |
| --- | --- | --- |
| SDF | 1 | Sample the distance directly |
| PSDF | 1 | Sample the perpendicular distance |
| MSDF | 3 | Median of RGB |
| MTSDF | 4 | Median of RGB plus true distance in alpha |

When SDF or PSDF is stored in a texture with multiple channels, the distance is copied to every available color and alpha channel. Color compression starts from replicated channels, but lossy compression can introduce small channel differences.

The importer encodes generated floating-point values into supported uncompressed 8-bit, 16-bit, or 32-bit texture storage. A requested compressed format is produced from valid uncompressed distance data.
RGB48 requests generate using RGBA64 because RGB48 cannot be sampled reliably on all GPUs; this preserves 16-bit color precision before any compression.
UNorm and half-float storage clamps values to 0–1, while 32-bit float storage can preserve mapped distances outside that range.

The zero contour is at `0.5`. The configured lower and upper signed-distance limits define the mapping in SVG user units.

## Sizing

Power-of-two padding is optional and disabled by default; when enabled, it preserves aspect ratio. Stretch mode explicitly changes the projection on each axis. With Box or Kaiser mip filtering enabled, each lower mip is generated from the complete source frame at the preceding level's resolution, then downsampled using the selected filter rather than only cropping the base level.

Maximum-size reductions are performed on normalized floating-point distance data before quantization and compression. This preserves the contour more accurately than downscaling encoded texture bytes.

## SVG scope

The converter currently supports path commands, basic SVG geometry, groups, and affine transforms. Malformed or geometry-empty SVGs are rejected. This managed parser is not a drop-in replacement for the reference source's `loadSvgShape`: reference behavior depends on build configuration, including optional Skia support, so input coverage can differ. This package intentionally retains its documented subset rather than expanding it as part of default-setting alignment. Text, raster images, external references, masks, filters, paint servers, stroke-to-outline conversion, and arbitrary CSS should not be assumed to behave like a browser renderer.

## Shader sampling

```hlsl
float Median(float3 value) {
    return max(min(value.r, value.g), min(max(value.r, value.g), value.b));
}
```

## Attribution

The managed algorithm is based on msdfgen by Viktor Chlumsky. Its applicable license notice is included with the package. UniMSDF contains the managed implementation it needs; external reference source files are not required by the package.

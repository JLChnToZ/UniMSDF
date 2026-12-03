# UniMSDF

UniMSDF is a Unity package that imports specially named SVG files as signed distance-field textures. It provides a managed C# implementation and does not require native msdfgen binaries.

## Features

- Imports `.sdf.svg` and `.msdf.svg` files through Scripted Importers.
- Supports SDF, PSDF, MSDF, and MTSDF generation.
- Produces linear Unity textures with platform-specific format and compression settings.
- Supports Default, Standalone, Android, and iPhone texture profiles.
- Supports power-of-two padding, None/Box/Kaiser mipmap filtering, maximum dimensions, and Bilinear/Mitchell resizing.
- Optionally creates a single Sprite cropped to the original SVG viewport.

## Repository layout

- [`Packages/UniMSDF`](Packages/UniMSDF) — importable Unity package and editor tooling.
- [`Assets`](Assets) — sample Unity project content.

## Using the package

The package is embedded at `Packages/UniMSDF`, so it is already available in this Unity project.

To use it in another project:

1. Add the `Packages/UniMSDF` directory to a Unity project using the Package Manager, or copy it into that project's `Packages` directory.
2. Rename an SVG source to `.sdf.svg` or `.msdf.svg`; the suffix selects the default generation mode.
3. Select the asset in Unity to override the generation mode if needed and configure its importer settings.

See the [package README](Packages/UniMSDF/README.md) for supported distance modes, texture settings, Sprite output, SVG scope, and shader sampling.

## Testing

The EditMode tests are under [`Packages/UniMSDF/Tests`](Packages/UniMSDF/Tests). Run them from Unity's Test Runner using Edit Mode.

The generated editor test assembly can also be compiled from the command line:

```powershell
dotnet build UniMSDF.Editor.Tests.csproj --no-restore --nologo
```

## Requirements

- Unity 2022.3
- Burst 1.8.7+
- Collections 2.1.4
- Mathematics 1.2.6

## Attribution

The managed algorithm is based on [msdfgen](https://github.com/Chlumsky/msdfgen) by Viktor Chlumsky. See the license notice in `Packages/UniMSDF/Runtime/MSDFGen/COPYING`.

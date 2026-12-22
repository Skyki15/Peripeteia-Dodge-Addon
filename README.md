# Dodge

BepInEx mod for the game Peripeteia. Side step, dive roll and a timed landing roll for Marie.

**Download:** [Dodge on ModDB](https://www.moddb.com/games/peripeteia/addons/dodge-addon)

See [README.txt](README.txt) for the full guide, settings and changelog.

## Credits

Dodge sounds: MADNESS: Project Nexus. They are **not** covered by the MIT license: free, non-commercial use with credit only.

## Install

Requires BepInEx 6 bleeding edge build 793 (`BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip` from https://builds.bepinex.dev/projects/bepinex_be). BepInEx 5 and the Mono versions don't work: the game is IL2CPP.

Put `DodgeMod.dll` into `Peripeteia\BepInEx\plugins\DodgeMod\`.

## Building

```
dotnet build -c Release -p:GameDir="C:\path\to\Peripeteia"
```

The game folder must have BepInEx installed and started once (for the `BepInEx\interop` assemblies). The build copies the mod into `BepInEx\plugins\DodgeMod`.

## License

MIT (the code; not the sounds, see Credits)

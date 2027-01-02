# MCC 2.0 Early Access Build 15

> [!IMPORTANT]
> This is an early access, preview build of the new upcoming Minecraft Console Client 2.0.
> Support is provided on our Discord server, do not open issues here

> [!IMPORTANT]
> The old configuration, scripts, and Chat Bots do not work in MCC 2.0 as of now. Everything is brand new.
> The release version will port configurations, but won't port ChatBots or scripts, for this I'll provide separate AI skills that you could use to convert old Scripts and Chat Bots into Beacon Scripts and Plugins.

> [!NOTE]
> This early-access build comes from [`feat/mcc-2.0`](https://github.com/MCCTeam/Minecraft-Console-Client/tree/feat/mcc-2.0/)
> You can use `/help` and `/man` for help and manuals for commands, features, and plugins.
> You can use `Mcc.Cli --help` for the help on the CLI usage and parameters

## Documentation

**The documentation is located in the repo**: [here](https://github.com/MCCTeam/Minecraft-Console-Client/tree/feat/mcc-2.0/docs)

## Start MCC

1. Download the archive for your operating system and architecture from this release.
2. Extract the archive. It contains one MCC executable and the license file.
3. Run `Mcc.Cli.exe` on Windows or `./Mcc.Cli` on Linux and macOS.
4. Follow the login prompts. Use `--help` for command-line options, or `/help` and `/man` inside MCC.

MCC creates its configuration files on first startup. MCC 2.0 uses TOML configuration, Beacon scripts and DMCBK plugins; legacy INI files, scripts and ChatBots need migration.

## Changes

- MCC can join Minecraft 26.4 and 26.4.1.
- Movement is closer to the vanilla client at edges, steps and lava.
- Signed chat works after a proxy moves you to another server. A private message no longer breaks later messages from the same player on 1.19 and later.
- The password prompt no longer loses characters or shows a pasted password.
- The classic console is much faster in terminals that answer slowly.
- Fix a disconnect on 1.14 to 1.19.2 when the server plays an entity sound.
- Beacon scripts can read item lore, villager professions, trade prices, block properties and biome names.
- The TUI status bar has icons for nine more effects.
- MCC uses UTF-8 when another program runs it through pipes.

Run `/plugins update all` after you install this build. Build 15 does not load the plugin versions for build 14. The marketplace has new versions of all 25 official plugins.

Plugin authors: set the `umpk` range in `plugin.toml` to `>=0.12.0-beta <0.13.0`. Then rebuild compiled plugins against the new packages.

## Downloads

| Platform | Archives |
| --- | --- |
| Windows | x86 (32-bit), x64, ARM64 |
| macOS | x64, ARM64 |
| Linux with glibc | x64, ARM32, ARM64 |
| Linux with musl, including Alpine | x64, ARM32, ARM64 |

Choose the Linux variant that matches your distribution. Windows ARM32, Linux x86 and 32-bit macOS are outside [.NET 10's supported architectures](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md).

`SHA256SUMS` contains the digest for every archive. The build uses DMCBK `0.1.0-preview.13` and UMPK `0.12.0-beta.1`.

For the MCC 2.0 Python installer, select this preview explicitly:

```sh
python3 tools/install_mcc.py --version v2.0.0-early-access.15
```

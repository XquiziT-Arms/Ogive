# <img src="src/Ogive/Assets/Ogive.png" alt="" width="48" align="top"> Ogive

**GMP on Steroids** (beta). A calm place to explore a rifle load: change a number and watch pressure and velocity answer.

Ogive is a new interface for GMP (GRTMultiPlatform), the XquiziT Arms rewrite of Gordon's Reloading Tool. Every
result is computed by GMP's engine, running unchanged inside Ogive: Ogive adds the interface only. It opens the same
.grtload files, uses the same powder, bullet and cartridge database, and gives the same numbers. It runs on Windows,
macOS and Linux.

Ogive is made by XquiziT Arms. It is **not affiliated with Gordon's Reloading Tool**; please don't ask the Gordon's
Reloading Tool team for help with it.

> **Safety:** a simulation is not load data. Start from a published manual, work up in small steps and stop at the
> first sign of pressure. You use this software and its results at your own risk.

This is the first public release, and it is a beta: please tell us what you find (see below).

![Welcome to Ogive: start a new load, open a load file, search everything, and your database by topic](docs/readme/welcome.png)

![Ogive's Canvas: a load's muzzle velocity, peak pressure, pressure and velocity curves, and the charge slider](docs/readme/canvas.png)

## Download

Get the zip for your system from the [latest release](../../releases/latest):

| System | Zip |
|---|---|
| Windows 10/11 (64-bit) | `Ogive-<version>-win-x64.zip` |
| macOS 12 and later, Apple silicon (M1 and later) | `Ogive-<version>-osx-arm64.zip` |
| macOS 12 and later, Intel | `Ogive-<version>-osx-x64.zip` |
| Linux (64-bit, x86_64) | `Ogive-<version>-linux-x64.zip` |

Unzip it anywhere and keep the `Ogive` folder together: the program needs the files beside it, and the `Database`
folder in the zip is GMP's database (the same one GMP ships). The `READ ME.txt` in the zip, in 27 languages, has the
details. **Check for updates** in About Ogive tells you when a new release is out (Ogive asks once whether to check
when it starts; it only reads a small file on this repo's releases page and downloads nothing itself).

**Your entries from Gordon's Reloading Tool.** On its very first start, Ogive copies your own entries (calibers,
projectiles, powders and guns) from Gordon's Reloading Tool on the same computer into the folder it shares with GMP,
just as GMP does, so they are ready to use. It only reads them: Gordon's Reloading Tool's files are never changed. If
you'd rather start without them, then before the first start rename Gordon's Reloading Tool's folder,
`%AppData%\GordonsReloadingTool` (paste that into the File Explorer address bar), for example to
`GordonsReloadingTool-off`. You don't need to rename it back, and nothing is lost in Gordon's Reloading Tool: the next
time you add to your user data there, it writes a fresh set of these files. (Ogive and GMP copy only while they have
no entries of their own.)

## Running it

The apps are not signed or notarised, so Windows and macOS warn the first time.

- **Windows:** double-click `Ogive.exe`. If SmartScreen says "Windows protected your PC", choose **More info**, then
  **Run anyway**.
- **macOS:** do this once for each new version, before you open the app:

  1. Unzip it with Finder (double-click the zip) and put the `Ogive` folder where you want to keep it. Other unzip
     tools can leave parts out, and macOS then says Ogive.app is damaged.
  2. Open **Terminal** (press Cmd+Space, type `Terminal`, press Return).
  3. Drag the file `Unblock Ogive.command` from that folder onto the Terminal window, then press Return. Terminal
     says "Done: Ogive is unblocked." (Double-clicking that file doesn't work: macOS blocks it too.)
  4. Double-click `Ogive.app`.

  Or by hand, in place of step 3: type this, with a space at the end, and **don't press Return yet**:

  ```
  xattr -dr com.apple.quarantine 
  ```

  then drag the `Ogive` folder onto the Terminal window and press Return. If it worked, Terminal shows no message.

  This tells macOS that you trust this download; it doesn't change any other macOS setting. If you skip it, macOS may
  say that it can't check the app or that the app is damaged. If you see that message, choose Cancel or Done, not Move
  to Trash, and do the steps above. Don't use "Open Anyway" in System Settings: macOS may then run the app from a
  temporary copy that can't see the database or the Loads folder beside it.
- **Linux:** start `./Ogive` in the unzipped folder. Run `./install.sh` once to add Ogive to your applications menu
  and desktop and to open load files with it (for this user only, no administrator needed);
  `./install.sh --uninstall` takes them away again. A desktop system has what Ogive needs; on a minimal one, install
  fontconfig, ICU and the X11 libraries (the zip's `READ ME.txt` names the packages).

Ogive keeps its settings in your user folder; nothing about you or your loads is sent anywhere. To run it from a USB
stick, see the zip's `READ ME.txt`.

## Help, bugs and ideas

Ogive shares the GRTMultiPlatform Discord with GMP: **https://discord.gg/ngujG5n2au**

- Bugs: #bugs. Say it is Ogive, with the version (About Ogive shows it), your OS, the steps, and the load file if
  you can. One problem per post.
- Questions: #help
- Ideas: #feature-requests
- New versions are announced in #releases.

Issues can't be opened here directly; the "New issue" button points to the Discord. Security problems:
[SECURITY](SECURITY.md). What changed in each version: [CHANGELOG](CHANGELOG.md).

## Credits

- **Gordon**, who wrote Gordon's Reloading Tool and gave it to reloaders everywhere. These numbers began with him.
- **Charlie**, who keeps the database up to date.
- **XquiziT Arms**, who wrote GMP and Ogive.

Designed by Claude.

## Building from source

Ogive compiles GMP's engine and core from GMP's own source, so its numbers are GMP's. Check out
[GRTMultiPlatform](https://github.com/XquiziT-Arms/GRTMultiPlatform) next to this repo (as `../GRTMultiPlatform`),
or point at another copy with `-p:GmpRoot=/path/to/GRTMultiPlatform/`. You need the .NET 10 SDK (`global.json` pins
10.0.100); the app itself targets net10.0.

```
dotnet build Ogive.sln
dotnet run --project src/Ogive
dotnet test tests/Ogive.Tests
```

The database of Gordon's Reloading Tool is encrypted, and its passphrase is not in this repo or GMP's. A build
without it runs, but can't open `GordonsReloadingTool.db`, and the tests that need the database skip. Use the release
zips to run the app. `packaging/package.sh` builds the zips.

## Licence

Ogive is under the GNU General Public License v3.0 only; see [LICENSE.txt](LICENSE.txt). The database and short
labels of Gordon's Reloading Tool belong to its rights holders and are not covered by that licence; see
[NOTICE](NOTICE).

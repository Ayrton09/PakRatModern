# PakRat Modern 1.3.3

Maintenance release. Maps saved with 1.3.2 open the same way, and nothing
needs to be converted. Update if you use the scan, edit maps that come from
other people, or keep the GUI open while you recompile in Hammer.

## Fixed: saving could drop files from a map without warning

Every ZIP records how many files it holds. A few tools write that number
wrong, and with more than 65535 entries it wraps around. The GUI trusted it:
if a map's PAK said "1 file" but held 2, only the first was loaded, and saving
removed the second from the map with no message. The GUI now reads the whole
file list, as the command line tool always did.

Two related checks now match the command line tool too:

- A file whose name in its local header differs from the name in the file
  list is refused, because there is no way to know which name is right.
- The size and file-count limits are checked against every file in the PAK
  before anything is read, including files that are skipped for having an
  unsafe name. Folders no longer count towards the file limit.

## Fixed: a single Enter could throw your changes away

Three questions had the destructive answer as the default button, so pressing
Enter or Space picked it:

- **Saving over a map that was recompiled** defaulted to *reload from disk*,
  which discarded every change made since opening. It now defaults to
  *Cancel*.
- **Coming back to the window after a recompile** defaulted to *reload* even
  with unsaved changes. With unsaved changes it now defaults to *No*.
- **Closing or opening another map with unsaved changes** defaulted to
  *discard*. It now defaults to *No*.

## Fixed: the "changed on disk" question could appear in the middle of something else

Closing any dialog (renaming an entry, the scan results, the "unsaved changes"
question) gives the main window focus again, and that triggered the check for
a recompiled map right in the middle of the operation that opened the dialog.
Answering *Yes* swapped the map underneath it: a rename failed with "Entry not
found", files from the scan were added to the reloaded map, and closing the
window asked a second, unrelated question. The check now waits until the
operation is over and is skipped while the window is closing.

## Fixed: scan

Faster:

- A game with many folders in `custom/` (common in TF2) made the scan check
  every file once per folder, several times over. A large map with 200 custom
  folders took close to three minutes; it now takes about two seconds.

Stopped failing:

- A `gameinfo.txt` line with an invalid path (for example `Game "bad|path"`)
  aborted the whole scan. The line is now ignored.
- With a Game Path ending in a slash (`...\tf\`), the game's own VPKs under
  `|all_source_engine_paths|` were looked up in the wrong folder and their
  files were reported as *Missing on disk*.

Finds more of what the map needs:

- Materials written on one line, or with several parameters per line, lost
  every texture after the first. For example
  `UnlitGeneric { $basetexture "a/one" }` or
  `"$basetexture" "a/t1" "$bumpmap" "a/t2"`. Materials are now read token by
  token, so line breaks no longer matter. Comments and `[$X360]` style
  conditions are understood.
- `$underwateroverlay` and `$fallbackmaterial` point to another material
  (`.vmt`), not to a texture. They were reported as missing `.vtf` files and
  the real material was never checked.
- Models that use `$includemodel` (usually a shared `_animations.mdl`) or an
  external `.ani` animation file now have those files packed too, along with
  the materials of the included model.
- Scripts started from an entity output (`...,RunScriptFile,myscript,...`)
  are found under `scripts/vscripts/`.
- Sounds whose names contain spaces or parentheses (`ambient_generic`), `.ogg`
  sounds in soundscapes, and video files (`.bik`, `.avi`, `.webm`) are found.

Fewer false alarms:

- For the skybox, only the six materials are requested. Before, a texture
  with the same name as each material was also requested and reported missing
  when the material used a different one.

## Fixed: GUI and command line tool now produce exactly the same map

Both tools are meant to write the same bytes for the same files. These cases
broke that:

- **Replacing a file with a name that differs only in capitals.** Replacing
  `materials/Custom/A.vmt` with `materials/custom/a.vmt` kept the old name in
  the command line tool and took the new one in the GUI. Both keep the name
  already in the map now.
- **Capital letters outside A to Z.** The GUI and the command line tool
  merged different sets of non-English letters as "the same file" (for
  example the Kelvin sign and `k`). Both now ignore case only for A to Z,
  which is what the engine does.
- **Spaces and control characters in names.** Only plain spaces at the start
  or end of a name are removed now, in both tools. Other characters stay part
  of the name or make it unsafe, the same way in both.

## Fixed: other issues in the GUI

- A file added from outside the Game Path under `materials\vgui\maps\` (menu
  thumbnails) was packed as `maps/...`, where the game never looks. Materials
  now always start at their innermost `materials` folder.
- A save that failed (the map locked by the game, a full disk) left the map in
  memory different from the file on disk, and a later touch of the file was
  mistaken for a recompile.
- Extracting through a folder link (junction or symlink) already present in
  the destination folder could write outside it. It is refused now, as in the
  command line tool.
- At 150 % scaling on a 1080p screen, or at 100 % on a 768-pixel-high screen,
  the window was taller than the screen and its bottom buttons were cut off.
  It now fits the screen.
- Dropping files on the tree view did nothing. Dropping several files together
  with a `.bsp` packed the `.bsp` into the map; it is now ignored.
- Dropping files no longer freezes Explorer while a question is open.
- Keyboard: **Delete** removes the selected entries, **F2** renames,
  **Enter** previews, and **Enter** in the path box opens the map typed there.
- Text files with Unix line endings are shown with their lines in the preview.
- When opening a map fails, the status bar says the previous map is still
  loaded instead of "Load a BSP to start".
- A scan row with an invalid internal path is listed as not added, instead of
  stopping **Add checked** halfway.
- Small fixes: exporting scan results to a read-only place shows an error, a
  path passed on the command line that does not exist is reported, the folder
  picker releases its resources and no longer opens the old dialog after you
  already chose a folder, and a game path is no longer added twice with
  different capitals.

## Fixed: command line tool

- `list` (and the final message of `add`, `remove` and `repack`) failed with a
  "charmap" error on names in Cyrillic, Chinese and similar scripts when the
  output was piped or redirected on Windows, including through
  `pakrat_modern.ps1`. After `add` or `remove` that happened once the map was
  already written, so a successful change ended with exit code 1.
- `extract <map.bsp> --out DIR PATTERN`, the order shown in the README, was
  rejected on Python 3.8 to 3.12. Patterns now work before or after the
  options.
- `verify` returned exit code 1 for a PAK with damaged compressed data or an
  encrypted entry. It now returns 2, as documented for a damaged PAK.
- `remove` with names that match nothing rewrote the map and its `.bak`
  anyway. It now writes nothing and exits with code 1.
- `pakrat_modern.ps1` on Windows PowerShell 5.1 broke a quoted path ending in a
  backslash (`--out "C:\my maps\"`). When it falls back to WSL it also
  converts `C:/...` paths and `--option=C:\...` values.

## Fixed: maps from other games

- A damaged lump table was sometimes read as a Left 4 Dead 2 table (whose
  fields are in a different order) and then saved in that order. That reading
  is now only tried for BSP version 21, the one Left 4 Dead 2 uses.
- A very large PAK could make the GUI fail with an "arithmetic overflow" error
  instead of the "BSP is too large" message.

## Release and repository

- A file in the map whose name is marked as UTF-8 but is not valid UTF-8 is
  refused by both tools. The GUI used to replace the bad bytes and save it
  under a different name; the command line tool failed with a raw codec error.
- Dependabot now keeps the GitHub Actions used to build and test up to date,
  and `SECURITY.md` explains how to report a vulnerability privately.
- The release workflow stops if the tag does not match the version of the
  application and the command line tool, and running it again no longer adds
  a second list of hashes to these notes.
- `build_release.ps1` cleans the previous build first, so an old DLL can no
  longer end up in the zip, and detects the Microsoft Store placeholder for
  Python instead of failing without explanation.
- The README now lists the requirements, what the zip contains, the exit codes
  of every command and the keyboard shortcuts.
